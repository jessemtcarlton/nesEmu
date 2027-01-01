using NesCore;

namespace Sh2Core;

// The SH7604's on-chip modules at FFFFFE00h-FFFFFFFFh, as the hardware manual's register descriptions give them:
//   SCI   FE00-FE05  SMR BRR SCR TDR SSR RDR (8 bits): asynchronous transmit / receive, joined to the other CPU's (SciPeer)
//   FRT   FE10-FE19  TIER FTCSR FRC OCRA/B TCR TOCR ICR (8 bits, the 16-bit ones through the TEMP latch)
//   INTC  FE60-FE69  IPRB VCRA VCRB VCRC VCRD (16 bits), FEE0 ICR, FEE2 IPRA, FEE4 VCRWDT
//   DMAC  FE71/FE72  DRCR0/1 (8 bits); FF80-FFB3 SAR DAR TCR CHCR (32 bits) per channel, VCRDMA0/1, DMAOR
//   WDT   FE80-FE83  WTCSR / WTCNT (written as words keyed A5h / 5Ah), RSTCSR
//   SBYCR FE91, CCR FE92 (8 bits)
//   DIVU  FF00-FF1F  DVSR DVDNT DVCR VCRDIV DVDNTH DVDNTL (32 bits, mirrored at FF20-FF3F)
//   UBC   FF40-FF7F  (kept, no break function)
//   BSC   FFE0-FFFF  BCR1 BCR2 WCR MCR RTCSR RTCNT RTCOR (32-bit writes keyed A55Ah in the upper half)
// The timers are brought up to date when read and at their next event (RunOnchip), so their interrupts come on time.
public sealed partial class Sh2
{
    /// <summary>Raw storage for registers with no side effects (indexed by address - FFFFFE00h).</summary>
    readonly byte[] _io = new byte[0x200];
    byte _ccr;

    // interrupt controller
    ushort _ipra, _iprb, _vcra, _vcrb, _vcrc, _vcrd, _vcrwdt, _icr;
    /// <summary>The highest on-chip interrupt request and its vector (0 = none); derived from the modules' flags.</summary>
    [NonState] int _onchipLevel, _onchipVector;
    /// <summary>The cycle at which a timer next needs attention.</summary>
    [NonState] long _nextEvent;

    // division unit
    uint _dvsr, _dvcr, _vcrdiv, _dvdnth, _dvdntl;
    long _divReady;

    // DMA controller
    readonly uint[] _sar = new uint[2], _dar = new uint[2], _tcr = new uint[2], _chcr = new uint[2], _vcrdma = new uint[2];
    readonly byte[] _drcr = new byte[2];
    uint _dmaor;

    // free-running timer
    byte _tier, _ftcsr, _frtTcr, _tocr, _frtTemp;
    ushort _frc, _ocra, _ocrb, _icrFrt;
    long _frtAt;

    // watchdog timer
    byte _wtcsr, _wtcnt, _rstcsr;
    long _wdtAt;

    // serial port
    byte _smr, _brr, _scr, _tdr, _ssr, _rdr;
    /// <summary>The other CPU's serial port (the 32X joins the master's and the slave's).</summary>
    [NonState] public Sh2? SciPeer;

    void InitOnchip() => ResetOnchip();

    void ResetOnchip()
    {
        Array.Clear(_io);
        _ccr = 0;
        _ipra = _iprb = _vcra = _vcrb = _vcrc = _vcrd = _vcrwdt = _icr = 0;
        _dvsr = _dvcr = _vcrdiv = _dvdnth = _dvdntl = 0;
        _divReady = 0;
        Array.Clear(_sar); Array.Clear(_dar); Array.Clear(_tcr); Array.Clear(_chcr); Array.Clear(_vcrdma); Array.Clear(_drcr);
        _dmaor = 0;
        _tier = 1; _ftcsr = 0; _frtTcr = 0; _tocr = 0xE0; _frtTemp = 0;
        _frc = 0; _ocra = _ocrb = 0xFFFF; _icrFrt = 0;
        _frtAt = Cycles;
        _wtcsr = 0x18; _wtcnt = 0; _rstcsr = 0x1F;
        _wdtAt = Cycles;
        _smr = 0; _brr = 0xFF; _scr = 0; _tdr = 0xFF; _ssr = 0x84; _rdr = 0;
        Array.Clear(_dataArray);
        Array.Clear(_addressArray);
        _nextEvent = Cycles;
        UpdateOnchipIrq();
    }

