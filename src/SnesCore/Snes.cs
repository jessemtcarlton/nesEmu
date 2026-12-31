using NesCore;

namespace SnesCore;

/// <summary>
/// The Super NES: the 65C816 CPU on its A and B buses, work RAM, the CPU's I/O registers ($4200-$421F, joypads, multiply and
/// divide), DMA and HDMA (Snes.Dma.cs), the PPU and the sound module, timed in master clocks (21.477 MHz NTSC, 21.281 MHz PAL).
/// The CPU drives time: every bus cycle adds its 6, 8 or 12 clocks (fullsnes "SNES Memory Speed"); the scanline events at fixed
/// H positions (HDMA set-up and transfers, DRAM refresh, the line render, IRQ, NMI and vertical blank) run as time passes them,
/// and the sound module is caught up when the CPU touches its ports and at every line.
/// </summary>
public sealed partial class Snes : ICpuBus
{
    /// <summary>NTSC master clock: 315/88 MHz × 6 = 945/44 MHz.</summary>
    public const double NtscMasterClock = 945e6 / 44;
    /// <summary>PAL master clock: 4.43361875 MHz × 4.8 = 21.28137 MHz.</summary>
    public const double PalMasterClock = 21281370;
    /// <summary>NTSC frame: 262 lines of 1364 clocks, every second (non-interlaced) frame 4 clocks shorter: 357366 on average.</summary>
    public const double NtscFrameRate = NtscMasterClock / (262 * 1364 - 2);
    /// <summary>PAL frame: 312 lines of 1364 clocks.</summary>
    public const double PalFrameRate = PalMasterClock / (312 * 1364);

    public const int MaxWidth = 512, MaxHeight = 478;

    [NonState] public SnesCartridge? Cart;
    /// <summary>The cartridge's enhancement chip (null for none); its state is saved with the console's.</summary>
    public SnesCoprocessor? Coprocessor;
    /// <summary><see cref="Coprocessor"/> when it is the SA-1, which runs beside the CPU (set at power on).</summary>
    [NonState] SnesSa1? _sa1;
    public readonly Cpu65816 Cpu;
    public readonly SnesPpu Ppu;
    public readonly SnesApu Apu;
    readonly byte[] _wram = new byte[0x20000];
    byte[] _sram = [];

    /// <summary>The picture of the last completed frame (rows of <see cref="FrameWidth"/>).</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[MaxWidth * MaxHeight];
    [NonState] public int FrameWidth = 256, FrameHeight = 224;
    /// <summary>How much of <see cref="FrameBuffer"/> the last frames have written: a smaller frame clears the rest, so the buffer
    /// past the picture holds nothing of an earlier, larger frame (a save state does not carry the picture).</summary>
    [NonState] int _frameBufferUsed;

    internal bool Pal;
    // timing
    long _clock;
    int _h, _v;
    internal bool Field;
    int _lineLength = 1364;
    int _evStage;
    int _nextEvent;
    bool _frameDone;
    /// <summary>Frames completed since power on.</summary>
    public long FrameCount;

    // CPU I/O
    byte _mdr;
    byte _nmitimen, _wrmpya = 0xFF, _wrmpyb = 0xFF, _wrdivb = 0xFF, _memsel, _hdmaen;
    internal byte Wrio = 0xFF;
    ushort _wrdiv = 0xFFFF, _htime = 0x1FF, _vtime = 0x1FF, _rddiv, _rdmpy;
    bool _nmiFlag, _irqFlag;
    internal bool InVblank;
    int _wramAddr;
    // joypads
    readonly ushort[] _pad = new ushort[2];
    readonly ushort[] _joy = new ushort[4];
    readonly uint[] _shift = new uint[2];
    bool _joyLatch;
    long _autoJoyStart, _autoJoyEnd;
    bool _joyPolled;
    /// <summary>The auto-joypad read of the vblank that ended the last frame is still to take the pads (<see cref="LatchPads"/>).</summary>
    bool _joyLatchPending;

    public Snes()
    {
        Cpu = new Cpu65816(this);
        Ppu = new SnesPpu(this);
        Apu = new SnesApu();
    }

