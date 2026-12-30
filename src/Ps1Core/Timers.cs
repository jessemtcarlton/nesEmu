namespace Ps1Core;

/// <summary>
/// The three root counters: 16-bit counters with a target, counting the system clock, the GPU's dot clock (timer 0), its
/// horizontal blanking (timer 1) or the system clock / 8 (timer 2); reset at the target or after FFFFh; interrupts at the
/// target and / or at FFFFh, once or repeatedly, pulsed or toggled; the synchronisation modes with horizontal (timer 0) or
/// vertical (timer 1) blanking and the stop modes of timer 2.
/// <para>Counters that count clocks are brought up to date when read or written and when their next interrupt is due (an
/// event is scheduled for it); timer 1 on blanking counts lines when the GPU reports them. Source: psx-spx "Timers".</para>
/// </summary>
public sealed class Timers
{
    public readonly uint[] Counter = new uint[3], Mode = new uint[3], Target = new uint[3];
    /// <summary>The cycle each counter was last brought up to date at, and the clocks left over below one tick.</summary>
    public readonly long[] Synced = new long[3], Fraction = new long[3];
    /// <summary>A one-shot counter has fired since its mode was written; a sync mode is waiting (paused).</summary>
    public readonly bool[] Fired = new bool[3], Paused = new bool[3];
    public bool InHblank, InVblank;
    [NonState] readonly Psx _m;

    internal Timers(Psx m) => _m = m;

    public void Reset()
    {
        Array.Clear(Counter); Array.Clear(Mode); Array.Clear(Target); Array.Clear(Synced); Array.Clear(Fraction);
        Array.Clear(Fired); Array.Clear(Paused);
        InHblank = InVblank = false;
        for (int i = 0; i < 3; i++) Mode[i] = 0x400;
    }

    /// <summary>What the counter counts: 0 system clock, 1 dot clock, 2 horizontal blanking, 3 system clock / 8.</summary>
    int Source(int i)
    {
        uint s = (Mode[i] >> 8) & 3;
        return i switch
        {
            0 => (s & 1) != 0 ? 1 : 0,
            1 => (s & 1) != 0 ? 2 : 0,
            _ => (s & 2) != 0 ? 3 : 0,
        };
    }

    bool Stopped(int i)
    {
        if (Paused[i]) return true;
        if (i == 2 && (Mode[2] & 1) != 0) { uint sm = (Mode[2] >> 1) & 3; return sm is 0 or 3; }
        return false;
    }

    /// <summary>Brings counter <paramref name="i"/> up to the current cycle.</summary>
    void Sync(int i)
    {
        long now = _m.Cycles;
        long elapsed = now - Synced[i];
        Synced[i] = now;
        if (elapsed <= 0) return;
        int src = Source(i);
        if (src == 2 || Stopped(i)) return; // blanking counts lines (Hblank), a stopped counter nothing
        long ticks;
        switch (src)
        {
            case 1:
                {
                    // the dot clock: video clock (CPU x 11 / 7) / the dot divider of the display mode
                    long div = 7L * _m.Gpu.DotDivider;
                    long total = elapsed * 11 + Fraction[i];
                    ticks = total / div;
                    Fraction[i] = total % div;
                    break;
                }
            case 3:
                {
                    long total = elapsed + Fraction[i];
                    ticks = total >> 3;
                    Fraction[i] = total & 7;
                    break;
                }
            default: ticks = elapsed; break;
        }
        Advance(i, ticks);
    }

    /// <summary>Counts <paramref name="ticks"/> on counter <paramref name="i"/>, with its target and FFFFh events.</summary>
    void Advance(int i, long ticks)
    {
        long c = Counter[i], t = Target[i];
        bool rt = (Mode[i] & 8) != 0;
        while (ticks > 0)
        {
            if (rt && c == 0 && ticks > t + 1)
            {
                // whole periods at once: one target hit each (and FFFFh too when the target is FFFFh)
                long periods = ticks / (t + 1);
                ticks -= periods * (t + 1);
                Hit(i, true);
                if (t == 0xFFFF) Hit(i, false);
                if (periods == 0) break;
                continue;
            }
            long toWrap = rt && c <= t ? t - c + 1 : 0x10000 - c;
            long step = Math.Min(ticks, toWrap);
            if (t > c && t - c <= step) Hit(i, true);
            if (c < 0xFFFF && 0xFFFF - c <= step && (!rt || c > t || t == 0xFFFF)) Hit(i, false);
            if (rt && c <= t && t == c && step >= 1 && toWrap == 1 && t == 0) Hit(i, true);
            c = step == toWrap ? 0 : c + step;
            ticks -= step;
        }
        Counter[i] = (uint)c;
    }

