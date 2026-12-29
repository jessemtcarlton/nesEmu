using NesCore;

namespace PceCore;

/// <summary>
/// The PC Engine / TurboGrafx-16, and the SuperGrafx (a second VDC, the HuC6202 priority mixer and 32 KB of work RAM): the
/// HuC6280's physical memory map (HuCard 00h-7Fh, CD-ROM² RAM 80h-87h and 68h-7Fh, backup RAM F7h, work RAM F8h-FBh, I/O FFh),
/// the line-based timing that drives the video chips and the CPU together, and the frame loop.
/// <para>Timing: a 21.477 MHz master clock; the CPU takes 3 (7.16 MHz) or 12 (1.79 MHz) per cycle, the VCE 2, 3 or 4 per dot; a
/// line is 1365 master clocks and a frame 262 or 263 lines. Line 0 is the VCE's vertical sync; the picture shows lines 20-259.</para>
/// Clean room: docs/cleanroom/PCENGINE.md.
/// </summary>
public sealed partial class Pce : IHuC6280Bus
{
    /// <summary>Master clock (NTSC colour burst x 6) and the clocks of one line.</summary>
    public const double MasterClock = 315e6 / 88 * 6;
    public const int LineClocks = 1365;
    /// <summary>The first line of the frame shown, and how many.</summary>
    public const int FirstLine = 20, Height = 240;

    public readonly HuC6280 Cpu = new();
    public readonly Vdc Vdc1 = new();
    /// <summary>The SuperGrafx's second VDC (idle on a PC Engine).</summary>
    public readonly Vdc Vdc2 = new();
    public readonly Vce Vce = new();
    public readonly Psg Psg = new();

    /// <summary>Work RAM: 8 KB (mirrored four times in F8h-FBh) or 32 KB on the SuperGrafx.</summary>
    byte[] _ram = new byte[0x2000];
    /// <summary>Populous's 32 KB of card RAM.</summary>
    byte[] _cardRam = [];
    /// <summary>Backup RAM (2 KB at F7h; the CD-ROM² unit's, or a Tennokoe / backup booster's for HuCard games) and its lock.</summary>
    readonly byte[] _bram = new byte[0x800];
    bool _bramUnlocked;
    bool _bramUsed;
    /// <summary>Street Fighter II's bank at 40h-7Fh.</summary>
    byte _sf2Bank;

    /// <summary>The SuperGrafx: two VDCs, the VPC, 32 KB of RAM.</summary>
    public bool SuperGrafx { get; private set; }
    /// <summary>The VPC's registers (08h-0Fh of the video area: priorities, the two window widths, store-immediate to VDC 2).</summary>
    readonly byte[] _vpc = new byte[8];

    [NonState] PceCartridge? _cart;
    [NonState] byte[] _rom = [];
    [NonState] uint _romCrc;

    // master-clock position within the current line, and counters driven by it
    int _lineClock;
    int _timerClock;
    byte _timerReload, _timerCounter;
    bool _timerOn;
    byte _ioBuffer;

    /// <summary>Frames completed since power on.</summary>
    public long FrameCount;

    // page tables for the CPU's physical reads and writes (rebuilt from the mapping state; not saved)
    [NonState] readonly byte[]?[] _readMap = new byte[]?[256];
    [NonState] readonly int[] _readOff = new int[256];
    [NonState] readonly byte[]?[] _writeMap = new byte[]?[256];
    [NonState] readonly int[] _writeOff = new int[256];

    public Pce()
    {
        Cpu.Attach(this);
        FrameBuffer = new uint[512 * Height];
    }

    /// <summary>The loaded HuCard, or null.</summary>
    public PceCartridge? Cart => _cart;

    /// <summary>The loaded game's image (after the header and bit order were undone).</summary>
    public byte[] Rom => _rom;