    /// <summary>Current dot (0-339) and line, as the H/V counters show them.</summary>
    internal int HCounter => Math.Min(_h >> 2, 339);
    internal int VCounter => _v;
    internal int VblankStartLine => Ppu.Overscan ? 240 : 225;
    int TotalLines => (Pal ? 312 : 262) + (Ppu.Interlace && !Field ? 1 : 0);

    /// <summary>The video standard games run on: null = the cartridge's country code (the default), true = PAL (50 Hz), false =
    /// NTSC (60 Hz). Read by <see cref="Load"/> (a host setting; netplay and movies compare <see cref="IsPal"/> through the frame
    /// rate and the state).</summary>
    [NonState] public bool? RegionOverride;

    /// <summary>The console runs as a PAL Super NES.</summary>
    public bool IsPal => Pal;

    /// <summary>Loads a cartridge and powers on. Throws <see cref="InvalidDataException"/> for a file that is not a Super NES ROM
    /// and <see cref="SnesUnsupportedChipException"/> for one that needs an enhancement chip.</summary>
    public void Load(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        _superFx = null;
        if (LoadAddOn(rom)) { ClearMsu(); return; }
        var cart = SnesCartridge.Parse(rom);
        var chip = OpenMsuChip(); // before the cartridge changes: a failed open leaves the previous game as it was
        Board = null;
        Cart = cart;
        AttachMsu(chip);
        Coprocessor = cart.Chip switch
        {
            SnesChip.Dsp => new SnesDsp1(),
            SnesChip.Cx4 => new SnesCx4(cart),
            SnesChip.Dsp2 => new SnesDsp2(),
            SnesChip.St010 => new SnesSt010(cart),
            SnesChip.SuperFx => new SnesSuperFx(cart, this),
            SnesChip.Sa1 => new SnesSa1(this, cart),
            _ => null,
        };
        _superFx = Coprocessor as SnesSuperFx;
        _sram = cart.Sram;
        Pal = RegionOverride ?? cart.Pal;
        _romCrc = Crc32(rom);
        if (_sram.Length > 0) Array.Fill(_sram, (byte)0xFF);
        ApplyEnhancements(); // Snes.Enhance.cs
        PowerOn();
    }

    static uint Crc32(byte[] data)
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

    /// <summary>Power cycle: work RAM filled with a fixed pattern (deterministic), registers reset, both CPUs restarted.</summary>
    public void PowerOn()
    {
        Array.Fill(_wram, (byte)0x55);
        Array.Clear(Ppu.Vram); Array.Clear(Ppu.Oam); Array.Clear(Ppu.Cgram);
        Array.Clear(Apu.Ram);
        // the 65C816 forces S into page 1 at reset and leaves the low byte as it was; at power on it is taken as $FF (some games
        // never set S, and a low value would put their stack into the direct page they clear)
        Cpu.S = 0x01FF;
        _sa1 = Coprocessor as SnesSa1;
        _sa1?.PowerOn();
        Reset();
    }

    /// <summary>The reset button: CPU, PPU registers, I/O and the sound module restart; RAM keeps its content.</summary>
    public void Reset()
    {
        _clock = 0; _h = 0; _v = 0; Field = false; _lineLength = 1364; _evStage = 0; _nextEvent = 24;
        _mdr = 0; _nmitimen = 0; Wrio = 0xFF; _wrmpya = _wrmpyb = _wrdivb = 0xFF; _wrdiv = 0xFFFF;
        _htime = _vtime = 0x1FF; _memsel = 0; _hdmaen = 0; _rddiv = _rdmpy = 0;
        _nmiFlag = _irqFlag = false; InVblank = false; _wramAddr = 0;
        _joyLatch = false; _joyLatchPending = false; Array.Clear(_joy); Array.Clear(_shift); _autoJoyStart = _autoJoyEnd = 0; _frameDone = false;
        _mdmaPending = 0;
        Msu?.Reset();
        Array.Clear(_dma); Array.Fill(_dma, (byte)0xFF);
        Array.Clear(_hdmaDo); Array.Clear(_hdmaDone);
        Ppu.Reset();
        Apu.Reset();
        Coprocessor?.Reset();
        Cpu.IrqLine = false;
        Board?.Reset();
        Cpu.Reset();
    }

