namespace NesCore.Pacing;

/// <summary>
/// Frame-pacing instrumentation: timestamps of presented frames, analysed against the display's refresh period.
/// An interval of k refresh periods between two presents means the earlier frame stayed on screen for k vblanks:
/// k = 0 is a dropped frame (two presents inside one vblank, one is never seen), k - expected > 0 are repeated vblanks
/// (judder). Thread-safe for one writer and occasional readers.
/// </summary>
public sealed class PacingStats
{
    readonly object _lock = new();
    readonly List<double> _t = new();
    long _emulated, _presented;
    double _start = -1;

    public void Reset() { lock (_lock) { _t.Clear(); _emulated = _presented = 0; _start = -1; } }

    /// <summary>An emulated frame finished at time t (seconds).</summary>
    public void Frame(double t) { lock (_lock) { if (_start < 0) _start = t; _emulated++; } }

    /// <summary>A frame was presented (handed to the display) at time t (seconds).</summary>
    public void Present(double t) { lock (_lock) { if (_start < 0) _start = t; _presented++; if (_t.Count < 1 << 20) _t.Add(t); } }

    public readonly record struct Result(double Seconds, long Emulated, long Presented, double MeanMs, double StdMs, double MaxMs,
        long Drops, long Repeats, double RefreshHz, int ExpectedVblanks)
    {
        public override string ToString() =>
            $"{Seconds:0.0} s: emulated {Emulated}, presented {Presented} ({(Emulated > 0 ? Presented / (double)Emulated : 0):0.000}/frame), " +
            $"present interval {MeanMs:0.000} ms +- {StdMs:0.000} (max {MaxMs:0.0}), refresh {RefreshHz:0.000} Hz: " +
            $"dropped {Drops}, repeated vblanks {Repeats} (expected {ExpectedVblanks} vblank/frame)";
    }

    /// <summary>
    /// Analyses everything recorded so far against a display at refreshHz; expected = vblanks each frame should be shown.
    /// vblankPhase (seconds, same clock): time of any vblank. With it every present is assigned to the vblank that follows it
    /// (exact for presents that make that vblank); without it the interval between presents is rounded to whole periods.
    /// </summary>
    public Result Analyze(double refreshHz, int expected = 1, double? vblankPhase = null)
    {
        lock (_lock)
        {
            double period = 1.0 / refreshHz;
            int n = _t.Count;
            double sum = 0, sum2 = 0, max = 0;
            long drops = 0, repeats = 0;
            for (int i = 1; i < n; i++)
            {
                double dt = _t[i] - _t[i - 1];
                sum += dt; sum2 += dt * dt; max = Math.Max(max, dt);
                long k = vblankPhase is double ph
                    ? (long)Math.Floor((_t[i] - ph) / period) - (long)Math.Floor((_t[i - 1] - ph) / period)
                    : (long)Math.Round(dt / period);
                if (k == 0) drops++;
                else if (k > expected) repeats += k - expected;
            }
            int m = Math.Max(1, n - 1);
            double mean = sum / m, std = Math.Sqrt(Math.Max(0, sum2 / m - mean * mean));
            double secs = n > 0 ? _t[n - 1] - (_start < 0 ? _t[0] : _start) : 0;
            return new Result(secs, _emulated, _presented, mean * 1000, std * 1000, max * 1000, drops, repeats, refreshHz, expected);
        }
    }
}
