using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using NesCore;

/// <summary>
/// Regression baseline: per-ROM hashes of CPU RAM + screen color indices at fixed frames under the diff harness's scripted input.
///   NesTest baseline record &lt;baseline.json&gt; [--list roms.txt] [--frames 600,1800,3000] [--lib dir] [--testroms dir] [--jobs N]
///   NesTest baseline check  &lt;baseline.json&gt; [--lib dir] [--testroms dir] [--jobs N] [--only lib|test]
///   NesTest baseline pick   &lt;roms.txt&gt; [--count 300] [--lib dir]        (choose a mapper-diverse game list from the library)
///   NesTest baseline testlist &lt;roms.txt&gt; [--testroms dir]                  (every .nes under the test ROM root)
/// ROMs are named "lib:&lt;path relative to the library root&gt;" or "test:&lt;path relative to the test ROM root&gt;". Roots default to
/// $NES_LIB or the local library, and $NES_TESTROMS or ./testroms. ROMs whose file is missing are reported and skipped (CI has no
/// library). check exits 1 when any present ROM's hashes changed (or it now fails to load / loaded before).
/// </summary>
static class Baseline
{
    const string DefaultLib = @"X:\Emulators\Console\NES\Roms";

    sealed class Roots
    {
        public string Lib = Environment.GetEnvironmentVariable("NES_LIB") ?? DefaultLib;
        public string Test = Environment.GetEnvironmentVariable("NES_TESTROMS") ?? "testroms";
        public string? Resolve(string id)
        {
            int c = id.IndexOf(':');
            if (c < 0) return null;
            string root = id[..c] switch { "lib" => Lib, "test" => Test, _ => "" };
            return root.Length == 0 ? null : Path.Combine(root, id[(c + 1)..].Replace('/', Path.DirectorySeparatorChar));
        }
    }

