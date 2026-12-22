using System.Diagnostics;
using System.Globalization;

namespace Feasibility;

/// <summary>A device a scheduler keeps in step with the CPU: catching up costs a call, its time arithmetic and, now and
/// then, an event (a counter wrapping, an interrupt line changing), as our cores' timers and video units do.</summary>
public sealed class StubDevice
{
    long _at, _next;
    readonly int _period;
    uint _state;
    public int Events;

    public StubDevice(int period) { _period = period; _next = period; }

    public void Run(long until)
    {
        if (until <= _at) return;
        _state += (uint)(until - _at);
        _at = until;
        while (_at >= _next)
        {
            _next += _period;
            _state = _state * 1664525 + 1013904223;
            Events++;
        }
    }
}

/// <summary>Scheduler overhead: a CPU kernel run in slices of 1 instruction, 64 cycles, 1000 cycles or a scanline, with N
/// devices caught up after every slice; also two CPUs in lockstep (the Saturn's SH-2s, the PS2's EE and IOP).</summary>
public static class SchedSuite
{
    public sealed class Result
    {
        public required string Name { get; init; }
        public double Mips, Relative;
        public string Line() => string.Create(CultureInfo.InvariantCulture, $"{Name,-52} {Mips,8:F1} MIPS  {Relative * 100,5:F0} % of unsynchronised");
    }

    /// <summary>Runs <paramref name="kernel"/> on <paramref name="engine"/> for about <paramref name="seconds"/> per point.</summary>
    public static List<Result> Run(CpuKernel kernel, Engine engine, int scanline, double seconds, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(kernel);
        ArgumentNullException.ThrowIfNull(log);
        var results = new List<Result>();
        double baseline = 0;
        var points = new List<(string Name, int Slice, int Devices)> { ("unsynchronised", 0, 0) };
        foreach (int devices in new[] { 1, 4, 8 })
        {
            points.Add(($"per instruction, {devices} devices", 1, devices));
            points.Add(($"every 64 cycles, {devices} devices", 64, devices));
            points.Add(($"every 1000 cycles, {devices} devices", 1000, devices));
            points.Add(($"per scanline ({scanline} cycles), {devices} devices", scanline, devices));
        }
        foreach (var (name, slice, count) in points)
        {
            var body = ProgramGen.Generate(kernel.Mix, kernel.BodyOps, 77);
            var m = new Machine(kernel.NewIsa!(), kernel.NewEncoder!(), body, 1 << 30, engine, slice == 1 ? 1 : 64);
            var devices = new StubDevice[count];
            for (int i = 0; i < count; i++) devices[i] = new StubDevice(97 + 31 * i);
            // warm up, then time
            Step(m, devices, slice, 2_000_000);
            var sw = Stopwatch.StartNew();
            long i0 = m.Instructions;
            long cycles = 0;
            do { Step(m, devices, slice, 1_000_000); cycles += 1_000_000; }
            while (sw.Elapsed.TotalSeconds < seconds);
            double mips = (m.Instructions - i0) / sw.Elapsed.TotalSeconds / 1e6;
            if (slice == 0) baseline = mips;
            var r = new Result { Name = $"{kernel.Id} {engine}: {name}", Mips = mips, Relative = baseline > 0 ? mips / baseline : 1 };
            results.Add(r);
            log(r.Line());
        }
        return results;
    }

    static void Step(Machine m, StubDevice[] devices, int slice, long cycles)
    {
        long end = m.Time + cycles;
        if (slice == 0) { m.Run(end); return; }
        while (m.Time < end)
        {
            m.Run(m.Time + slice);
            long now = m.Time;
            foreach (var d in devices) d.Run(now);
        }
    }

    /// <summary>Two Sh2Core CPUs in lockstep at a slice length (the Saturn's master and slave SH-2): MIPS of both together.</summary>
    public static List<Result> DualSh2(double seconds, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var results = new List<Result>();
        double baseline = 0;
        var k = Array.Find(CpuSuite.Kernels, x => x.Id == "sh2")!;
        foreach (int slice in new[] { 100_000, 1000, 64, 16, 4, 1 })
        {
            var body = ProgramGen.Generate(k.Mix, k.BodyOps, 77);
            var a = new Machine("sh2", new ShEncoder(false), body, 1 << 30);
            var b = new Machine("sh2", new ShEncoder(false), ProgramGen.Generate(k.Mix, k.BodyOps, 78), 1 << 30);
            void Go(long cycles)
            {
                long end = a.Time + cycles;
                while (a.Time < end)
                {
                    long to = a.Time + slice;
                    a.Run(to);
                    b.Run(to);
                }
            }
            Go(1_000_000);
            var sw = Stopwatch.StartNew();
            long i0 = a.Instructions + b.Instructions;
            do Go(500_000); while (sw.Elapsed.TotalSeconds < seconds);
            double mips = (a.Instructions + b.Instructions - i0) / sw.Elapsed.TotalSeconds / 1e6;
            if (baseline == 0) baseline = mips;
            var r = new Result { Name = $"2x Sh2Core lockstep, slice {slice} cycles", Mips = mips, Relative = mips / baseline };
            results.Add(r);
            log(r.Line());
        }
        return results;
    }
}
