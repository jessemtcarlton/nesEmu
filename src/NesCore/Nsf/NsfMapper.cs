using NesCore.Audio;

namespace NesCore.Nsf;

/// <summary>
/// The NSF "board": 4 KB bankswitching at $5FF8-$5FFF ($5FF6/$5FF7 for FDS RAM at $6000-$7FFF), 8 KB WRAM, the
/// expansion sound chips named in the header (reusing the cartridge implementations), NSF2 IRQ timer ($401B-$401D)
/// and a small player "BIOS" that the real 6502 core executes, like hardware NSF players do.
///
/// DRIVER (reserved region $4100-$41FF, which no NSF chip decodes): the player owns the NMI and reset vectors
/// ($FFFA-$FFFD read from the driver). Reset runs the NESdev init sequence (SEI/CLD, S=$FF, $4000-$4013 = 0,
/// $4015 = 0 then $0F, $4017 = $40), loads A = song, X = region, Y = 0 and JSR init (RAM and banks were set up by
/// <see cref="Reset"/>, i.e. before the CPU starts). After init returns it writes $4182 ("init done") and polls
/// $4180: bit 7 is set by the play timer (a CPU-cycle counter with the header's play period, fractional cycles kept)
/// and cleared by the read; then JSR play. Play is never interrupted: a tick that arrives while init/play still runs is
/// latched once (a long routine delays, it never nests). No interrupts are used in this mode (I stays set).
///
/// NSF2 non-returning init (flag bit 5): init is called with Y=$80 (must return), the play NMI is enabled, init is called
/// again with Y=$81 and may loop forever; play then runs from an NMI wrapper (saves A/X/Y, acknowledges via $4183,
/// JSR play, $4184 = done, RTI). The timer raises NMI only while no play is running. NSF2 IRQ (bit 4): $FFFE/$FFFF are
/// RAM preloaded with the ROM vector, $401B/$401C = reload, $401D bit 0 = enable (read: bit 7 IRQ flag, acknowledges).
/// </summary>
public sealed class NsfMapper : Mapper
{
    public const ushort DriverBase = 0x4100;
    const ushort RegPoll = 0x4180, RegInitDone = 0x4182, RegNmiAck = 0x4183, RegPlayDone = 0x4184, RegNmiEnable = 0x4181;

    [NonState] public readonly NsfFile Nsf;
    [NonState] readonly byte[] _image;
    [NonState] readonly byte[] _initialBanks;
    [NonState] readonly int _bankCount;
    [NonState] readonly bool _fds;

    // chips (null when absent)
    readonly Vrc6Audio? _vrc6;
    readonly Vrc7Audio? _vrc7;
    readonly FdsAudio? _fdsAudio;
    readonly Mmc5Audio? _mmc5;
    readonly Namco163Audio? _n163;
    readonly Sunsoft5BAudio? _s5b;
    readonly byte[]? _exRam;
    byte _mulA, _mulB;

    readonly byte[] _bank = new byte[8];
    /// <summary>FDS: 40 KB RAM for $6000-$FFFF (banks are copied in when selected).</summary>
    readonly byte[]? _fdsRam;
    readonly byte[] _driver = new byte[0x100];
    readonly byte[] _irqVector = new byte[2];

    /// <summary>Song played after the next reset/power-on (0-based).</summary>
    public int Song;
    // play timer: 16.16 fixed-point CPU cycles
    long _playPeriod, _playTimer;
    bool _initDone, _playDue, _nmiEnabled, _busy;
    // NSF2 IRQ timer
    int _irqReload, _irqCounter;
    bool _irqActive, _irqFlag;

    /// <summary>Play calls since the last reset (tests / diagnostics) and the CPU cycle of the last one.</summary>
    public int PlayCalls;
    public long LastPlayCycle = -1, InitDoneCycle = -1;

    /// <summary>Bit per <see cref="NsfChips"/> flag: silences that expansion chip in the mix (player UI).</summary>
    [NonState] public int ChipMuteMask;

