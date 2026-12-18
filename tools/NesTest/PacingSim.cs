using NesCore.Audio;
using NesCore.Pacing;

/// <summary>
/// pacingsim [minutes]: simulates the hosts' frame pacing against displays at 59.94 / 60 / 60.1 / 50 / 120 / 144 Hz for an
/// NTSC (60.0988) or PAL (50.007) game, for 10 simulated minutes each, with the real FramePacer / DynamicRateControl /
/// VsyncEstimator / RateResampler. The audio device consumes 44100 samples/s on its own clock (with drift), the queue fill
/// the controller sees is quantized like a real device position, vsync callbacks jitter by up to +-1 ms.
/// Checks: vsync-locked displays show every frame for exactly N vblanks (no drops / repeats), the resampling ratio stays
/// within +-0.5%, the audio queue stays bounded (no underrun = no crackle, no overflow = no added latency), and the
/// resampled audio is continuous. Also reports the old timer pacing on the same displays for comparison.
/// </summary>
static class PacingSim
{
    /// <summary>Audio output model: device rate, queue target the hosts hold, hard cap (excess dropped), position granularity.</summary>
    readonly record struct AudioCfg(string Name, double Rate, double Target, double Cap, double Quantum);
    static readonly AudioCfg[] Configs =
    {
        new("WASAPI 48k (desktop)", 48000, 1440, 32768, 480),    // ~30 ms queue, padding known per 10 ms period
        new("waveOut 44.1k (fallback)", 44100, 4096, 7168, 256),
        new("AudioTrack 48k (Android)", 48000, 1184, 9600, 192),  // sr/60 + 2 bursts, head position in 4 ms steps
    };
    static double _rate = 44100;
    static int _fail;

