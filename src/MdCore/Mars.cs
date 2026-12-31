using NesCore;
using Sh2Core;

namespace MdCore;

/// <summary>
/// The 32X: two SH-2s (master and slave) at master clock x 3 / 7 (23.01 MHz NTSC), 256 KB of SDRAM, two 128 KB frame buffers
/// with their own palette, the PWM sound, and the registers both sides share (adapter control, the interrupt lines, the bank of
/// the cartridge's second megabyte, the 68000-to-SH-2 FIFO, eight communication words). The Mega Drive's 68000 drives time; the
/// two SH-2s are run up to it after each slice of its time and before it touches anything they share (<see cref="CatchUp"/>),
/// in turns of <see cref="Quantum"/> clocks each so that the two see each other's writes in step. The boot programs are
/// BeamRacer's own (<see cref="MarsBios"/>) unless the user gives the original ROMs. Sources: Sega's 32X Hardware Manual and its
/// supplements (docs/cleanroom/32X.md).
/// </summary>
public sealed partial class Mars
{
    /// <summary>SH-2 clocks of each CPU's turn while catching up.</summary>
    const int Quantum = 32;

    [NonState] readonly Md _md;
    public readonly Sh2 Master, Slave;
    [NonState] readonly CpuBus _masterBus, _slaveBus;

    /// <summary>256 KB of SDRAM at 06000000h.</summary>
    readonly byte[] _sdram = new byte[0x40000];
    /// <summary>The two frame buffers, 128 KB each: buffer 0 then buffer 1.</summary>
    readonly byte[] _fb = new byte[0x40000];
    /// <summary>The 256-colour palette (bit 15 the priority / through bit, then BGR 5:5:5).</summary>
    readonly ushort[] _palette = new ushort[256];
    /// <summary>The eight communication words (A15120h / 20004020h).</summary>
    readonly ushort[] _comm = new ushort[8];

    // adapter control
    bool _aden, _fm, _shRunning;
    int _bank;
    /// <summary>The 68000's command interrupt requests (INTM bit 0 to the master, INTS bit 1 to the slave).</summary>
    int _cmd;
    /// <summary>Each CPU's interrupt mask (V bit 3, H bit 2, CMD bit 1, PWM bit 0) and its pending V / H / PWM / VRES
    /// interrupts (bits 3, 2, 0 and 4).</summary>
    readonly int[] _intMask = new int[2], _pending = new int[2];
    bool _hen;
    int _hCount, _hCounter;

    // the 68000-to-SH-2 FIFO
    bool _dreq68s, _rv;
    uint _dreqSrc, _dreqDst;
    int _dreqLen, _dreqLeft;
    readonly ushort[] _fifo = new ushort[8];
    int _fifoHead, _fifoCount;

    /// <summary>The SH-2s were released from reset at this master clock (the SH-2 clocks count from 0 there).</summary>
    long _shBase;

    public Mars(Md md)
    {
        _md = md ?? throw new ArgumentNullException(nameof(md));
        _masterBus = new CpuBus(this, 0);
        _slaveBus = new CpuBus(this, 1);
        Master = new Sh2(_masterBus);
        Slave = new Sh2(_slaveBus);
        _masterBus.Cpu = Master;
        _slaveBus.Cpu = Slave;
        Master.SciPeer = Slave;
        Slave.SciPeer = Master;
        _bios = MarsBios.BuiltIn;
        MapFetch();
    }

    /// <summary>The SDRAM (06000000h, mirrored to 06FFFFFFh) for the SH-2s' direct instruction fetch, with the bus's own wait
    /// states (2 through, none cached, as CpuBus.Fetch16 counts them); everything else is fetched through the bus.</summary>
    void MapFetch()
    {
        foreach (var cpu in (Sh2[])[Master, Slave])
        {
            cpu.UnmapFetch();
            cpu.MapFetch(0x06000000, 0x01000000, _sdram, 2, 0);
        }
    }