    public NsfMapper(Nes nes, Cartridge cart) : base(nes, cart)
    {
        Nsf = cart.Nsf ?? throw new InvalidOperationException("NsfMapper needs an NSF");
        (_image, _initialBanks) = Nsf.BuildImage();
        _bankCount = _image.Length / 0x1000;
        _fds = (Nsf.Chips & NsfChips.Fds) != 0;
        var c = Nsf.Chips;
        if ((c & NsfChips.Vrc6) != 0) _vrc6 = new Vrc6Audio();
        if ((c & NsfChips.Vrc7) != 0) { _vrc7 = new Vrc7Audio(); if (Nsf.Vrc7Patches != null) _vrc7.SetPatchSet(Nsf.Vrc7Patches); }
        if (_fds) { _fdsAudio = new FdsAudio(); _fdsRam = new byte[0xA000]; }
        if ((c & NsfChips.Mmc5) != 0) { _mmc5 = new Mmc5Audio(); _exRam = new byte[0x400]; }
        if ((c & NsfChips.N163) != 0) _n163 = new Namco163Audio();
        if ((c & NsfChips.Sunsoft5B) != 0) _s5b = new Sunsoft5BAudio();
        Song = Nsf.StartSong;
        Mirroring = MirrorMode.Vertical;
    }

    public override string Name => "NSF";
    public override bool HasExpansionAudio => _vrc6 != null || _vrc7 != null || _fdsAudio != null || _mmc5 != null || _n163 != null || _s5b != null;

    public override float ExpansionAudio
    {
        get
        {
            int m = ChipMuteMask;
            float s = 0;
            if (_vrc6 != null && (m & (int)NsfChips.Vrc6) == 0) s += _vrc6.Output;
            if (_vrc7 != null && (m & (int)NsfChips.Vrc7) == 0) s += _vrc7.Output;
            if (_fdsAudio != null && (m & (int)NsfChips.Fds) == 0) s += _fdsAudio.Output;
            if (_mmc5 != null && (m & (int)NsfChips.Mmc5) == 0) s += _mmc5.Output;
            if (_n163 != null && (m & (int)NsfChips.N163) == 0) s += _n163.Output;
            if (_s5b != null && (m & (int)NsfChips.Sunsoft5B) == 0) s += _s5b.Output;
            return s;
        }
    }

    /// <summary>Current output of one expansion chip (2A03-mixer units, unmuted), 0 when absent. For channel meters.</summary>
    public float ChipOutput(NsfChips chip) => chip switch
    {
        NsfChips.Vrc6 => _vrc6?.Output ?? 0,
        NsfChips.Vrc7 => _vrc7?.Output ?? 0,
        NsfChips.Fds => _fdsAudio?.Output ?? 0,
        NsfChips.Mmc5 => _mmc5?.Output ?? 0,
        NsfChips.N163 => _n163?.Output ?? 0,
        NsfChips.Sunsoft5B => _s5b?.Output ?? 0,
        _ => 0,
    };

    public override bool Irq => _irqFlag || (_mmc5?.Irq ?? false);
    public override void AfterStateLoad() => _mmc5?.AfterStateLoad();

    public bool NonReturningInit => Nsf.NonReturningInit;
    bool VectorRam => Nsf.UsesIrq || Nsf.NonReturningInit;

    /// <summary>CPU clock of the current region (Hz).</summary>
    double CpuHz => Nes.Region == Region.Pal ? 1662607.0 : 1789773.0;

