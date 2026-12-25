using NesCore;

namespace SnesCore;

// The SA-1's ports at 2200h-23FFh (fullsnes "SA-1 I/O Map", manual chapter 4): control, interrupts and messages both ways, the
// vectors, the H/V timer, the Super MMC and BW-RAM / I-RAM mapping and protection, and the arithmetic and bit-reader units. A
// write port is written by the side the documents name for it (the other side's write is ignored); the read ports answer
// either side (unverified: the documents name one reader for each).
public sealed partial class SnesSa1
{
    // control and interrupts
    /// <summary>CCNT (2200h): bits 0-3 the message to the SA-1, 4 NMI, 5 reset, 6 wait, 7 IRQ.</summary>
    byte _ccnt;
    /// <summary>SIE (2201h): the console's IRQ enables (bit 7 from the SA-1, bit 5 character conversion).</summary>
    byte _sie;
    /// <summary>SFR's interrupt flags (2300h bits 7 and 5), set even while masked (manual 5.3.2).</summary>
    byte _sfrFlags;
    /// <summary>SCNT (2209h): bits 0-3 the message to the console, 4 / 6 its NMI / IRQ vector from SNV / SIV, 7 IRQ.</summary>
    byte _scnt;
    /// <summary>CIE (220Ah): the SA-1's interrupt enables (bit 4 NMI, 5 DMA, 6 timer, 7 the console's IRQ).</summary>
    byte _cie;
    /// <summary>CFR's interrupt flags (2301h bits 4-7), set even while masked.</summary>
    byte _cfrFlags;
    /// <summary>The SA-1's NMI condition (flag and enable) as last seen: the NMI is an edge.</summary>
    bool _nmiLine;
    ushort _crv, _cnv, _civ, _snv, _siv;

    // the H/V timer
    byte _tmc;
    ushort _hcnt, _vcnt;
    /// <summary>The master clock at which the timer counted 0 (reset and CTR restart it).</summary>
    long _timerBase;
    /// <summary>The master clock of the next timer IRQ (long.MaxValue: none), and of the next timer or DMA event.</summary>
    long _timerAt, _eventAt;
    ushort _latchH, _latchV;

    // memory control
    /// <summary>CXB, DXB, EXB, FXB (2220h-2223h).</summary>
    readonly byte[] _mmc = new byte[4];
    byte _bmaps, _bmap, _sbwe, _cbwe, _bwpa, _siwp, _ciwp, _bbf;
    /// <summary>VDA (2259h-225Bh), the bit reader's start address.</summary>
    uint _vda;

    /// <summary>Dots of the H/V timer per line (fullsnes: 341, one more than the PPU's dots and without long dots, so 4 master
    /// clocks each and a line of 1364 like the PPU's).</summary>
    const int TimerDots = 341;

    /// <summary>The power-on and reset values (fullsnes "SA-1 I/O Map", Reset).</summary>
    void ResetPorts()
    {
        _ccnt = 0x20; _sie = 0; _sfrFlags = 0; _scnt = 0; _cie = 0; _cfrFlags = 0; _nmiLine = false;
        _tmc = 0; _timerBase = 0; _latchH = _latchV = 0;
        _mmc[0] = 0; _mmc[1] = 1; _mmc[2] = 2; _mmc[3] = 3;
        _bmaps = _bmap = _sbwe = _cbwe = 0; _bwpa = 0xFF; _siwp = _ciwp = 0; _bbf = 0;
        _math.Reset();
        _bits.Reset();
        _timerAt = long.MaxValue;
        _eventAt = long.MaxValue;
    }

    /// <summary>The interrupt lines from the flags and enables: the SA-1 CPU's IRQ is a level; its NMI is taken on the rising
    /// edge of flag-and-enable, so an NMI that was masked comes when CIE enables it (manual 5.3.2).</summary>
    void UpdateLines()
    {
        Cpu.IrqLine = (_cfrFlags & _cie & 0xE0) != 0;
        bool nmi = (_cfrFlags & _cie & 0x10) != 0;
        if (nmi && !_nmiLine) Cpu.NmiPending = true;
        _nmiLine = nmi;
    }

    void RunEvents()
    {
        if (_clock >= _timerAt)
        {
            _cfrFlags |= 0x40;
            _timerAt = NextTimer((_timerAt - _timerBase) >> 2);
        }
        if (_clock >= _dmaAt)
        {
            _cfrFlags |= 0x20;
            _dmaAt = long.MaxValue;
        }
        _eventAt = Math.Min(_timerAt, _dmaAt);
        UpdateLines();
    }

    /// <summary>Lines of the H/V timer's frame: 262 (NTSC) or 312 (PAL), as the console runs.</summary>
    int TimerLines => _snes.Pal ? 312 : 262;

    /// <summary>The timer's count in dots now.</summary>
    long TimerDot => (_clock - _timerBase) >> 2;

