using NesCore;

namespace GbaCore;

/// <summary>
/// The Game Boy Advance (GBATEK "GBA Reference"): the ARM7TDMI on a 16.78 MHz bus, 256 KiB on-board and 32 KiB on-chip work
/// RAM, the I/O registers (Gba.Io.cs), four DMA channels (Gba.Dma.cs), four timers (Gba.Timers.cs), the PPU, the sound unit, the
/// cartridge with its backup memory and clock, and the BIOS (Nintendo's, when the user has a copy, or the original replacement
/// in GbaBios.cs). Time is counted in CPU cycles: every bus access adds its wait states (Gba.Bus.cs), and the events that happen
/// at fixed times (the PPU's line phases, timer overflows, sound samples) run from a small event table when time passes them.
/// </summary>
public sealed partial class Gba
{
    /// <summary>16.78 MHz: 2^24 cycles a second.</summary>
    public const int ClockRate = 16777216;
    /// <summary>228 lines of 1232 cycles.</summary>
    public const int CyclesPerFrame = 280896;
    /// <summary>59.7275 frames a second.</summary>
    public const double FrameRateHz = (double)ClockRate / CyclesPerFrame;
    public const int ScreenWidth = 240, ScreenHeight = 160;

    [NonState] public GbaCartridge? Cart;
    public readonly Arm7 Cpu;
    public readonly GbaPpu Ppu;
    public readonly GbaApu Apu;
    /// <summary>The cartridge's backup memory and GPIO port (state of the cartridge, so they live here, not on <see cref="Cart"/>).</summary>
    public readonly GbaSave Save = new();
    public readonly GbaGpio Gpio = new();
    readonly byte[] _ewram = new byte[0x40000];
    readonly byte[] _iwram = new byte[0x8000];
    /// <summary>The BIOS image in use: a user-supplied copy, or the built-in replacement (<see cref="GbaBios"/>).</summary>
    [NonState] byte[] _bios = GbaBios.BuiltInImage;
    /// <summary>True when the built-in BIOS is in use (its HLE traps are honoured).</summary>
    [NonState] internal bool BuiltInBios = true;
    /// <summary>CRC32 of <see cref="_bios"/> when it is the user's (0 for the built-in one): the BIOS's identity in states and movies.</summary>
    [NonState] uint _biosCrc;

    /// <summary>The picture of the last completed frame, 240x160, 0xAARRGGBB.</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[ScreenWidth * ScreenHeight];

    /// <summary>CPU cycles since power on.</summary>
    long _now;
    /// <summary>Frames completed since power on.</summary>
    public long FrameCount;
    bool _frameDone;
    uint _romCrc;

    public Gba()
    {
        Cpu = new Arm7(this);
        Ppu = new GbaPpu(this);
        Apu = new GbaApu(this);
    }

    /// <summary>CPU cycles since power on.</summary>
    public long Cycles => _now;

    /// <summary>Loads a cartridge (a .gba image) and powers on. Throws <see cref="InvalidDataException"/> for a file that is not a
    /// GBA ROM and <see cref="GbaUnsupportedCartException"/> for hardware that is not emulated (e-Reader, Play-Yan).</summary>
    public void Load(byte[] rom, byte[]? userBios = null)
    {
        var cart = GbaCartridge.Parse(rom);
        Cart = cart;
        Save.Configure(cart.SaveKind, cart.DetectSaveByAccess);
        Gpio.Configure(cart.HasRtc, RtcStartTime ?? DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        _romCrc = Crc32(rom);
        SetBios(userBios);
        ApplyEnhancements(); // Gba.Enhance.cs
        PowerOn();
    }

    /// <summary>Unix time the cartridge clock starts at when a game is loaded (null: the host's clock). Tests set it for
    /// repeatable runs.</summary>
    [NonState] public long? RtcStartTime;

    /// <summary>Uses a 16 KiB BIOS image (null: the built-in replacement). Takes effect at the next <see cref="PowerOn"/>.</summary>
    public void SetBios(byte[]? image)
    {
        if (image != null && image.Length != 0x4000) throw new InvalidDataException("A GBA BIOS image is 16384 bytes");
        _bios = image ?? GbaBios.BuiltInImage;
        BuiltInBios = image == null;
        _biosCrc = image == null ? 0 : Crc32(image);
    }

    /// <summary>True when a user-supplied BIOS image is in use.</summary>
    public bool OriginalBios => !BuiltInBios;

    internal static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++) crc = (crc >> 1) ^ (0xEDB88320 & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }

    /// <summary>Power cycle: RAM cleared (deterministic), every register reset, then the state the BIOS leaves when it hands
    /// over to the cartridge (GBATEK "BIOS RAM Usage", "SoftReset"): the intro is not shown.</summary>
    public void PowerOn()
    {
        Array.Clear(_ewram); Array.Clear(_iwram);
        Ppu.PowerOn();
        Apu.Reset();
        ResetIo();
        ResetDma();
        ResetTimers();
        ResetPrefetch();
        Save.Reset();
        Gpio.Fold(_now);
        Gpio.Reset();
        _now = 0;
        FrameCount = 0;
        _frameDone = false;
        InitEvents();
        Cpu.Reset();
        Boot();
    }

    /// <summary>The GBA has no reset button: a reset is a power cycle with battery memory kept.</summary>
    public void Reset() => PowerOn();

    /// <summary>Runs until the next vertical blank starts (the picture is then complete).</summary>
    public void RunFrame()
    {
        if (Cart == null) return;
        _frameDone = false;
        _keyPolled = false;
        CheckKeypadIrq();
        long limit = _now + CyclesPerFrame * 2L;
        while (!_frameDone)
        {
            StepInstruction();
            if (_holdArmed) RunExtraTime(); // overclock (Gba.Enhance.cs)
            // a frame always ends (stop mode with the display off would otherwise never return)
            if (_now >= limit) break;
        }
        _lagFrame = !_keyPolled;
        Apu.EndFrame(_now);
    }

    /// <summary>One step: a pending DMA transfer, one CPU instruction, or (halted) the time to the next event; then the events
    /// that are due.</summary>
    public void StepInstruction()
    {
        if (_dmaPending != 0) RunPendingDma();
        else if (Cpu.Halted)
        {
            if (_now < _nextEvent) _now = _nextEvent;
        }
        else
        {
            StepHook?.Invoke();
            Cpu.Step();
            _dmaBusHeld = false;
        }
        if (_now >= _nextEvent) RunEvents();
    }

    /// <summary>Diagnostics: called before every CPU instruction when set.</summary>
    [NonState] public Action? StepHook;

    // ---------------------------------------------------------------- events

    const int EvPpu = 0, EvTimer0 = 1, EvApu = 5, EvCount = 6;
    readonly long[] _events = new long[EvCount];
    long _nextEvent;

    void InitEvents()
    {
        Array.Fill(_events, long.MaxValue);
        _events[EvPpu] = Ppu.NextEventTime;
        _events[EvApu] = Apu.NextEventTime;
        UpdateNextEvent();
    }

    void UpdateNextEvent()
    {
        long m = long.MaxValue;
        for (int i = 0; i < EvCount; i++) if (_events[i] < m) m = _events[i];
        _nextEvent = m;
    }

    internal void Schedule(int ev, long when)
    {
        _events[ev] = when;
        if (when < _nextEvent) _nextEvent = when;
        else UpdateNextEvent();
    }

    void RunEvents()
    {
        while (_now >= _nextEvent)
        {
            // the earliest event first, so a timer that overflows before a line ends is seen before it
            int ev = 0;
            long t = _events[0];
            for (int i = 1; i < EvCount; i++) if (_events[i] < t) { t = _events[i]; ev = i; }
            _eventTime = t;
            switch (ev)
            {
                case EvPpu: _events[EvPpu] = Ppu.RunEvent(t); break;
                case EvApu: _events[EvApu] = Apu.RunEvent(t); break;
                default: TimerOverflow(ev - EvTimer0, t); break;
            }
            UpdateNextEvent();
        }
        _eventTime = -1;
    }

