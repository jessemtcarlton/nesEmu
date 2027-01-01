using M68kCore;
using NesCore;
using NesCore.Media;

namespace MdCore;

/// <summary>
/// The Sega CD / Mega-CD: a second 68000 (the sub CPU, 12.5 MHz) with 512 KB of program RAM, 256 KB of Word RAM shared with
/// the Mega Drive's 68000 (one 2 Mbit block handed back and forth, or two 1 Mbit blocks one each), the graphics ASIC that
/// draws rotated and scaled stamp maps into Word RAM, the LC8951 CD-ROM decoder with its 16 KB buffer, the CD drive and its
/// command protocol, the RF5C164 PCM chip, 8 KB of backup RAM and the registers both CPUs share (reset and bus request of the
/// sub CPU, the program RAM bank, Word RAM's mode and owner, sixteen communication words, the interrupt to the sub CPU). The
/// Mega Drive's 68000 drives time; the sub CPU is run up to it after each slice of its time and before it touches anything the
/// two share (<see cref="CatchUp"/>), its events (timer, the drive's 75 Hz clock, the end of a graphics operation) in between.
/// The boot ROM is BeamRacer's own (<see cref="McdBios"/>: an HLE BIOS behind line-A opcodes) unless the user gives the
/// original. Mode 2 only (boot from the disc); mode 1 (a cartridge using the CD hardware) and the 32X together with it are not
/// emulated. Sources: Sega's Mega-CD Hardware Manual, Mega-CD BIOS Manual and Mega-CD software manual (docs/cleanroom/SEGACD.md).
/// </summary>
public sealed partial class MegaCd : IM68kBus, IM68kCodePages
{
    /// <summary>The sub CPU's clock (Hz).</summary>
    public const int SubClock = 12_500_000;

    [NonState] readonly Md _md;
    public readonly M68k Sub;
    public readonly Rf5c164 Pcm = new();

    /// <summary>512 KB of program RAM (the sub CPU's memory from 000000h; the main CPU sees one 128 KB bank at 020000h).</summary>
    readonly byte[] _prg = new byte[0x80000];
    /// <summary>256 KB of Word RAM: in 1M mode bank 0 is the even words and bank 1 the odd words.</summary>
    readonly byte[] _wram = new byte[0x40000];
    /// <summary>The internal 8 KB backup RAM.</summary>
    readonly byte[] _bram = new byte[0x2000];

    [NonState] McdBios _bios;
    [NonState] CdImage? _disc;

    // main-side control
    bool _subRunning, _subBusReq;
    byte _wp;
    int _prgBank;
    bool _mode1M, _dmna, _ret = true;
    /// <summary>The sub CPU's clock when a 1M-mode swap ends (DMNA back to 0).</summary>
    long _dmnaUntil;
    /// <summary>The sub CPU's clock when 2M Word RAM, given away by the main CPU's DMNA, reaches the sub CPU (0: no hand-over under
    /// way). Until then RET reads 1 and DMNA 0.</summary>
    long _wramToSubAt;
    /// <summary>The DMNA bit the main CPU wrote last, also in 1M mode, where it asks for nothing: when the sub CPU then switches to
    /// 2M with RET 0, Word RAM goes to the sub CPU as if DMNA had been written in 2M (Rise of the Dragon; an assumption fitted to
    /// that game, unverified on hardware).</summary>
    bool _mainDmna;
    int _pm;
    ushort _hintVector;
    byte _flagsMain, _flagsSub;
    readonly ushort[] _cmd = new ushort[8], _status = new ushort[8];
    bool _ledRed, _ledGreen;
    /// <summary>The sub CPU's clock when the periphery reset (RES0 of FF8001h) ends: RES0 reads 0 until then.</summary>
    long _res0Until;

    // sub-side interrupts: pending levels (bit n = level n) and the mask (IEN1-IEN6 at bits 1-6)
    int _pending, _mask;

    // timer, stopwatch
    int _timer;
    long _timerNext = long.MaxValue;
    long _stopwatchBase;

    // font generator
    byte _fontColor;
    ushort _fontBits;

    /// <summary>A debugging hook (NesTest scdprobe): every access to the shared registers, the sub CPU's (FF8000h + r) and the
    /// main CPU's (A12000h + r): the address, the value, true for a write; and the built-in BIOS's calls (the line-A opcode as
    /// the address, d0 as the value). Null in the apps.</summary>
    [NonState] public Action<uint, ushort, bool>? IoTrace;
    /// <summary>A debugging hook: called with the sub CPU's PC before each instruction it runs (NesTest scdprobe).</summary>
    [NonState] public Action<uint>? SubStepTrace;

    /// <summary>The sub CPU's clock count at the next timer / drive / graphics event.</summary>
    long _nextEvent;

    public MegaCd(Md md)
    {
        _md = md ?? throw new ArgumentNullException(nameof(md));
        Sub = new M68k(this);
        _bios = McdBios.BuiltIn;
        _cartRam = [];
    }

