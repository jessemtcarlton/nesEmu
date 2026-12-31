using NesCore;
using Z80Core;

namespace SmsCore;

/// <summary>
/// The Sega 8-bit consoles: SG-1000, Master System (Mark III) and Game Gear, one core with three models. The Z80 drives time;
/// a line is 228 CPU cycles (342 pixel clocks), 262 lines a frame on NTSC (59.92 Hz) and 313 on PAL (49.70 Hz). Line events
/// (the VDP's line start: drawing, counters, interrupt flags) run when the CPU passes a line boundary, also in the middle of an
/// instruction when it touches a VDP port. Sources: SMS Power's I/O, memory, mapper and peripheral pages, Charles MacDonald's
/// VDP document (docs/cleanroom/SMSCORE.md).
/// </summary>
public sealed partial class Sms : IZ80Bus
{
    /// <summary>NTSC CPU clock: the 53.693175 MHz master clock / 15.</summary>
    public const double NtscClock = 3579545.0;
    /// <summary>PAL CPU clock: 53.203424 MHz / 15.</summary>
    public const double PalClock = 3546893.0;
    public const int CyclesPerLine = 228;
    public const double NtscFrameRate = NtscClock / (CyclesPerLine * 262);
    public const double PalFrameRate = PalClock / (CyclesPerLine * 313);

    [NonState] public SmsCartridge? Cart;
    [NonState] byte[] _rom = [];
    public readonly Z80 Cpu;
    public readonly SmsVdp Vdp;
    public readonly SmsPsg Psg;
    public readonly Ym2413 Fm;

    /// <summary>Console RAM at C000h-FFFFh (8 KB, mirrored). The SG-1000 has 1 KB and the SC-3000 2 KB, but cartridges with the
    /// "type B" expansion put 8 KB there; 8 KB serves both (no game relies on the smaller mirror).</summary>
    readonly byte[] _ram = new byte[0x2000];
    const int RamMask = 0x1FFF;

    public SmsModel Model { get; private set; } = SmsModel.MasterSystem;
    /// <summary>A Japanese console (Mark III / Japanese Master System / Japanese Game Gear): the controller port's TH lines read
    /// back as unconnected (region detection), the first VDP revision on the Master System, the FM port.</summary>
    public bool Japanese { get; private set; }
    /// <summary>A PAL console (313 lines, 49.70 Hz).</summary>
    public bool Pal { get; private set; }
    /// <summary>The YM2413 FM unit is fitted (Japanese Master System / Mark III with FM unit).</summary>
    public bool HasFm { get; private set; }

    // timing
    long _lineStartAt;
    long _nextLineAt;
    bool _frameDone;
    /// <summary>Frames completed since power on.</summary>
    public long FrameCount;

    // I/O
    byte _memControl;
    byte _ioControl = 0xFF;
    byte _hCounterLatch;
    byte _fmControl;
    byte _ggSerialControl = 0xFF, _ggSerialData = 0x7F, _ggSerialMode;

    /// <summary>The video standard: null = by the game (PAL for a file whose name says Europe, <see cref="PalByName"/>; NTSC
    /// otherwise), true = PAL, false = NTSC. Read by <see cref="Load"/> (a host setting; netplay and movies compare it through
    /// the frame rate and the state).</summary>
    [NonState] public bool? PalOverride;
    /// <summary>The console's region: null = by the cartridge header (and file name), true = Japanese, false = export.</summary>
    [NonState] public bool? JapaneseOverride;
    /// <summary>Fit the FM unit to Japanese Master Systems (on by default; the games that use it detect it themselves).</summary>
    [NonState] public bool FmUnit = true;

    public Sms()
    {
        Cpu = new Z80(this);
        Vdp = new SmsVdp(SmsVdp.Chip.Sms2);
        Psg = new SmsPsg();
        Fm = new Ym2413();
    }