    bool OnchipConsistent() => _io.Length == 0x200 && _sar.Length == 2 && _dar.Length == 2 && _tcr.Length == 2 && _chcr.Length == 2
        && _vcrdma.Length == 2 && _drcr.Length == 2;

    /// <summary>The cache is on (CCR.CE): cached-space accesses cost no wait states.</summary>
    public bool CacheOn => (_ccr & 1) != 0;

    // ---------------------------------------------------------------- timers

    static readonly int[] FrtDivs = [8, 32, 128, 0];
    static readonly int[] WdtDivs = [2, 64, 128, 256, 512, 1024, 4096, 8192];

    /// <summary>Brings the timers up to <see cref="Cycles"/> and schedules the next event.</summary>
    void RunOnchip()
    {
        FrtAdvance();
        WdtAdvance();
        _nextEvent = Math.Min(FrtNext(), WdtNext());
        UpdateOnchipIrq();
    }

    void FrtAdvance()
    {
        int div = FrtDivs[_frtTcr & 3];
        if (div == 0) { _frtAt = Cycles; return; }
        long ticks = (Cycles - _frtAt) / div;
        if (ticks <= 0) return;
        _frtAt += ticks * div;
        while (ticks > 0)
        {
            int frc = _frc;
            long dA = (_ocra - frc) & 0xFFFF; if (dA == 0) dA = 0x10000;
            long dB = (_ocrb - frc) & 0xFFFF; if (dB == 0) dB = 0x10000;
            long dO = 0x10000 - frc;
            long d = Math.Min(Math.Min(dA, dB), Math.Min(dO, ticks));
            ticks -= d;
            frc = (int)((frc + d) & 0xFFFF);
            if (d == dO) _ftcsr |= 0x02;               // OVF
            if (d == dB) _ftcsr |= 0x04;               // OCFB
            if (d == dA)
            {
                _ftcsr |= 0x08;                         // OCFA
                if ((_ftcsr & 1) != 0) frc = 0;         // CCLRA: cleared on compare match A
            }
            _frc = (ushort)frc;
        }
    }

    /// <summary>An edge on the FTI pin: FRC is copied into the input capture register and ICF set (its interrupt, ICI, if
    /// TIER's ICIE allows). The Saturn wires each CPU's FTI to a write the other CPU makes (the master's "MINIT", the slave's
    /// "SINIT"), which is how the two signal each other.</summary>
    public void FrtInputCapture()
    {
        FrtAdvance();
        _icrFrt = _frc;
        _ftcsr |= 0x80;
        _nextEvent = Cycles;
        UpdateOnchipIrq();
    }

    long FrtNext()
    {
        int div = FrtDivs[_frtTcr & 3];
        if (div == 0) return long.MaxValue;
        int frc = _frc;
        long dA = (_ocra - frc) & 0xFFFF; if (dA == 0) dA = 0x10000;
        long dB = (_ocrb - frc) & 0xFFFF; if (dB == 0) dB = 0x10000;
        long dO = 0x10000 - frc;
        return _frtAt + Math.Min(dA, Math.Min(dB, dO)) * div;
    }

    void WdtAdvance()
    {
        if ((_wtcsr & 0x20) == 0) { _wdtAt = Cycles; return; } // TME off
        int div = WdtDivs[_wtcsr & 7];
        long ticks = (Cycles - _wdtAt) / div;
        if (ticks <= 0) return;
        _wdtAt += ticks * div;
        long v = _wtcnt + ticks;
        if (v > 0xFF)
        {
            if ((_wtcsr & 0x40) == 0) _wtcsr |= 0x80;   // interval timer: OVF, the ITI interrupt
            else _rstcsr |= 0x80;                       // watchdog: WOVF (no reset: the 32X's games must not use it)
        }
        _wtcnt = (byte)v;
    }

