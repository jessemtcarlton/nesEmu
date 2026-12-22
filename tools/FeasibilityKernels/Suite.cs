using System.Globalization;
using System.Text;

namespace Feasibility;

/// <summary>Runs the benchmark parts shared by the desktop tool and the Android app, collecting the results.</summary>
public sealed class Suite
{
    public readonly List<CpuResult> Cpu = [];
    public readonly List<SchedSuite.Result> Sched = [];
    public readonly List<RasterCpu.Result> Raster = [];
    public readonly List<Mpeg1Kernel.Result> Mpeg = [];
    public int SelftestFailures;
    readonly Action<string> _log;

    public Suite(Action<string> log) => _log = log;

    /// <summary>Selftest, CPU kernels, scheduler, CPU render and MPEG-1; <paramref name="quick"/> runs fewer and shorter
    /// repetitions (phones, the Android emulator).</summary>
    public void RunAll(bool quick, string? only = null)
    {
        _log("runtime: " + Recompiler.RuntimeReport());
        if (only is null or "selftest")
        {
            _log("== selftest: engines agree, decoders against known answers and Sh2Core");
            SelftestFailures = CpuSuite.Selftest(_log);
            _log($"selftest failures: {SelftestFailures}");
        }
        if (only is null or "cpu") RunCpu(quick ? 3 : 7, quick ? 0.15 : 0.3);
        if (only is null or "sched") RunSched(quick ? 0.15 : 0.4);
        if (only is null or "raster")
        {
            _log("== CPU render kernels (one thread)");
            Raster.AddRange(RasterCpu.Run(quick ? 3 : 7, _log));
        }
        if (only is null or "mpeg")
        {
            _log("== MPEG-1 video decode kernel (one thread)");
            Mpeg.AddRange(Mpeg1Kernel.Run(quick ? 5 : 15, _log));
        }
    }

    public void RunCpu(int reps, double seconds)
    {
        _log("== CPU kernels: guest MIPS (median of runs, min-max), guest MHz of emulated time per second, cycles per instruction");
        foreach (var k in CpuSuite.Kernels)
        {
            foreach (var e in CpuSuite.EnginesOf(k))
            {
                try
                {
                    var r = CpuSuite.Measure(k, e, reps, seconds);
                    Cpu.Add(r);
                    _log(r.Line());
                }
                catch (Exception x) when (x is PlatformNotSupportedException or NotSupportedException or InvalidProgramException)
                {
                    // where code cannot be generated at run time (an AOT-only runtime) the recompiler says so here
                    _log($"{k.Id,-8} {e,-12} not available: {x.GetType().Name}: {x.Message}");
                }
            }
        }
    }

    public void RunSched(double seconds)
    {
        _log("== scheduler: R3000A kernel in slices, N devices caught up after each slice");
        var k = Array.Find(CpuSuite.Kernels, x => x.Id == "r3000a")!;
        // the PS1's scanline: 33.8688 MHz / (59.94 Hz x 263 lines) = 2148 cycles
        Sched.AddRange(SchedSuite.Run(k, Engine.Interpreter, 2148, seconds, _log));
        Sched.AddRange(SchedSuite.Run(k, Engine.Recompiler, 2148, seconds, _log));
        _log("== scheduler: two SH-2s in lockstep (Saturn)");
        Sched.AddRange(SchedSuite.DualSh2(seconds, _log));
    }

    /// <summary>The results as JSON (docs/site/data/feasibility).</summary>
    public string Json(string machine, string note, string? extra = null)
    {
        var sb = new StringBuilder();
        var ci = CultureInfo.InvariantCulture;
        sb.Append("{\n  \"machine\": ").Append(Q(machine)).Append(",\n  \"note\": ").Append(Q(note));
        sb.Append(",\n  \"runtime\": ").Append(Q(Recompiler.RuntimeReport()));
        sb.Append(",\n  \"selftestFailures\": ").Append(SelftestFailures);
        sb.Append(",\n  \"cpu\": [");
        for (int i = 0; i < Cpu.Count; i++)
        {
            var r = Cpu[i];
            sb.Append(i == 0 ? "\n" : ",\n").Append(ci, $"    {{ \"kernel\": {Q(r.Kernel)}, \"engine\": {Q(r.Engine.ToString())}, \"mips\": {r.Mips:F1}, \"mipsMin\": {r.MipsMin:F1}, \"mipsMax\": {r.MipsMax:F1}, \"guestMHz\": {r.Mhz:F1}, \"cpi\": {r.Cpi:F2} }}");
        }
        sb.Append("\n  ],\n  \"sched\": [");
        for (int i = 0; i < Sched.Count; i++)
            sb.Append(i == 0 ? "\n" : ",\n").Append(ci, $"    {{ \"name\": {Q(Sched[i].Name)}, \"mips\": {Sched[i].Mips:F1}, \"relative\": {Sched[i].Relative:F3} }}");
        sb.Append("\n  ],\n  \"raster\": [");
        for (int i = 0; i < Raster.Count; i++)
            sb.Append(i == 0 ? "\n" : ",\n").Append(ci, $"    {{ \"name\": {Q(Raster[i].Name)}, \"mpix\": {Raster[i].Mpix:F1}, \"mpixMin\": {Raster[i].MpixMin:F1}, \"mpixMax\": {Raster[i].MpixMax:F1}, \"mprims\": {Raster[i].Mprims:F3} }}");
        sb.Append("\n  ],\n  \"mpeg\": [");
        for (int i = 0; i < Mpeg.Count; i++)
            sb.Append(i == 0 ? "\n" : ",\n").Append(ci, $"    {{ \"name\": {Q(Mpeg[i].Name)}, \"ms\": {Mpeg[i].Ms:F2}, \"msMin\": {Mpeg[i].MsMin:F2}, \"msMax\": {Mpeg[i].MsMax:F2} }}");
        sb.Append("\n  ]");
        if (extra != null) sb.Append(",\n").Append(extra);
        sb.Append("\n}\n");
        return sb.ToString();
    }

    public static string Q(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