    public override void Reset(bool hard)
    {
        Array.Clear(PrgRam);
        if (_exRam != null) Array.Clear(_exRam);
        _mulA = _mulB = 0;
        _vrc6?.Reset(); _vrc7?.Reset(); _fdsAudio?.Reset(); _mmc5?.Reset(); _n163?.Reset(); _s5b?.Reset();
        if (_vrc7 != null && Nsf.Vrc7Patches != null) _vrc7.SetPatchSet(Nsf.Vrc7Patches);
        if (_fdsRam != null)
        {
            Array.Clear(_fdsRam);
            if (Nsf.Bankswitched)
            {
                SelectFdsBank(0, _initialBanks[6]);
                SelectFdsBank(1, _initialBanks[7]);
                for (int i = 0; i < 8; i++) SelectFdsBank(i + 2, _initialBanks[i]);
            }
            else
            {
                int off = Nsf.LoadAddress - 0x6000;
                if (off >= 0) Array.Copy(Nsf.Data, 0, _fdsRam, off, Math.Min(Nsf.Data.Length, _fdsRam.Length - off));
            }
        }
        Array.Copy(_initialBanks, _bank, 8);
        _irqVector[0] = (byte)Math.Max(0, ReadPrg(0xFFFE));
        _irqVector[1] = (byte)Math.Max(0, ReadPrg(0xFFFF));
        _irqReload = _irqCounter = 0; _irqActive = _irqFlag = false;
        _initDone = _playDue = _nmiEnabled = _busy = false;
        Nes.ExtNmi = false;
        PlayCalls = 0; LastPlayCycle = InitDoneCycle = -1;
        if (Song < 0 || Song >= Nsf.SongCount) Song = 0;
        double cycles = Nsf.SpeedFor(Nes.Region) * CpuHz / 1_000_000.0;
        _playPeriod = Math.Max(1L << 16, (long)Math.Round(cycles * 65536.0));
        _playTimer = _playPeriod;
        BuildDriver();
    }

    // ---------------- driver ----------------
    void BuildDriver()
    {
        var d = _driver;
        Array.Clear(d);
        int p = 0;
        void B(params int[] b) { foreach (int x in b) d[p++] = (byte)x; }
        bool pal = Nes.Region == Region.Pal;
        ushort init = Nsf.InitAddress, play = Nsf.PlayAddress;
        // reset ($4100)
        B(0x78, 0xD8, 0xA2, 0xFF, 0x9A);                 // SEI; CLD; LDX #$FF; TXS
        B(0xA9, 0x00, 0xA2, 0x13);                       // LDA #0; LDX #$13
        B(0x9D, 0x00, 0x40, 0xCA, 0x10, 0xFA);           // : STA $4000,X; DEX; BPL :-
        B(0x8D, 0x15, 0x40, 0xA9, 0x0F, 0x8D, 0x15, 0x40); // STA $4015; LDA #$0F; STA $4015
        B(0xA9, 0x40, 0x8D, 0x17, 0x40);                 // LDA #$40; STA $4017
        bool nri = Nsf.NonReturningInit;
        B(0xA9, Song, 0xA2, pal ? 1 : 0, 0xA0, nri ? 0x80 : 0x00, 0x20, init & 0xFF, init >> 8); // LDA #song; LDX #reg; LDY #y; JSR init
        if (nri)
        {
            B(0x8D, RegNmiEnable & 0xFF, RegNmiEnable >> 8);                                // STA $4181 (play NMI on)
            B(0xA9, Song, 0xA2, pal ? 1 : 0, 0xA0, 0x81, 0x20, init & 0xFF, init >> 8);    // second init call, Y=$81
        }
        B(0x8D, RegInitDone & 0xFF, RegInitDone >> 8);    // STA $4182
        int loop = p;
        if (nri || Nsf.SuppressPlay)
        {
            B(0x4C, (DriverBase + loop) & 0xFF, (DriverBase + loop) >> 8); // JMP * (play comes from NMI / never)
        }
        else
        {
            B(0x2C, RegPoll & 0xFF, RegPoll >> 8, 0x10, 0xFB); // : BIT $4180; BPL :-
            B(0x20, play & 0xFF, play >> 8);                    // JSR play
            B(0x4C, (DriverBase + loop) & 0xFF, (DriverBase + loop) >> 8); // JMP loop
        }
        _nmiAddr = (ushort)(DriverBase + p);
        if (nri && !Nsf.SuppressPlay)
        {
            B(0x48, 0x8A, 0x48, 0x98, 0x48);                  // PHA; TXA; PHA; TYA; PHA
            B(0x8D, RegNmiAck & 0xFF, RegNmiAck >> 8);        // STA $4183 (busy, NMI line released)
            B(0x20, play & 0xFF, play >> 8);                  // JSR play
            B(0x8D, RegPlayDone & 0xFF, RegPlayDone >> 8);    // STA $4184
            B(0x68, 0xA8, 0x68, 0xAA, 0x68);                  // PLA; TAY; PLA; TAX; PLA
        }
        B(0x40);                                              // RTI (also the plain NMI handler)
    }
    ushort _nmiAddr;