    /// <summary>The counter reached its target (<paramref name="target"/>) or FFFFh: the flag, and the interrupt as the mode says.</summary>
    void Hit(int i, bool target)
    {
        uint m = Mode[i];
        Mode[i] |= target ? 0x800u : 0x1000u;
        if ((m & (target ? 0x10u : 0x20u)) == 0) return;
        if ((m & 0x40) == 0 && Fired[i]) return; // one-shot: only the first
        Fired[i] = true;
        if ((m & 0x80) != 0)
        {
            // toggle mode: bit 10 flips; the interrupt comes when it goes to 0
            Mode[i] ^= 0x400;
            if ((Mode[i] & 0x400) == 0) _m.Irq(Psx.IrqTimer0 + i);
        }
        else
        {
            Mode[i] &= ~0x400u; // pulse: low for a moment, then high again
            _m.Irq(Psx.IrqTimer0 + i);
            Mode[i] |= 0x400;
        }
    }

    internal uint Read(uint o)
    {
        int i = (int)((o - 0x100) >> 4);
        if (i > 2) return 0;
        Sync(i);
        switch (o & 0xC)
        {
            case 0x0: return Counter[i] & 0xFFFF;
            case 0x4:
                {
                    uint v = Mode[i];
                    Mode[i] &= ~0x1800u; // the reached flags clear when read
                    return v;
                }
            case 0x8: return Target[i];
            default: return 0;
        }
    }

    internal void Write(uint o, uint v)
    {
        int i = (int)((o - 0x100) >> 4);
        if (i > 2) return;
        Sync(i);
        switch (o & 0xC)
        {
            case 0x0: Counter[i] = v & 0xFFFF; break;
            case 0x4:
                Mode[i] = (v & 0x3FF) | 0x400;
                Counter[i] = 0;
                Fired[i] = false;
                Fraction[i] = 0;
                Paused[i] = false;
                if ((v & 1) != 0)
                {
                    uint sm = (v >> 1) & 3;
                    if (i == 0) Paused[i] = sm == 3 || (sm == 0 && InHblank) || (sm == 2 && !InHblank);
                    else if (i == 1) Paused[i] = sm == 3 || (sm == 0 && InVblank) || (sm == 2 && !InVblank);
                }
                break;
            case 0x8: Target[i] = v & 0xFFFF; break;
        }
        ScheduleNext();
    }

    /// <summary>The next interrupt of a clock-counting timer is due: bring them up to date.</summary>
    internal void Event()
    {
        for (int i = 0; i < 3; i++) Sync(i);
        ScheduleNext();
    }

    /// <summary>Schedules the earliest cycle a clock-counting timer with an interrupt enabled reaches its target or FFFFh.</summary>
    void ScheduleNext()
    {
        long best = long.MaxValue;
        for (int i = 0; i < 3; i++)
        {
            uint m = Mode[i];
            if ((m & 0x30) == 0 || ((m & 0x40) == 0 && Fired[i])) continue;
            int src = Source(i);
            if (src == 2 || Stopped(i)) continue;
            long c = Counter[i], t = Target[i];
            long ticks = long.MaxValue;
            if ((m & 0x10) != 0) ticks = t > c ? t - c : c == t && (m & 8) != 0 ? t + 1 : 0x10000 - c + t;
            if ((m & 0x20) != 0) ticks = Math.Min(ticks, 0xFFFF - c > 0 ? 0xFFFF - c : 0x10000);
            if (ticks <= 0) ticks = 1;
            long cycles = src switch
            {
                1 => (ticks * 7L * _m.Gpu.DotDivider - Fraction[i] + 10) / 11,
                3 => ticks * 8 - Fraction[i],
                _ => ticks,
            };
            best = Math.Min(best, Synced[i] + Math.Max(1, cycles));
        }
        _m.Schedule(Psx.EvTimers, best);
    }

    /// <summary>The GPU starts or ends horizontal blanking on a line.</summary>
    internal void Hblank(bool start)
    {
        Sync(0);
        Sync(1);
        InHblank = start;
        if (start)
        {
            if ((Mode[1] & 0x100) != 0 && !Paused[1]) Advance(1, 1);
            if ((Mode[0] & 1) != 0)
            {
                uint sm = (Mode[0] >> 1) & 3;
                if (sm is 1 or 2) Counter[0] = 0;
                if (sm == 3) Paused[0] = false;
                if (sm == 0) Paused[0] = true;
                if (sm == 2) Paused[0] = false;
            }
        }
        else if ((Mode[0] & 1) != 0)
        {
            uint sm = (Mode[0] >> 1) & 3;
            if (sm == 0) Paused[0] = false;
            if (sm == 2) Paused[0] = true;
        }
        ScheduleNext();
    }

    /// <summary>The GPU starts or ends vertical blanking.</summary>
    internal void Vblank(bool start)
    {
        Sync(1);
        InVblank = start;
        if ((Mode[1] & 1) != 0)
        {
            uint sm = (Mode[1] >> 1) & 3;
            if (start)
            {
                if (sm is 1 or 2) Counter[1] = 0;
                if (sm == 3) Paused[1] = false;
                if (sm == 0) Paused[1] = true;
                if (sm == 2) Paused[1] = false;
            }
            else
            {
                if (sm == 0) Paused[1] = false;
                if (sm == 2) Paused[1] = true;
            }
        }
        ScheduleNext();
    }

    /// <summary>The dot clock changed (a display mode write): the counter is brought up to date at the old rate.</summary>
    internal void DotClockChanging() => Sync(0);
}