    long WdtNext()
    {
        if ((_wtcsr & 0x20) == 0) return long.MaxValue;
        return _wdtAt + (0x100 - _wtcnt) * (long)WdtDivs[_wtcsr & 7];
    }

    /// <summary>Recomputes the highest pending on-chip interrupt (priority from IPRA / IPRB, vectors from the vector
    /// registers; equal levels in the manual's order: DIVU, DMAC 0, DMAC 1, WDT, SCI, FRT).</summary>
    void UpdateOnchipIrq()
    {
        int level = 0, vector = 0;
        void Offer(int l, int v)
        {
            if (l > level) { level = l; vector = v; }
        }
        if ((_dvcr & 3) == 3) Offer(_ipra >> 12 & 15, (int)(_vcrdiv & 0x7F));
        for (int c = 0; c < 2; c++)
            if ((_chcr[c] & 6) == 6) Offer(_ipra >> 8 & 15, (int)(_vcrdma[c] & 0x7F));
        if ((_wtcsr & 0xC0) == 0x80) Offer(_ipra >> 4 & 15, _vcrwdt >> 8 & 0x7F);
        int sci = _iprb >> 12 & 15;
        if ((_scr & 0x40) != 0 && (_ssr & 0x38) != 0) Offer(sci, _vcra >> 8 & 0x7F);
        if ((_scr & 0x40) != 0 && (_ssr & 0x40) != 0) Offer(sci, _vcra & 0x7F);
        if ((_scr & 0x80) != 0 && (_ssr & 0x80) != 0) Offer(sci, _vcrb >> 8 & 0x7F);
        if ((_scr & 0x04) != 0 && (_ssr & 0x04) != 0) Offer(sci, _vcrb & 0x7F);
        int frt = _iprb >> 8 & 15;
        if ((_tier & 0x80) != 0 && (_ftcsr & 0x80) != 0) Offer(frt, _vcrc >> 8 & 0x7F);
        if (((_tier & 0x08) != 0 && (_ftcsr & 0x08) != 0) || ((_tier & 0x04) != 0 && (_ftcsr & 0x04) != 0)) Offer(frt, _vcrc & 0x7F);
        if ((_tier & 0x02) != 0 && (_ftcsr & 0x02) != 0) Offer(frt, _vcrd >> 8 & 0x7F);
        _onchipLevel = level;
        _onchipVector = vector;
    }

    // ---------------------------------------------------------------- register access

    byte OnchipRead8(uint a)
    {
        int o = (int)(a - 0xFFFFFE00);
        if (o >= 0x100) { uint w = OnchipRead32(a & ~3u); return (byte)(w >> (int)((3 - (a & 3)) * 8)); }
        if (o is >= 0x60 and < 0x70 || o is >= 0xE0 and < 0xE6) { ushort w = OnchipRead16(a & ~1u); return (a & 1) == 0 ? (byte)(w >> 8) : (byte)w; }
        switch (o)
        {
            case 0x00: return _smr;
            case 0x01: return _brr;
            case 0x02: return _scr;
            case 0x03: return _tdr;
            case 0x04: return _ssr;
            case 0x05: return _rdr;
            case 0x10: return _tier;
            case 0x11: FrtAdvance(); return _ftcsr;
            case 0x12: FrtAdvance(); _frtTemp = (byte)_frc; return (byte)(_frc >> 8);
            case 0x13: return _frtTemp;
            case 0x14: return (byte)(((_tocr & 0x10) != 0 ? _ocrb : _ocra) >> 8);
            case 0x15: return (byte)((_tocr & 0x10) != 0 ? _ocrb : _ocra);
            case 0x16: return _frtTcr;
            case 0x17: return _tocr;
            case 0x18: _frtTemp = (byte)_icrFrt; return (byte)(_icrFrt >> 8);
            case 0x19: return _frtTemp;
            case 0x71: return _drcr[0];
            case 0x72: return _drcr[1];
            case 0x80: WdtAdvance(); return _wtcsr;
            case 0x81: WdtAdvance(); return _wtcnt;
            case 0x83: return _rstcsr;
            case 0x92: return _ccr;
            default: return _io[o];
        }
    }