    /// <summary>The disc in the drive (null: no disc, or the tray open).</summary>
    public CdImage? Disc => _disc;

    /// <summary>The boot ROM in use.</summary>
    public McdBios Bios => _bios;

    /// <summary>Uses <paramref name="bios"/> from the next power-on.</summary>
    public void UseBios(McdBios bios)
    {
        _bios = bios ?? throw new ArgumentNullException(nameof(bios));
        _md.Cpu.InvalidateCode(0, 0x1FFFF); // the main CPU's code pages of the boot ROM (MegaCd.Code.cs)
    }

    /// <summary>Puts a disc in the drive (null takes it out); a swap opens and closes the tray (the drive reads the new table of
    /// contents).</summary>
    public void InsertDisc(CdImage? disc, bool atPowerOn)
    {
        _disc = disc;
        if (!atPowerOn) DiscChanged();
    }

    /// <summary>The sub CPU's clock at master clock <paramref name="master"/>.</summary>
    long SubTarget(long master) => (long)((Int128)master * SubClock / (long)(_md.Pal ? Md.PalMaster : Md.NtscMaster));

    /// <summary>The master clock at the sub CPU's clock <paramref name="sub"/>.</summary>
    internal long MasterAt(long sub) => (long)((Int128)sub * (long)(_md.Pal ? Md.PalMaster : Md.NtscMaster) / SubClock);

    /// <summary>Power on: memories cleared (not the backup RAM), the sub CPU held in reset, Word RAM in 2M mode given to the main
    /// CPU, the drive with the disc closed.</summary>
    public void PowerOn()
    {
        Array.Clear(_prg);
        Array.Clear(_wram);
        Pcm.PowerOn();
        Array.Clear(Sub.D); Array.Clear(Sub.A); Sub.USP = Sub.SSP = 0; Sub.SR = 0x2700; Sub.IR = Sub.IRC = 0;
        Sub.Cycles = 0;
        _subRunning = _subBusReq = false;
        _wp = 0; _prgBank = 0;
        _mode1M = false; _dmna = false; _ret = true; _pm = 0; _dmnaUntil = 0; _wramToSubAt = 0; _mainDmna = false;
        WordRamMapChanged();
        _bramPrepared = false;
        _flagsMain = _flagsSub = 0;
        Array.Clear(_cmd); Array.Clear(_status);
        _ledRed = _ledGreen = false;
        _res0Until = PeripheryResetClocks;
        _pending = 0; _mask = 0;
        _timer = 0; _timerNext = long.MaxValue;
        _stopwatchBase = 0;
        _fontColor = 0; _fontBits = 0;
        ResetCdc();
        PowerOnCdd();
        ResetGfx();
        ResetFader();
        _bios.PowerOn(this);
        Reset();
        UpdateNextEvent();
    }

    /// <summary>The Mega Drive's reset button: the sub CPU is held in reset again (the main CPU's boot code releases it).</summary>
    public void Reset()
    {
        CatchUp(_md.NowMaster);
        _subRunning = false;
        _subBusReq = false;
        _hintVector = (ushort)(_bios.Main[0x72] << 8 | _bios.Main[0x73]);
        _pending = 0;
        UpdateIrq();
    }

    internal void AfterStateLoad()
    {
        Sub.Attach(this);
        _bios.Attach(this);
        RestoreDisc();
        UpdateIrq();
    }

    // ---------------------------------------------------------------- running the sub CPU

    /// <summary>Runs the sub CPU and its events up to master clock <paramref name="master"/>.</summary>
    public void CatchUp(long master)
    {
        long target = SubTarget(master);
        var cpu = Sub;
        while (cpu.Cycles < target)
        {
            long until = Math.Min(target, _nextEvent);
            if (!_subRunning || _subBusReq || cpu.Halted) cpu.Cycles = until;
            else
            {
                while (cpu.Cycles < until)
                {
                    if (cpu.Stopped && cpu.IrqLevel <= ((cpu.SR >> 8) & 7)) { cpu.Cycles = until; break; }
                    SubStepTrace?.Invoke(cpu.PC);
                    cpu.Step();
                }
            }
            if (cpu.Cycles >= _nextEvent) RunEvents(cpu.Cycles);
        }
    }

    void RunEvents(long now)
    {
        if (now >= _timerNext)
        {
            _timerNext += Math.Max(1, _timer) * 384L;
            if (_timerNext <= now) _timerNext = now + Math.Max(1, _timer) * 384L;
            Raise(3);
        }
        if (now >= _cddNext) CddTick();
        if (now >= _gfxDone) GfxFinished();
        if (_wramToSubAt != 0 && now >= _wramToSubAt) WordRamReachesSub();
        UpdateNextEvent();
    }

    void UpdateNextEvent() => _nextEvent = Math.Min(Math.Min(_timer == 0 ? long.MaxValue : _timerNext, _wramToSubAt == 0 ? long.MaxValue : _wramToSubAt),
        Math.Min(_cddNext, _gfxDone));

    // ---------------------------------------------------------------- interrupts