    /// <summary>A No-Intro / GoodTools style file name that names a PAL region (Europe, Australia, Brazil's PAL-M is NTSC-like
    /// and not included) and no NTSC one.</summary>
    public static bool PalByName(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return false;
        string n = Path.GetFileNameWithoutExtension(fileName);
        bool pal = n.Contains("(Europe", StringComparison.OrdinalIgnoreCase) || n.Contains("Europe)", StringComparison.OrdinalIgnoreCase)
            || n.Contains("(E)", StringComparison.Ordinal) || n.Contains("Australia", StringComparison.OrdinalIgnoreCase);
        bool ntsc = n.Contains("USA", StringComparison.OrdinalIgnoreCase) || n.Contains("Japan", StringComparison.OrdinalIgnoreCase)
            || n.Contains("(U)", StringComparison.Ordinal) || n.Contains("(J)", StringComparison.Ordinal) || n.Contains("Brazil", StringComparison.OrdinalIgnoreCase)
            || n.Contains("Korea", StringComparison.OrdinalIgnoreCase) || n.Contains("(W)", StringComparison.Ordinal) || n.Contains("World", StringComparison.OrdinalIgnoreCase);
        return pal && !ntsc;
    }

    /// <summary>The file name carries a region tag.</summary>
    static bool NamesRegion(string? fileName) => fileName != null && (JapaneseByName(fileName) || PalByName(fileName)
        || fileName.Contains("USA", StringComparison.OrdinalIgnoreCase) || fileName.Contains("Brazil", StringComparison.OrdinalIgnoreCase)
        || fileName.Contains("Korea", StringComparison.OrdinalIgnoreCase) || fileName.Contains("World", StringComparison.OrdinalIgnoreCase));