    public override void CpuCycle()
    {
        if ((_playTimer -= 1 << 16) <= 0)
        {
            _playTimer += _playPeriod;
            if (!Nsf.SuppressPlay)
            {
                if (!Nsf.NonReturningInit) { if (_initDone) _playDue = true; }
                else if (_nmiEnabled && !_busy) Nes.ExtNmi = true;
            }
        }
        if (Nsf.UsesIrq)
        {
            if (!_irqActive) _irqCounter = _irqReload;
            else if (_irqCounter == 0) { _irqFlag = true; _irqCounter = _irqReload; }
            else _irqCounter--;
        }
        _vrc6?.Clock(); _vrc7?.Clock(); _fdsAudio?.Clock(); _mmc5?.Clock(); _n163?.Clock(); _s5b?.Clock();
    }

    // ---------------- $4018-$401F (NSF2 IRQ timer) ----------------
    public override int ReadIo(ushort addr, bool peek)
    {
        if (!Nsf.UsesIrq) return -1;
        switch (addr)
        {
            case 0x401B: return _irqReload & 0xFF;
            case 0x401C: return _irqReload >> 8;
            case 0x401D:
            {
                int v = (_irqFlag ? 0x80 : 0) | (_irqActive ? 1 : 0);
                if (!peek) _irqFlag = false;
                return v;
            }
        }
        return -1;
    }

    public override void WriteIo(ushort addr, byte value)
    {
        if (!Nsf.UsesIrq) return;
        switch (addr)
        {
            case 0x401B: _irqReload = (_irqReload & 0xFF00) | value; break;
            case 0x401C: _irqReload = (_irqReload & 0x00FF) | (value << 8); break;
            case 0x401D: _irqActive = (value & 1) != 0; break;
        }
    }

    // ---------------- CPU bus ----------------
    int ReadPrg(int addr)
    {
        if (_fdsRam != null) return _fdsRam[addr - 0x6000];
        int b = _bank[(addr >> 12) & 7];
        if (b >= _bankCount) return 0;
        return _image[b * 0x1000 + (addr & 0xFFF)];
    }

    void SelectFdsBank(int window, int bank)
    {
        if (_fdsRam == null) return;
        int dst = window * 0x1000;
        if (bank < _bankCount) Array.Copy(_image, bank * 0x1000, _fdsRam, dst, 0x1000);
        else Array.Clear(_fdsRam, dst, 0x1000);
    }

    public override int CpuPeek(ushort addr) => Read(addr, true);
    public override int CpuRead(ushort addr) => Read(addr, false);