    ushort OnchipRead16(uint a)
    {
        int o = (int)(a - 0xFFFFFE00);
        if (o >= 0x100) { uint w = OnchipRead32(a & ~3u); return (a & 2) == 0 ? (ushort)(w >> 16) : (ushort)w; }
        switch (o)
        {
            case 0x60: return _iprb;
            case 0x62: return _vcra;
            case 0x64: return _vcrb;
            case 0x66: return _vcrc;
            case 0x68: return _vcrd;
            // NMIL (bit 15) shows the NMI pin's level: high, as an NMI here is a pulse already over (SH7604 manual, ICR);
            // the Saturn BIOS's clock change waits for it after the SMPC's NMI
            case 0xE0: return (ushort)(_icr | 0x8000);
            case 0xE2: return _ipra;
            case 0xE4: return _vcrwdt;
            // OnchipRead8 sends 0x60-0x6F and 0xE0-0xE5 here as words, so the unlisted ones (0x6A-0x6F) read the plain
            // register file rather than going back to OnchipRead8, which would call this again without end.
            default:
                return o is >= 0x60 and < 0x70 || o is >= 0xE0 and < 0xE6
                    ? (ushort)(_io[o] << 8 | _io[o + 1])
                    : (ushort)(OnchipRead8(a) << 8 | OnchipRead8(a + 1));
        }
    }

    uint OnchipRead32(uint a)
    {
        int o = (int)(a - 0xFFFFFE00) & ~3;
        if (o < 0x100) return (uint)(OnchipRead16(a) << 16 | OnchipRead16(a + 2));
        if (o is >= 0x100 and < 0x140)
        {
            // a result read waits for the division to finish (39 states)
            if (Cycles < _divReady) Cycles = _divReady;
            return (o & 0x1F) switch
            {
                0x00 => _dvsr,
                0x04 => _dvdntl,
                0x08 => _dvcr,
                0x0C => _vcrdiv,
                0x10 => _dvdnth,
                0x14 => _dvdntl,
                0x18 => _dvdnth,
                _ => _dvdntl,
            };
        }
        switch (o)
        {
            case 0x180: return _sar[0];
            case 0x184: return _dar[0];
            case 0x188: return _tcr[0] & 0xFFFFFF;
            case 0x18C: return _chcr[0];
            case 0x190: return _sar[1];
            case 0x194: return _dar[1];
            case 0x198: return _tcr[1] & 0xFFFFFF;
            case 0x19C: return _chcr[1];
            case 0x1A0: return _vcrdma[0];
            case 0x1A8: return _vcrdma[1];
            case 0x1B0: return _dmaor;
            // BCR1's MASTER bit (15) reads the MD5 pin: 1 on a chip wired as the slave (SH7604 manual, BCR1); the Saturn
            // BIOS's reset code tells the two SH-2s apart by it
            case 0x1E0: return (uint)(_io[o] << 24 | _io[o + 1] << 16 | _io[o + 2] << 8 | _io[o + 3]) & 0x7FFF | (SlaveMode ? 0x8000u : 0);
            default: return (uint)(_io[o] << 24 | _io[o + 1] << 16 | _io[o + 2] << 8 | _io[o + 3]);
        }
    }