    /// <summary>Runs until the next vertical blank starts (the picture is then complete).</summary>
    public void RunFrame()
    {
        if (Cart == null) return;
        _frameDone = false;
        _joyPolled = false;
        if (_joyLatchPending) LatchPads();
        while (!_frameDone)
        {
            StepHook?.Invoke();
            Cpu.Step();
            if (_mdmaPending != 0) RunGpDma();
            if (_superFx != null) CatchUpSuperFx(); // per instruction, so a STOP's IRQ is seen in time (Snes.SuperFx.cs)
            if (_sa1 != null) RunSa1();
            if (_holdArmed) RunExtraTime(); // overclock (Snes.Enhance.cs)
        }
        Apu.RunBefore(ApuTime());
    }

    /// <summary>Diagnostics: called before every CPU instruction when set.</summary>
    [NonState] public Action? StepHook;

    /// <summary>Diagnostics: called for every CPU write (address, value, false) and every DMA write to the B bus ($21xx, value,
    /// true) when set.</summary>
    [NonState] public Action<uint, byte, bool>? WriteHook;

    /// <summary>Diagnostics: the line and the master clocks into it.</summary>
    public (int Line, int Clock) Beam => (_v, _h);

    /// <summary>Diagnostics: master clocks since reset.</summary>
    public long MasterClock => _clock;

    /// <summary>The last frame never read a joypad (lag frame).</summary>
    public bool LagFrame => !_joyPolled;

    /// <summary>Sets the buttons of a port (bit 0..11 = B Y Select Start Up Down Left Right A X L R).</summary>
    public void SetButtons(int port, ushort buttons)
    {
        if ((uint)port < 2) _pad[port] = (ushort)(buttons & 0x0FFF);
    }

    public ushort GetButtons(int port) => (uint)port < 2 ? _pad[port] : (ushort)0;

    // ---------------------------------------------------------------- time

    /// <summary>The master clock (the SA-1 runs up to it).</summary>
    internal long Clock => _clock;

    /// <summary>After each CPU instruction: the SA-1 runs up to the CPU's time, and its IRQ joins the IRQ timer's on the CPU's
    /// line (both are levels; the CPU samples the line before its next instruction).</summary>
    void RunSa1()
    {
        _sa1!.RunTo(_clock);
        Cpu.IrqLine = _irqFlag || _sa1.SnesIrq;
    }

    /// <summary>Runs the sound module up to the CPU's time, for a CPU read of $2140-$2143; returns that time in SPC700 cycles.
    /// The instruction crossing that time stops there (<see cref="SnesApu.RunTo"/>), so its later reads of $F4-$F7 wait for
    /// the CPU's writes in between (snestest --part ports checks both directions).</summary>
    long CatchUpApu()
    {
        long target = ApuTime();
        Apu.RunTo(target);
        return target;
    }

    /// <summary>The CPU's time in SPC700 cycles.</summary>
    long ApuTime() => Pal ? _clock * 102400 / 2128137 : _clock * 5632 / 118125;

    void Tick(int n)
    {
        if (_holdLeft > 0) { _holdLeft -= n; return; } // overclock: time stands still (Snes.Enhance.cs)
        int from = _h;
        _h += n;
        _clock += n;
        if ((_nmitimen & 0x30) != 0) CheckIrq(from, _h);
        if (_h >= _nextEvent) RunEvents();
    }

    void CheckIrq(int from, int to)
    {
        int mode = _nmitimen >> 4 & 3;
        int p;
        if (mode == 2) p = 10;
        else
        {
            if (_htime > 339) return;
            p = _htime * 4 + 14;
        }
        if (from < p && p <= to && (mode == 1 || _v == _vtime))
        {
            _irqFlag = true;
            Cpu.IrqLine = true;
        }
    }

