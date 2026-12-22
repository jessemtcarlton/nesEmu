using System.Diagnostics;
using System.Globalization;
using System.Text;
using Feasibility;

// Feasibility benchmarks (docs/site/feasibility.md). Usage:
//   Feasibility [all|selftest|cpu|sched|raster|mpeg|gpu] [--quick] [--json <file>]
// One thread, below-normal priority. "gpu" uses a D3D11 device with no window: a few short frames per test.
string part = "all";
bool quick = false;
string? json = null;
for (int i = 0; i < args.Length; i++)
{
    if (args[i] == "--quick") quick = true;
    else if (args[i] == "--json" && i + 1 < args.Length) json = args[++i];
    else part = args[i];
}
using (var p = Process.GetCurrentProcess()) p.PriorityClass = ProcessPriorityClass.BelowNormal;
var log = new Action<string>(s => Console.WriteLine(s));
log($"Feasibility {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC, {Environment.ProcessorCount} logical CPUs, {Environment.OSVersion}");
log("probe: " + Recompiler.Probe());
var suite = new Suite(log);
if (part != "gpu") suite.RunAll(quick, part == "all" ? null : part);

var gpuJson = new StringBuilder();
if (part is "all" or "gpu")
{
    log("== GPU render stubs (D3D11 compute, offscreen, short capped runs)");
    try
    {
        using var gpu = new GpuBench();
        log("adapter: " + gpu.Adapter);
        var results = gpu.Run(log);
        gpuJson.Append("  \"gpuAdapter\": ").Append(Suite.Q(gpu.Adapter)).Append(",\n  \"gpu\": [");
        for (int i = 0; i < results.Count; i++)
            gpuJson.Append(i == 0 ? "\n" : ",\n").Append(CultureInfo.InvariantCulture,
                $"    {{ \"name\": {Suite.Q(results[i].Name)}, \"ms\": {results[i].Ms:F3}, \"msMin\": {results[i].MsMin:F3}, \"msMax\": {results[i].MsMax:F3}, \"mpix\": {results[i].Mpix:F0} }}");
        gpuJson.Append("\n  ]");
    }
    catch (Exception e) when (e is InvalidOperationException or TimeoutException or SharpGen.Runtime.SharpGenException)
    {
        log("GPU part stopped: " + e.Message);
    }
}
if (json != null)
{
    string machine = $"{Environment.ProcessorCount} logical CPUs, {System.Runtime.InteropServices.RuntimeInformation.OSDescription}";
    File.WriteAllText(json, suite.Json(machine, "desktop, one thread, below-normal priority, other work running", gpuJson.Length > 0 ? gpuJson.ToString() : null));
    log("wrote " + json);
}
return suite.SelftestFailures == 0 ? 0 : 1;