    int Read(ushort addr, bool peek)
    {
        if (addr >= 0x8000)
        {
            if (addr >= 0xFFFA)
            {
                switch (addr)
                {
                    case 0xFFFA: return _nmiAddr & 0xFF;
                    case 0xFFFB: return _nmiAddr >> 8;
                    case 0xFFFC: return DriverBase & 0xFF;
                    case 0xFFFD: return DriverBase >> 8;
                    default: if (VectorRam) return _irqVector[addr - 0xFFFE]; break;
                }
            }
            int v = ReadPrg(addr);
            if (_mmc5 != null && !peek && addr < 0xC000) _mmc5.CpuReadPcm((byte)v);
            return v;
        }
        if (addr >= 0x6000) return _fdsRam != null ? _fdsRam[addr - 0x6000] : PrgRam[addr - 0x6000];
        if (addr >= DriverBase && addr < DriverBase + 0x100)
        {
            if (addr == RegPoll)
            {
                if (peek) return _playDue ? 0x80 : 0;
                if (!_playDue) return 0;
                _playDue = false; PlayCalls++; LastPlayCycle = Nes.CycleCount;
                return 0x80;
            }
            return _driver[addr - DriverBase];
        }
        if (_fdsAudio != null && addr >= 0x4040 && addr < 0x4098) return _fdsAudio.Handles(addr) ? _fdsAudio.Read(addr) : -1;
        if (_n163 != null && addr >= 0x4800 && addr < 0x5000) return peek ? _n163.Ram[_n163.Addr] : _n163.ReadData();
        if (_mmc5 != null)
        {
            if (addr == 0x5205) return (_mulA * _mulB) & 0xFF;
            if (addr == 0x5206) return (_mulA * _mulB) >> 8;
            if (addr >= 0x5010 && addr <= 0x5015) return _mmc5.Read(addr, peek);
            if (addr >= 0x5C00 && addr < 0x5FF6) return _exRam![addr - 0x5C00];
        }
        return -1;
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr < 0x6000)
        {
            if (addr >= 0x5FF6)
            {
                if (addr >= 0x5FF8) { _bank[addr - 0x5FF8] = value; if (_fdsRam != null) SelectFdsBank(addr - 0x5FF8 + 2, value); }
                else if (_fdsRam != null) SelectFdsBank(addr - 0x5FF6, value);
                return;
            }
            if (addr >= DriverBase && addr < DriverBase + 0x100)
            {
                switch (addr)
                {
                    case RegNmiEnable: _nmiEnabled = true; break;
                    case RegInitDone: _initDone = true; InitDoneCycle = Nes.CycleCount; break;
                    case RegNmiAck: _busy = true; Nes.ExtNmi = false; PlayCalls++; LastPlayCycle = Nes.CycleCount; break;
                    case RegPlayDone: _busy = false; break;
                }
                return;
            }
            if (_fdsAudio != null && addr >= 0x4040 && addr < 0x4098) { _fdsAudio.Write(addr, value); return; }
            if (_n163 != null && addr >= 0x4800 && addr < 0x5000) { _n163.WriteData(value); return; }
            if (_mmc5 != null)
            {
                if (addr >= 0x5000 && addr <= 0x5015) { _mmc5.Write(addr, value); return; }
                if (addr == 0x5205) { _mulA = value; return; }
                if (addr == 0x5206) { _mulB = value; return; }
                if (addr >= 0x5C00) { _exRam![addr - 0x5C00] = value; return; }
            }
            return;
        }
        if (addr < 0x8000)
        {
            if (_fdsRam != null) _fdsRam[addr - 0x6000] = value; else PrgRam[addr - 0x6000] = value;
            return;
        }
        if (_fdsRam != null && addr < 0xE000) _fdsRam[addr - 0x6000] = value;
        if (addr >= 0xFFFE && VectorRam) _irqVector[addr - 0xFFFE] = value;
        if (_vrc6 != null && addr >= 0x9000 && addr < 0xC000 && (addr & 0x0FFC) == 0)
        {
            int reg = addr & 3, group = (addr >> 12) - 9;
            if (group < 2 || reg != 3) _vrc6.Write(group, reg, value);
        }
        if (_vrc7 != null)
        {
            if (addr == 0x9010) _vrc7.WriteAddress(value);
            else if (addr == 0x9030) _vrc7.WriteData(value);
        }
        if (_n163 != null && addr >= 0xF800) { _n163.Addr = value & 0x7F; _n163.AutoInc = (value & 0x80) != 0; }
        if (_s5b != null && addr >= 0xC000)
        {
            if (addr < 0xE000) _s5b.WriteSelect(value); else _s5b.WriteData(value);
        }
    }

    public override byte ChrRead(ushort addr) => Cart.Chr[addr & 0x1FFF];
    public override void ChrWrite(ushort addr, byte value) => Cart.Chr[addr & 0x1FFF] = value;

    public override int CpuToPrgOffset(ushort addr)
    {
        if (addr < 0x8000 || _fdsRam != null) return -1;
        int b = _bank[(addr >> 12) & 7];
        return b < _bankCount ? b * 0x1000 + (addr & 0xFFF) : -1;
    }

    /// <summary>Current bank number of each 4 KB window $8000-$FFFF (tests).</summary>
    public byte[] CurrentBanks => (byte[])_bank.Clone();
}