    /// <summary>Whether the V-only timer's condition holds at this moment: from H=2.5 of line VTIME to the line's end. The H
    /// and H+V modes' condition holds for one dot (fullsnes: 4-8 master clocks); no game or test here shows what a write in that
    /// dot does, so they are left out (false).</summary>
    bool IrqConditionNow() => (_nmitimen & 0x30) == 0x20 && _v == _vtime && _h >= 10;

    static readonly int[] EventPos = [24, 536, 600, 1112];

    void RunEvents()
    {
        while (_h >= _nextEvent)
        {
            int stage = _evStage++;
            _nextEvent = _evStage < 4 ? EventPos[_evStage] : _lineLength;
            switch (stage)
            {
                case 0:
                    if (_v == 0) HdmaInit();
                    break;
                case 1:
                {
                    // DRAM refresh: the CPU is held for 40 clocks; the H/V timer keeps counting, so an HTIME in them still fires
                    int from = _h;
                    _h += 40;
                    _clock += 40;
                    if ((_nmitimen & 0x30) != 0) CheckIrq(from, _h);
                    break;
                }
                case 2:
                {
                    int visible = Ppu.Overscan ? 239 : 224;
                    if (_v >= 1 && _v <= visible)
                    {
                        int row = Ppu.Interlace ? (_v - 1) * 2 + (Field ? 1 : 0) : _v - 1;
                        Ppu.RenderLine(_v, row);
                    }
                    break;
                }
                case 3:
                    if (_v < VblankStartLine) HdmaLine();
                    if (_v == VblankStartLine - 1) ArmExtraTime(); // overclock (Snes.Enhance.cs)
                    break;
                default:
                    _h -= _lineLength;
                    NewLine();
                    _evStage = 0;
                    _nextEvent = EventPos[0];
                    break;
            }
        }
    }

    void NewLine()
    {
        _v++;
        if (_v == VblankStartLine)
        {
            InVblank = true;
            _nmiFlag = true;
            if ((_nmitimen & 0x80) != 0) Cpu.NmiPending = true;
            Ppu.StartVblank();
            if ((_nmitimen & 1) != 0) AutoJoypad(); // the pads themselves at the next frame's start (LatchPads)
            ComposeFrame();
            FrameCount++;
            _frameDone = true;
        }
        if (_v >= TotalLines)
        {
            _v = 0;
            Field = !Field;
            InVblank = false;
            _nmiFlag = false;
            Ppu.StartFrame();
        }
        _lineLength = 1364;
        if (!Pal && !Ppu.Interlace && Field && _v == 240) _lineLength = 1360;
        if (Pal && Ppu.Interlace && Field && _v == 311) _lineLength = 1368;
        Apu.RunBefore(ApuTime()); // short of the CPU's time, so that this catch-up runs no port read before the CPU's next write
    }

    void ComposeFrame()
    {
        int visible = Ppu.Overscan ? 239 : 224;
        bool interlace = Ppu.Interlace;
        int rows = interlace ? visible * 2 : visible;
        bool hires = false;
        for (int r = 0; r < rows; r++) hires |= Ppu.RowHires[r];
        int w = hires ? 512 : 256;
        FrameWidth = w; FrameHeight = rows;
        var src = Ppu.Output;
        for (int r = 0; r < rows; r++)
        {
            int s = r * 512, d = r * w;
            if (!hires || Ppu.RowHires[r]) Array.Copy(src, s, FrameBuffer, d, w);
            else
                for (int x = 0; x < 256; x++)
                {
                    uint c = src[s + x];
                    FrameBuffer[d + x * 2] = c;
                    FrameBuffer[d + x * 2 + 1] = c;
                }
        }
        int used = w * rows;
        if (_frameBufferUsed > used) Array.Clear(FrameBuffer, used, _frameBufferUsed - used);
        _frameBufferUsed = used;
        Ppu.HiResEndFrame(rows); // high-resolution Mode 7 (SnesPpu.HiRes.cs)
    }