    /// <summary>A 32X game: the .32x extension, "32X" in the header's system name (100h) or the 32X user header's "MARS" module
    /// name at 3C0h.</summary>
    public static bool IsMarsRom(byte[] rom, string? fileName)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (fileName != null && fileName.EndsWith(".32x", StringComparison.OrdinalIgnoreCase)) return true;
        if (rom.Length < 0x400) return false;
        var sys = System.Text.Encoding.ASCII.GetString(rom, 0x100, 16);
        if (sys.Contains("32X", StringComparison.Ordinal)) return true;
        return rom[0x3C0] == 'M' && rom[0x3C1] == 'A' && rom[0x3C2] == 'R' && rom[0x3C3] == 'S';
    }

    /// <summary>The boot ROMs in use.</summary>
    public MarsBios Bios => _bios;
    [NonState] MarsBios _bios;

    /// <summary>Uses <paramref name="bios"/> from the next power-on.</summary>
    public void UseBios(MarsBios bios) => _bios = bios ?? throw new ArgumentNullException(nameof(bios));

    /// <summary>Power on: memories cleared, the adapter off and the SH-2s held in reset.</summary>
    public void PowerOn(long now)
    {
        Array.Clear(_sdram);
        Array.Clear(_fb);
        Array.Clear(_palette);
        Array.Clear(_comm);
        _aden = _fm = _shRunning = false;
        _bank = 0;
        _cmd = 0;
        Array.Clear(_intMask); Array.Clear(_pending);
        _hen = false; _hCount = _hCounter = 0;
        _dreq68s = _rv = false;
        _dreqSrc = _dreqDst = 0; _dreqLen = _dreqLeft = 0;
        var vec = Bios.Vectors;
        _hintVector = (uint)(vec[0x70] << 24 | vec[0x71] << 16 | vec[0x72] << 8 | vec[0x73]);
        Array.Clear(_fifo); _fifoHead = _fifoCount = 0;
        _shBase = now;
        Master.PowerOn();
        Slave.PowerOn();
        ResetVideo();
        ResetPwm();
        UpdateIrl();
    }

    /// <summary>The Mega Drive's reset button: both SH-2s get the VRES interrupt (their programs restart themselves).</summary>
    public void Reset(long now)
    {
        CatchUp(now);
        if (!_shRunning) return;
        _pending[0] |= 0x10;
        _pending[1] |= 0x10;
        UpdateIrl();
    }

    /// <summary>SH-2 clock that corresponds to master clock <paramref name="now"/>.</summary>
    long ShTime(long now) => (now - _shBase) * 3 / 7;

    /// <summary>Master clock of SH-2 clock <paramref name="t"/>.</summary>
    long MasterTime(long t) => _shBase + t * 7 / 3;

    /// <summary>Runs both SH-2s (and the PWM timer) up to master clock <paramref name="now"/>.</summary>
    public void CatchUp(long now)
    {
        long target = ShTime(now);
        if (!_shRunning)
        {
            if (Master.Cycles < target) Master.Cycles = target;
            if (Slave.Cycles < target) Slave.Cycles = target;
            RunPwm(target);
            return;
        }
        var m = Master;
        var s = Slave;
        while (m.Cycles < target || s.Cycles < target)
        {
            long t = Math.Min(target, Math.Min(m.Cycles, s.Cycles) + Quantum);
            RunPwm(t);
            if (_fifoCount >= 4) FeedDreq();
            m.Run(t);
            s.Run(t);
        }
    }

    // ---------------------------------------------------------------- interrupts

    /// <summary>Sets each CPU's IRL level from its pending interrupts and mask: VRES 14, V 12, H 10, CMD 8, PWM 6.</summary>
    void UpdateIrl()
    {
        for (int c = 0; c < 2; c++)
        {
            int p = _pending[c], mask = _intMask[c];
            int level = (p & 0x10) != 0 ? 14
                : (p & 8) != 0 && (mask & 8) != 0 ? 12
                : (p & 4) != 0 && (mask & 4) != 0 ? 10
                : (_cmd >> c & 1) != 0 && (mask & 2) != 0 ? 8
                : (p & 1) != 0 && (mask & 1) != 0 ? 6 : 0;
            (c == 0 ? Master : Slave).SetIrl(level);
        }
    }

    void Raise(int bit)
    {
        for (int c = 0; c < 2; c++)
            if ((_intMask[c] & bit) != 0) _pending[c] |= bit;
        UpdateIrl();
    }

    /// <summary>The vertical blank starts (the first line below the picture): the V interrupt, a pending frame-buffer swap.</summary>
    internal void VBlankStart(long now)
    {
        CatchUp(now);
        SwapIfPending();
        Raise(8);
        _hCounter = _hCount;
    }

    /// <summary>A line's horizontal blank: the H interrupt counter (in the vertical blank only with HEN).</summary>
    internal void HBlank(long now, bool vblank)
    {
        CatchUp(now);
        if (vblank && !_hen) { _hCounter = _hCount; return; }
        if (_hCounter == 0)
        {
            _hCounter = _hCount;
            Raise(4);
        }
        else _hCounter--;
    }

    // ---------------------------------------------------------------- the 68000's side

    /// <summary>The 68000's view of the adapter: A15100h-A1517Fh (system), A15180h-A151FFh (VDP), A15200h-A153FFh (palette).</summary>
    internal ushort Read68k(uint a, long now)
    {
        CatchUp(now);
        int r = (int)(a & 0x3FE);
        if (r >= 0x200) return _palette[(r - 0x200) >> 1];
        if (r >= 0x180) return ReadVdp(r & 0x1F, ShTime(now), now);
        if (r >= 0x120 && r < 0x130) return _comm[(r - 0x120) >> 1];
        if (r >= 0x130 && r < 0x140) return ReadPwm(r - 0x130, true);
        return r switch
        {
            0x100 => (ushort)((_fm ? 0x8000 : 0) | 0x80 | (_shRunning ? 2 : 0) | (_aden ? 1 : 0)),
            0x102 => (ushort)_cmd,
            0x104 => (ushort)_bank,
            0x106 => (ushort)((_fifoCount == 8 ? 0x80 : 0) | (_dreq68s ? 4 : 0) | (_rv ? 1 : 0)),
            0x108 => (ushort)(_dreqSrc >> 16),
            0x10A => (ushort)_dreqSrc,
            0x10C => (ushort)(_dreqDst >> 16),
            0x10E => (ushort)_dreqDst,
            0x110 => (ushort)_dreqLen,
            _ => 0,
        };
    }

    internal void Write68k(uint a, ushort v, long now, int byteMask = 3)
    {
        CatchUp(now);
        int r = (int)(a & 0x3FE);
        if (r >= 0x200)
        {
            ref ushort p = ref _palette[(r - 0x200) >> 1];
            p = Merge(p, v, byteMask);
            return;
        }
        if (r >= 0x180) { WriteVdp(r & 0x1F, v, byteMask, ShTime(now)); return; }
        if (r >= 0x120 && r < 0x130)
        {
            ref ushort c = ref _comm[(r - 0x120) >> 1];
            c = Merge(c, v, byteMask);
            return;
        }
        if (r >= 0x130 && r < 0x140) { WritePwm(r - 0x130, v, byteMask); return; }
        switch (r)
        {
            case 0x100:
                if ((byteMask & 2) != 0) _fm = (v & 0x8000) != 0;
                if ((byteMask & 1) != 0)
                {
                    _aden |= (v & 1) != 0; // the adapter, once on, stays on until power off
                    bool run = (v & 2) != 0;
                    if (run && !_shRunning) StartSh2(now);
                    else if (!run && _shRunning) _shRunning = false;
                }
                return;
            case 0x102:
                if ((byteMask & 1) != 0) { _cmd = v & 3; UpdateIrl(); }
                return;
            case 0x104:
                if ((byteMask & 1) != 0) _bank = v & 3;
                return;
            case 0x106:
                if ((byteMask & 1) == 0) return;
                _rv = (v & 1) != 0;
                bool start = (v & 4) != 0;
                if (start && !_dreq68s) { _dreqLeft = _dreqLen; _fifoHead = _fifoCount = 0; }
                _dreq68s = start;
                return;
            case 0x108: _dreqSrc = (_dreqSrc & 0xFFFF) | (uint)(v & 0xFF) << 16; return;
            case 0x10A: _dreqSrc = (_dreqSrc & 0xFF0000) | (uint)(v & 0xFFFE); return;
            case 0x10C: _dreqDst = (_dreqDst & 0xFFFF) | (uint)(v & 0xFF) << 16; return;
            case 0x10E: _dreqDst = (_dreqDst & 0xFF0000) | v; return;
            case 0x110: _dreqLen = v & 0xFFFC; return;
            case 0x112: PushFifo(v); return;
        }
    }

    static ushort Merge(ushort old, ushort v, int byteMask) => byteMask switch
    {
        3 => v,
        2 => (ushort)((old & 0x00FF) | (v & 0xFF00)),
        _ => (ushort)((old & 0xFF00) | (v & 0x00FF)),
    };

    /// <summary>The 68000 released the SH-2s from reset: both start from their boot ROMs' vectors.</summary>
    void StartSh2(long now)
    {
        long t = ShTime(now);
        _shRunning = true;
        Master.Cycles = Slave.Cycles = t;
        Master.Reset();
        Slave.Reset();
    }

    void PushFifo(ushort v)
    {
        if (!_dreq68s || _fifoCount == 8) return;
        _fifo[(_fifoHead + _fifoCount) & 7] = v;
        _fifoCount++;
        if (_dreqLeft > 0 && --_dreqLeft == 0) { /* the last word: 68S clears once the FIFO has been read empty */ }
        if (_fifoCount >= 4 || _dreqLeft == 0) FeedDreq();
    }

    ushort PopFifo()
    {
        if (_fifoCount == 0) return 0;
        ushort v = _fifo[_fifoHead];
        _fifoHead = (_fifoHead + 1) & 7;
        _fifoCount--;
        if (_fifoCount == 0 && _dreqLeft == 0) _dreq68s = false;
        return v;
    }

    /// <summary>DREQ0: whole blocks of four words (or the last words) go to whichever SH-2 waits on DMA channel 0.</summary>
    void FeedDreq()
    {
        for (int c = 0; c < 2 && _fifoCount > 0; c++)
        {
            var cpu = c == 0 ? Master : Slave;
            if (!cpu.DreqArmed(0)) continue;
            int words = _fifoCount >= 4 ? _fifoCount & ~3 : _dreqLeft == 0 ? _fifoCount : 0;
            if (words == 0) return;
            int unit = cpu.DmaUnitBytes(0) / 2;
            cpu.Dreq(0, Math.Max(1, words / Math.Max(1, unit)));
        }
    }

    // ---------------------------------------------------------------- the SH-2s' side

    /// <summary>System registers 20004000h-200040FFh as SH-2 <paramref name="cpu"/> sees them.</summary>
    ushort ReadSys(int cpu, int r)
    {
        if (r >= 0x20 && r < 0x30) return _comm[(r - 0x20) >> 1];
        if (r >= 0x30 && r < 0x40) return ReadPwm(r - 0x30, false);
        return r switch
        {
            0x00 => (ushort)((_fm ? 0x8000 : 0) | (_aden ? 0x200 : 0) | (_hen ? 0x80 : 0) | _intMask[cpu]),
            0x04 => (ushort)_hCount,
            0x06 => (ushort)((_fifoCount == 8 ? 0x80 : 0) | (_fifoCount == 0 ? 0x4000 : 0) | (_dreq68s ? 4 : 0) | (_rv ? 1 : 0)),
            0x08 => (ushort)(_dreqSrc >> 16),
            0x0A => (ushort)_dreqSrc,
            0x0C => (ushort)(_dreqDst >> 16),
            0x0E => (ushort)_dreqDst,
            0x10 => (ushort)_dreqLen,
            0x12 => PopFifo(),
            _ => 0,
        };
    }

    void WriteSys(int cpu, int r, ushort v, int byteMask)
    {
        if (r >= 0x20 && r < 0x30)
        {
            ref ushort c = ref _comm[(r - 0x20) >> 1];
            c = Merge(c, v, byteMask);
            return;
        }
        if (r >= 0x30 && r < 0x40) { WritePwm(r - 0x30, v, byteMask); return; }
        switch (r)
        {
            case 0x00:
                if ((byteMask & 2) != 0) _fm = (v & 0x8000) != 0;
                if ((byteMask & 1) != 0) { _intMask[cpu] = v & 0xF; _hen = (v & 0x80) != 0; }
                UpdateIrl();
                return;
            case 0x04:
                if ((byteMask & 1) != 0) _hCount = v & 0xFF;
                return;
            case 0x14: _pending[cpu] &= ~0x10; UpdateIrl(); return;
            case 0x16: _pending[cpu] &= ~8; UpdateIrl(); return;
            case 0x18: _pending[cpu] &= ~4; UpdateIrl(); return;
            case 0x1A: _cmd &= ~(1 << cpu); UpdateIrl(); return;
            case 0x1C: _pending[cpu] &= ~1; UpdateIrl(); return;
        }
    }

    /// <summary>One SH-2's bus: boot ROM, system / VDP / palette registers, cartridge, frame buffer and its overwrite image,
    /// SDRAM. Each access adds its wait states to the CPU's clock (none for cached areas with the cache on: the cache is not
    /// modelled, so cached accesses are taken to hit).</summary>
    sealed class CpuBus(Mars m, int index) : ISh2Bus
    {
        public Sh2 Cpu = null!;
        readonly Mars _m = m;
        readonly int _index = index;

        byte[] Rom => _index == 0 ? _m.Bios.Master : _m.Bios.Slave;

        void Wait(uint a, int through, int cached)
        {
            if (a >= 0x20000000 || !Cpu.CacheOn) Cpu.Cycles += through;
            else Cpu.Cycles += cached;
        }

        public ushort Fetch16(uint a)
        {
            uint p = a & 0x1FFFFFFF;
            if ((p & 0xFF000000) == 0x06000000)
            {
                Wait(a, 2, 0);
                int o = (int)(p & 0x3FFFE);
                return (ushort)(_m._sdram[o] << 8 | _m._sdram[o + 1]);
            }
            return Read16(a);
        }

        public byte Read8(uint a)
        {
            uint p = a & 0x1FFFFFFF;
            switch (p >> 24)
            {
                case 0x00:
                    if (p < 0x4000) { var rom = Rom; return rom[p & (uint)(rom.Length - 1)]; }
                    {
                        ushort w = ReadReg(p & ~1u);
                        return (p & 1) == 0 ? (byte)(w >> 8) : (byte)w;
                    }
                case 0x02: case 0x03:
                    {
                        Wait(a, 6, 1);
                        var rom = _m._md.Rom;
                        uint o = p & 0x3FFFFF;
                        return o < rom.Length ? rom[o] : (byte)0;
                    }
                case 0x04:
                    {
                        Cpu.Cycles += 4;
                        return _m._fb[_m.DrawOffset + (int)(p & 0x1FFFF)];
                    }
                case 0x06:
                    Wait(a, 2, 0);
                    return _m._sdram[p & 0x3FFFF];
                default: return 0;
            }
        }

        public ushort Read16(uint a)
        {
            uint p = a & 0x1FFFFFFE;
            switch (p >> 24)
            {
                case 0x00:
                    if (p < 0x4000) { var rom = Rom; int o = (int)(p & (uint)(rom.Length - 1)); return (ushort)(rom[o] << 8 | rom[o + 1]); }
                    return ReadReg(p);
                case 0x02: case 0x03:
                    {
                        Wait(a, 6, 1);
                        var rom = _m._md.Rom;
                        uint o = p & 0x3FFFFF;
                        return o + 1 < rom.Length ? (ushort)(rom[o] << 8 | rom[o + 1]) : (ushort)0;
                    }
                case 0x04:
                    {
                        Cpu.Cycles += 4;
                        int o = _m.DrawOffset + (int)(p & 0x1FFFF);
                        return (ushort)(_m._fb[o] << 8 | _m._fb[o + 1]);
                    }
                case 0x06:
                    {
                        Wait(a, 2, 0);
                        int o = (int)(p & 0x3FFFF);
                        return (ushort)(_m._sdram[o] << 8 | _m._sdram[o + 1]);
                    }
                default: return 0;
            }
        }

        public uint Read32(uint a)
        {
            uint p = a & 0x1FFFFFFC;
            if ((p & 0xFF000000) == 0x06000000)
            {
                Wait(a, 3, 0);
                int o = (int)(p & 0x3FFFC);
                var s = _m._sdram;
                return (uint)(s[o] << 24 | s[o + 1] << 16 | s[o + 2] << 8 | s[o + 3]);
            }
            return (uint)(Read16(a) << 16 | Read16(a + 2));
        }

        ushort ReadReg(uint p)
        {
            Cpu.Cycles += 3;
            if (p >= 0x4000 && p < 0x4100) return _m.ReadSys(_index, (int)(p & 0xFE));
            if (p >= 0x4100 && p < 0x4200) return _m.ReadVdp((int)(p & 0x1E), Cpu.Cycles, _m._md.NowMaster);
            if (p >= 0x4200 && p < 0x4400) return _m._palette[(p - 0x4200) >> 1];
            return 0;
        }

        void WriteReg(uint p, ushort v, int byteMask)
        {
            Cpu.Cycles += 2;
            if (p >= 0x4000 && p < 0x4100) { _m.WriteSys(_index, (int)(p & 0xFE), v, byteMask); return; }
            if (p >= 0x4100 && p < 0x4200) { _m.WriteVdp((int)(p & 0x1E), v, byteMask, Cpu.Cycles); return; }
            if (p >= 0x4200 && p < 0x4400)
            {
                ref ushort c = ref _m._palette[(p - 0x4200) >> 1];
                c = Merge(c, v, byteMask);
            }
        }

        public void Write8(uint a, byte v)
        {
            uint p = a & 0x1FFFFFFF;
            switch (p >> 24)
            {
                case 0x00:
                    if (p >= 0x4000) WriteReg(p & ~1u, (ushort)(v << 8 | v), (p & 1) == 0 ? 2 : 1);
                    return;
                case 0x04:
                    {
                        Cpu.Cycles += 1;
                        int o = _m.DrawOffset + (int)(p & 0x1FFFF);
                        if ((p & 0x20000) == 0 || v != 0) _m._fb[o] = v;
                        return;
                    }
                case 0x06:
                    Wait(a, 1, 1);
                    _m._sdram[p & 0x3FFFF] = v;
                    return;
            }
        }

        public void Write16(uint a, ushort v)
        {
            uint p = a & 0x1FFFFFFE;
            switch (p >> 24)
            {
                case 0x00:
                    if (p >= 0x4000) WriteReg(p, v, 3);
                    return;
                case 0x04:
                    {
                        Cpu.Cycles += 1;
                        int o = _m.DrawOffset + (int)(p & 0x1FFFF);
                        var fb = _m._fb;
                        if ((p & 0x20000) == 0) { fb[o] = (byte)(v >> 8); fb[o + 1] = (byte)v; }
                        else
                        {
                            // the overwrite image: zero bytes leave the frame buffer as it is
                            if ((v & 0xFF00) != 0) fb[o] = (byte)(v >> 8);
                            if ((v & 0xFF) != 0) fb[o + 1] = (byte)v;
                        }
                        return;
                    }
                case 0x06:
                    {
                        Wait(a, 1, 1);
                        int o = (int)(p & 0x3FFFF);
                        _m._sdram[o] = (byte)(v >> 8); _m._sdram[o + 1] = (byte)v;
                        return;
                    }
            }
        }

        public void Write32(uint a, uint v)
        {
            uint p = a & 0x1FFFFFFC;
            if ((p & 0xFF000000) == 0x06000000)
            {
                Wait(a, 1, 1);
                int o = (int)(p & 0x3FFFC);
                var s = _m._sdram;
                s[o] = (byte)(v >> 24); s[o + 1] = (byte)(v >> 16); s[o + 2] = (byte)(v >> 8); s[o + 3] = (byte)v;
                return;
            }
            Write16(a, (ushort)(v >> 16));
            Write16(a + 2, (ushort)v);
        }
    }

    // ---------------------------------------------------------------- the 68000's windows

    /// <summary>The frame buffer (840000h) and its overwrite image (860000h) as the 68000 sees them.</summary>
    internal ushort ReadFb68k(uint a, long now)
    {
        CatchUp(now);
        int o = DrawOffset + (int)(a & 0x1FFFE);
        return (ushort)(_fb[o] << 8 | _fb[o + 1]);
    }

    internal void WriteFb68k(uint a, ushort v, int byteMask, long now)
    {
        CatchUp(now);
        int o = DrawOffset + (int)(a & 0x1FFFE);
        bool over = (a & 0x20000) != 0;
        if ((byteMask & 2) != 0 && (!over || (v & 0xFF00) != 0)) _fb[o] = (byte)(v >> 8);
        if ((byteMask & 1) != 0 && (!over || (v & 0xFF) != 0)) _fb[o + 1] = (byte)v;
    }

    /// <summary>The adapter is on: the 68000 sees the vector ROM at 0 and the cartridge at 880000h / 900000h.</summary>
    public bool AdapterOn => _aden;
    /// <summary>RV: the cartridge back at 0 for the VDP's DMA.</summary>
    public bool RomVisible => _rv;
    /// <summary>The 1 MB bank of the cartridge shown at 900000h.</summary>
    public int Bank => _bank;

    // ---------------------------------------------------------------- state

    internal bool IsConsistent() =>
        _sdram.Length == 0x40000 && _fb.Length == 0x40000 && _palette.Length == 256 && _comm.Length == 8 && _intMask.Length == 2
        && _pending.Length == 2 && _fifo.Length == 8 && _fifoHead is >= 0 and < 8 && _fifoCount is >= 0 and <= 8 && _bank is >= 0 and < 4
        && Master.IsConsistent() && Slave.IsConsistent() && VideoConsistent() && PwmConsistent();

    internal void AfterStateLoad()
    {
        Master.Attach(_masterBus);
        Slave.Attach(_slaveBus);
        Master.AfterStateLoad();
        Slave.AfterStateLoad();
        MapFetch();
        ClearPwmEvents();
        UpdateIrl();
    }

    /// <summary>The registers in one line (diagnostics).</summary>
    public string Describe() =>
        $"aden {_aden} fm {_fm} run {_shRunning} cmd {_cmd} mask {_intMask[0]:X}/{_intMask[1]:X} pend {_pending[0]:X}/{_pending[1]:X} "
        + $"mode {_mode:X2} disp {_displayed} pwm {_pwmCtl:X4}/{_pwmCycle} comm {string.Join(" ", _comm.Select(c => c.ToString("X4", System.Globalization.CultureInfo.InvariantCulture)))}";

    /// <summary>The 68000's level-4 (H interrupt) vector at 70h: unlike the rest of the vector ROM it can be written (every
    /// cartridge's start-up code stores 8802A2h there, and some games their own handler), so it is kept here.</summary>
    uint _hintVector;

    internal ushort HintVector16(uint a) => (a & 2) == 0 ? (ushort)(_hintVector >> 16) : (ushort)_hintVector;

    internal void WriteHintVector(uint a, ushort v, int byteMask)
    {
        int shift = (a & 2) == 0 ? 16 : 0;
        uint word = (uint)Merge((ushort)(_hintVector >> shift), v, byteMask);
        _hintVector = (_hintVector & ~(0xFFFFu << shift)) | word << shift;
    }

    /// <summary>The communication words (diagnostics and tests).</summary>
    public ushort[] Comm => _comm;

    /// <summary>SDRAM, for RAM search and achievements.</summary>
    public byte[] Sdram => _sdram;

    /// <summary>Hashes the 32X's state through <paramref name="bytes"/> and <paramref name="word"/>.</summary>
    internal void Hash(Action<byte[]> bytes, Action<long> word)
    {
        foreach (var c in new[] { Master, Slave })
        {
            for (int i = 0; i < 16; i++) word(c.R[i]);
            word(c.PC); word(c.SR); word(c.GBR); word(c.VBR); word(c.MACH); word(c.MACL); word(c.PR); word(c.Cycles);
        }
        bytes(_sdram); bytes(_fb);
        foreach (ushort w in _palette) word(w);
        foreach (ushort w in _comm) word(w);
        word(_cmd); word(_intMask[0]); word(_intMask[1]); word(_pending[0]); word(_pending[1]); word(_fifoCount);
        word(_pwmLeft); word(_pwmRight);
    }
}