    void OnchipWrite8(uint a, byte v)
    {
        int o = (int)(a - 0xFFFFFE00);
        if (o >= 0x100)
        {
            uint w = OnchipRead32Raw(a & ~3u);
            int sh = (int)((3 - (a & 3)) * 8);
            OnchipWrite32(a & ~3u, (w & ~(0xFFu << sh)) | (uint)v << sh);
            return;
        }
        if (o is >= 0x60 and < 0x70 || o is >= 0xE0 and < 0xE6)
        {
            ushort w = OnchipRead16(a & ~1u);
            OnchipWrite16(a & ~1u, (a & 1) == 0 ? (ushort)(w & 0xFF | v << 8) : (ushort)(w & 0xFF00 | v));
            return;
        }
        switch (o)
        {
            case 0x00: _smr = v; return;
            case 0x01: _brr = v; return;
            case 0x02: _scr = v; break;
            case 0x03: _tdr = v; return;
            case 0x04: SciWriteStatus(v); break;
            case 0x05: return;
            case 0x10: _tier = (byte)(v | 1); break;
            case 0x11: FrtAdvance(); _ftcsr = (byte)((_ftcsr & v & 0x8E) | (v & 1)); break; // flags clear by writing 0 after reading 1
            case 0x12: _frtTemp = v; return;
            case 0x13: FrtAdvance(); _frc = (ushort)(_frtTemp << 8 | v); break;
            case 0x14: _frtTemp = v; return;
            case 0x15:
                FrtAdvance();
                if ((_tocr & 0x10) != 0) _ocrb = (ushort)(_frtTemp << 8 | v); else _ocra = (ushort)(_frtTemp << 8 | v);
                break;
            case 0x16: FrtAdvance(); _frtTcr = v; _frtAt = Cycles; break;
            case 0x17: _tocr = (byte)(v | 0xE0); return;
            case 0x71: _drcr[0] = (byte)(v & 3); return;
            case 0x72: _drcr[1] = (byte)(v & 3); return;
            case 0x92:
                _ccr = (byte)(v & 0xEF);
                if ((v & 0x10) != 0) Array.Clear(_addressArray); // CP: purge every line
                return;
            default: _io[o] = v; return;
        }
        _nextEvent = Cycles;
        UpdateOnchipIrq();
    }

    void OnchipWrite16(uint a, ushort v)
    {
        int o = (int)(a - 0xFFFFFE00);
        if (o >= 0x100)
        {
            uint w = OnchipRead32Raw(a & ~3u);
            OnchipWrite32(a & ~3u, (a & 2) == 0 ? (w & 0xFFFF) | (uint)v << 16 : (w & 0xFFFF0000) | v);
            return;
        }
        switch (o)
        {
            case 0x60: _iprb = (ushort)(v & 0xFF00); break;
            case 0x62: _vcra = (ushort)(v & 0x7F7F); break;
            case 0x64: _vcrb = (ushort)(v & 0x7F7F); break;
            case 0x66: _vcrc = (ushort)(v & 0x7F7F); break;
            case 0x68: _vcrd = (ushort)(v & 0x7F00); break;
            case 0xE0: _icr = (ushort)(v & 0x0101); break;
            case 0xE2: _ipra = (ushort)(v & 0xFFF0); break;
            case 0xE4: _vcrwdt = (ushort)(v & 0x7F7F); break;
            case 0x80:
                // WTCSR with key A5h, WTCNT with key 5Ah
                WdtAdvance();
                if (v >> 8 == 0xA5) { _wtcsr = (byte)((_wtcsr & (v | 0x7F) & 0x80) | (v & 0x67) | 0x18); _wdtAt = Cycles; }
                else if (v >> 8 == 0x5A) { _wtcnt = (byte)v; _wdtAt = Cycles; }
                break;
            case 0x82:
                if (v >> 8 == 0xA5) _rstcsr = (byte)((_rstcsr & 0x7F) | 0x1F);
                else if (v >> 8 == 0x5A) _rstcsr = (byte)((_rstcsr & 0x80) | (v & 0x60) | 0x1F);
                return;
            default:
                OnchipWrite8(a, (byte)(v >> 8));
                OnchipWrite8(a + 1, (byte)v);
                return;
        }
        _nextEvent = Cycles;
        UpdateOnchipIrq();
    }

    uint OnchipRead32Raw(uint a)
    {
        long c = Cycles;
        uint v = OnchipRead32(a);
        Cycles = c;
        return v;
    }