    /// <summary>Raises sub-CPU interrupt <paramref name="level"/> (1-6) when its mask bit is set.</summary>
    internal void Raise(int level)
    {
        if ((_mask >> level & 1) == 0) return;
        _pending |= 1 << level;
        UpdateIrq();
    }

    void UpdateIrq()
    {
        int p = _pending & _mask;
        int level = 0;
        for (int l = 6; l >= 1; l--) if ((p >> l & 1) != 0) { level = l; break; }
        Sub.IrqLevel = level;
    }

    public int InterruptAck(int level)
    {
        _pending &= ~(1 << level);
        UpdateIrq();
        return -1;
    }

    public void ResetDevices() { }

    // ---------------------------------------------------------------- the sub CPU's bus

    public ushort Read16(uint a)
    {
        a &= 0xFFFFFF;
        if (a < 0x80000) return (ushort)(_prg[a & ~1u] << 8 | _prg[a | 1]);
        if (a < 0xE0000) return SubWordRam16(a);
        if (a >= 0xFF8000) return SubRegister(a & 0x1FE);
        if (a >= 0xFF0000) return SubPcm(a);
        if (a >= 0xFE0000) { if (!_bramPrepared) PrepareBram(); BramReadTrace?.Invoke(a); return (ushort)(0xFF00 | _bram[(a >> 1) & 0x1FFF]); }
        return 0;
    }

    public byte Read8(uint a)
    {
        a &= 0xFFFFFF;
        if (a < 0x80000) return _prg[a];
        if (a < 0xE0000)
        {
            if (_mode1M && a < 0xC0000) return SubDot(a);
            ushort w = SubWordRam16(a & ~1u);
            return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
        }
        if (a >= 0xFF8000)
        {
            ushort w = SubRegister(a & 0x1FE);
            return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
        }
        if (a >= 0xFF0000) return (a & 1) == 0 ? (byte)0 : (byte)SubPcm(a);
        if (a >= 0xFE0000) { if (!_bramPrepared) PrepareBram(); BramReadTrace?.Invoke(a); return (a & 1) == 0 ? (byte)0xFF : _bram[(a >> 1) & 0x1FFF]; }
        return 0;
    }

    public void Write16(uint a, ushort v)
    {
        a &= 0xFFFFFF;
        if (a < 0x80000) { if (a >= (uint)_wp << 9) { _prg[a & ~1u] = (byte)(v >> 8); _prg[a | 1] = (byte)v; } return; }
        if (a < 0xE0000) { SubWriteWordRam(a & ~1u, v, 3); return; }
        if (a >= 0xFF8000) { WriteSubRegister(a & 0x1FE, v, 3); return; }
        if (a >= 0xFF0000) { WriteSubPcm(a | 1, (byte)v); return; }
        if (a >= 0xFE0000) { _bram[(a >> 1) & 0x1FFF] = (byte)v; BramWriteTrace?.Invoke(a, (byte)v); }
    }

    public void Write8(uint a, byte v)
    {
        a &= 0xFFFFFF;
        if (a < 0x80000) { if (a >= (uint)_wp << 9) _prg[a] = v; return; }
        if (a < 0xE0000)
        {
            if (_mode1M && a < 0xC0000) { SubWriteDot(a, v); return; }
            SubWriteWordRam(a & ~1u, (ushort)(v << 8 | v), (a & 1) == 0 ? 2 : 1);
            return;
        }
        if (a >= 0xFF8000) { WriteSubRegister(a & 0x1FE, (ushort)(v << 8 | v), (a & 1) == 0 ? 2 : 1); return; }
        if (a >= 0xFF0000) { if ((a & 1) != 0) WriteSubPcm(a, v); return; }
        if (a >= 0xFE0000 && (a & 1) != 0) { _bram[(a >> 1) & 0x1FFF] = v; BramWriteTrace?.Invoke(a, v); }
    }

    ushort SubPcm(uint a)
    {
        int o = (int)(a & 0x3FFF);
        if (o >= 0x2000) return Pcm.ReadWindow(o >> 1);
        return Pcm.ReadRegister((o >> 1) & 0x1F);
    }

    void WriteSubPcm(uint a, byte v)
    {
        int o = (int)(a & 0x3FFF);
        if (o >= 0x2000) { Pcm.WriteWindow(o >> 1, v); return; }
        int reg = (o >> 1) & 0x1F;
        if (reg > 8) return;
        _md.RunAudioTo(MasterAt(Sub.Cycles));
        Pcm.WriteRegister(reg, v);
    }

    // ---------------------------------------------------------------- Word RAM

    /// <summary>The 2M offset of byte <paramref name="o"/> of 1M bank <paramref name="bank"/> (banks interleaved by word).</summary>
    static int BankOffset(int bank, int o) => (o & 0x1FFFE) << 1 | bank << 1 | (o & 1);

    /// <summary>The bank the main CPU has in 1M mode (RET selects: 0 gives bank 0 to the main CPU, 1 gives it bank 1).</summary>
    int MainBank => _ret ? 1 : 0;
    int SubBank => _ret ? 0 : 1;

