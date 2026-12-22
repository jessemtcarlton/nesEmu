namespace CommodoreCore;

/// <summary>
/// The MOS 6526 Complex Interface Adapter (the C64 has two), from the MOS 6526 data sheet: two 8-bit ports with data direction
/// registers, timers A and B (one shot or continuous, Φ2 or CNT counting, timer B also counting timer A's underflows, PB6 / PB7
/// outputs), the time-of-day clock (BCD tenths, seconds, minutes, hours with AM/PM, alarm, the read latch and write stop), the
/// serial data register and the interrupt control register with the FLAG input.
/// <para>The machine calls <see cref="Tick"/> once per Φ2 cycle and <see cref="TodPulse"/> at the mains rate (50 or 60 Hz, as
/// the power line feeds the TOD pin); a timer underflow raises /IRQ on the cycle after it (the 6526's delay; the later 6526A
/// raises it a cycle sooner, <see cref="NewModel"/>).</para>
/// </summary>
public sealed class Cia6526
{
    public const int IcrTA = 0x01, IcrTB = 0x02, IcrAlarm = 0x04, IcrSP = 0x08, IcrFlag = 0x10;

    public byte Pra, Prb, Ddra, Ddrb, Cra, Crb, Icr, Mask, Sdr;
    public ushort TaCounter = 0xFFFF, TaLatch = 0xFFFF, TbCounter = 0xFFFF, TbLatch = 0xFFFF;
    /// <summary>Levels driven onto the port pins from outside (1 = high: the pull-ups).</summary>
    public byte PortAIn = 0xFF, PortBIn = 0xFF;
    /// <summary>The 6526A (C64C): the interrupt line follows a flag in the same cycle.</summary>
    public bool NewModel;
    // time of day: tenths, seconds, minutes, hours (BCD; hours bit 7 = PM), the read latch, the alarm
    public byte TodTenths, TodSec, TodMin, TodHr = 1, AlarmTenths, AlarmSec, AlarmMin, AlarmHr;
    public byte LatchTenths, LatchSec, LatchMin, LatchHr;
    bool _todLatched, _todStopped = true;
    int _todDivider;
    // timer start / load pipeline (the 6526 starts counting two cycles after the write, loads one cycle after the strobe)
    int _taDelay, _tbDelay;
    bool _taPb, _tbPb, _taToggle, _tbToggle;
    bool _irqOut, _irqPending;
    int _sdrBits;
    bool _sdrLoaded, _cnt = true;
    public bool FlagPin = true;

    /// <summary>The /IRQ output, active (true) while an enabled interrupt is flagged.</summary>
    public bool Irq => _irqOut;

    /// <summary>Port A pins (outputs from PRA, inputs from outside).</summary>
    public byte PortAOut => (byte)((Pra & Ddra) | (PortAIn & ~Ddra));
    /// <summary>Port B pins; PB6 / PB7 carry the timers' outputs when CRA / CRB bit 1 is set.</summary>
    public byte PortBOut
    {
        get
        {
            byte v = (byte)((Prb & Ddrb) | (PortBIn & ~Ddrb));
            if ((Cra & 0x02) != 0) v = (byte)((v & 0xBF) | (TimerOut(Cra, _taPb, _taToggle) ? 0x40 : 0));
            if ((Crb & 0x02) != 0) v = (byte)((v & 0x7F) | (TimerOut(Crb, _tbPb, _tbToggle) ? 0x80 : 0));
            return v;
        }
    }

    static bool TimerOut(byte cr, bool pulse, bool toggle) => (cr & 0x04) != 0 ? toggle : pulse;

    public void Reset()
    {
        Pra = Prb = Ddra = Ddrb = Cra = Crb = Icr = Mask = Sdr = 0;
        TaCounter = TaLatch = TbCounter = TbLatch = 0xFFFF;
        TodTenths = TodSec = TodMin = 0; TodHr = 1;
        AlarmTenths = AlarmSec = AlarmMin = AlarmHr = 0;
        _todLatched = false; _todStopped = true; _todDivider = 0;
        _taDelay = _tbDelay = 0;
        _taPb = _tbPb = false; _taToggle = _tbToggle = true;
        _irqOut = _irqPending = false;
        _sdrBits = 0; _sdrLoaded = false;
    }