    public static int Run(string[] a)
    {
        if (a.Length < 3) { Console.WriteLine("usage: baseline record|check|pick|testlist <file> [options]"); return 2; }
        string cmd = a[1], file = a[2];
        var roots = new Roots();
        string? list = null, only = null; int[] frames = { 600, 1800, 3000 }; int jobs = Environment.ProcessorCount, count = 300;
        for (int i = 3; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--list": list = a[++i]; break;
                case "--frames": frames = a[++i].Split(',').Select(int.Parse).OrderBy(x => x).ToArray(); break;
                case "--lib": roots.Lib = a[++i]; break;
                case "--testroms": roots.Test = a[++i]; break;
                case "--jobs": jobs = int.Parse(a[++i]); break;
                case "--count": count = int.Parse(a[++i]); break;
                case "--only": only = a[++i]; break;
            }
        }
        return cmd switch
        {
            "record" => Record(file, list, frames, roots, jobs),
            "check" => Check(file, roots, jobs, only),
            "pick" => Pick(file, roots, count, jobs),
            "testlist" => TestList(file, roots),
            _ => 2,
        };
    }

    /// <summary>Hashes at the requested frames ("ramhash:screenhash" per frame) or "error: ..." when the ROM does not load/run.</summary>
    static (int mapper, Dictionary<int, string> h, string? err) Hash(string path, int[] frames)
    {
        try
        {
            int n = frames.Max();
            var input = new byte[n + 2];
            for (int f = 0; f < input.Length; f++) input[f] = DiffTest.DefaultInput(f);
            var r = DiffTest.RunOurs(path, null, input, n, only: frames.ToHashSet());
            return (r.Mapper, frames.ToDictionary(f => f, f => $"{r.Ram[f]:x8}:{r.Scr[f]:x8}"), null);
        }
        catch (Exception ex) { return (-1, new(), ex.GetType().Name + ": " + ex.Message); }
    }

    static int Record(string file, string? list, int[] frames, Roots roots, int jobs)
    {
        List<string> ids;
        if (list != null) ids = File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).Distinct().ToList();
        else if (File.Exists(file)) ids = JsonNode.Parse(File.ReadAllText(file))!["roms"]!.AsObject().Select(kv => kv.Key).ToList();
        else { Console.WriteLine("record: --list required for a new baseline"); return 2; }
        var res = new ConcurrentDictionary<string, JsonObject>();
        var sw = Stopwatch.StartNew();
        int missing = 0;
        Parallel.ForEach(ids, new ParallelOptions { MaxDegreeOfParallelism = jobs }, id =>
        {
            var p = roots.Resolve(id);
            if (p == null || !File.Exists(p)) { Interlocked.Increment(ref missing); Console.WriteLine($"missing {id}"); return; }
            var (m, h, err) = Hash(p, frames);
            var o = new JsonObject();
            if (err != null) o["error"] = err;
            else { o["mapper"] = m; foreach (var (f, v) in h) o[f.ToString()] = v; }
            res[id] = o;
        });
        var roms = new JsonObject();
        foreach (var id in ids.Where(res.ContainsKey).OrderBy(x => x, StringComparer.Ordinal)) roms[id] = res[id];
        var root = new JsonObject
        {
            ["comment"] = "NesTest baseline: FNV-1a of CPU RAM and of the 9-bit screen color indices at scanline 240 dot 0 of each listed frame, DiffTest.DefaultInput on pad 1. Regenerate with `NesTest baseline record <this file>` after an intended behaviour change.",
            ["frames"] = new JsonArray(frames.Select(f => (JsonNode)f).ToArray()),
            ["roms"] = roms,
        };
        File.WriteAllText(file, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }) + "\n");
        Console.WriteLine($"recorded {roms.Count} ROMs ({missing} missing) in {sw.Elapsed.TotalSeconds:F0}s -> {file}");
        return 0;
    }

    static int Check(string file, Roots roots, int jobs, string? only)
    {
        var j = JsonNode.Parse(File.ReadAllText(file))!;
        int[] frames = j["frames"]!.AsArray().Select(x => (int)x!).ToArray();
        var entries = j["roms"]!.AsObject().Where(kv => only == null || kv.Key.StartsWith(only + ":")).Select(kv => (kv.Key, kv.Value!.AsObject())).ToList();
        int same = 0, changed = 0, missing = 0;
        var report = new ConcurrentBag<string>();
        var sw = Stopwatch.StartNew();
        Parallel.ForEach(entries, new ParallelOptions { MaxDegreeOfParallelism = jobs }, e =>
        {
            var (id, exp) = e;
            var p = roots.Resolve(id);
            if (p == null || !File.Exists(p)) { Interlocked.Increment(ref missing); return; }
            var (_, h, err) = Hash(p, frames);
            string? diff = null;
            string? expErr = (string?)exp["error"];
            if (err != null || expErr != null) { if (err != expErr) diff = $"error was '{expErr}' now '{err}'"; }
            else
            {
                var bad = frames.Where(f => (string?)exp[f.ToString()] != h[f]).ToList();
                if (bad.Count > 0) diff = "frames " + string.Join(", ", bad.Select(f => $"{f} ({What((string?)exp[f.ToString()] ?? ":", h[f])})"));
            }
            if (diff == null) Interlocked.Increment(ref same);
            else { Interlocked.Increment(ref changed); report.Add($"CHANGED {id}: {diff}"); }
        });
        foreach (var l in report.OrderBy(x => x)) Console.WriteLine(l);
        Console.WriteLine($"baseline {Path.GetFileName(file)}: {same} same, {changed} changed, {missing} missing (skipped) in {sw.Elapsed.TotalSeconds:F0}s");
        return changed > 0 ? 1 : 0;
    }

    static string What(string was, string now)
    {
        var o = was.Split(':'); var n = now.Split(':');
        bool ram = o[0] != n[0], scr = o.Length < 2 || o[1] != n[1];
        return ram && scr ? "ram+screen" : ram ? "ram" : "screen";
    }

    /// <summary>Picks ~count games: every mapper we support gets at least one ROM (top-level library zips first, then GoodNES "[!]" dumps),
    /// the rest filled round-robin across mappers from the top-level zips.</summary>
    static int Pick(string outFile, Roots roots, int count, int jobs)
    {
        var top = Directory.EnumerateFiles(roots.Lib, "*.zip", SearchOption.TopDirectoryOnly).ToList();
        string good = Path.Combine(roots.Lib, "[NES] - GoodNES V3.23b", "AlphaSorted");
        var goodFiles = Directory.Exists(good)
            ? Directory.EnumerateFiles(good, "*.nes", SearchOption.AllDirectories).Where(f => Path.GetFileName(f).Contains("[!]") && !Path.GetFileName(f).Contains("(Hack")).ToList()
            : new List<string>();
        Console.WriteLine($"pick: scanning {top.Count} top-level zips + {goodFiles.Count} GoodNES [!] dumps");
        var probe = new ConcurrentBag<(string path, bool isTop, int mapper)>();
        Parallel.ForEach(top.Select(p => (p, true)).Concat(goodFiles.Select(p => (p, false))), new ParallelOptions { MaxDegreeOfParallelism = jobs }, t =>
        {
            try
            {
                var nes = new Nes(); var c = Cartridge.Load(nes, t.p);
                if (c.IsFds) return;
                nes.LoadCartridge(c); // throws for unsupported mappers
                probe.Add((t.p, t.Item2, c.MapperNumber));
            }
            catch { }
        });
        var byMapper = probe.GroupBy(x => x.mapper).ToDictionary(g => g.Key, g => g.OrderBy(x => x.isTop ? 0 : 1).ThenBy(x => x.path, StringComparer.OrdinalIgnoreCase).ToList());
        var picked = new List<string>();
        foreach (var (m, l) in byMapper.OrderBy(kv => kv.Key)) picked.Add(l[0].path);
        var queues = byMapper.ToDictionary(kv => kv.Key, kv => new Queue<string>(kv.Value.Where(x => x.isTop).Select(x => x.path).Where(p => !picked.Contains(p))));
        while (picked.Count < count && queues.Values.Any(q => q.Count > 0))
            foreach (var q in queues.Values.Where(q => q.Count > 0))
                if (picked.Count < count) picked.Add(q.Dequeue());
        var lines = picked.Select(p => "lib:" + Path.GetRelativePath(roots.Lib, p).Replace('\\', '/')).OrderBy(x => x, StringComparer.Ordinal).ToList();
        File.WriteAllLines(outFile, new[] { $"# {lines.Count} ROMs covering {byMapper.Count} mappers (NesTest baseline pick)" }.Concat(lines));
        Console.WriteLine($"pick: {lines.Count} ROMs, {byMapper.Count} mappers -> {outFile}");
        return 0;
    }

    static int TestList(string outFile, Roots roots)
    {
        var lines = Directory.EnumerateFiles(roots.Test, "*.nes", SearchOption.AllDirectories)
            .Select(p => "test:" + Path.GetRelativePath(roots.Test, p).Replace('\\', '/')).OrderBy(x => x, StringComparer.Ordinal).ToList();
        File.WriteAllLines(outFile, lines);
        Console.WriteLine($"testlist: {lines.Count} ROMs -> {outFile}");
        return 0;
    }
}