    /// <summary>Word RAM belongs to the sub CPU in 2M mode.</summary>
    bool SubOwns2M => !_ret;

    ushort SubWordRam16(uint a)
    {
        if (!_mode1M)
        {
            if (a >= 0xC0000 || !SubOwns2M) return 0;
            int o = (int)(a & 0x3FFFE);
            return (ushort)(_wram[o] << 8 | _wram[o + 1]);
        }
        if (a >= 0xC0000)
        {
            int o = BankOffset(SubBank, (int)(a & 0x1FFFE));
            return (ushort)(_wram[o] << 8 | _wram[o + 1]);
        }
        return (ushort)(SubDot(a) << 8 | SubDot(a | 1));
    }

    void SubWriteWordRam(uint a, ushort v, int byteMask)
    {
        if (!_mode1M)
        {
            if (a >= 0xC0000 || !SubOwns2M) return;
            int o = (int)(a & 0x3FFFE);
            if ((byteMask & 2) != 0) _wram[o] = (byte)(v >> 8);
            if ((byteMask & 1) != 0) _wram[o + 1] = (byte)v;
            return;
        }
        if (a >= 0xC0000)
        {
            int o = BankOffset(SubBank, (int)(a & 0x1FFFE));
            if ((byteMask & 2) != 0) _wram[o] = (byte)(v >> 8);
            if ((byteMask & 1) != 0) _wram[o + 1] = (byte)v;
            return;
        }
        if ((byteMask & 2) != 0) SubWriteDot(a, (byte)(v >> 8));
        if ((byteMask & 1) != 0) SubWriteDot(a | 1, (byte)v);
    }

    /// <summary>1M mode's dot image (080000h-0BFFFFh): one pixel of the sub CPU's bank per address, in the low nibble.</summary>
    byte SubDot(uint a)
    {
        int p = (int)(a & 0x3FFFF);
        byte b = _wram[BankOffset(SubBank, p >> 1)];
        return (byte)((p & 1) == 0 ? b >> 4 : b & 0x0F);
    }

    /// <summary>A pixel written to the dot image, through the priority mode: underwrite writes only over 0, overwrite writes only
    /// a pixel that is not 0.</summary>
    void SubWriteDot(uint a, byte v)
    {
        int p = (int)(a & 0x3FFFF);
        int o = BankOffset(SubBank, p >> 1);
        int px = v & 0x0F;
        int old = (p & 1) == 0 ? _wram[o] >> 4 : _wram[o] & 0x0F;
        if (_pm == 1 && old != 0) return;
        if (_pm == 2 && px == 0) return;
        _wram[o] = (p & 1) == 0 ? (byte)(_wram[o] & 0x0F | px << 4) : (byte)(_wram[o] & 0xF0 | px);
    }

    /// <summary>A byte of 1M mode's cell image (main CPU 220000h-23FFFFh): the main CPU's bank, a bitmap of 512-pixel lines,
    /// read as VDP cells stacked in columns (32, 16, 8 or 4 cells high by the address).</summary>
    int CellImageOffset(int o)
    {
        // o: 0-1FFFFh from 220000h
        int baseBmp, cells, rel;
        if (o < 0x10000) { baseBmp = 0; cells = 32; rel = o; }
        else if (o < 0x18000) { baseBmp = 0x10000; cells = 16; rel = o - 0x10000; }
        else if (o < 0x1C000) { baseBmp = 0x18000; cells = 8; rel = o - 0x18000; }
        else if (o < 0x1E000) { baseBmp = 0x1C000; cells = 4; rel = o - 0x1C000; }
        else { baseBmp = 0x1E000; cells = 4; rel = o - 0x1E000; }
        int cell = rel >> 5, b = rel & 31;
        int col = cell / cells, row = cell % cells;
        int line = row * 8 + (b >> 2);
        return baseBmp + line * 256 + col * 4 + (b & 3);
    }

    // ---------------------------------------------------------------- the main CPU's side

    /// <summary>A main-CPU read below 400000h: the boot ROM, the program RAM bank, Word RAM.</summary>
    internal ushort MainRead16(uint a)
    {
        MainAreaTrace?.Invoke(a, false);
        if (a < 0x20000)
        {
            if ((a & 0x1FFFE) == 0x72) return _hintVector;
            var rom = _bios.Main;
            return (ushort)(rom[a & 0x1FFFE] << 8 | rom[(a & 0x1FFFE) + 1]);
        }
        if (a < 0x40000)
        {
            CatchUp(_md.NowMaster);
            int o = _prgBank << 17 | (int)(a & 0x1FFFE);
            return (ushort)(_prg[o] << 8 | _prg[o + 1]);
        }
        if (a >= 0x200000 && a < 0x240000)
        {
            if (!_mode1M)
            {
                if (!_ret) return 0;
                int o = (int)(a & 0x3FFFE);
                return (ushort)(_wram[o] << 8 | _wram[o + 1]);
            }
            int bo = a < 0x220000 ? (int)(a & 0x1FFFE) : CellImageOffset((int)(a & 0x1FFFE));
            int w = BankOffset(MainBank, bo);
            return (ushort)(_wram[w] << 8 | _wram[w + 1]);
        }
        if (a >= 0x400000 && a < 0x800000) return ReadCartRam(a);
        return 0;
    }

