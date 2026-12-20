namespace PmCore;

// The three general purpose timers (General Purpose Timers; Registers $18-$1D, $30-$3F, $48-$4F), the 256 Hz timer ($40-$41) and
// the second counter ($08-$0B). A timer is two 8-bit down counters (or one 16-bit counter when TMRn_CTRL_L bit 7 is set, run by
// the low half's settings), each clocked from oscillator 1 (the 4 MHz CPU clock / 2..4096) or oscillator 2 (32768 Hz / 1..128),
// counting when the oscillator ($19 bits 5 / 4), the prescaler enable (TMRn_SCALE) and the control enable are all on. Underflow
// reloads the preset and raises the half's interrupt; timer 3's second interrupt fires when its count comes down to the pivot.
public sealed partial class Pm
{
    static readonly int[] Osc1Divider = [2, 8, 32, 64, 128, 256, 1024, 4096];
    static readonly int[] TimerBase = [0x30, 0x38, 0x48];
    static readonly int[] IrqHi = [IrqTimer1Hi, IrqTimer2Hi, IrqTimer3Hi];
    static readonly int[] IrqLo = [IrqTimer1Lo, IrqTimer2Lo, 0];

    /// <summary>Clocks of one 256 Hz tick (32768 Hz / 128).</summary>
    const int Cycles256 = CpuClock / 256;

    readonly ushort[] _timerCount = new ushort[3];
    /// <summary>Prescaler phase of each timer's low and high half, in clocks (oscillator 1) or clocks x 32768 (oscillator 2).</summary>
    readonly long[] _timerAccLo = new long[3], _timerAccHi = new long[3];
    /// <summary>Timer 3's count is at or below its pivot (the pivot interrupt fires on the change to true).</summary>
    bool _pivotReached;

    byte _count256;
    int _acc256;
    /// <summary>The second counter (24 bits) and its phase.</summary>
    int _seconds, _secondAcc;

    void ResetTimers()
    {
        Array.Clear(_timerCount);
        Array.Clear(_timerAccLo);
        Array.Clear(_timerAccHi);
        _pivotReached = false;
        _count256 = 0;
        _acc256 = 0;
    }

    byte ReadTimer(int r)
    {
        int t = r < 0x38 ? 0 : r < 0x40 ? 1 : 2;
        int o = r - TimerBase[t];
        return o switch
        {
            0 or 1 => (byte)(_io[r] & ~2),
            6 => (byte)_timerCount[t],
            7 => (byte)(_timerCount[t] >> 8),
            _ => _io[r],
        };
    }

    void WriteTimer(int r, byte v)
    {
        int t = r < 0x38 ? 0 : r < 0x40 ? 1 : 2;
        int b = TimerBase[t];
        switch (r - b)
        {
            case 0:
                _io[r] = (byte)(v & ~2);
                if ((v & 2) != 0)
                {
                    ushort preset = (ushort)(_io[b + 2] | _io[b + 3] << 8);
                    _timerCount[t] = (v & 0x80) != 0 ? preset : (ushort)((_timerCount[t] & 0xFF00) | (preset & 0xFF));
                }
                break;
            case 1:
                _io[r] = (byte)(v & ~2);
                if ((v & 2) != 0 && (_io[b] & 0x80) == 0) _timerCount[t] = (ushort)((_timerCount[t] & 0x00FF) | _io[b + 3] << 8);
                break;
            case 6: case 7: break; // the count is read-only
            default: _io[r] = v; break;
        }
        if (t == 2) _pivotReached = PivotReached();
    }