    /// <summary>The PPU entered vertical blank: the frame is complete.</summary>
    internal void FrameComplete()
    {
        Ppu.HdTiles?.EndFrame(); // GbaPpu.Hd.cs
        Array.Copy(Ppu.Output, FrameBuffer, FrameBuffer.Length);
        Ppu.HiResEndFrame(); // high-resolution rotation (GbaPpu.HiRes.cs)
        FrameCount++;
        _frameDone = true;
    }

    // ---------------------------------------------------------------- interrupts

    public const int IrqVBlank = 1, IrqHBlank = 2, IrqVCount = 4, IrqTimer0 = 8, IrqSerial = 0x80, IrqDma0 = 0x100,
        IrqKeypad = 0x1000, IrqGamePak = 0x2000;

    ushort _ie, _if;
    bool _ime;

    internal void RaiseIrq(int bits)
    {
        _if |= (ushort)bits;
        UpdateIrq();
    }

    void UpdateIrq()
    {
        bool pending = (_ie & _if & 0x3FFF) != 0;
        bool line = pending && _ime;
        // a new request passes the CPU's interrupt synchronizer first (the ARM7TDMI Technical Reference Manual, "Interrupt
        // latencies"), so an instruction that starts within a few cycles of it still runs. James Pond - Codename Robocod and
        // Winter Sports wait for VCOUNT = 160 with the VBlank IRQ on and a handler longer than the vertical blank: they only
        // leave the loop because a read of VCOUNT gets in before the IRQ. A CPU woken from halt takes it at once.
        if (line && !Cpu.IrqLine) _irqReadyAt = Cpu.Halted ? 0 : (_eventTime >= 0 ? _eventTime : _now) + IrqSyncCycles;
        if (pending) Cpu.Halted = false;
        Cpu.IrqLine = line;
    }

    /// <summary>Cycles from an interrupt request to the first instruction boundary where the CPU can take it: the TRM's
    /// Tsyncmin ("Minimum interrupt latencies": Tsyncmin + Tfiq = 5 cycles, Tfiq = 2; Tsyncmax is 4). Not measured on a
    /// console; the games above need at least 1.</summary>
    internal const int IrqSyncCycles = 3;
    /// <summary>The cycle from which the CPU takes the pending IRQ.</summary>
    long _irqReadyAt;
    /// <summary>The time of the event being run (-1 between events), so a request raised by it is timed from the event.</summary>
    [NonState] long _eventTime = -1;

    /// <summary>The pending IRQ has passed the synchronizer.</summary>
    internal bool IrqReady => _now >= _irqReadyAt;

    /// <summary>The CPU took the IRQ exception (the built-in BIOS's handler runs from here).</summary>
    internal void OnIrqEntered() { }

    // ---------------------------------------------------------------- input

    ushort _buttons;
    bool _keyPolled, _lagFrame;
    ushort _keycnt;

    /// <summary>Buttons held, bit 0..9 = A, B, Select, Start, Right, Left, Up, Down, R, L (KEYINPUT order, 1 = pressed).</summary>
    public ushort Buttons
    {
        get => _buttons;
        set { _buttons = (ushort)(value & 0x3FF); CheckKeypadIrq(); }
    }

    /// <summary>The last frame never read KEYINPUT.</summary>
    public bool LagFrame => _lagFrame;

    void CheckKeypadIrq()
    {
        if ((_keycnt & 0x4000) == 0) return;
        int sel = _keycnt & 0x3FF;
        bool hit = (_keycnt & 0x8000) != 0 ? sel != 0 && (_buttons & sel) == sel : (_buttons & sel) != 0;
        if (hit) RaiseIrq(IrqKeypad);
    }

    internal bool StateIsConsistent() =>
        Cpu.StateIsConsistent() && Ppu.StateIsConsistent() && Apu.StateIsConsistent() && DmaStateIsConsistent()
        && _pfCount is >= 0 and <= 8 && _pfProgress >= 0 && Save.StateIsConsistent() && Gpio.StateIsConsistent();
}