    /// <summary>A sub-CPU byte without side effects (the debugger): PRG-RAM; Word RAM, the PCM, backup RAM and the registers read
    /// as 0 here (their reads go through the gate array's state).</summary>
    internal byte SubPeek(uint a)
    {
        a &= 0xFFFFFF;
        return a < 0x80000 ? _prg[a] : (byte)0;
    }

    /// <summary>A main-CPU byte without side effects (debuggers, RAM search's bus view).</summary>
    internal byte Peek(uint a)
    {
        if (a < 0x20000) return a is 0x72 or 0x73 ? (byte)(a == 0x72 ? _hintVector >> 8 : _hintVector) : _bios.Main[a];
        if (a < 0x40000) return _prg[_prgBank << 17 | (int)(a & 0x1FFFF)];
        if (a >= 0x200000 && a < 0x240000)
        {
            if (!_mode1M) return _ret ? _wram[a & 0x3FFFF] : (byte)0;
            int bo = a < 0x220000 ? (int)(a & 0x1FFFF) : CellImageOffset((int)(a & 0x1FFFF));
            return _wram[BankOffset(MainBank, bo)];
        }
        if (a >= 0x400000 && a < 0x800000) return (byte)ReadCartRam(a);
        return 0;
    }

    internal byte MainRead8(uint a)
    {
        if (a >= 0x400000 && a < 0x800000) return (byte)ReadCartRam(a);
        ushort w = MainRead16(a & ~1u);
        return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w;
    }

    /// <summary>Debug hook: each main-CPU word read (false) or write (true) of the boot ROM, program RAM window, Word RAM and RAM
    /// cartridge areas (NesTest scdprobe --areas). The main CPU fetches its instructions from these through the bus while it is
    /// set (MegaCd.Code.cs).</summary>
    public Action<uint, bool>? MainAreaTrace
    {
        get => _mainAreaTrace;
        set { _mainAreaTrace = value; _md.Cpu.InvalidateCode(0, 0x7FFFFF); }
    }
    [NonState] Action<uint, bool>? _mainAreaTrace;

    /// <summary>The program RAM bank the main CPU sees at 020000h (A12003h bits 7-6), for debuggers.</summary>
    public int MainProgramBank => _prgBank;

    /// <summary>The Word RAM and program RAM settings as the sub CPU's FF8002h shows them (write protect, MODE, DMNA, RET), for
    /// debuggers.</summary>
    public string WordRamState => $"WP {_wp:X2} {(_mode1M ? "1M" : "2M")} DMNA {(Dmna() ? 1 : 0)} RET {(_ret ? 1 : 0)}";

    internal void MainWrite(uint a, ushort v, int byteMask)
    {
        MainAreaTrace?.Invoke(a, true);
        if (a < 0x20000) return;
        if (a < 0x40000)
        {
            CatchUp(_md.NowMaster);
            int o = _prgBank << 17 | (int)(a & 0x1FFFE);
            if ((byteMask & 2) != 0) _prg[o] = (byte)(v >> 8);
            if ((byteMask & 1) != 0) _prg[o + 1] = (byte)v;
            return;
        }
        if (a >= 0x200000 && a < 0x240000)
        {
            int w;
            if (!_mode1M)
            {
                if (!_ret) return;
                w = (int)(a & 0x3FFFE);
            }
            else w = BankOffset(MainBank, a < 0x220000 ? (int)(a & 0x1FFFE) : CellImageOffset((int)(a & 0x1FFFE)));
            if ((byteMask & 2) != 0) _wram[w] = (byte)(v >> 8);
            if ((byteMask & 1) != 0) _wram[w + 1] = (byte)v;
            return;
        }
        if (a >= 0x400000 && a < 0x800000) WriteCartRam(a, (byte)v, byteMask);
    }

    /// <summary>A word for the VDP's DMA from Word RAM: the VDP reads it one word late (games add 2 to the source address).</summary>
    internal ushort DmaRead16(uint a) => a is >= 0x200000 and < 0x240000 ? MainRead16(a - 2) : MainRead16(a);

    /// <summary>The main CPU's registers A12000h-A1202Fh.</summary>
    internal ushort MainRegister(uint a)
    {
        CatchUp(_md.NowMaster);
        ushort v = MainRegisterValue(a);
        IoTrace?.Invoke(0xA12000 | (a & 0x3E), v, false);
        return v;
    }