    /// <summary>The auto-joypad read of this vblank: its busy time from H=32.5-95.5 (see <see cref="AutoJoypadStart"/>). The frame
    /// ends at the vblank's start, before the read begins, so the pads it takes are the ones the host sets for the next frame:
    /// <see cref="LatchPads"/> runs when that frame starts. Taken at the vblank's start instead, a button reached the game a frame
    /// after the frame it was pressed for (one frame later than Mesen 2 and Mesen-S, measured on a Super FX 2 homebrew with
    /// recorded inputs: docs/cleanroom/SNESCORE.md "Input lag").</summary>
    void AutoJoypad()
    {
        _autoJoyStart = AutoJoypadStart(_clock - _h);
        _autoJoyEnd = _autoJoyStart + 4224;
        _joyLatchPending = true;
        if (_latchAtVblank) LatchPads(); // a movie of an earlier build (Snes.Movie.cs)
    }

    /// <summary>The auto-joypad read takes the pads (the host's buttons for the frame that is starting).</summary>
    void LatchPads()
    {
        _joyLatchPending = false;
        for (int p = 0; p < 2; p++)
        {
            _joy[p] = Reverse16(_pad[p]);
            _shift[p] = 0xFFFFFFFF;
        }
        _joy[2] = _joy[3] = 0;
        _joyPolled = true;
    }

    /// <summary>Master clocks from reset to the first auto-joypad read: H=74.5 of line 225 (fullsnes "Automatic Reading").</summary>
    const long AutoJoypadFirst = 225 * 1364 + 298;

    /// <summary>
    /// Where the auto-joypad read of the vblank line that started at <paramref name="lineStart"/> begins. fullsnes ("SNES
    /// Controllers I/O Ports - Automatic Reading"): the read "begins between H=32.5 and H=95.5 of the first V-Blank scanline ...
    /// Specifically, it begins at H=74.5 on the first frame, and thereafter some multiple of 256 cycles after the start of the
    /// previous read that falls within the observed range." The reads are kept on that 256-clock grid from the first one, taking
    /// the first grid point at or after H=32.5 (130 clocks). An NTSC frame is 357368 clocks (248 mod 256; 357364 with the short
    /// line), so the start moves 8 or 12 clocks earlier each frame and jumps back by 256 at the low end. (It used to start 520
    /// clocks, H=130, into the line, past the range, so a game that waits for the read in its NMI handler lost 134-390 clocks a
    /// frame. Aero the Acro-Bat's Iguana logo counts frames with one counter in the NMI handler and one in its main loop, and the
    /// lost time put the end of a decompression on the wrong side of an NMI, so its countdown stepped over zero and the logo
    /// stayed for good: docs/cleanroom/SNESCORE.md, "Timing constants".)
    /// </summary>
    static long AutoJoypadStart(long lineStart)
    {
        long earliest = lineStart + 130;
        if (earliest <= AutoJoypadFirst) return AutoJoypadFirst;
        return AutoJoypadFirst + (earliest - AutoJoypadFirst + 255) / 256 * 256;
    }

    static ushort Reverse16(ushort v)
    {
        int r = 0;
        for (int i = 0; i < 16; i++) r |= (v >> i & 1) << (15 - i);
        return (ushort)r;
    }

    // ---------------------------------------------------------------- the CPU's bus

    int Speed(uint addr)
    {
        uint bank = addr >> 16, a = addr & 0xFFFF;
        if ((bank & 0x40) == 0)
        {
            if (a < 0x2000) return 8;
            if (a < 0x4000) return 6;
            if (a < 0x4200) return 12;
            if (a < 0x6000) return 6;
            if (a < 0x8000) return 8;
            return (bank & 0x80) != 0 && (_memsel & 1) != 0 ? 6 : 8;
        }
        if ((bank & 0xFE) == 0x7E) return 8;
        return (bank & 0x80) != 0 && (_memsel & 1) != 0 ? 6 : 8;
    }

    public void Idle() => Tick(6);

    public byte Read(uint addr)
    {
        Tick(Speed(addr));
        byte v = ReadBus(addr);
        return _mdr = _cheatPatches is { } cp ? cp.Apply((int)(addr & 0xFFFFFF), v) : v;
    }