    /// <summary>Japanese by the file name when the header does not say (SG-1000 games are all Japanese).</summary>
    static bool JapaneseByName(string? fileName)
    {
        if (string.IsNullOrEmpty(fileName)) return false;
        string n = Path.GetFileNameWithoutExtension(fileName);
        return (n.Contains("Japan", StringComparison.OrdinalIgnoreCase) || n.Contains("(J)", StringComparison.Ordinal))
            && !n.Contains("USA", StringComparison.OrdinalIgnoreCase) && !n.Contains("Europe", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Loads a cartridge for <paramref name="model"/> and powers on. <paramref name="fileName"/> (optional) helps pick
    /// the region for games whose header does not say. Throws <see cref="InvalidDataException"/> for an unusable file.</summary>
    public void Load(byte[] rom, SmsModel model, string? fileName = null)
    {
        var cart = SmsCartridge.Parse(rom, model);
        Cart = cart;
        _fileName = fileName; // Sms.Paddle.cs: the paddle games by title
        _rom = cart.Rom;
        Model = model;
        // the file name wins (many Japanese releases carry an export region code), then the header
        Japanese = JapaneseOverride ?? (model == SmsModel.Sg1000 || JapaneseByName(fileName) || (!NamesRegion(fileName) && cart.JapaneseHeader)
            || (fileName?.EndsWith(".mk3", StringComparison.OrdinalIgnoreCase) ?? false));
        // the Game Gear is NTSC-timed everywhere (its LCD runs at 59.92 Hz)
        Pal = model != SmsModel.GameGear && (PalOverride ?? PalByName(fileName));
        HasFm = model == SmsModel.MasterSystem && Japanese && FmUnit;
        _romCrc = Crc32(rom);
        Vdp.Kind = model switch
        {
            SmsModel.Sg1000 => SmsVdp.Chip.Tms9918,
            SmsModel.GameGear => SmsVdp.Chip.GameGear,
            _ => Japanese ? SmsVdp.Chip.Sms1 : SmsVdp.Chip.Sms2,
        };
        Vdp.Pal = Pal;
        if (Vdp.Kind != SmsVdp.Chip.GameGear) Vdp.Cram = new byte[32];
        else Vdp.Cram = new byte[64];
        Array.Fill(_cartRam, (byte)0);
        _cartRamUsed = false;
        // the picture's size from the start (the hosts size the window and the display for it on load, before a frame is run)
        Array.Clear(FrameBuffer);
        (FrameWidth, FrameHeight) = model == SmsModel.GameGear ? (160, 144) : (256, 192);
        ApplyEnhancements(); // Sms.Enhance.cs
        PowerOn();
    }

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

    uint _romCrc;

    /// <summary>Power on: RAM cleared, every chip reset, then <see cref="Reset"/>.</summary>
    public void PowerOn()
    {
        _glasses.Reset(); _glassesRight = false;
        Array.Clear(_ram);
        Vdp.PowerOn();
        Psg.Reset();
        Fm.Reset();
        Cpu.PowerOn();
        Cpu.Cycles = 0;
        FrameCount = 0;
        _psgPhase = _samplePhase = 0; _resamplePhase = 0;
        _accL = _accR = _prevL = _prevR = _curL = _curR = 0; _hpL = _hpR = 0;
        Reset();
    }

    /// <summary>The reset line: the CPU restarts at 0 in the state the BIOS leaves (interrupt mode 1, SP at DFF0h, the
    /// cartridge mapped with banks 0, 1, 2), the VDP registers as the BIOS sets them, the I/O chip and the frame timing
    /// restart. RAM and the cartridge RAM keep their content.</summary>
    public void Reset()
    {
        Cpu.Reset();
        if (Model != SmsModel.Sg1000)
        {
            // the BIOS hands over with interrupts in mode 1 and the stack at the top of RAM below the mapper mirror
            Cpu.IM = 1;
            Cpu.SP = 0xDFF0;
        }
        Vdp.Reset();
        ResetMapper();
        // the BIOS leaves the cartridge slot, RAM and I/O enabled (0xAB, as Sega's BIOSes write it)
        _memControl = 0xAB;
        _ioControl = 0xFF;
        _hCounterLatch = 0;
        _fmControl = 0;
        _ggSerialControl = 0xFF; _ggSerialData = 0x7F; _ggSerialMode = 0;
        Psg.Stereo = 0xFF;
        _pausePrev = false;
        _lineStartAt = Cpu.Cycles;
        _nextLineAt = _lineStartAt + CyclesPerLine;
        _audioAt = Cpu.Cycles;
        Vdp.StartLine(0, _lineStartAt);
        UpdateIrq();
    }

    /// <summary>Runs one frame: until the picture's last line has been drawn (the bottom border starts), so the frame's picture
    /// is complete when this returns.</summary>
    public void RunFrame()
    {
        if (Cart == null) return;
        _frameDone = false;
        _polled = false;
        while (!_frameDone)
        {
            StepHook?.Invoke();
            Cpu.Step();
            if (Cpu.Cycles >= _nextLineAt) CatchUp();
            else if (Cpu.Cycles >= Vdp.LineFlagAt && !Cpu.IrqLine) UpdateIrq();
        }
        RunAudio(Cpu.Cycles);
        RunExtraTime(); // overclock (Sms.Enhance.cs)
        FrameCount++;
    }

    /// <summary>Diagnostics: called before every CPU instruction when set.</summary>
    [NonState] public Action? StepHook;

    /// <summary>Runs the line events the CPU has passed.</summary>
    void CatchUp()
    {
        while (Cpu.Cycles >= _nextLineAt)
        {
            _lineStartAt = _nextLineAt;
            _nextLineAt += CyclesPerLine;
            int line = Vdp.Line + 1;
            if (line >= Vdp.TotalLines) line = 0;
            Vdp.StartLine(line, _lineStartAt);
            if (line == Vdp.PictureLines) FinishPicture();
            UpdateIrq();
        }
    }

    void UpdateIrq() => Cpu.IrqLine = Vdp.IrqAt(Cpu.Cycles);

    /// <summary>The H clock when a line starts (CPU cycle 0 of the line: the frame interrupt, the V counter's change and the frame
    /// flag; the line interrupt a cycle later). With it the H counter reads F4h as the V counter changes, the order of FluBBa's
    /// VDP test notes (interrupt F3h, V counter F4h, flags F5h, within the CPU's sampling), and every timing test of his VDP test
    /// passes.</summary>
    public const int LineStartHClock = -24;

    /// <summary>The H counter at CPU cycle <paramref name="now"/>: 1.5 H clocks a CPU cycle, the 342 clocks of a line numbered
    /// -47..294 and the counter showing (clock + 1) / 2, so that it runs 00h-93h then E9h-FFh with every third value repeated
    /// (MacDonald; FluBBa's VDP test, "HCounter correct").</summary>
    byte HCounterAt(long now)
    {
        int c = (int)((now - _lineStartAt) % CyclesPerLine + CyclesPerLine) % CyclesPerLine;
        int hclock = LineStartHClock + c * 3 / 2;
        if (hclock > 294) hclock -= 342;
        return (byte)((hclock + 1) >> 1);
    }

    // ---------------------------------------------------------------- picture

    /// <summary>The picture of the last completed frame (rows of <see cref="FrameWidth"/>).</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[256 * 240];
    [NonState] public int FrameWidth = 256, FrameHeight = 192;

    void FinishPicture()
    {
        _frameDone = true;
        Vdp.HdTiles?.EndFrame(); // SmsVdp.Hd.cs
        int lines = Vdp.PictureLines;
        if (Model == SmsModel.GameGear)
        {
            // the LCD shows 160x144 from the middle of the picture
            int top = (lines - 144) / 2;
            for (int y = 0; y < 144; y++) Array.Copy(Vdp.Screen, (top + y) * 256 + 48, FrameBuffer, y * 160, 160);
            FrameWidth = 160; FrameHeight = 144;
        }
        else
        {
            Array.Copy(Vdp.Screen, FrameBuffer, 256 * lines);
            FrameWidth = 256; FrameHeight = lines;
            if (Model == SmsModel.MasterSystem) _glasses.EndFrame(_glassesRight, FrameBuffer, FrameWidth, FrameHeight);
        }
    }

    // ---------------------------------------------------------------- bus

    public byte Read(ushort a)
    {
        if (a >= 0xC000)
        {
            if (_cartRamHigh) return _cartRam[a & 0x3FFF];
            return _ram[a & RamMask];
        }
        return _cheatPatches is { } cp ? cp.Apply(a, ReadCart(a)) : ReadCart(a);
    }

    /// <summary>A read without the cheat codes (<see cref="Peek"/>).</summary>
    byte ReadPlain(ushort a) => a >= 0xC000 ? (_cartRamHigh ? _cartRam[a & 0x3FFF] : _ram[a & RamMask]) : ReadCart(a);

    public void Write(ushort a, byte v)
    {
        if (a >= 0xC000)
        {
            if (_cartRamHigh) _cartRam[a & 0x3FFF] = v;
            else _ram[a & RamMask] = v;
            if (a >= 0xFFF8)
            {
                if (a < 0xFFFC) _glassesRight = (v & 1) == 0; // the 3-D glasses (Sms.Glasses.cs)
                else if (_mapper == SmsMapper.Sega) WriteSegaRegister(a, v);
            }
            return;
        }
        WriteCart(a, v);
    }

    public byte InterruptData() => 0xFF;

    public byte In(ushort port)
    {
        int p = port & 0xFF;
        if (Model == SmsModel.GameGear && p <= 0x06) return ReadGgPort(p);
        switch (p & 0xC1)
        {
            case 0x00:
            case 0x01:
                return 0xFF;
            case 0x40:
                if (Model == SmsModel.Sg1000) return 0xFF;
                CatchUp();
                return (byte)Vdp.VCounterAt(Vdp.Line);
            case 0x41:
                if (Model == SmsModel.Sg1000) return 0xFF;
                return _hCounterLatch;
            case 0x80:
                CatchUp();
                return Vdp.ReadData();
            case 0x81:
                {
                    CatchUp();
                    byte s = Vdp.ReadStatus(Cpu.Cycles);
                    UpdateIrq();
                    return s;
                }
            default:
                if (HasFm && p == 0xF2) return (byte)(_fmControl & 0x03);
                if (Model != SmsModel.Sg1000 && (_memControl & 0x04) != 0) return 0xFF; // I/O chip disabled
                return (p & 1) == 0 ? ReadPortA() : ReadPortB();
        }
    }

    public void Out(ushort port, byte v)
    {
        int p = port & 0xFF;
        if (Model == SmsModel.GameGear && p <= 0x06)
        {
            switch (p)
            {
                case 0x01: _ggSerialData = (byte)(v & 0x7F); return;
                case 0x02: _ggSerialControl = v; return;
                case 0x05: _ggSerialMode = (byte)(v & 0xF8); return; // baud rate, receive / send enable, interrupt enable
                case 0x06: RunAudio(Cpu.Cycles); Psg.Stereo = v; return;
                default: return;
            }
        }
        if (HasFm && p is 0xF0 or 0xF1 or 0xF2)
        {
            RunAudio(Cpu.Cycles);
            if (p == 0xF0) Fm.WriteAddress(v);
            else if (p == 0xF1) Fm.WriteData(v);
            else _fmControl = (byte)(v & 0x03);
            return;
        }
        switch (p & 0xC1)
        {
            case 0x00:
                if (Model != SmsModel.Sg1000) _memControl = v;
                break;
            case 0x01:
                if (Model != SmsModel.Sg1000) WriteIoControl(v);
                break;
            case 0x40:
            case 0x41:
                RunAudio(Cpu.Cycles);
                Psg.Write(v);
                break;
            case 0x80:
                CatchUp();
                Vdp.WriteData(v);
                break;
            case 0x81:
                CatchUp();
                Vdp.WriteControl(v);
                UpdateIrq();
                break;
        }
    }

    /// <summary>Game Gear ports 00h-06h: 00h = Start (bit 7, active low), export (bit 6) and NTSC (bit 5 clear); 01h-05h the
    /// link port with nothing connected: 01h the parallel data (pins set as inputs read high), 02h their directions, 03h / 04h
    /// the serial send / receive bytes, 05h the serial mode bits as written with the status bits clear (a byte sent leaves at
    /// once, none arrives, no framing error); 06h the stereo register (write only).</summary>
    byte ReadGgPort(int p)
    {
        switch (p)
        {
            case 0x00:
                _polled = true;
                return (byte)(((_pad[0] & ButtonStart) != 0 ? 0 : 0x80) | (Japanese ? 0 : 0x40));
            case 0x01: return (byte)((_ggSerialData & ~_ggSerialControl | _ggSerialControl) & 0x7F | _ggSerialData & 0x80);
            case 0x02: return _ggSerialControl;
            case 0x03: return 0x00;
            case 0x04: return 0xFF;
            case 0x05: return _ggSerialMode;
            default: return 0xFF;
        }
    }

    /// <summary>Port 3Fh: TR / TH directions (bits 0-3, 1 = input) and output levels (bits 4-7). A TH line going from 0 to 1
    /// latches the H counter (FluBBa's VDP test: "HC change on TH 0->1").</summary>
    void WriteIoControl(byte v)
    {
        bool th1Before = ThOut(_ioControl, 0), th2Before = ThOut(_ioControl, 1);
        _ioControl = v;
        if ((!th1Before && ThOut(v, 0)) || (!th2Before && ThOut(v, 1))) _hCounterLatch = HCounterAt(Cpu.Cycles);
    }

    /// <summary>The level on port <paramref name="port"/>'s TH pin as the I/O chip drives it (1 when it is an input: pulled up).</summary>
    static bool ThOut(byte io, int port) => (io >> (1 + port * 2) & 1) != 0 || (io >> (5 + port * 2) & 1) != 0;
}
