namespace NesCore.Pacing;

/// <summary>
/// Vsync-locked frame pacing with dynamic rate control (the RetroArch "DRC" scheme), shared by both hosts and the
/// pacingsim test.
///
/// When the display refresh is within <see cref="LockTolerance"/> of a whole multiple N of the game's frame rate
/// (59.94 / 60 / 60.1 Hz for NTSC's 60.0988, 50 Hz for PAL's 50.007, 120 Hz = N 2, ...), the host runs exactly one
/// emulated frame every N vblanks, paced by the display itself (DXGI waitable swap chain / Android Choreographer): every
/// frame is shown for exactly N refreshes, nothing is dropped or repeated. The game then runs a hair fast or slow
/// (59.94 Hz: 0.27% slow), which the audio absorbs: the APU's samples are resampled by a ratio within
/// +-<see cref="DynamicRateControl.MaxDeviation"/> of 1, steered by a PI controller on the audio queue fill, so the queue
/// neither drains (crackle) nor grows (latency). Otherwise (144 Hz, 75 Hz, VRR, fast-forward, slow motion, rewind,
/// netplay ...) the host falls back to timer pacing and the ratio relaxes back to exactly 1.
/// </summary>
public sealed class FramePacer
{
    /// <summary>Largest refresh / (N * fps) mismatch that is locked; leaves the controller headroom inside its +-0.5%.</summary>
    public const double LockTolerance = 0.004;

    public readonly DynamicRateControl Drc = new();
    public readonly VsyncEstimator Vsync = new();

    /// <summary>Vblanks per emulated frame while locked (1 at ~60 Hz, 2 at ~120 Hz); 0 = timer pacing.</summary>
    public int Interval { get; private set; }
    public bool Locked => Interval > 0;

    /// <summary>Vblanks per emulated frame for a display at refreshHz, or 0 when it is not close to a whole multiple of fps.</summary>
    public static int LockInterval(double refreshHz, double fps)
    {
        if (refreshHz <= 0 || fps <= 0) return 0;
        int n = (int)Math.Round(refreshHz / fps);
        if (n < 1 || n > 4) return 0;
        return Math.Abs(refreshHz / (n * fps) - 1) <= LockTolerance ? n : 0;
    }

    /// <summary>
    /// Chooses the pacing for the next frame. eligible: the host can lock right now (vsync source available, 1x speed,
    /// not fast-forwarding / rewinding / in netplay, window visible ...).
    /// </summary>
    public void Update(bool eligible, double fps)
    {
        // decided on the OS-reported rate: a measurement disturbed by stalls must not be able to lock us out
        int n = eligible ? LockInterval(Vsync.Nominal, fps) : 0;
        Interval = n;
    }

    /// <summary>
    /// The resampling ratio (output samples per APU sample) for this frame's audio. queued / target: audio waiting in the
    /// device queue and the level to hold, in samples.
    /// </summary>
    public double AudioRatio(double queued, double target, double fps)
    {
        if (!Locked) return Drc.Relax();
        return Drc.Update(fps * Interval / Vsync.Hz, queued, target);
    }
}

/// <summary>
/// PI controller for the audio resampling ratio (dynamic rate control). The proportional term reacts to the queue error, the
/// integral term absorbs whatever the feed-forward ratio got wrong (refresh estimate, audio clock drift). The error is
/// low-pass filtered first: hosts can only read the queue fill coarsely.
/// </summary>
public sealed class DynamicRateControl
{
    /// <summary>The ratio never leaves 1 +- this (0.5%: about 8.6 cents of pitch, inaudible as it changes slowly).</summary>
    public const double MaxDeviation = 0.005;
    public double Kp = 0.01, Ki = 0.00002, Smoothing = 0.05;
    public double Ratio { get; private set; } = 1;
    double _e, _i;
    bool _has;

    public void Reset() { Ratio = 1; _e = _i = 0; _has = false; }

    /// <summary>One controller step per emulated frame. baseRatio: the expected ratio (game fps * N / refresh).</summary>
    public double Update(double baseRatio, double queued, double target)
    {
        double e = (queued - target) / Math.Max(1, target);
        e = Math.Clamp(e, -1, 1);
        if (!_has) { _e = e; _has = true; } else _e += (e - _e) * Smoothing;
        double lo = 1 - MaxDeviation, hi = 1 + MaxDeviation;
        double r = baseRatio * (1 - (Kp * _e + _i));
        // integrate unless the output is pinned at a limit by an error of the same sign (anti-windup)
        if (!(r >= hi && _e < 0) && !(r <= lo && _e > 0)) _i = Math.Clamp(_i + Ki * _e, -0.01, 0.01);
        Ratio = Math.Clamp(r, lo, hi);
        return Ratio;
    }

    /// <summary>Not locked: glide back to exactly 1 (no step in pitch) and forget the controller state.</summary>
    public double Relax()
    {
        _has = false;
        _i *= 0.95;
        Ratio = Math.Abs(Ratio - 1) < 1e-6 ? 1 : Ratio + (1 - Ratio) * 0.05;
        return Ratio;
    }
}

/// <summary>
/// Estimates the real refresh rate from vblank timestamps (seconds): a long-baseline average, so millisecond callback
/// jitter costs only a few ppm. Until enough vblanks have been seen it reports the OS's nominal rate.
/// </summary>
public sealed class VsyncEstimator
{
    double _nominal = 60, _t0 = -1, _tPrev, _measured;
    long _count;
    /// <summary>The OS-reported refresh rate (may be rounded, e.g. 59 or 60 for 59.94). Setting a clearly different rate drops the measurement.</summary>
    public double Nominal
    {
        get => _nominal;
        set
        {
            if (value <= 0) return;
            if (Math.Abs(value - _nominal) > 0.5 && Math.Abs(value - _measured) > 0.5) { _measured = 0; _t0 = -1; }
            _nominal = value;
        }
    }
    /// <summary>Best estimate in Hz: measured once 2 seconds of vblanks have been seen, else nominal.</summary>
    public double Hz => _measured > 0 ? _measured : _nominal;
    public bool Measured => _measured > 0;

    /// <summary>A vblank (or a callback for one) happened at time t, seconds. Missed vblanks are counted from the gap.</summary>
    public void Tick(double t)
    {
        if (_t0 < 0) { _t0 = _tPrev = t; _count = 0; return; }
        double dt = t - _tPrev;
        if (dt > 0.25 || dt <= 0) { _t0 = _tPrev = t; _count = 0; return; } // a stall: new baseline
        long k = (long)Math.Round(dt * Hz);
        if (k < 1) return; // a second callback within the same vblank
        _count += k;
        _tPrev = t;
        if (_count < 120) return;
        double hz = _count / (t - _t0);
        // off the nominal rate by more than a real display clock can be: the ticks were not vblank-regular (stalls, hidden
        // window, VRR) - start over
        if (Math.Abs(hz / _nominal - 1) > 0.005) { _t0 = t; _count = 0; return; }
        _measured = hz;
        if (_count > 36000) { _t0 = t; _count = 0; } // ~10 minutes: rebase (follows slow drift)
    }
}