    ushort MainRegisterValue(uint a)
    {
        switch (a & 0x3E)
        {
            case 0x00:
                return (ushort)(((_mask & 4) != 0 ? 0x8000 : 0) | ((_pending & 4) != 0 ? 0x0100 : 0)
                    | (_subBusReq || !_subRunning ? 2 : 0) | (_subRunning ? 1 : 0));
            case 0x02: return (ushort)(_wp << 8 | _prgBank << 6 | (_mode1M ? 4 : 0) | (Dmna() ? 2 : 0) | (_ret ? 1 : 0));
            case 0x04: return CdcModeWord();
            case 0x06: return _hintVector;
            case 0x08: return HostData(main: true);
            case 0x0C: return Stopwatch();
            case 0x0E: return (ushort)(_flagsMain << 8 | _flagsSub);
            case >= 0x10 and < 0x20: return _cmd[(a >> 1) & 7];
            case >= 0x20 and < 0x30: return _status[(a >> 1) & 7];
        }
        return 0;
    }

    internal void WriteMainRegister(uint a, ushort v, int byteMask)
    {
        CatchUp(_md.NowMaster);
        IoTrace?.Invoke(0xA12000 | (a & 0x3E), v, true);
        switch (a & 0x3E)
        {
            case 0x00:
                if ((byteMask & 2) != 0 && (v & 0x0100) != 0) Raise(2);
                if ((byteMask & 1) != 0)
                {
                    bool run = (v & 1) != 0;
                    if (run && !_subRunning) { _subRunning = true; Sub.Reset(); }
                    else if (!run) _subRunning = false;
                    _subBusReq = (v & 2) != 0;
                }
                break;
            case 0x02:
                if ((byteMask & 2) != 0) _wp = (byte)(v >> 8);
                if ((byteMask & 1) != 0)
                {
                    _prgBank = (v >> 6) & 3;
                    _mainDmna = (v & 2) != 0;
                    if (_mode1M)
                    {
                        // 1M mode: writing DMNA = 0 asks the sub CPU for a swap: DMNA reads 1 until the sub CPU writes RET.
                        // Writing 1 asks for nothing. The Terminator writes 0, waits for 1 and its sub CPU waits for that 1;
                        // Time Gal sets DMNA to 1 after each RET and waits for 0 (an assumption fitted to both;
                        // docs/cleanroom/SEGACD.md)
                        if ((v & 2) == 0) { _dmna = true; _dmnaUntil = long.MaxValue; }
                    }
                    else if ((v & 2) != 0 && _ret && _wramToSubAt == 0)
                    {
                        // DMNA: 2M mode hands Word RAM to the sub CPU, which has it after a short switch: until then RET reads 1
                        // and DMNA 0 ("not yet returned to the SUB-CPU", Hardware Manual). Silpheed's sub CPU writes RET and reads
                        // the register again a few clocks after its main CPU wrote DMNA, and waits for RET 1 DMNA 0: with an
                        // instant hand-over both waited for ever (the switch's length is an assumption, unverified)
                        _wramToSubAt = Sub.Cycles + HandOverClocks;
                        UpdateNextEvent();
                    }
                    else if ((v & 2) != 0 && !_ret) _dmna = true;
                }
                break;
            case 0x06:
                if (byteMask == 3) _hintVector = v;
                else if ((byteMask & 2) != 0) _hintVector = (ushort)(_hintVector & 0x00FF | v & 0xFF00);
                else _hintVector = (ushort)(_hintVector & 0xFF00 | v & 0x00FF);
                break;
            case 0x0E:
                if ((byteMask & 2) != 0) _flagsMain = (byte)(v >> 8);
                break;
            case >= 0x10 and < 0x20:
                {
                    int i = (int)(a >> 1) & 7;
                    ushort old = _cmd[i];
                    _cmd[i] = byteMask == 3 ? v : byteMask == 2 ? (ushort)(old & 0x00FF | v & 0xFF00) : (ushort)(old & 0xFF00 | v & 0x00FF);
                    break;
                }
        }
    }

    // ---------------------------------------------------------------- the sub CPU's registers (FF8000h-FF81FFh)

    ushort Stopwatch() => (ushort)((Sub.Cycles - _stopwatchBase) / 384 & 0xFFF);

    ushort SubRegister(uint r)
    {
        if (IoTrace == null) return SubRegisterValue(r);
        ushort v = SubRegisterValue(r);
        IoTrace(0xFF8000 | r, v, false);
        return v;
    }