    public void Write(uint addr, byte v)
    {
        Tick(Speed(addr));
        WriteHook?.Invoke(addr, v, false);
        _mdr = v;
        WriteBus(addr, v);
    }

    /// <summary>A-bus read without timing (CPU and DMA).</summary>
    byte ReadBus(uint addr)
    {
        uint bank = addr >> 16;
        int a = (int)(addr & 0xFFFF);
        if ((bank & 0x40) == 0)
        {
            if (a < 0x2000) return _wram[a];
            if (a < 0x2100) return a < 0x2000 + SnesMsu1.RegisterCount && Msu != null ? Msu.Read(a - 0x2000) : _mdr;
            if (a < 0x2200) return ReadB(a & 0xFF);
            // the SA-1 answers 2200-3FFF (its map has no chip pages there); otherwise the Super FX's window at 3000-3FFF
            if (a < 0x4000)
                return _sa1 != null ? _sa1.Read((int)addr, _mdr)
                    : a >= 0x3000 && Coprocessor != null && Cart!.KindAt(addr) == SnesCartridge.PageChip ? Coprocessor.Read(Cart.ChipRegisterAt(addr), _mdr) : _mdr;
            if (a < 0x4400) return ReadIo(a);
            if (a < 0x6000) return Board != null ? Board.ReadLow(addr, _mdr) : _mdr;
        }
        else if ((bank & 0xFE) == 0x7E) return _wram[(int)(addr & 0x1FFFF)];
        if (Board != null) return Board.Read(addr, _mdr);
        if (Coprocessor != null && Cart!.KindAt(addr) == SnesCartridge.PageChip) return Coprocessor.Read(Cart.ChipRegisterAt(addr), _mdr);
        return Cart!.Read(addr, _mdr);
    }

    void WriteBus(uint addr, byte v)
    {
        uint bank = addr >> 16;
        int a = (int)(addr & 0xFFFF);
        if ((bank & 0x40) == 0)
        {
            if (a < 0x2000) { _wram[a] = v; return; }
            if (a < 0x2100)
            {
                if (a < 0x2000 + SnesMsu1.RegisterCount) Msu?.Write(a - 0x2000, v);
                return;
            }
            if (a < 0x2200) { WriteB(a & 0xFF, v); return; }
            if (a < 0x4000)
            {
                if (_sa1 != null) _sa1.Write((int)addr, v);
                else if (a >= 0x3000 && Coprocessor != null && Cart!.KindAt(addr) == SnesCartridge.PageChip) Coprocessor.Write(Cart.ChipRegisterAt(addr), v); // the Super FX's window
                return;
            }
            if (a < 0x4400) { WriteIo(a, v); return; }
            if (a < 0x6000) { Board?.WriteLow(addr, v); return; }
        }
        else if ((bank & 0xFE) == 0x7E) { _wram[(int)(addr & 0x1FFFF)] = v; return; }
        if (Board != null) { Board.Write(addr, v); return; }
        if (Coprocessor != null && Cart!.KindAt(addr) == SnesCartridge.PageChip) { Coprocessor.Write(Cart.ChipRegisterAt(addr), v); return; }
        Cart!.Write(addr, v);
    }

    /// <summary>Diagnostics: called for every access to the sound ports (register, value, write) when set.</summary>
    [NonState] public Action<int, byte, bool>? ApuPortLog;

    /// <summary>Strict mode (Snes.Strict.cs): work RAM written through the $2180 port (a WRAM offset, 0-1FFFF) or by a DMA's A-bus
    /// side (a CPU address), writes the main processor's access hook does not see. Emulation thread.</summary>
    [NonState] internal Action<int>? StrictWramWrote;
    [NonState] internal Action<uint>? StrictDmaWrote;

    /// <summary>The H counter is in horizontal blank (as $4212 bit 6 reports it).</summary>
    internal bool InHblank => _h >= 1096 || _h < 4;

