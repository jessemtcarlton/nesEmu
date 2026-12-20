namespace GbaCore;

/// <summary>
/// The four 16-bit timers (GBATEK "GBA Timers"): counting at F/1, F/64, F/256 or F/1024 from the moment they are started, or
/// on the overflow of the timer before (count-up); an overflow reloads the counter, may request an IRQ, clocks the next timer
/// in count-up mode, and for timers 0 and 1 steps the sound FIFOs that use them. Counters are not ticked one by one: a running
/// timer keeps the cycle its count was last taken at, and its overflow is an event.
/// </summary>
public sealed partial class Gba
{
    readonly ushort[] _tmReload = new ushort[4], _tmCtl = new ushort[4];
    /// <summary>Counter value at <see cref="_tmStamp"/> (for a stopped or count-up timer: the current value).</summary>
    readonly int[] _tmCounter = new int[4];
    readonly long[] _tmStamp = new long[4];

    static int PrescaleShift(ushort ctl) => (ctl & 3) switch { 0 => 0, 1 => 6, 2 => 8, _ => 10 };

    /// <summary>The timer counts with its prescaler (started and not count-up).</summary>
    bool TimerFree(int t) => (_tmCtl[t] & 0x80) != 0 && (t == 0 || (_tmCtl[t] & 4) == 0);

    void ResetTimers()
    {
        Array.Clear(_tmReload); Array.Clear(_tmCtl); Array.Clear(_tmCounter); Array.Clear(_tmStamp);
    }

    /// <summary>The counter as the CPU reads it now.</summary>
    ushort TimerCounter(int t)
    {
        if (!TimerFree(t)) return (ushort)_tmCounter[t];
        long ticks = (_now - _tmStamp[t]) >> PrescaleShift(_tmCtl[t]);
        long v = _tmCounter[t] + ticks;
        if (v >= 0x10000)
        {
            // the overflow event has not run yet (it is due within this instruction)
            int period = 0x10000 - _tmReload[t];
            v = _tmReload[t] + (v - 0x10000) % period;
        }
        return (ushort)v;
    }

    void ScheduleTimer(int t)
    {
        if (!TimerFree(t)) { _events[EvTimer0 + t] = long.MaxValue; UpdateNextEvent(); return; }
        long when = _tmStamp[t] + ((long)(0x10000 - _tmCounter[t]) << PrescaleShift(_tmCtl[t]));
        Schedule(EvTimer0 + t, when);
    }

    void TimerWrite(int rel, ushort v, ushort old)
    {
        int t = rel >> 2;
        if ((rel & 2) == 0)
        {
            _tmReload[t] = v;
            return;
        }
        ushort ctl = (ushort)(v & 0xC7);
        // take the count so far with the old settings
        if (TimerFree(t))
        {
            _tmCounter[t] = TimerCounter(t);
            _tmStamp[t] = _now;
        }
        bool start = (old & 0x80) == 0 && (ctl & 0x80) != 0;
        _tmCtl[t] = ctl;
        if (start)
        {
            _tmCounter[t] = _tmReload[t];
            _tmStamp[t] = _now;
        }
        else if (TimerFree(t)) _tmStamp[t] = _now;
        ScheduleTimer(t);
    }

    void TimerOverflow(int t, long when)
    {
        _tmCounter[t] = _tmReload[t];
        _tmStamp[t] = when;
        _events[EvTimer0 + t] = when + ((long)(0x10000 - _tmCounter[t]) << PrescaleShift(_tmCtl[t]));
        Overflowed(t, when);
    }

    /// <summary>What an overflow of timer <paramref name="t"/> does besides reloading it.</summary>
    void Overflowed(int t, long when)
    {
        if ((_tmCtl[t] & 0x40) != 0) RaiseIrq(IrqTimer0 << t);
        if (t < 2) Apu.TimerOverflow(t, when);
        if (t < 3 && (_tmCtl[t + 1] & 0x84) == 0x84)
        {
            int n = t + 1;
            if (++_tmCounter[n] > 0xFFFF)
            {
                _tmCounter[n] = _tmReload[n];
                Overflowed(n, when);
            }
        }
    }
}