    ushort SubRegisterValue(uint r)
    {
        switch (r)
        {
            case 0x00: return (ushort)((_ledGreen ? 0x200 : 0) | (_ledRed ? 0x100 : 0) | (Sub.Cycles >= _res0Until ? 1 : 0));
            case 0x02: return (ushort)(_wp << 8 | _pm << 3 | (_mode1M ? 4 : 0) | (Dmna() ? 2 : 0) | (_ret ? 1 : 0));
            case 0x04: return (ushort)(CdcModeWord() | _cdcAddr);
            case 0x06: return ReadCdcRegister();
            case 0x08: return HostData(main: false);
            case 0x0A: return _dmaAddr;
            case 0x0C: return Stopwatch();
            case 0x0E: return (ushort)(_flagsMain << 8 | _flagsSub);
            case >= 0x10 and < 0x20: return _cmd[(r >> 1) & 7];
            case >= 0x20 and < 0x30: return _status[(r >> 1) & 7];
            case 0x30: return (ushort)_timer;
            case 0x32: return (ushort)_mask;
            case 0x34: return FaderRegister();
            case 0x36: return CddControl();
            case >= 0x38 and < 0x42: return (ushort)(_cddStatus[r - 0x38] << 8 | _cddStatus[r - 0x38 + 1]);
            case >= 0x42 and < 0x4C: return (ushort)(_cddCommand[r - 0x42] << 8 | _cddCommand[r - 0x42 + 1]);
            case 0x4C: return _fontColor;
            case 0x4E: return _fontBits;
            case >= 0x50 and < 0x58: return FontData((int)(r - 0x50) >> 1);
            case >= 0x58 and < 0x68: return GfxRegister(r);
            case 0x68: return _subcodeAddr;
            case >= 0x100: return (ushort)(_subcode[(r & 0x7E)] << 8 | _subcode[(r & 0x7E) + 1]);
        }
        return 0;
    }

    void WriteSubRegister(uint r, ushort v, int byteMask)
    {
        IoTrace?.Invoke(0xFF8000 | r, v, true);
        bool hi = (byteMask & 2) != 0, lo = (byteMask & 1) != 0;
        switch (r)
        {
            case 0x00:
                if (hi) { _ledRed = (v & 0x100) != 0; _ledGreen = (v & 0x200) != 0; }
                if (lo && (v & 1) == 0) ResetPeriphery();
                break;
            case 0x02:
                if (lo) WriteMemoryMode(v);
                break;
            case 0x04:
                if (hi) WriteCdcMode(v >> 8);
                if (lo) _cdcAddr = v & 0x0F;
                break;
            case 0x06:
                if (lo) WriteCdcRegister((byte)v);
                break;
            case 0x0A: _dmaAddr = v; break;
            case 0x0C: _stopwatchBase = Sub.Cycles; break;
            case 0x0E:
                // the sub CPU's flag is FF800Fh, and a byte written to FF800Eh (the main CPU's flag, read only) lands there too: the
                // 68000 puts a byte it writes on both halves of the data bus (MC68000 User's Manual, "Data Strobe Control of Data
                // Bus"), and the flag latches the low half. Dragon's Lair's sub CPU writes its flag at FF800Eh and its main CPU waits
                // for that value under Sega's BIOS (docs/cleanroom/SEGACD.md; unverified on hardware)
                _flagsSub = (byte)v;
                break;
            case >= 0x20 and < 0x30:
                {
                    int i = (int)(r >> 1) & 7;
                    ushort old = _status[i];
                    _status[i] = byteMask == 3 ? v : hi ? (ushort)(old & 0x00FF | v & 0xFF00) : (ushort)(old & 0xFF00 | v & 0x00FF);
                    break;
                }
            case 0x30:
                if (lo)
                {
                    _timer = v & 0xFF;
                    _timerNext = _timer == 0 ? long.MaxValue : Sub.Cycles + _timer * 384L;
                    UpdateNextEvent();
                }
                break;
            case 0x32:
                if (lo)
                {
                    _mask = v & 0x7E;
                    _pending &= _mask;
                    UpdateIrq();
                }
                break;
            case 0x34: WriteFader(v, byteMask); break;
            case 0x36: WriteCddControl(v, byteMask); break;
            case >= 0x42 and < 0x4C:
                if (hi) _cddCommand[r - 0x42] = (byte)(v >> 8 & 0x0F);
                if (lo) _cddCommand[r - 0x42 + 1] = (byte)(v & 0x0F);
                if (lo && r == 0x4A) CddCommandWritten();
                break;
            case 0x4C: if (lo) _fontColor = (byte)v; break;
            case 0x4E:
                _fontBits = byteMask == 3 ? v : hi ? (ushort)(_fontBits & 0x00FF | v & 0xFF00) : (ushort)(_fontBits & 0xFF00 | v & 0x00FF);
                break;
            case >= 0x58 and < 0x68: WriteGfxRegister(r, v, byteMask); break;
            case 0x68: _subcodeAddr = (ushort)(v & 0x7E); break;
            case >= 0x100:
                if (hi) _subcode[r & 0x7E] = (byte)(v >> 8);
                if (lo) _subcode[(r & 0x7E) + 1] = (byte)v;
                break;
        }
    }

    /// <summary>About 100 ms of the sub CPU's clock: how long a periphery reset lasts (Hardware Manual, FF8000h).</summary>
    const long PeripheryResetClocks = SubClock / 10;

    /// <summary>RES0 = 0 (FF8001h): the periphery reset (ERES in JVC's X'Eye technical manual): the CD-ROM decoder, the PCM
    /// sound source and the drive's mechanism controller are reset; RES0 reads 0 for about 100 ms, then 1 (Hardware Manual).
    /// Sega's BIOS does this at every start and waits for RES0.</summary>
    void ResetPeriphery()
    {
        _res0Until = Sub.Cycles + PeripheryResetClocks;
        ResetCdcRegisters();
        Pcm.Reset();
        ResetDrive();
    }