    /// <summary>Prescaler ticks of one half of timer <paramref name="t"/> in <paramref name="c"/> clocks, or 0 when it is stopped.</summary>
    int TimerTicks(int t, bool hi, int c, ref long acc)
    {
        int scale = _io[0x18 + 2 * t];
        int ctrl = _io[TimerBase[t] + (hi ? 1 : 0)];
        if ((ctrl & 4) == 0 || (scale & (hi ? 0x80 : 0x08)) == 0) return 0;
        int sel = (scale >> (hi ? 4 : 0)) & 7;
        bool osc2 = (_io[0x19 + 2 * t] & (hi ? 2 : 1)) != 0;
        if ((_io[0x19] & (osc2 ? 0x10 : 0x20)) == 0) return 0;
        long period;
        if (osc2)
        {
            acc += c * 32768L;
            period = (1L << sel) * CpuClock;
        }
        else
        {
            acc += c;
            period = Osc1Divider[sel];
        }
        if (acc < period) return 0;
        long n = acc / period;
        acc -= n * period;
        return (int)Math.Min(n, 0x20000);
    }

    void AdvanceTimers(int c)
    {
        for (int t = 0; t < 3; t++)
        {
            int b = TimerBase[t];
            bool sixteen = (_io[b] & 0x80) != 0;
            int n = TimerTicks(t, false, c, ref _timerAccLo[t]);
            for (int i = 0; i < n; i++)
            {
                ushort count = _timerCount[t];
                if (sixteen)
                {
                    if (count == 0)
                    {
                        _timerCount[t] = (ushort)(_io[b + 2] | _io[b + 3] << 8);
                        RaiseIrq(IrqHi[t]);
                    }
                    else _timerCount[t] = (ushort)(count - 1);
                }
                else if ((count & 0xFF) == 0)
                {
                    _timerCount[t] = (ushort)((count & 0xFF00) | _io[b + 2]);
                    if (IrqLo[t] != 0) RaiseIrq(IrqLo[t]);
                }
                else _timerCount[t] = (ushort)(count - 1);
                if (t == 2) CheckPivot();
            }
            if (sixteen) continue;
            n = TimerTicks(t, true, c, ref _timerAccHi[t]);
            for (int i = 0; i < n; i++)
            {
                ushort count = _timerCount[t];
                if (count >> 8 == 0)
                {
                    _timerCount[t] = (ushort)((count & 0x00FF) | _io[b + 3] << 8);
                    RaiseIrq(IrqHi[t]);
                }
                else _timerCount[t] = (ushort)(count - 0x100);
                if (t == 2) CheckPivot();
            }
        }
    }

    /// <summary>Timer 3's comparison: the whole count against the pivot in 16-bit mode, the upper halves in 8-bit mode.</summary>
    bool PivotReached()
    {
        int pivot = _io[0x4C] | _io[0x4D] << 8;
        int count = _timerCount[2];
        return (_io[0x48] & 0x80) != 0 ? count <= pivot : count >> 8 <= pivot >> 8;
    }

    void CheckPivot()
    {
        bool now = PivotReached();
        if (now && !_pivotReached) RaiseIrq(IrqTimer3Pivot);
        _pivotReached = now;
    }

    /// <summary>The 256 Hz timer (its 32, 8, 2 and 1 Hz interrupts at every 8th, 32nd, 128th and 256th tick) and the second
    /// counter, both from oscillator 2.</summary>
    void AdvanceClocks(int c)
    {
        _acc256 += c;
        while (_acc256 >= Cycles256)
        {
            _acc256 -= Cycles256;
            if ((_io[0x40] & 1) == 0) continue;
            _count256++;
            if ((_count256 & 7) == 0) RaiseIrq(Irq32Hz);
            if ((_count256 & 31) == 0) RaiseIrq(Irq8Hz);
            if ((_count256 & 127) == 0) RaiseIrq(Irq2Hz);
            if (_count256 == 0) RaiseIrq(Irq1Hz);
        }
        _secondAcc += c;
        if (_secondAcc >= CpuClock)
        {
            _secondAcc -= CpuClock;
            if ((_io[0x08] & 1) != 0) _seconds = (_seconds + 1) & 0xFFFFFF;
        }
    }
}
