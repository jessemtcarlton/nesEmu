namespace NesCore.Pacing;

/// <summary>
/// Counts the times a front end's pacing fell behind real time, and lights the slowdown indicator (a red mark at the picture's
/// top left, <see cref="Display.SlowdownMark"/>) for half a second after each. The pacer reports what happened to each frame:
/// <list type="bullet">
/// <item><see cref="Late"/>: the frame started more than its pacing slack late and the next one ran at once to catch up
/// (emulation slowed, then recovered). A run of late frames counts once.</item>
/// <item><see cref="Dropped"/>: so far behind that the pacer gave up catching up and restarted its schedule (that time is lost).</item>
/// <item><see cref="AudioGap"/>: the audio device ran dry (an audible gap).</item>
/// </list>
/// Times are <see cref="System.Diagnostics.Stopwatch"/> timestamps passed in by the caller. One writer (the emulation thread);
/// the counters may be read from any thread.
/// </summary>
public sealed class SlowdownMonitor
{
    readonly long _alertTicks;
    long _slow, _drop, _droppedMs, _gaps, _alertUntil = long.MinValue;
    bool _catchingUp;

    /// <summary>A monitor whose indicator stays lit for half a second; <paramref name="ticksPerSecond"/> is the clock of the
    /// timestamps passed in (default <see cref="System.Diagnostics.Stopwatch.Frequency"/>).</summary>
    public SlowdownMonitor(long ticksPerSecond = 0)
    {
        _alertTicks = (ticksPerSecond > 0 ? ticksPerSecond : System.Diagnostics.Stopwatch.Frequency) / 2;
    }

    /// <summary>Show the indicator (the counters run either way).</summary>
    public volatile bool Enabled = true;

    /// <summary>Runs of late frames that had to be caught up.</summary>
    public long SlowEvents => Interlocked.Read(ref _slow);
    /// <summary>Times the schedule was restarted and real time was dropped; <see cref="DroppedMs"/> in total.</summary>
    public long DropEvents => Interlocked.Read(ref _drop);
    /// <summary>Milliseconds of real time dropped in total.</summary>
    public long DroppedMs => Interlocked.Read(ref _droppedMs);
    /// <summary>Audio device underruns counted so far.</summary>
    public long AudioGaps => Interlocked.Read(ref _gaps);

    /// <summary>One line for a settings summary / tooltip (same wording as the desktop app's).</summary>
    public string Summary => $"slowed {SlowEvents}x, dropped {DropEvents}x ({DroppedMs} ms), audio gaps {AudioGaps}";

    /// <summary>The indicator should be lit at <paramref name="now"/> (a slip in the half second before it).</summary>
    public bool AlertActive(long now) => Enabled && now < Interlocked.Read(ref _alertUntil);

    void Alert(long now) => Interlocked.Exchange(ref _alertUntil, now + _alertTicks);

    /// <summary>This frame started late beyond the pacer's slack: the next one runs at once to catch up.</summary>
    public void Late(long now)
    {
        if (!_catchingUp) { _catchingUp = true; Interlocked.Increment(ref _slow); }
        Alert(now);
    }

    /// <summary>This frame was on time: ends a run of late frames.</summary>
    public void OnTime() => _catchingUp = false;

    /// <summary>The pacer gave up catching up and restarted its schedule, <paramref name="behindMs"/> behind.</summary>
    public void Dropped(double behindMs, long now)
    {
        Interlocked.Increment(ref _drop);
        Interlocked.Add(ref _droppedMs, (long)Math.Max(0, behindMs));
        _catchingUp = false;
        Alert(now);
    }

    /// <summary><paramref name="count"/> new audio device underruns.</summary>
    public void AudioGap(long count, long now)
    {
        if (count <= 0) return;
        Interlocked.Add(ref _gaps, count);
        Alert(now);
    }
}