    void OnchipWrite32(uint a, uint v)
    {
        int o = (int)(a - 0xFFFFFE00) & ~3;
        if (o < 0x100)
        {
            OnchipWrite16(a, (ushort)(v >> 16));
            OnchipWrite16(a + 2, (ushort)v);
            return;
        }
        if (o is >= 0x100 and < 0x140) { DivuWrite(o & 0x1F, v); return; }
        if (o >= 0x1E0)
        {
            // the bus state controller's registers take writes keyed A55Ah in the upper half (the boot program's settings)
            if (v >> 16 != 0xA55A) return;
            _io[o + 2] = (byte)(v >> 8); _io[o + 3] = (byte)v;
            return;
        }
        switch (o)
        {
            case 0x180: _sar[0] = v; return;
            case 0x184: _dar[0] = v; return;
            case 0x188: _tcr[0] = v & 0xFFFFFF; return;
            case 0x18C: WriteChcr(0, v); return;
            case 0x190: _sar[1] = v; return;
            case 0x194: _dar[1] = v; return;
            case 0x198: _tcr[1] = v & 0xFFFFFF; return;
            case 0x19C: WriteChcr(1, v); return;
            case 0x1A0: _vcrdma[0] = v & 0xFF; return;
            case 0x1A8: _vcrdma[1] = v & 0xFF; return;
            case 0x1B0:
                // NMIF and AE clear by writing 0 after reading 1
                _dmaor = (v & 0x9) | (_dmaor & v & 0x6);
                StartAutoDma(0);
                StartAutoDma(1);
                return;
            default:
                _io[o] = (byte)(v >> 24); _io[o + 1] = (byte)(v >> 16); _io[o + 2] = (byte)(v >> 8); _io[o + 3] = (byte)v;
                return;
        }
    }

    // ---------------------------------------------------------------- division unit

    void DivuWrite(int reg, uint v)
    {
        switch (reg)
        {
            case 0x00: _dvsr = v; return;
            case 0x04:
                {
                    // 32 / 32 signed: quotient in DVDNT / DVDNTL, remainder in DVDNTH
                    int n = (int)v, d = (int)_dvsr;
                    if (d == 0 || (n == int.MinValue && d == -1)) Overflow(n < 0 != d < 0, n);
                    else { _dvdntl = (uint)(n / d); _dvdnth = (uint)(n % d); }
                    _divReady = Cycles + 39;
                    break;
                }
            case 0x08: _dvcr = v & 3; break;
            case 0x0C: _vcrdiv = v & 0xFFFF; return;
            case 0x10: _dvdnth = v; return;
            case 0x14:
                {
                    // 64 / 32 signed (DVDNTH:DVDNTL): quotient in DVDNTL, remainder in DVDNTH
                    long n = (long)((ulong)_dvdnth << 32 | v);
                    int d = (int)_dvsr;
                    if (d == 0) Overflow(n < 0, (int)_dvdnth);
                    else
                    {
                        long q = n / d;
                        if (q is > int.MaxValue or < int.MinValue) Overflow(n < 0 != d < 0, (int)(n % d));
                        else { _dvdntl = (uint)q; _dvdnth = (uint)(n % d); }
                    }
                    _divReady = Cycles + 39;
                    break;
                }
            default: return;
        }
        UpdateOnchipIrq();
    }

    /// <summary>A quotient that does not fit, or a division by zero: OVF set, the quotient saturated to the sign the result
    /// would have had.</summary>
    void Overflow(bool negative, int remainder)
    {
        _dvcr |= 1;
        _dvdntl = negative ? 0x80000000 : 0x7FFFFFFF;
        _dvdnth = (uint)remainder;
    }

    // ---------------------------------------------------------------- DMA controller

    void WriteChcr(int c, uint v)
    {
        // TE clears by writing 0 after reading 1
        _chcr[c] = (v & 0xFFFD) | (_chcr[c] & v & 2);
        UpdateOnchipIrq();
        StartAutoDma(c);
    }

    bool DmaActive(int c) => (_dmaor & 7) == 1 && (_chcr[c] & 3) == 1;

    /// <summary>An auto-request transfer runs to the end as soon as it is enabled (the CPU is not held: the 32X's games wait on
    /// TE or the end interrupt).</summary>
    void StartAutoDma(int c)
    {
        if (!DmaActive(c) || (_chcr[c] & 0x200) == 0) return;
        long units = _tcr[c] == 0 ? 0x1000000 : _tcr[c];
        DmaTransfer(c, units);
    }