    static void Check(string name, bool ok, string detail)
    {
        if (!ok) _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name,-34} {detail}");
    }

    sealed class Device
    {
        public double Written, Drift, Underrun, Overflow;
        public readonly double Target, Cap;
        public Device(double target, double cap, double drift) { Target = target; Cap = cap; Drift = drift; Written = target; }
        public double Played(double t) => t * _rate * (1 + Drift);
        /// <summary>Queue at time t; accounts underruns (device ran dry: silence inserted) and overflow (excess dropped).</summary>
        public double Queue(double t)
        {
            double q = Written - Played(t);
            if (q < 0) { Underrun += -q; Written -= q; q = 0; }
            return q;
        }
        public void Write(double t, int n)
        {
            Written += n;
            double q = Written - Played(t);
            if (q > Cap) { Overflow += q - Cap; Written -= q - Cap; }
        }
        /// <summary>What the host can measure: position updates in blocks (like waveOut / AudioTrack head position).</summary>
        public double Measured(double t, double quantum) => Written - Math.Floor(Played(t) / quantum) * quantum;
    }

    readonly record struct Outcome(double RatioMin, double RatioMax, double QMin, double QMax, double Underrun, double Overflow,
        PacingStats.Result Stats, double MaxStep, bool Locked, int Interval);

    /// <summary>One display / game combination. locked = use the FramePacer (else: the old timer loop).</summary>
    static Outcome Simulate(double refresh, double fps, double minutes, bool useLock, double drift, int seed, AudioCfg cfg)
    {
        var rng = new Random(seed);
        _rate = cfg.Rate;
        double target = cfg.Target, cap = cfg.Cap, quantum = cfg.Quantum;
        var dev = new Device(target, cap, drift);
        var pacer = new FramePacer();
        pacer.Vsync.Nominal = Math.Round(refresh);       // what a coarse OS query reports (59.94 -> 60); refined by measurement
        var rs = new RateResampler();
        var stats = new PacingStats();
        double acc = 0, phase = 0, prev = 0, maxStep = 0;
        double rMin = 2, rMax = 0, qMin = double.MaxValue, qMax = 0;
        double settle = 20, end = minutes * 60;
        var buf = new float[2048];
        double period = 1 / refresh;
        int interval = 0;
        bool locked = false;

        void Frame(double t)
        {
            stats.Frame(t);
            acc += _rate / fps;
            int n = (int)acc; acc -= n;
            for (int i = 0; i < n; i++) { buf[i] = (float)(0.5 * Math.Sin(phase)); phase += 2 * Math.PI * 1000 / _rate; }
            double q = dev.Queue(t);
            double ratio = pacer.AudioRatio(dev.Measured(t, quantum), target, fps);
            var o = rs.Process(buf, n, ratio, out int m);
            for (int i = 0; i < m; i++) { maxStep = Math.Max(maxStep, Math.Abs(o[i] - prev)); prev = o[i]; }
            dev.Write(t, m);
            if (t > settle)
            {
                rMin = Math.Min(rMin, ratio); rMax = Math.Max(rMax, ratio);
                qMin = Math.Min(qMin, q); qMax = Math.Max(qMax, q);
            }
        }

        pacer.Update(useLock, fps);
        if (useLock && pacer.Locked)
        {
            // vsync-locked: wait for the vblank (callback jitter +-1 ms), run one frame, present it for the next vblank
            locked = true;
            long vb = 0;
            while (true)
            {
                vb += pacer.Interval;
                double tv = vb * period;
                if (tv > end) break;
                double tw = tv + (rng.NextDouble() * 2 - 1) * 0.001;
                pacer.Vsync.Tick(tw);
                pacer.Update(true, fps);
                interval = pacer.Interval;
                Frame(tw);
                stats.Present(tv + period * 0.5); // shown from the next vblank: every frame lands in its own N-vblank slot
            }
            return new Outcome(rMin, rMax, qMin, qMax, dev.Underrun, dev.Overflow, stats.Analyze(refresh, interval, 0), maxStep, locked, interval);
        }

        // timer pacing (the previous behaviour; still used when the refresh does not match): frame times from the clock,
        // nudged +-2% by the audio queue, Sleep(1)-granular wake-ups; each frame is shown from the vblank after its present
        double next = 0;
        while (next < end)
        {
            double wake = next + rng.NextDouble() * 0.001;
            pacer.Update(false, fps);
            Frame(wake);
            stats.Present(wake + 0.002); // ~2 ms to blit and present
            double err = (dev.Measured(wake, quantum) - target) / target;
            next += 1 / fps * (1 + Math.Clamp(err * 0.02, -0.02, 0.02));
        }
        // expected cadence: round(refresh / fps) vblanks per frame (120 Hz: 2; 144 Hz: 2, so every 3-vblank frame counts as judder)
        return new Outcome(rMin, rMax, qMin, qMax, dev.Underrun, dev.Overflow, stats.Analyze(refresh, Math.Max(1, (int)Math.Round(refresh / fps)), 0), maxStep, locked, 0);
    }

    public static int Run(string[] args)
    {
        double minutes = args.Length > 1 && double.TryParse(args[1], System.Globalization.CultureInfo.InvariantCulture, out var m) ? m : 10;
        const double Ntsc = 60.0988, Pal = 50.0070;
        var cases = new (double Hz, double Fps, string Game, double Drift)[]
        {
            (59.94, Ntsc, "NTSC", 0), (60, Ntsc, "NTSC", 0), (60.1, Ntsc, "NTSC", 0), (50, Pal, "PAL", 0),
            (120, Ntsc, "NTSC", 0), (144, Ntsc, "NTSC", 0),
            (60, Ntsc, "NTSC", +150e-6), (59.94, Ntsc, "NTSC", -150e-6), // audio clock +-150 ppm off the vsync clock
        };
        foreach (var cfg in Configs) RunConfig(cfg, minutes, cases);
        Console.WriteLine(_fail == 0 ? "pacingsim: ALL PASS" : $"pacingsim: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void RunConfig(AudioCfg cfg, double minutes, (double Hz, double Fps, string Game, double Drift)[] cases)
    {
        Console.WriteLine($"pacingsim: {cfg.Name}: {minutes} simulated minutes per case, queue target {cfg.Target} samples");
        int seed = 1;
        foreach (var c in cases)
        {
            string name = $"{c.Hz} Hz / {c.Game}{(c.Drift != 0 ? $" drift {c.Drift * 1e6:+0;-0}ppm" : "")}";
            var before = Simulate(c.Hz, c.Fps, minutes, false, c.Drift, seed, cfg);
            var after = Simulate(c.Hz, c.Fps, minutes, true, c.Drift, seed++, cfg);
            Console.WriteLine($"  {name}");
            Console.WriteLine($"    before (timer): {before.Stats.Drops} dropped, {before.Stats.Repeats} repeated vblanks, underrun {before.Underrun:0} smp");
            Console.WriteLine($"    after ({(after.Locked ? $"vsync-locked N={after.Interval}" : "timer")}): {after.Stats.Drops} dropped, {after.Stats.Repeats} repeated vblanks, " +
                              $"ratio {after.RatioMin:0.00000}..{after.RatioMax:0.00000}, queue {after.QMin:0}..{after.QMax:0}, underrun {after.Underrun:0}, overflow {after.Overflow:0}");
            bool expectLock = FramePacer.LockInterval(c.Hz, c.Fps) > 0;
            Check(name + ": lock decision", after.Locked == expectLock && (c.Hz != 144 || !after.Locked), expectLock ? $"locked, N={after.Interval}" : "timer (no whole multiple)");
            Check(name + ": no dropped frames", after.Stats.Drops == 0, $"{after.Stats.Drops}");
            if (after.Locked) Check(name + ": no repeated vblanks", after.Stats.Repeats == 0, $"{after.Stats.Repeats}");
            Check(name + ": ratio within +-0.5%", after.RatioMin >= 0.995 - 1e-12 && after.RatioMax <= 1.005 + 1e-12, $"{after.RatioMin:0.00000}..{after.RatioMax:0.00000}");
            Check(name + ": queue bounded, no underrun", after.Underrun == 0 && after.Overflow == 0 && (!after.Locked || (after.QMin > 0.25 * cfg.Target && after.QMax < 1.75 * cfg.Target)),
                $"{after.QMin:0}..{after.QMax:0} (target {cfg.Target})");
            Check(name + ": continuous audio", after.MaxStep < 1.05 * Math.PI * 1000 / _rate, $"max step {after.MaxStep:0.0000} (1 kHz sine: {Math.PI * 1000 / _rate:0.0000})");
        }
    }
}