    /// <summary>
    /// Loads a HuCard image and powers on. <paramref name="superGrafx"/>: run it on a SuperGrafx (a .sgx file, or the SuperGrafx
    /// folder). <paramref name="regionName"/>: the file name whose tags pick the console's region (a "(Japan)" game runs on a PC
    /// Engine, others on a TurboGrafx-16 unless <see cref="TurboGrafxOverride"/> says otherwise). Throws
    /// <see cref="InvalidDataException"/> for an image that cannot be a HuCard; the running game is then untouched.
    /// </summary>
    public void Load(byte[] image, bool superGrafx, string? regionName = null)
    {
        var cart = PceCartridge.Load(image, superGrafx);
        CloseCd();
        _cart = cart;
        _rom = cart.Rom;
        _romCrc = Cartridge.Crc32Of(cart.Rom);
        SuperGrafx = superGrafx;
        _ram = new byte[superGrafx ? 0x8000 : 0x2000];
        _cardRam = cart.Mapper == PceMapper.Populous ? new byte[0x8000] : [];
        Array.Clear(_bram);
        _bramUsed = false;
        TurboGrafx = TurboGrafxOverride ?? (cart.WasBitReversed || IsExportName(regionName));
        _memory = null;
        ApplyEnhancements(); // Pce.Enhance.cs
        PowerOn();
    }

    /// <summary>The console's region (I/O port bit 6) for the next game: null = by the game, true = TurboGrafx-16, false = PC Engine.</summary>
    [NonState] public bool? TurboGrafxOverride;

    /// <summary>The running console is a TurboGrafx-16 (the port's region bit reads 0) rather than a PC Engine.</summary>
    public bool TurboGrafx;