    /// <summary>The 32X's request lines: <paramref name="units"/> transfers on channel <paramref name="channel"/> when it is
    /// enabled for an external request (DREQ0: the 68000's FIFO, DREQ1: the PWM timer). Returns the units moved.</summary>
    public int Dreq(int channel, int units)
    {
        if (!DmaActive(channel) || (_chcr[channel] & 0x200) != 0 || _drcr[channel] != 0) return 0;
        return (int)DmaTransfer(channel, units);
    }

    /// <summary>Bytes a transfer unit of DMA channel <paramref name="channel"/> moves (CHCR's TS: 1, 2, 4 or 16).</summary>
    public int DmaUnitBytes(int channel) => ((_chcr[channel] >> 10) & 3) switch { 0 => 1, 1 => 2, 2 => 4, _ => 16 };

    /// <summary>The DMA channel <paramref name="channel"/> waits for an external request (the system polls this before feeding it).</summary>
    public bool DreqArmed(int channel) => DmaActive(channel) && (_chcr[channel] & 0x200) == 0 && _drcr[channel] == 0;

    long DmaTransfer(int c, long units)
    {
        uint chcr = _chcr[c];
        int ts = (int)(chcr >> 10) & 3;
        int size = ts switch { 0 => 1, 1 => 2, 2 => 4, _ => 16 };
        int sm = (int)(chcr >> 12) & 3, dm = (int)(chcr >> 14) & 3;
        int sstep = sm == 1 ? size : sm == 2 ? -size : 0, dstep = dm == 1 ? size : dm == 2 ? -size : 0;
        uint count = _tcr[c] == 0 ? 0x1000000u : _tcr[c];
        long done = 0;
        bool strict = StrictAlignment;
        StrictAlignment = false;
        try
        {
            while (done < units && count > 0)
            {
                uint s = _sar[c], d = _dar[c];
                switch (ts)
                {
                    case 0: Wr8(d, Rd8(s)); break;
                    case 1: Wr16(d & ~1u, Rd16(s & ~1u)); break;
                    case 2: Wr32(d & ~3u, Rd32(s & ~3u)); break;
                    default:
                        // 16 bytes as four longs; the source side of a fixed address (the FIFO) is read four times
                        for (int k = 0; k < 4; k++)
                            Wr32((d & ~3u) + (uint)(dm == 0 ? 0 : k * 4), Rd32((s & ~3u) + (uint)(sm == 0 ? 0 : k * 4)));
                        break;
                }
                _sar[c] = (uint)(s + sstep);
                _dar[c] = (uint)(d + dstep);
                // a 16-byte unit counts as four
                count = ts == 3 ? (count > 4 ? count - 4 : 0) : count - 1;
                done++;
                Cycles += size >= 16 ? 4 : 1;
            }
        }
        finally { StrictAlignment = strict; }
        _tcr[c] = count & 0xFFFFFF;
        if (count == 0)
        {
            _chcr[c] |= 2; // TE
            UpdateOnchipIrq();
            DmaEnded?.Invoke(c);
        }
        return done;
    }

    /// <summary>Called when a DMA channel's transfer count reaches zero (diagnostics).</summary>
    [NonState] public Action<int>? DmaEnded;

    // ---------------------------------------------------------------- serial port

    /// <summary>SSR: the error and receive flags clear by writing 0 after reading 1; clearing TDRE with the transmitter on sends
    /// TDR to the other CPU at once (the 32X joins the two ports; the time a byte takes on the line is not modelled).</summary>
    void SciWriteStatus(byte v)
    {
        byte keep = (byte)(_ssr & (v | 0x07));
        bool send = (_ssr & 0x80) != 0 && (v & 0x80) == 0 && (_scr & 0x20) != 0;
        _ssr = (byte)((keep & 0xF8) | (_ssr & 0x06) | (v & 0x01));
        if (send)
        {
            _ssr &= 0x7B; // TDRE, TEND off while the byte goes out
            SciPeer?.SciReceive(_tdr);
            _ssr |= 0x84; // sent: TDRE and TEND
        }
    }

    void SciReceive(byte b)
    {
        if ((_scr & 0x10) == 0) return; // receiver off
        if ((_ssr & 0x40) != 0) _ssr |= 0x20; // overrun
        else { _rdr = b; _ssr |= 0x40; }
        UpdateOnchipIrq();
    }
}