    /// <summary>One Φ2 cycle.</summary>
    public void Tick()
    {
        if (_irqPending) { _irqOut = true; _irqPending = false; }
        _taPb = _tbPb = false;
        bool taUnder = false;
        if (_taDelay > 0) _taDelay--;
        else if ((Cra & 0x21) == 0x01) taUnder = CountA();
        if (_tbDelay > 0) --_tbDelay;
        else if ((Crb & 0x01) != 0)
        {
            int src = (Crb >> 5) & 3;
            if (src == 0 || (src == 2 && taUnder) || (src == 3 && taUnder && _cnt)) CountB();
        }
    }

    bool CountA()
    {
        if (TaCounter != 0) { TaCounter--; if (TaCounter != 0) return false; }
        // underflow: reload from the latch, flag it, stop in one-shot mode
        TaCounter = TaLatch;
        _taPb = true;
        _taToggle = !_taToggle;
        if ((Cra & 0x08) != 0) Cra &= 0xFE;
        Flag(IcrTA);
        if ((Cra & 0x40) != 0 && _sdrLoaded) // serial output: one bit per two underflows
        {
            if (++_sdrBits >= 16) { _sdrBits = 0; _sdrLoaded = false; Flag(IcrSP); }
        }
        return true;
    }

    void CountB()
    {
        if (TbCounter != 0) { TbCounter--; if (TbCounter != 0) return; }
        TbCounter = TbLatch;
        _tbPb = true;
        _tbToggle = !_tbToggle;
        if ((Crb & 0x08) != 0) Crb &= 0xFE;
        Flag(IcrTB);
    }

    void Flag(int bit)
    {
        Icr |= (byte)bit;
        if ((Mask & bit) != 0 && !_irqOut)
        {
            if (NewModel) _irqOut = true; else _irqPending = true;
        }
    }

    /// <summary>The FLAG input: a falling edge sets ICR bit 4 (tape read, serial SRQ).</summary>
    public void SetFlag(bool level)
    {
        if (FlagPin && !level) Flag(IcrFlag);
        FlagPin = level;
    }

    /// <summary>The CNT pin: timers counting CNT count its rising edges; serial input shifts on them.</summary>
    public void SetCnt(bool level)
    {
        bool rising = level && !_cnt;
        _cnt = level;
        if (!rising) return;
        if ((Cra & 0x21) == 0x21) CountA();
        if ((Crb & 0x61) == 0x21) CountB();
    }

    /// <summary>One cycle of the mains frequency at the TOD pin. CRA bit 7 says whether the chip divides by 5 (50 Hz) or 6 (60 Hz);
    /// <paramref name="hz50"/> is the actual mains rate, so a mismatch runs the clock fast or slow, as on the machine.</summary>
    public void TodPulse(bool hz50)
    {
        _ = hz50;
        if (_todStopped) return;
        int div = (Cra & 0x80) != 0 ? 5 : 6;
        if (++_todDivider < div) return;
        _todDivider = 0;
        TodTenths = (byte)((TodTenths + 1) & 0x0F);
        if (TodTenths == 10)
        {
            TodTenths = 0;
            TodSec = BcdInc(TodSec, 0x60);
            if (TodSec == 0)
            {
                TodMin = BcdInc(TodMin, 0x60);
                if (TodMin == 0)
                {
                    // hours 1-12 with the PM flag in bit 7; 11 -> 12 toggles AM/PM, 12 -> 1
                    int h = TodHr & 0x1F;
                    bool pm = (TodHr & 0x80) != 0;
                    if (h == 0x11) { h = 0x12; pm = !pm; }
                    else if (h == 0x12) h = 0x01;
                    else h = BcdInc((byte)h, 0x13);
                    TodHr = (byte)(h | (pm ? 0x80 : 0));
                }
            }
        }
        if (TodTenths == AlarmTenths && TodSec == AlarmSec && TodMin == AlarmMin && TodHr == AlarmHr) Flag(IcrAlarm);
    }

    static byte BcdInc(byte v, int wrap)
    {
        int lo = (v & 0x0F) + 1, hi = v >> 4;
        if (lo >= 10) { lo = 0; hi++; }
        int r = hi << 4 | lo;
        return (byte)(r >= wrap ? 0 : r);
    }

