using NesCore;

namespace VbCore;

/// <summary>
/// The Nintendo Virtual Boy: the NVC CPU at 20 MHz, 64 KiB of WRAM, the VIP (two 384x224 eyes, double-buffered frame buffers),
/// the VSU (five wave channels and noise), the game pad, the timer, the wait controller and a link port with no partner. The CPU
/// drives time; the VIP's display frame (FCLK) is the frame the host sees, about 50.27 a second. Sources: the Virtual Boy Sacred
/// Tech Scroll (docs/cleanroom/VBCORE.md).
/// </summary>
public sealed partial class Vb
{
    /// <summary>CPU clock (Hz).</summary>
    public const int CpuClock = 20_000_000;
    /// <summary>CPU cycles of one display frame: 50.27 frames a second.</summary>
    public const int CyclesPerFrame = 397_850;
    /// <summary>Display frames a second.</summary>
    public const double DisplayRate = CpuClock / (double)CyclesPerFrame;
    /// <summary>Game pak RAM every game pak gets (what commercial game paks with RAM carry).</summary>
    public const int SramSize = 0x2000;

    public readonly V810 Cpu;
    public readonly Vip Vip;
    public readonly Vsu Vsu;

    readonly byte[] _wram = new byte[0x10000];
    readonly byte[] _sram = new byte[SramSize];
    bool _sramUsed;

    [NonState] byte[] _rom = [];
    [NonState] uint _romMask;
    [NonState] uint _romCrc;

    /// <summary>Frames completed since power on.</summary>
    public long FrameCount;

    /// <summary>The CPU runs until this cycle; register writes that schedule an earlier event move it (<see cref="Reschedule"/>).</summary>
    [NonState] public long StopAt;

    /// <summary>The game's title from the ROM header (printable ASCII of its Shift JIS bytes), or "".</summary>
    public string Title { get; private set; } = "";
    /// <summary>The header's 2-character maker code and 4-character game code.</summary>
    public string GameCode { get; private set; } = "";

    /// <summary>How the two eyes are shown (a host option; not saved in states).</summary>
    [NonState] public VbDisplayMode DisplayMode = VbDisplayMode.Anaglyph;

    /// <summary>The picture of the last frame (0xAARRGGBB, 768x224 allocated; see <see cref="FrameWidth"/>).</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[768 * 224];
    /// <summary>Width of the picture: 384, or 768 for the two-picture modes.</summary>
    public int FrameWidth => DisplayMode is VbDisplayMode.SideBySide or VbDisplayMode.CrossEye ? 768 : 384;
    /// <summary>Height of the picture: 224.</summary>
    public static int FrameHeight => 224;

    /// <summary>Called before every instruction when set (debugging tools; slows the core down).</summary>
    [NonState] public Action? StepHook;

    public Vb()
    {
        Cpu = new V810(this);
        Vip = new Vip(this);
        Vsu = new Vsu();
    }

    /// <summary>A game is loaded.</summary>
    public bool IsLoaded => _rom.Length != 0;

    /// <summary>The loaded ROM (not a copy).</summary>
    public ReadOnlySpan<byte> Rom => _rom;

    /// <summary>Loads a game pak image (a power-of-two size from 1 KiB to 16 MiB; the header and vectors sit at its end) and
    /// powers on. Throws <see cref="InvalidDataException"/> for a file that cannot be one.</summary>
    public void Load(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length < 0x400) throw new InvalidDataException("Not a Virtual Boy game: the file is smaller than 1 KB.");
        if (rom.Length > 0x1000000) throw new InvalidDataException("Not a Virtual Boy game: the file is larger than 16 MB.");
        if ((rom.Length & (rom.Length - 1)) != 0)
            throw new InvalidDataException($"Not a Virtual Boy game: a game pak's ROM size is a power of two ({rom.Length} bytes is not; the file may be damaged or have extra data).");
        _rom = rom.ToArray();
        _romMask = (uint)rom.Length - 1;
        _romCrc = Cartridge.Crc32Of(rom);
        int h = rom.Length - 0x220;
        Title = Ascii(rom.AsSpan(h, 20)).Trim();
        GameCode = Ascii(rom.AsSpan(h + 0x19, 6));
        Array.Clear(_sram);
        _sramUsed = false;
        Array.Clear(FrameBuffer);
        PowerOn();
    }

    static string Ascii(ReadOnlySpan<byte> b)
    {
        var chars = new char[b.Length];
        int n = 0;
        foreach (byte c in b) if (c is >= 0x20 and < 0x7F) chars[n++] = (char)c;
        return new string(chars, 0, n);
    }

    /// <summary>Power on: WRAM, VIP memory and the sound unit cleared (their content is undefined on the hardware), then a
    /// reset. The game pak RAM keeps its content.</summary>
    public void PowerOn()
    {
        Array.Clear(_wram);
        Vip.PowerOn();
        Vsu.PowerOn();
        Cpu.Cycles = 0;
        FrameCount = 0;
        Reset();
    }

    /// <summary>The reset signal: every component as System Reset lists; memories keep their content.</summary>
    public void Reset()
    {
        long now = Cpu.Cycles;
        Cpu.Reset();
        Vip.Reset(now);
        Vsu.Reset(now);
        ResetIo(now);
        UpdateIrq();
    }

    /// <summary>Runs one display frame (FCLK to FCLK): the eyes shown during it are in <see cref="FrameBuffer"/> afterwards.</summary>
    public void RunFrame()
    {
        if (!IsLoaded) return;
        _polled = false;
        ProcessEvents();
        long end = Vip.NextFrameAt;
        while (Cpu.Cycles < end)
        {
            StopAt = Math.Min(end, NextEventAt());
            if (StepHook != null) RunHooked();
            else Cpu.Run();
            ProcessEvents();
        }
        Vsu.Sync(Cpu.Cycles);
        Vip.Compose(FrameBuffer, DisplayMode);
        FrameCount++;
    }

    void RunHooked()
    {
        long stop = StopAt;
        while (Cpu.Cycles < stop)
        {
            StepHook?.Invoke();
            StopAt = Cpu.Cycles + 1;
            Cpu.Run();
            stop = Math.Min(stop, NextEventAt());
        }
        StopAt = stop;
    }

    long NextEventAt() => Math.Min(Vip.NextEventAt, Math.Min(_timerNextAt, Math.Min(_padDoneAt, _linkDoneAt)));

    /// <summary>A register write scheduled an event: stop the CPU there at the latest.</summary>
    internal void Reschedule() => StopAt = Math.Min(StopAt, NextEventAt());

    void ProcessEvents()
    {
        long now = Cpu.Cycles;
        if (Vip.NextEventAt <= now) Vip.Process(now);
        if (_timerNextAt <= now) RunTimer(now);
        if (_padDoneAt <= now) FinishPadRead();
        if (_linkDoneAt <= now) FinishLink();
    }

    /// <summary>The CPU's interrupt request: the highest level any component asks for (VIP 4, link 3, game pak 2, timer 1,
    /// game pad 0).</summary>
    internal void UpdateIrq()
    {
        int level = -1;
        if (Vip.IrqPending) level = 4;
        else if (_linkIrq || _ccsrIrq) level = 3;
        else if (_timerIrq) level = 1;
        else if (_padIrq) level = 0;
        Cpu.IrqLevel = level;
    }
}