    /// <summary>The master clock of the first timer match after dot <paramref name="dot"/>, or long.MaxValue. HV mode: H counts
    /// 0-340, V 0-261 / 311; HEN alone matches H on every line, VEN alone V at H = 0 (unverified), both H and V. Linear mode: an
    /// 18-bit count, H the low 9 bits, V the high 9 (manual 4.1.14-15).</summary>
    long NextTimer(long dot)
    {
        bool h = (_tmc & 1) != 0, v = (_tmc & 2) != 0;
        if (!h && !v) return long.MaxValue;
        long residue, period;
        if ((_tmc & 0x80) == 0)
        {
            int lines = TimerLines;
            if ((h && _hcnt >= TimerDots) || (v && _vcnt >= lines)) return long.MaxValue;
            if (h && !v) { residue = _hcnt; period = TimerDots; }
            else { residue = (long)_vcnt * TimerDots + (h ? _hcnt : 0); period = (long)TimerDots * lines; }
        }
        else if (h && !v) { residue = _hcnt; period = 512; }
        else { residue = (long)_vcnt << 9 | (h ? _hcnt : 0u); period = 1 << 18; }
        long next = dot + 1 + ((residue - (dot + 1)) % period + period) % period;
        return _timerBase + next * 4;
    }

    void ScheduleTimer()
    {
        _timerAt = NextTimer(TimerDot);
        _eventAt = Math.Min(_timerAt, _dmaAt);
    }

    /// <summary>A read of 2300h-230Eh (either side); the write-only ports read as open bus.</summary>
    byte ReadPort(int a, byte openBus)
    {
        switch (a)
        {
            case 0x2300: return (byte)((_sfrFlags & 0xA0) | (_scnt & 0x5F));
            case 0x2301: return (byte)((_cfrFlags & 0xF0) | (_ccnt & 0x0F));
            case 0x2302:
            {
                // reading the H count latches the rest of the counter (fullsnes)
                long dot = TimerDot;
                if ((_tmc & 0x80) == 0)
                {
                    _latchH = (ushort)(dot % TimerDots);
                    _latchV = (ushort)(dot / TimerDots % TimerLines);
                }
                else
                {
                    _latchH = (ushort)(dot & 0x1FF);
                    _latchV = (ushort)(dot >> 9 & 0x1FF);
                }
                return (byte)_latchH;
            }
            case 0x2303: return (byte)(_latchH >> 8);
            case 0x2304: return (byte)_latchV;
            case 0x2305: return (byte)(_latchV >> 8);
            case >= 0x2306 and <= 0x230A: return _math.ReadResult(a - 0x2306);
            case 0x230B: return _math.ReadOverflow();
            case 0x230C: return (byte)_bits.Window(_cart.Rom);
            case 0x230D:
            {
                byte v = (byte)(_bits.Window(_cart.Rom) >> 8);
                // auto-increment moves on after the read of the data (fullsnes; taken as the high byte, the second of a 16-bit read)
                if (_bits.AutoIncrement) _bits.Advance();
                return v;
            }
            default: return openBus; // 230Eh VC: the version code's value is not known (fullsnes)
        }
    }

    /// <summary>Diagnostics: the ports' values as one line.</summary>
    public string Describe() => string.Create(System.Globalization.CultureInfo.InvariantCulture,
        $"CCNT {_ccnt:X2} SIE {_sie:X2} SFR {_sfrFlags:X2} SCNT {_scnt:X2} CIE {_cie:X2} CFR {_cfrFlags:X2} CRV {_crv:X4} CNV {_cnv:X4} CIV {_civ:X4} " +
        $"TMC {_tmc:X2} H {_hcnt:X3} V {_vcnt:X3} MMC {_mmc[0]:X2} {_mmc[1]:X2} {_mmc[2]:X2} {_mmc[3]:X2} BMAPS {_bmaps:X2} BMAP {_bmap:X2} " +
        $"SBWE {_sbwe:X2} CBWE {_cbwe:X2} BWPA {_bwpa:X2} SIWP {_siwp:X2} CIWP {_ciwp:X2} BBF {_bbf:X2} DCNT {_dcnt:X2} CDMA {_cdma:X2}");

    /// <summary>Diagnostics: called for every port write (port, value, true when the SA-1 CPU wrote it) when set.</summary>
    [NonState] public Action<int, byte, bool>? PortLog;

    /// <summary>A console write to 2200h-23FFh.</summary>
    void WriteSnesPort(int a, byte v)
    {
        PortLog?.Invoke(a, v, false);
        switch (a)
        {
            case 0x2200: WriteCcnt(v); break;
            case 0x2201: _sie = (byte)(v & 0xA0); break;
            case 0x2202: _sfrFlags &= (byte)~(v & 0xA0); break;
            case 0x2203: _crv = (ushort)((_crv & 0xFF00) | v); break;
            case 0x2204: _crv = (ushort)((_crv & 0x00FF) | v << 8); break;
            case 0x2205: _cnv = (ushort)((_cnv & 0xFF00) | v); break;
            case 0x2206: _cnv = (ushort)((_cnv & 0x00FF) | v << 8); break;
            case 0x2207: _civ = (ushort)((_civ & 0xFF00) | v); break;
            case 0x2208: _civ = (ushort)((_civ & 0x00FF) | v << 8); break;
            case >= 0x2220 and <= 0x2223: _mmc[a - 0x2220] = v; break;
            case 0x2224: _bmaps = v; break;
            case 0x2226: _sbwe = v; break;
            case 0x2228: _bwpa = v; break;
            case 0x2229: _siwp = v; break;
            case >= 0x2231 and <= 0x2237: WriteDmaPort(a, v); break; // SnesSa1.Dma.cs: written by both sides
        }
    }