    /// <summary>B bus ($21xx) read.</summary>
    byte ReadB(int reg)
    {
        if (reg is >= 0x40 and < 0x80)
        {
            byte v = Apu.ReadPortOut(reg & 3, CatchUpApu());
            ApuPortLog?.Invoke(reg, v, false);
            return v;
        }
        if (reg == 0x80)
        {
            byte v = _wram[_wramAddr];
            _wramAddr = (_wramAddr + 1) & 0x1FFFF;
            return v;
        }
        if (reg < 0x40) return Ppu.Read(reg, _mdr);
        return Board != null ? Board.ReadB(reg, _mdr) : _mdr;
    }

    void WriteB(int reg, byte v)
    {
        if (reg < 0x34) Ppu.Write(reg, v);
        else if (reg is >= 0x40 and < 0x80)
        {
            ApuPortLog?.Invoke(reg, v, true);
            Apu.WritePortIn(reg & 3, v, ApuTime());
        }
        else switch (reg)
        {
            case 0x80: _wram[_wramAddr] = v; StrictWramWrote?.Invoke(_wramAddr); _wramAddr = (_wramAddr + 1) & 0x1FFFF; break;
            case 0x81: _wramAddr = (_wramAddr & 0x1FF00) | v; break;
            case 0x82: _wramAddr = (_wramAddr & 0x100FF) | v << 8; break;
            case 0x83: _wramAddr = (_wramAddr & 0x0FFFF) | (v & 1) << 16; break;
            default: Board?.WriteB(reg, v); break;
        }
    }

    byte ReadIo(int a)
    {
        switch (a)
        {
            case 0x4016:
            {
                _joyPolled = true;
                byte v = (byte)((_mdr & 0xFC) | (int)(_shift[0] & 1));
                if (!_joyLatch) _shift[0] = _shift[0] >> 1 | 0x80000000;
                return v;
            }
            case 0x4017:
            {
                _joyPolled = true;
                byte v = (byte)((_mdr & 0xE0) | 0x1C | (int)(_shift[1] & 1));
                if (!_joyLatch) _shift[1] = _shift[1] >> 1 | 0x80000000;
                return v;
            }
            case 0x4210:
            {
                byte v = (byte)((_nmiFlag ? 0x80 : 0) | (_mdr & 0x70) | 0x02);
                _nmiFlag = false;
                return v;
            }
            case 0x4211:
            {
                byte v = (byte)((_irqFlag ? 0x80 : 0) | (_mdr & 0x7F));
                _irqFlag = false;
                Cpu.IrqLine = false;
                // a pending Super FX IRQ keeps the line up (Snes.SuperFx.cs); this matters only in the overclock's extra time
                // (Snes.Enhance.cs), where no per-step catch-up restores the line before the next instruction
                SuperFxIrqChanged();
                return v;
            }
            case 0x4212:
            {
                bool hblank = InHblank;
                bool busy = _clock >= _autoJoyStart && _clock < _autoJoyEnd;
                return (byte)((InVblank ? 0x80 : 0) | (hblank ? 0x40 : 0) | (busy ? 1 : 0) | (_mdr & 0x3E));
            }
            case 0x4213: return Wrio;
            case 0x4214: return (byte)_rddiv;
            case 0x4215: return (byte)(_rddiv >> 8);
            case 0x4216: return (byte)_rdmpy;
            case 0x4217: return (byte)(_rdmpy >> 8);
            case >= 0x4218 and <= 0x421F:
            {
                _joyPolled = true;
                ushort j = _joy[(a - 0x4218) >> 1];
                return (a & 1) == 0 ? (byte)j : (byte)(j >> 8);
            }
            case >= 0x4300 and < 0x4380:
                return (a & 0xF) == 0xB || (a & 0xF) == 0xF ? _dma[(a & 0x70) | 0xB] : (a & 0xF) < 0xB ? _dma[a & 0x7F] : _mdr;
            default: return _mdr;
        }
    }