    public byte Read(int reg)
    {
        switch (reg & 15)
        {
            case 0: return PortAOut;
            case 1: return PortBOut;
            case 2: return Ddra;
            case 3: return Ddrb;
            case 4: return (byte)TaCounter;
            case 5: return (byte)(TaCounter >> 8);
            case 6: return (byte)TbCounter;
            case 7: return (byte)(TbCounter >> 8);
            case 8: { byte v = _todLatched ? LatchTenths : TodTenths; _todLatched = false; return v; }
            case 9: return _todLatched ? LatchSec : TodSec;
            case 10: return _todLatched ? LatchMin : TodMin;
            case 11:
                LatchTenths = TodTenths; LatchSec = TodSec; LatchMin = TodMin; LatchHr = TodHr;
                _todLatched = true; // reading the hours freezes the read-out until the tenths are read
                return LatchHr;
            case 12: return Sdr;
            case 13:
            {
                byte v = (byte)(Icr | (_irqOut || _irqPending ? 0x80 : 0));
                Icr = 0;
                _irqOut = _irqPending = false;
                return v;
            }
            case 14: return (byte)(Cra & 0xEF);
            default: return (byte)(Crb & 0xEF);
        }
    }

    /// <summary>Reads without side effects.</summary>
    public byte Peek(int reg) => (reg & 15) switch
    {
        8 => TodTenths, 9 => TodSec, 10 => TodMin, 11 => TodHr,
        13 => (byte)(Icr | (_irqOut ? 0x80 : 0)),
        _ => Read(reg),
    };

    public void Write(int reg, byte v)
    {
        switch (reg & 15)
        {
            case 0: Pra = v; break;
            case 1: Prb = v; break;
            case 2: Ddra = v; break;
            case 3: Ddrb = v; break;
            case 4: TaLatch = (ushort)((TaLatch & 0xFF00) | v); break;
            case 5:
                TaLatch = (ushort)((TaLatch & 0x00FF) | v << 8);
                if ((Cra & 0x01) == 0) TaCounter = TaLatch; // a stopped timer loads when the high byte is written
                break;
            case 6: TbLatch = (ushort)((TbLatch & 0xFF00) | v); break;
            case 7:
                TbLatch = (ushort)((TbLatch & 0x00FF) | v << 8);
                if ((Crb & 0x01) == 0) TbCounter = TbLatch;
                break;
            case 8:
                if ((Crb & 0x80) != 0) AlarmTenths = (byte)(v & 0x0F);
                else { TodTenths = (byte)(v & 0x0F); _todStopped = false; } // writing the tenths starts the clock again
                break;
            case 9: if ((Crb & 0x80) != 0) AlarmSec = (byte)(v & 0x7F); else TodSec = (byte)(v & 0x7F); break;
            case 10: if ((Crb & 0x80) != 0) AlarmMin = (byte)(v & 0x7F); else TodMin = (byte)(v & 0x7F); break;
            case 11:
                if ((Crb & 0x80) != 0) AlarmHr = (byte)(v & 0x9F);
                else
                {
                    // writing 12 with the AM/PM bit flips it (a documented quirk of the chip); writing the hours stops the clock
                    if ((v & 0x1F) == 0x12) v ^= 0x80;
                    TodHr = (byte)(v & 0x9F);
                    _todStopped = true;
                }
                break;
            case 12:
                Sdr = v;
                if ((Cra & 0x40) != 0) { _sdrLoaded = true; _sdrBits = 0; }
                break;
            case 13:
                if ((v & 0x80) != 0) Mask |= (byte)(v & 0x1F); else Mask &= (byte)~(v & 0x1F);
                if ((Icr & Mask & 0x1F) != 0 && !_irqOut) { if (NewModel) _irqOut = true; else _irqPending = true; }
                break;
            case 14:
                if ((v & 0x10) != 0) TaCounter = TaLatch; // force load
                if ((v & 0x01) != 0 && (Cra & 0x01) == 0) _taDelay = 2; // starting: counting begins two cycles later
                Cra = (byte)(v & 0xEF);
                if ((v & 0x01) != 0 && (v & 0x10) != 0) _taDelay = Math.Max(_taDelay, 1);
                if ((Cra & 0x01) == 0) _taToggle = true;
                break;
            default:
                if ((v & 0x10) != 0) TbCounter = TbLatch;
                if ((v & 0x01) != 0 && (Crb & 0x01) == 0) _tbDelay = 2;
                Crb = (byte)(v & 0xEF);
                if ((Crb & 0x01) == 0) _tbToggle = true;
                break;
        }
    }
}