    /// <summary>CCNT: the message, an NMI or IRQ to the SA-1 (bits 4 and 7 set their flags), and the reset and wait lines. Clearing
    /// the reset bit starts the SA-1 CPU at CRV (manual 5.2.1); setting it stops the CPU.</summary>
    void WriteCcnt(byte v)
    {
        bool wasReset = (_ccnt & 0x20) != 0;
        _ccnt = v;
        if ((v & 0x80) != 0) _cfrFlags |= 0x80;
        if ((v & 0x10) != 0) _cfrFlags |= 0x10;
        UpdateLines();
        if (wasReset && (v & 0x20) == 0)
        {
            Cpu.Reset();
            UpdateLines();
        }
    }

    /// <summary>An SA-1 CPU write to 2200h-23FFh.</summary>
    void WriteSa1Port(int a, byte v)
    {
        PortLog?.Invoke(a, v, true);
        switch (a)
        {
            case 0x2209:
                _scnt = v;
                if ((v & 0x80) != 0) _sfrFlags |= 0x80;
                break;
            case 0x220A: _cie = (byte)(v & 0xF0); UpdateLines(); break;
            case 0x220B: _cfrFlags &= (byte)~(v & 0xF0); UpdateLines(); break;
            case 0x220C: _snv = (ushort)((_snv & 0xFF00) | v); break;
            case 0x220D: _snv = (ushort)((_snv & 0x00FF) | v << 8); break;
            case 0x220E: _siv = (ushort)((_siv & 0xFF00) | v); break;
            case 0x220F: _siv = (ushort)((_siv & 0x00FF) | v << 8); break;
            case 0x2210: _tmc = v; ScheduleTimer(); break;
            case 0x2211: _timerBase = _clock; ScheduleTimer(); break;
            case 0x2212: _hcnt = (ushort)((_hcnt & 0x100) | v); ScheduleTimer(); break;
            case 0x2213: _hcnt = (ushort)((_hcnt & 0xFF) | (v & 1) << 8); ScheduleTimer(); break;
            case 0x2214: _vcnt = (ushort)((_vcnt & 0x100) | v); ScheduleTimer(); break;
            case 0x2215: _vcnt = (ushort)((_vcnt & 0xFF) | (v & 1) << 8); ScheduleTimer(); break;
            case 0x2225: _bmap = v; break;
            case 0x2227: _cbwe = v; break;
            case 0x222A: _ciwp = v; break;
            case >= 0x2230 and <= 0x2239: WriteDmaPort(a, v); break; // SnesSa1.Dma.cs
            case 0x223F: _bbf = v; break;
            case >= 0x2240 and <= 0x224F: WriteBrf(a - 0x2240, v); break;
            case 0x2250: _math.WriteControl(v); break;
            case 0x2251: _math.WriteA(0, v); break;
            case 0x2252: _math.WriteA(1, v); break;
            case 0x2253: _math.WriteB(0, v); break;
            case 0x2254: _math.WriteB(1, v); break;
            case 0x2258:
                _bits.WriteControl(v);
                // fixed mode: the program's write of the length is the shift (manual 8.2); auto-increment shifts after reads
                if (!_bits.AutoIncrement) _bits.Advance();
                break;
            case 0x2259: _vda = (_vda & 0xFFFF00) | v; break;
            case 0x225A: _vda = (_vda & 0xFF00FF) | (uint)v << 8; break;
            case 0x225B:
                _vda = (_vda & 0x00FFFF) | (uint)v << 16;
                _bits.Kick(BitReaderStart(_vda));
                break;
        }
    }

    /// <summary>The bit reader's start, folded into the ROM, then read on linearly. What games show: the start must land inside the
    /// ROM (Jumpin' Derby, 2 MiB, writes VDA D73F7Ch and D73A3Ch with DXB = 81h; read as an unfolded offset it was past the end and
    /// read zeros). How VDA maps is an untested choice (unverified): it is taken as a CPU address through the Super MMC, like the
    /// DMA's SDA; fullsnes guesses a plain ROM offset ("probably originated at 000000h"). For that game both give ROM 173F7Ch, and
    /// the only other game of the set that writes VDA (Mini Yonku Shining Scorpion, 00:0000) reads offset 0 under either.</summary>
    uint BitReaderStart(uint vda)
    {
        uint bank = vda >> 16 & 0xFF;
        int a = (int)(vda & 0xFFFF);
        return (uint)_cart.RomOffset((bank & 0xC0) == 0xC0 ? HiRomOffset(bank, a) : LoRomOffset(bank, a));
    }
}