    static bool IsExportName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.Contains("(Japan", StringComparison.OrdinalIgnoreCase)) return false;
        return name.Contains("(USA", StringComparison.OrdinalIgnoreCase) || name.Contains("(Europe", StringComparison.OrdinalIgnoreCase)
            || name.Contains("(World", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Power cycle: work RAM, video and sound chips cleared, the CPU reset (the game and backup RAM stay).</summary>
    public void PowerOn()
    {
        if (_cart == null) return;
        Array.Clear(_ram);
        Array.Clear(_cardRam);
        Vdc1.Reset(); Vdc1.ClearMemory();
        Vdc2.Reset(); Vdc2.ClearMemory();
        Vce.Reset();
        Psg.Reset();
        _vpc.AsSpan().Clear();
        _vpc[0] = 0x11; _vpc[1] = 0x11; // VDC 1 alone everywhere (sgxtech.txt)
        _sf2Bank = 0;
        _bramUnlocked = false;
        Cpu.A = Cpu.X = Cpu.Y = 0; Cpu.S = 0xFF;
        Array.Clear(Cpu.Mpr);
        FrameCount = 0;
        Cd?.PowerOn();
        ResetCommon();
    }

    /// <summary>The reset button (Run + Select on the pad does this in software; the console has none): the CPU and timer restart,
    /// memory stays.</summary>
    public void Reset()
    {
        if (_cart == null) return;
        ResetCommon();
    }

    void ResetCommon()
    {
        _lineClock = 0; _timerClock = 0; _timerReload = 0; _timerCounter = 0; _timerOn = false; _ioBuffer = 0;
        Cpu.IrqLines = 0;
        Cd?.Reset();
        ResetInput();
        ResetAudio();
        Remap();
        Cpu.Reset();
    }

    /// <summary>Rebuilds the CPU's page tables from the mapping state (load, bank switch, state load).</summary>
    void Remap()
    {
        Array.Clear(_readMap);
        Array.Clear(_writeMap);
        var cart = _cart;
        if (cart == null) return;
        for (int p = 0; p < 0x80; p++)
        {
            int off;
            if (cart.Mapper == PceMapper.StreetFighter2)
                off = p < 0x40 ? p * 0x2000 : 0x80000 + _sf2Bank * 0x80000 + (p - 0x40) * 0x2000;
            else off = cart.PlainPageOffset(p);
            if (off + 0x2000 > _rom.Length) off %= Math.Max(0x2000, _rom.Length - _rom.Length % 0x2000);
            _readMap[p] = _rom; _readOff[p] = off;
        }
        if (cart.Mapper == PceMapper.Populous)
            for (int p = 0x40; p < 0x44; p++)
            {
                _readMap[p] = _writeMap[p] = _cardRam;
                _readOff[p] = _writeOff[p] = (p - 0x40) * 0x2000;
            }
        for (int p = 0xF8; p < 0xFC; p++)
        {
            int off = SuperGrafx ? (p - 0xF8) * 0x2000 : 0;
            _readMap[p] = _writeMap[p] = _ram;
            _readOff[p] = _writeOff[p] = off;
        }
        RemapCd();
    }

    partial void RemapCd();

    // ---------------------------------------------------------------- the bus

    /// <summary>A CPU read of physical address <paramref name="address"/>.</summary>
    public byte Read(int address)
    {
        int page = address >> 13;
        var m = _readMap[page];
        byte v = m != null ? m[_readOff[page] + (address & 0x1FFF)] : ReadSlow(page, address & 0x1FFF);
        return _cheatPatches is { } cp ? cp.Apply(address, v) : v;
    }

    /// <summary>A CPU write.</summary>
    public void Write(int address, byte value)
    {
        int page = address >> 13;
        var m = _writeMap[page];
        if (m != null) { m[_writeOff[page] + (address & 0x1FFF)] = value; return; }
        WriteSlow(page, address & 0x1FFF, value);
    }

    byte ReadSlow(int page, int off)
    {
        if (page == 0xFF) return ReadIo(off);
        if (page == 0xF7) return off < 0x800 && _bramUnlocked ? _bram[off] : (byte)0xFF;
        return ReadCdPage(page);
    }

    void WriteSlow(int page, int off, byte v)
    {
        if (page == 0xFF) { WriteIo(off, v); return; }
        if (page == 0xF7)
        {
            if (off < 0x800 && _bramUnlocked && _bram[off] != v) { _bram[off] = v; _bramUsed = true; }
            return;
        }
        if (page < 0x80 && _cart?.Mapper == PceMapper.StreetFighter2 && (off & 0x1FF0) == 0x1FF0)
        {
            byte bank = (byte)(off & 3);
            if (bank != _sf2Bank) { _sf2Bank = bank; Remap(); }
            return;
        }
        WriteCdPage(page, v);
    }

    /// <summary>Reads without side effects (RAM search, achievements, the bus view).</summary>
    public byte Peek(int address)
    {
        int page = (address >> 13) & 0xFF, off = address & 0x1FFF;
        var m = _readMap[page];
        if (m != null) return m[_readOff[page] + off];
        if (page == 0xF7) return off < 0x800 ? _bram[off] : (byte)0xFF;
        return PeekCdPage(page);
    }

    // CD-ROM² pages and registers (Pce.Cd.cs when a CD is attached)
    byte ReadCdPage(int page) => Cd != null ? Cd.ReadPage(page) : (byte)0xFF;
    void WriteCdPage(int page, byte v) => Cd?.WritePage(page, v);
    byte PeekCdPage(int page) => Cd != null ? Cd.PeekPage(page) : (byte)0xFF;

    // ---------------------------------------------------------------- running

    /// <summary>Emulates one frame (every line of the VCE's frame, from its vertical sync).</summary>
    public void RunFrame()
    {
        if (_cart == null) return;
        BeginFrameInput();
        int lines = Vce.LinesPerFrame;
        for (int line = 0; line < lines; line++) RunLine(line);
        ComposeFrame();
        _hdTiles?.EndFrame(); // Pce.Hd.cs
        FinishAudioFrame();
        FrameCount++;
    }

    void RunLine(int line)
    {
        _debugLine = line; // Pce.Cdl.cs: the debugger's line steps
        if (line == 0) { Vdc1.Vsync(); if (SuperGrafx) Vdc2.Vsync(); }
        Vdc1.BeginLine();
        if (SuperGrafx) Vdc2.BeginLine();
        UpdateIrq();
        int cpd = Vce.ClocksPerDot;
        // the display's start and end on this line: where the line is drawn and where the next line's raster interrupt comes
        int renderAt = Math.Clamp(Vdc1.DisplayStartDot * cpd, 64, 640);
        int irqAt = Math.Clamp((Vdc1.DisplayStartDot + Vdc1.DisplayWidth) * cpd, renderAt + 1, LineClocks - 16);
        RunCpu(renderAt);
        RenderLine(line);
        _eventsAt = irqAt;
        _eventsSync = line + 1 == Vce.LinesPerFrame; // the VCE's sync comes before the next line
        RunCpu(irqAt);
        bool due = _eventsAt != int.MaxValue; // not yet raised by a status read during the last instruction
        _eventsAt = int.MaxValue;
        RunExtraTime(); // overclock, before the vertical blank interrupt (Pce.Enhance.cs)
        if (due) RaiseLineEvents();
        RunCpu(LineClocks);
        _lineClock -= LineClocks;
    }

    /// <summary>Where in the line (master clocks) the display ends and the VDCs' line events (<see cref="Vdc.LineEvents"/>: the next
    /// line's raster match, the vertical blank) are due; <see cref="int.MaxValue"/> once they have been raised. Only meaningful
    /// inside a line, so not saved (states are taken between frames).</summary>
    [NonState] int _eventsAt = int.MaxValue;
    [NonState] bool _eventsSync;

    void RaiseLineEvents()
    {
        _eventsAt = int.MaxValue;
        Vdc1.LineEvents(_eventsSync);
        if (SuperGrafx) Vdc2.LineEvents(_eventsSync);
        UpdateIrq();
    }

    /// <summary>A VDC status read in the instruction that runs across the line events: the CPU steps an instruction at a time and
    /// the events come between instructions, but the read itself falls late in the instruction (after its opcode and operand
    /// fetches). When that moment is at or past the events, they are raised first, so the read sees the new flags (and, as any
    /// status read does, acknowledges them before the instruction ends and the interrupt could be taken). A game polling the
    /// vertical blank flag with the VDC's interrupt on relies on this: Dungeon Explorer waits on "BIT 0000h / BEQ" with its
    /// vertical blank interrupt enabled.</summary>
    void CatchUpLineEvents()
    {
        if (_eventsAt == int.MaxValue) return;
        int at = _lineClock + Cpu.BusAccesses * (Cpu.HighSpeed ? 3 : 12);
        if (at >= _eventsAt) RaiseLineEvents();
    }

    void RunCpu(int until)
    {
        while (_lineClock < until)
        {
            int cycles = Cpu.Step();
            int m = cycles * (Cpu.HighSpeed ? 3 : 12);
            _lineClock += m;
            _timerClock += m;
            _audioPending += m;
            ChipClock += m; // the chip debugger's time stamps (Pce.ChipTap.cs)
            if (_timerClock >= 3072) TimerTick();
            if (Cd != null) Cd.Advance(m);
        }
    }

    /// <summary>Probes for the tests (not saved): timer interrupts raised and PSG wave / direct D/A data writes (0806h) since power
    /// on, the timer's reload value and whether it runs.</summary>
    [NonState] public long TimerInterrupts, PsgDataWrites;
    public int TimerReload => _timerReload;
    public bool TimerOn => _timerOn;

    /// <summary>The timer counts once per 1024 high-speed cycles (3072 master clocks) whatever the CPU's speed; it interrupts when it
    /// passes zero and reloads (pcetech.txt), so every reload + 1 counts: games play D/A samples at reload 0, one per count.</summary>
    void TimerTick()
    {
        while (_timerClock >= 3072)
        {
            _timerClock -= 3072;
            if (!_timerOn) continue;
            if (_timerCounter == 0)
            {
                _timerCounter = _timerReload;
                Cpu.IrqLines |= HuC6280.IrqTimer;
                TimerInterrupts++;
            }
            else _timerCounter--;
        }
    }

    /// <summary>The count a read of 0C00h sees at its own cycle. The timer is brought up to time after each instruction; a read late in
    /// an instruction that runs across a count sees that count's result. Passing zero, the counter shows the wrap (7Fh) for a moment
    /// before the reload: with reload 0 the count otherwise reads 0 for ever, and Battle Royale starts the timer with reload 0 and
    /// waits for a count that is not 0 (inferred from the game; how long the wrap shows is not known, here the rest of the
    /// instruction that sees it).</summary>
    byte TimerCountAtRead()
    {
        if (!_timerOn || _timerClock + Cpu.BusAccesses * (Cpu.HighSpeed ? 3 : 12) < 3072) return _timerCounter;
        return _timerCounter == 0 ? (byte)0x7F : (byte)(_timerCounter - 1);
    }

    /// <summary>The VDCs' interrupt line (and the CD's) as the CPU sees them now.</summary>
    void UpdateIrq()
    {
        bool vdc = Vdc1.Irq || (SuperGrafx && Vdc2.Irq);
        int lines = Cpu.IrqLines & ~(HuC6280.Irq1 | HuC6280.Irq2);
        if (vdc) lines |= HuC6280.Irq1;
        if (Cd != null && Cd.Irq) lines |= HuC6280.Irq2;
        Cpu.IrqLines = (byte)lines;
    }

    /// <summary>The CD-ROM² unit, when a CD game is loaded.</summary>
    [field: StateNullable]
    public PceCd? Cd { get; private set; }

    /// <summary>The CD unit asks for an interrupt or drops it (called by <see cref="PceCd"/>).</summary>
    internal void CdIrqChanged() => UpdateIrq();
}