    /// <summary>Sub-CPU clocks a 1M-mode swap shows DMNA = 1 after RET (an assumption). Time Gal's main and sub CPUs both wait
    /// for DMNA to read 0 after the sub CPU wrote RET and then the main CPU wrote DMNA = 1, with nothing written in between: in
    /// 1M mode the swap ends by itself.</summary>
    const long SwapClocks = 100;

    /// <summary>Sub-CPU clocks a 2M hand-over to the sub CPU takes (an assumption, unverified): Silpheed's sub CPU reads the
    /// register 4 clocks after the main CPU's DMNA and needs to see the switch under way; Lunar: Eternal Blue under Sega's BIOS
    /// stopped with 100 and runs with 8 to 40 (NesTest compat).</summary>
    const long HandOverClocks = 20;

    /// <summary>The end of the 2M hand-over the main CPU's DMNA started: Word RAM is the sub CPU's.</summary>
    void WordRamReachesSub()
    {
        _wramToSubAt = 0;
        if (_mode1M) return;
        _dmna = true;
        _ret = false;
        WordRamMapChanged();
    }

    /// <summary>DMNA as read: a 1M-mode swap ends by itself.</summary>
    bool Dmna()
    {
        if (_dmna && _mode1M && Sub.Cycles >= _dmnaUntil) _dmna = false;
        return _dmna;
    }

    /// <summary>FF8003h: priority mode, 1M / 2M, RET. In 2M mode RET = 1 hands Word RAM back to the main CPU; in 1M mode RET
    /// chooses which bank each CPU has and ends the main CPU's swap request.</summary>
    void WriteMemoryMode(ushort v)
    {
        _pm = (v >> 3) & 3;
        bool mode1M = (v & 4) != 0;
        bool ret = (v & 1) != 0;
        bool to2M = _mode1M && !mode1M;
        if (mode1M != _mode1M) { _mode1M = mode1M; _dmna = false; _wramToSubAt = 0; }
        if (!_mode1M)
        {
            if (ret) { _ret = true; _dmna = false; }
            // from 1M with RET 0 after the main CPU's DMNA: Word RAM is the sub CPU's (Rise of the Dragon's sub CPU writes 00h
            // after its main CPU wrote DMNA 1 in 1M mode, then waits for the hand-over)
            else if (to2M && _mainDmna) { _ret = false; _dmna = true; }
        }
        else
        {
            // 1M: the banks swap at once; DMNA reads 1 while the swap is under way (Hardware Manual: "setting the RET bit also
            // causes the DMNA bit to be set to 1", "a DMNA of 0 means the completion of swap")
            _ret = ret;
            _dmna = true;
            _dmnaUntil = Sub.Cycles + SwapClocks;
        }
        WordRamMapChanged();
    }

    /// <summary>The font generator: four pixels of the font bits (most significant first) in the colours of FF804Dh.</summary>
    ushort FontData(int word)
    {
        int bits = _fontBits >> (12 - word * 4) & 0x0F;
        int c1 = _fontColor >> 4, c0 = _fontColor & 0x0F;
        int r = 0;
        for (int i = 0; i < 4; i++) r = r << 4 | ((bits >> (3 - i) & 1) != 0 ? c1 : c0);
        return (ushort)r;
    }

    // ---------------------------------------------------------------- memories for hosts

    /// <summary>Program RAM (512 KB).</summary>
    public byte[] ProgramRam => _prg;
    /// <summary>Word RAM (256 KB, 2M layout).</summary>
    public byte[] WordRam => _wram;
    /// <summary>The internal backup RAM (8 KB).</summary>
    public byte[] BackupRam => _bram;

    /// <summary>Debug hook: every sub-CPU write to the internal backup RAM (address, value).</summary>
    [NonState] public Action<uint, byte>? BramWriteTrace;
    /// <summary>Debug hook: every sub-CPU read of the internal backup RAM (address).</summary>
    [NonState] public Action<uint>? BramReadTrace;

    internal bool IsConsistent() =>
        _prg.Length == 0x80000 && _wram.Length == 0x40000 && _bram.Length == 0x2000 && _cmd.Length == 8 && _status.Length == 8
        && _prgBank is >= 0 and < 4 && _pm is >= 0 and < 4 && _timer is >= 0 and < 256 && Pcm.IsConsistent() && CdcConsistent()
        && CddConsistent() && GfxConsistent() && HleConsistent() && _cartRam.Length == CartRamSize;

    internal void Hash(Action<byte[]> a, Action<long> w)
    {
        a(_prg); a(_wram); a(_bram); a(Pcm.Wave); a(_cdcBuffer);
        var c = Sub;
        for (int i = 0; i < 8; i++) { w(c.D[i]); w(c.A[i]); }
        w(c.PC); w(c.SR); w(c.Cycles);
        w(_pending); w(_mask); w(_cddLba); w((int)_cddState);
        foreach (ushort x in _cmd) w(x);
        foreach (ushort x in _status) w(x);
    }
}
