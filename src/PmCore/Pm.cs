using NesCore;

namespace PmCore;

/// <summary>
/// The Nintendo Pokémon Mini: the Minx CPU (an Epson S1C88) at 4 MHz, 4 KiB BIOS, 4 KiB RAM shared with the PRC (the Program
/// Rendering Chip that draws the 96x64 picture into RAM and copies it to the LCD controller), three timers, the 256 Hz timer,
/// the second counter, the key pad, the shock sensor, the IR port (no partner), the rumble motor, the one-channel PWM sound and
/// the 8 KiB serial EEPROM. The PRC counter drives time: one frame is 65 PRC counts, about 71.9 frames a second. Sources: the
/// pokemon-mini.net hardware documentation and the S1C88 Core CPU Manual (docs/cleanroom/PMCORE.md).
/// </summary>
public sealed partial class Pm
{
    /// <summary>CPU clock (Hz).</summary>
    public const int CpuClock = 4_000_000;
    /// <summary>Clocks of one PRC count (the documentation measured 839-867, 855 on average).</summary>
    public const int PrcCountCycles = 856;
    /// <summary>PRC counts of a frame (01h-41h).</summary>
    public const int PrcCounts = 65;
    /// <summary>Clocks of one frame.</summary>
    public const int CyclesPerFrame = PrcCountCycles * PrcCounts;
    /// <summary>Frames a second.</summary>
    public const double DisplayRate = CpuClock / (double)CyclesPerFrame;
    /// <summary>Picture size.</summary>
    public const int Width = 96, Height = 64;
    /// <summary>Largest cartridge image (21 address lines).</summary>
    public const int MaxRomSize = 0x200000;

    /// <summary>The CPU.</summary>
    public readonly Minx Cpu;

    readonly byte[] _ram = new byte[0x1000];
    readonly byte[] _io = new byte[0x100];

    [NonState] byte[] _rom = [];
    [NonState] int _romMask;
    [NonState] uint _romCrc;
    [NonState] byte[] _bios = PmBuiltInBios.Image;

    /// <summary>The last byte on the data bus (what unmapped registers read).</summary>
    byte _openBus;

    /// <summary>Frames completed since power on.</summary>
    public long FrameCount;

    /// <summary>The game's title from the cartridge header (half-width katakana converted), or "".</summary>
    public string Title { get; private set; } = "";
    /// <summary>The header's 4-character game code ("MPBE"), or "".</summary>
    public string GameCode { get; private set; } = "";

    /// <summary>The picture of the last frame (0xAARRGGBB, 96x64).</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[Width * Height];

    /// <summary>Called before every instruction when set (debugging tools; slows the core down).</summary>
    [NonState] public Action? StepHook;

    /// <summary>Set when the PRC counter finished a frame.</summary>
    [NonState] bool _frameDone;

    /// <summary>A new console (load a game with <see cref="Load"/>).</summary>
    public Pm() => Cpu = new Minx(this);

    /// <summary>A game is loaded.</summary>
    public bool IsLoaded => _rom.Length != 0;

    /// <summary>The loaded ROM (mirrored up to a power of two).</summary>
    public ReadOnlySpan<byte> Rom => _rom;

    /// <summary>Loads a .min cartridge image (1 KB to 2 MB) and powers on; the BIOS is <see cref="OriginalBios"/> when set, else
    /// the built-in one. Throws <see cref="InvalidDataException"/> for a file that cannot be one.</summary>
    public void Load(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length < 0x400) throw new InvalidDataException("Not a Pokémon Mini game: the file is smaller than 1 KB.");
        if (rom.Length > MaxRomSize) throw new InvalidDataException("Not a Pokémon Mini game: the file is larger than 2 MB (the cartridge bus has 21 address lines).");
        int size = 1;
        while (size < rom.Length) size <<= 1;
        _rom = new byte[size];
        for (int o = 0; o < size; o += rom.Length) rom.AsSpan(0, Math.Min(rom.Length, size - o)).CopyTo(_rom.AsSpan(o));
        _romMask = size - 1;
        _romCrc = Cartridge.Crc32Of(rom);
        Title = rom.Length >= 0x21BC ? HeaderText(rom.AsSpan(0x21B0, 12)) : "";
        GameCode = rom.Length >= 0x21B0 ? HeaderText(rom.AsSpan(0x21AC, 4)) : "";
        SetBios(OriginalBios is { } b && PmBios.Check(b) is { } image ? image : null);
        Array.Fill(_eeprom, (byte)0xFF);
        Array.Clear(FrameBuffer);
        PowerOn();
    }

    /// <summary>Printable text of header bytes: ASCII, and the JIS X 0201 half-width katakana of Japanese titles.</summary>
    static string HeaderText(ReadOnlySpan<byte> b)
    {
        var chars = new char[b.Length];
        int n = 0;
        foreach (byte c in b)
        {
            if (c is >= 0x20 and < 0x7F) chars[n++] = (char)c;
            else if (c is >= 0xA1 and <= 0xDF) chars[n++] = (char)(0xFF61 + c - 0xA1);
        }
        return new string(chars, 0, n).Trim();
    }

    /// <summary>Power on: RAM, registers, the LCD and the timers cleared, then the BIOS starts. The EEPROM keeps its content.</summary>
    public void PowerOn()
    {
        Array.Clear(_ram);
        Cpu.Cycles = 0;
        FrameCount = 0;
        _buttons = _lastButtons = 0;
        _seconds = 0;
        _secondAcc = 0;
        _eeAddr = 0; // a fresh EEPROM chip's address counter (a reset leaves it, as the chip is not reset)
        Reset();
    }

    /// <summary>The reset button: registers, PRC, LCD, timers and sound back to their power-on values, then the BIOS's reset
    /// vector; RAM, the second counter and the EEPROM keep their content.</summary>
    public void Reset()
    {
        Array.Clear(_io);
        Array.Clear(_irqActive); // the interrupt flags are I/O registers too
        _openBus = 0;
        _poweredOff = false;
        ResetTimers();
        ResetPrc();
        ResetLcd();
        ResetEeprom();
        ResetAudio();
        Cpu.A = Cpu.B = Cpu.H = Cpu.L = 0;
        Cpu.IX = Cpu.IY = Cpu.SP = 0;
        Cpu.BR = 0;
        Cpu.Reset();
        UpdateIrq();
        _rumble = false;
    }

    /// <summary>Runs one frame: until the PRC counter reaches the end of its frame copy (count 03h). The LCD as it shows then is
    /// in <see cref="FrameBuffer"/> afterwards.</summary>
    public void RunFrame()
    {
        if (!IsLoaded) return;
        _polled = false;
        KeyEdges();
        _frameDone = false;
        long limit = Cpu.Cycles + 2 * CyclesPerFrame; // a frame always ends; this only guards against a stuck counter
        while (!_frameDone && Cpu.Cycles < limit)
        {
            int c;
            if (_prcBusy || _poweredOff)
            {
                c = 16; // the PRC holds the bus (or the console is off): time passes without the CPU
                Cpu.Cycles += c;
            }
            else
            {
                StepHook?.Invoke();
                c = Cpu.Step();
            }
            Advance(c);
        }
        ComposePicture();
        FrameCount++;
    }

    /// <summary>Moves every clocked unit on by <paramref name="c"/> CPU clocks.</summary>
    void Advance(int c)
    {
        AdvanceTimers(c);
        AdvanceClocks(c);
        AdvanceAudio(c);
        _prcAcc += c;
        while (_prcAcc >= PrcCountCycles)
        {
            _prcAcc -= PrcCountCycles;
            PrcStep();
        }
    }
}