    void WriteIo(int a, byte v)
    {
        // A write to NMITIMEN or VTIME that makes the V-only timer's condition true raises the IRQ there, as the condition
        // becoming true does when the counters reach it (fullsnes and the Development Manual give only that case). RoboCop versus
        // The Terminator needs it: its line-31 handler sets VTIME to 32, then acknowledges by writing $4200 off and on again
        // about 20 dots into line 32, after that line's IRQ was raised; its line-32 handler must still run in that frame, or the
        // next frame's line-8 IRQ, which turns the screen on, is never set and every second frame is black.
        bool timer = a is 0x4200 or 0x4209 or 0x420A;
        bool wasTrue = timer && IrqConditionNow();
        WriteIoRegister(a, v);
        if (timer && !wasTrue && IrqConditionNow())
        {
            _irqFlag = true;
            Cpu.IrqLine = true;
        }
    }

    void WriteIoRegister(int a, byte v)
    {
        switch (a)
        {
            case 0x4016:
                _joyLatch = (v & 1) != 0;
                if (_joyLatch)
                    for (int p = 0; p < 2; p++) _shift[p] = _pad[p] | 0xFFFF0000u; // 12 buttons, 4 zero bits, then ones
                break;
            case 0x4200:
                if ((v & 0x80) != 0 && (_nmitimen & 0x80) == 0 && _nmiFlag) Cpu.NmiAfterNext = true; // after the next instruction
                _nmitimen = v;
                if ((v & 0x30) == 0) { _irqFlag = false; Cpu.IrqLine = false; SuperFxIrqChanged(); } // as at 4211h
                break;
            case 0x4201:
                if ((Wrio & 0x80) != 0 && (v & 0x80) == 0) Ppu.LatchCounters();
                Wrio = v;
                break;
            case 0x4202: _wrmpya = v; break;
            case 0x4203:
                _wrmpyb = v;
                _rdmpy = (ushort)(_wrmpya * v);
                _rddiv = v;
                break;
            case 0x4204: _wrdiv = (ushort)((_wrdiv & 0xFF00) | v); break;
            case 0x4205: _wrdiv = (ushort)((_wrdiv & 0x00FF) | v << 8); break;
            case 0x4206:
                _wrdivb = v;
                if (v == 0) { _rddiv = 0xFFFF; _rdmpy = _wrdiv; }
                else { _rddiv = (ushort)(_wrdiv / v); _rdmpy = (ushort)(_wrdiv % v); }
                break;
            case 0x4207: _htime = (ushort)((_htime & 0x100) | v); break;
            case 0x4208: _htime = (ushort)((_htime & 0xFF) | (v & 1) << 8); break;
            case 0x4209: _vtime = (ushort)((_vtime & 0x100) | v); break;
            case 0x420A: _vtime = (ushort)((_vtime & 0xFF) | (v & 1) << 8); break;
            case 0x420B: _mdmaPending = v; break;
            case 0x420C:
                // fullsnes "Starting HDMA midframe": a channel started outside vertical blank isn't set up again (its table address
                // and line counter are as the program left them); when it is the frame's first (HDMAEN still 0) it begins by counting
                // its line counter down, and when other channels already run it begins with a transfer
                if (!InVblank)
                    for (int c = 0; c < 8; c++)
                        if (((v & ~_hdmaen) >> c & 1) != 0) _hdmaDo[c] = _hdmaen != 0;
                _hdmaen = v;
                break;
            case 0x420D: _memsel = _sa1 != null ? (byte)0 : v; break; // SA-1 boards have no 3.58 MHz mode (Development Manual book II 3.3.6.1, page 1-3-3)
            case >= 0x4300 and < 0x4380:
                if ((a & 0xF) <= 0xB) _dma[a & 0x7F] = v;
                else if ((a & 0xF) == 0xF) _dma[(a & 0x70) | 0xB] = v;
                break;
        }
    }

    internal bool StateIsConsistent() =>
        _h >= 0 && _h < 1400 && _v >= 0 && _v < 314 && _evStage is >= 0 and <= 4 && _wramAddr is >= 0 and < 0x20000
        && Ppu.StateIsConsistent() && Apu.StateIsConsistent() && (_superFx == null || _superFx.StateIsConsistent(_clock))
        && (_sa1 == null || _sa1.StateIsConsistent()) && (Msu?.StateIsConsistent() ?? true);
}
