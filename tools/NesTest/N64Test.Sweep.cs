using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using N64Core;
using NesCore.Display;
using NesCore.Systems;

// n64test --part sweep: every cartridge of a folder (recursively: .z64, .v64, .n64 and zips holding one), each run in a child
// process (--part one) so a crash or a hang of one cartridge ends only its own run; the parent's watchdog kills a child whose
// progress stops. Each cartridge gets a status from what its run shows, and the set's compatibility list is written.
//   NesTest n64test --part sweep --romdir dir [--frames N] [--press N] [--jobs 1-2] [--shots dir] [--json file] [--notes file]
//                   [--only a;b] [--stall seconds]
static partial class N64Test
{
    /// <summary>The RDP's split threads for this run (0: the core's default); the sweep gives each child 2, so two children
    /// use six threads in all.</summary>
    static int _splitThreads;

    // the exception codes that mean a game has crashed into its fault handler (interrupts, TLB misses, syscalls and the
    // coprocessor-unusable exception libultra uses to switch the FPU in lazily are normal)
    static readonly int[] FaultCodes = [Vr4300.ExcMod, Vr4300.ExcAdel, Vr4300.ExcAdes, Vr4300.ExcIbe, Vr4300.ExcDbe, Vr4300.ExcBp,
        Vr4300.ExcRi, Vr4300.ExcOv, Vr4300.ExcTr, Vr4300.ExcFpe, Vr4300.ExcWatch];

    static string FaultName(int code) => code switch
    {
        Vr4300.ExcMod => "TLB modified",
        Vr4300.ExcAdel => "address error (load)",
        Vr4300.ExcAdes => "address error (store)",
        Vr4300.ExcIbe => "bus error (fetch)",
        Vr4300.ExcDbe => "bus error (data)",
        Vr4300.ExcBp => "break",
        Vr4300.ExcRi => "reserved instruction",
        Vr4300.ExcCpu => "coprocessor unusable",
        Vr4300.ExcOv => "overflow",
        Vr4300.ExcTr => "trap",
        Vr4300.ExcFpe => "floating-point",
        Vr4300.ExcWatch => "watch",
        _ => "exception " + code.ToString(CultureInfo.InvariantCulture),
    };

    /// <summary>A cartridge file's ROM: the file, or the N64 ROM inside a zip.</summary>
    static byte[] ReadCartridge(string path)
    {
        var bytes = File.ReadAllBytes(path);
        return RomFiles.IsZip(bytes) ? RomFiles.ExtractRom(bytes, Path.GetFileName(path), Nintendo64.Extensions).Data : bytes;
    }

    static bool IsCartridgeFile(string path)
    {
        string ext = Path.GetExtension(path);
        return ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) || Nintendo64.Extensions.Any(e => e.Equals(ext, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The sweep's verdict on one run: (status, check, why). ok / boots: the picture still changes in the last 600
    /// frames (ok when the game also reads its pads and shows 10 or more pictures); partial: it stopped changing before that;
    /// fails: no picture, an emulator error, a hang.</summary>
    internal static (string Status, string Check, string Why) Classify(int frames, int wanted, int pictures, int lastChange, long padReads,
        string error, string faults, bool hung)
    {
        if (hung) return ("fails", "hang", "the emulator stopped making frames");
        if (error.Length > 0) return ("fails", "fail", "emulator error: " + error);
        if (pictures == 0) return ("fails", "fail", faults.Length > 0 ? "no picture; the game crashed (" + faults + ")" : "no picture");
        bool moving = lastChange >= frames - 600 && frames >= wanted;
        if (!moving)
            return ("fails", "partial", string.Create(CultureInfo.InvariantCulture, $"the picture stops changing at frame {lastChange}")
                + (faults.Length > 0 ? " after a crash (" + faults + ")" : ""));
        if (padReads == 0 || pictures < 10)
            return ("flagged", "boots", padReads == 0 ? "the picture changes but the game never reads its pads" : "only a few different pictures");
        return ("ok", "ok", "");
    }

    sealed class SweepEntry
    {
        public string Title { get; set; } = "";
        public string File { get; set; } = "";
        public string Code { get; set; } = "";
        public string Cic { get; set; } = "";
        public string Save { get; set; } = "";
        public string Header { get; set; } = "";
        public int Frames { get; set; }
        public int Pictures { get; set; }
        public int LastChange { get; set; }
        public double Fps { get; set; }
        public long RspFrames { get; set; }
        public long RdpFrames { get; set; }
        public long PadReads { get; set; }
        public long ForcedFrames { get; set; }
        public string Faults { get; set; } = "";
        public string Error { get; set; } = "";
        public string Reason { get; set; } = "";
        public string Profile { get; set; } = "";
        public bool Hung { get; set; }
    }

    static readonly JsonSerializerOptions SweepJson = new() { WriteIndented = false };

    static int SweepMain(string part, string[] a, List<string> roms, string? romDir, int frames, int press, string? shots, string? json, string? notes)
    {
        int jobs = 2, stall = 120;
        string? outFile = null;
        var only = new List<string>();
        for (int i = 1; i + 1 < a.Length; i++)
            switch (a[i])
            {
                case "--jobs": jobs = Math.Clamp(int.Parse(a[++i], Inv), 1, 2); break;
                case "--out": outFile = a[++i]; break;
                case "--split": _splitThreads = Math.Clamp(int.Parse(a[++i], Inv), 1, 4); break;
                case "--stall": stall = Math.Max(10, int.Parse(a[++i], Inv)); break;
                case "--only": only.AddRange(a[++i].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
            }
        if (part == "one") return SweepChild(roms, frames, press, shots, outFile);
        if (romDir == null || !Directory.Exists(romDir)) { Console.WriteLine("FAIL  sweep: --romdir folder needed"); return 1; }
        var files = Directory.EnumerateFiles(romDir, "*", SearchOption.AllDirectories).Where(IsCartridgeFile)
            .Where(f => only.Count == 0 || only.Contains(Path.GetFileNameWithoutExtension(f), StringComparer.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        Console.WriteLine($"SWEEP {files.Count} cartridges in {romDir}, {frames} frames each, {Limits.Jobs(jobs)} at a time");
        string tmp = Path.Combine(Path.GetTempPath(), "n64sweep-" + Environment.ProcessId.ToString(Inv));
        Directory.CreateDirectory(tmp);
        var results = new SweepEntry[files.Count];
        var seen = ReadNotes(notes);
        var sw = Stopwatch.StartNew();
        int done = 0;
        Limits.ForEach(Enumerable.Range(0, files.Count), jobs, i =>
        {
            results[i] = RunChild(files[i], tmp, i, frames, press, shots, stall);
            var r = results[i];
            var (status, check, why) = Verdict(r, frames, seen);
            int n = Interlocked.Increment(ref done);
            Console.WriteLine(string.Create(Inv, $"[{n}/{files.Count}] {status,-8} {check,-8} {r.Title} [{r.Code}, CIC {r.Cic.Replace("Cic", "", StringComparison.Ordinal)}, save {r.Save}]: "
                + $"{r.Pictures} pictures, last change {r.LastChange}, {r.PadReads} pad reads, {r.Fps:0.0} fps{(why.Length > 0 ? "; " + why : "")}"));
        });
        try { Directory.Delete(tmp, true); } catch (IOException) { /* best-effort cleanup of the children's result files */ }
        var tally = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var lines = new List<string>();
        foreach (var r in results)
        {
            var (status, check, why) = Verdict(r, frames, seen);
            tally[check] = tally.GetValueOrDefault(check) + 1;
            lines.Add(string.Join('\t', r.Title, status, check, r.Code, r.Cic, r.Save, r.Pictures.ToString(Inv), r.LastChange.ToString(Inv),
                r.PadReads.ToString(Inv), r.Fps.ToString("0.0", Inv), why, r.Faults, r.Profile));
        }
        Console.WriteLine($"SWEEP done in {sw.Elapsed.TotalMinutes:0.0} min: " + string.Join(", ", tally.Select(kv => $"{kv.Value} {kv.Key}")));
        if (shots != null)
        {
            File.WriteAllLines(Path.Combine(shots, "sweep.tsv"), lines);
            ContactSheets(shots, results);
        }
        if (json != null) WriteSweepJson(json, results, frames, press, seen);
        return 0;
    }

    /// <summary><see cref="Classify"/>, except that a cartridge the notes mark "unsupported" (it needs hardware the core does not
    /// have: the 64DD, the Voice Recognition Unit) is listed so, with the note as its reason.</summary>
    static (string Status, string Check, string Why) Verdict(SweepEntry r, int frames, Dictionary<string, (string Stage, string Seen)> seen) =>
        seen.TryGetValue(r.Title, out var n) && n.Stage == "unsupported"
            ? ("unsupported", "unsupported", n.Seen)
            : Classify(r.Frames, frames, r.Pictures, r.LastChange, r.PadReads, r.Error, r.Faults, r.Hung);

    static Dictionary<string, (string Stage, string Seen)> ReadNotes(string? path)
    {
        var notes = new Dictionary<string, (string Stage, string Seen)>(StringComparer.OrdinalIgnoreCase);
        if (path != null && File.Exists(path))
            foreach (var line in File.ReadAllLines(path))
            {
                var p = line.Split('\t');
                if (p.Length >= 3 && !line.StartsWith('#')) notes[p[0]] = (p[1], p[2]);
            }
        return notes;
    }

    static SweepEntry RunChild(string file, string tmp, int index, int frames, int press, string? shots, int stall)
    {
        string title = Path.GetFileNameWithoutExtension(file);
        string outFile = Path.Combine(tmp, index.ToString(Inv) + ".json");
        var psi = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var s in new[] { "n64test", "--part", "one", "--rom", file, "--frames", frames.ToString(Inv), "--press", press.ToString(Inv),
                     "--out", outFile, "--split", "2" })
            psi.ArgumentList.Add(s);
        if (shots != null) { psi.ArgumentList.Add("--shots"); psi.ArgumentList.Add(shots); }
        if (_noExpansion) psi.ArgumentList.Add("--noexp");
        psi.Environment["NES_TEST_THREADS"] = "1";
        psi.Environment["NES_TEST_MEM_MB"] = "1536";
        using var p = Process.Start(psi)!;
        int lastFrame = 0;
        long lastTick = Environment.TickCount64;
        var errors = new StringBuilder();
        p.OutputDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            if (e.Data.StartsWith("PROGRESS ", StringComparison.Ordinal) && int.TryParse(e.Data.AsSpan(9), Inv, out int fr))
            {
                Volatile.Write(ref lastFrame, fr);
                Interlocked.Exchange(ref lastTick, Environment.TickCount64);
            }
        };
        p.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (errors) if (errors.Length < 600) errors.Append(e.Data).Append(' '); };
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        bool hung = false;
        while (!p.WaitForExit(1000))
            if (Environment.TickCount64 - Interlocked.Read(ref lastTick) > stall * 1000L)
            {
                hung = true;
                try { p.Kill(true); } catch (InvalidOperationException) { /* it ended meanwhile */ }
                p.WaitForExit();
                break;
            }
        p.WaitForExit();
        if (!hung && File.Exists(outFile))
        {
            var r = JsonSerializer.Deserialize<SweepEntry>(File.ReadAllText(outFile), SweepJson)!;
            r.File = file;
            return r;
        }
        string why;
        lock (errors) why = hung ? $"no progress for {stall} s after frame {Volatile.Read(ref lastFrame)}" : $"the run ended with exit code {p.ExitCode}: {errors.ToString().Trim()}";
        return new SweepEntry { Title = title, File = file, Code = "?", Cic = "?", Save = "?", Frames = Volatile.Read(ref lastFrame), Hung = hung, Error = hung ? "" : why, Reason = why };
    }

    static int SweepChild(List<string> roms, int frames, int press, string? shots, string? outFile)
    {
        if (roms.Count != 1 || outFile == null) { Console.WriteLine("FAIL  --part one needs one --rom and --out"); return 1; }
        _progress = f => Console.WriteLine("PROGRESS " + f.ToString(Inv));
        var r = BootOne(roms[0], frames, shots, press, noCache: false, sync: false, skipIpl3: false);
        var e = new SweepEntry
        {
            Title = r.Title, Code = r.Code, Cic = r.Cic, Save = r.Save, Header = r.Header, Frames = r.Frames, Pictures = r.Pictures,
            LastChange = r.LastChange, Fps = Math.Round(r.Fps, 1), RspFrames = r.RspFrames, RdpFrames = r.RdpFrames, PadReads = r.PadReads,
            ForcedFrames = r.ForcedFrames, Faults = r.Faults, Error = r.Stage == "load error" ? "load error: " + r.Reason : r.Error,
            Reason = r.Reason, Profile = r.Profile,
        };
        File.WriteAllText(outFile, JsonSerializer.Serialize(e, SweepJson));
        // the RDP's worker threads are background threads: the process ends without waiting for them
        return 0;
    }

    static void WriteSweepJson(string path, SweepEntry[] results, int frames, int press, Dictionary<string, (string Stage, string Seen)> seen)
    {
        var w = new StringBuilder();
        w.Append("{\n  \"set\": \"n64\",\n  \"name\": \"Nintendo 64\",\n  \"date\": \"").Append(DateTime.UtcNow.ToString("yyyy-MM-dd", Inv))
            .Append("\",\n  \"tool\": ").Append(Q(string.Create(Inv, $"NesTest n64test --part sweep, {frames} frames per cartridge in a child process of its own, booted through the cartridge's own IPL3 (CIC 6105 and unknown IPL3s past it)")
                + (press > 0 ? string.Create(Inv, $", Start and A pressed in turn from frame {press}") : "")
                + "; ok: the picture still changes in the last 600 frames and the game reads its pads; partial: the picture stops; fps headless, two cartridges at a time on a shared PC (rough)"))
            .Append(",\n  \"source\": \"NesTest n64test --part sweep --json\",\n  \"games\": [\n");
        var ordered = results.OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            var r = ordered[i];
            var (status, check, why) = Verdict(r, frames, seen);
            string reason = r.Hung || r.Error.Length > 0 && r.Pictures == 0 && r.Code == "?"
                ? why
                : string.Create(Inv, $"{r.Frames} frames: CIC {r.Cic.Replace("Cic", "", StringComparison.Ordinal)}, save {r.Save}; {r.Pictures} distinct pictures, last change at frame {r.LastChange}, "
                    + $"RSP ran in {r.RspFrames} frames, {r.RdpFrames} RDP frames, {r.PadReads} pad reads")
                    + (r.ForcedFrames > 0 ? string.Create(Inv, $", {r.ForcedFrames} frames without a VI wrap") : "")
                    + (r.Faults.Length > 0 ? "; exceptions: " + r.Faults : "")
                    + (why.Length > 0 ? "; " + why : "")
                    + string.Create(Inv, $"; {r.Fps:0.0} fps headless");
            if (seen.TryGetValue(r.Title, out var n)) reason += "; seen: " + n.Seen;
            w.Append("    {\n      \"title\": ").Append(Q(r.Title)).Append(",\n      \"status\": ").Append(Q(status))
                .Append(",\n      \"check\": ").Append(Q(check)).Append(",\n      \"reason\": ").Append(Q(reason)).Append("\n    }")
                .Append(i + 1 < ordered.Count ? ",\n" : "\n");
        }
        w.Append("  ]\n}\n");
        File.WriteAllText(path, w.ToString());
    }

    /// <summary>Pages of small pictures for a person to look through: each cartridge's pictures at frames 600, 1200 and the
    /// last, 24 cartridges a page, from the --shots folder (not the repository).</summary>
    static void ContactSheets(string shots, SweepEntry[] results)
    {
        const int tw = 160, th = 120, perPage = 24, cols = 3;
        var ordered = results.OrderBy(r => r.Title, StringComparer.OrdinalIgnoreCase).ToList();
        for (int page = 0; page * perPage < ordered.Count; page++)
        {
            int rows = Math.Min(perPage, ordered.Count - page * perPage);
            int gw = tw * cols * 2 + 8, gh = th * ((rows + 1) / 2);
            var img = new uint[gw * gh];
            for (int k = 0; k < rows; k++)
            {
                var r = ordered[page * perPage + k];
                string dir = Path.Combine(shots, Sanitize(r.Title));
                var pics = Directory.Exists(dir) ? Directory.GetFiles(dir, "f*.png").Order(StringComparer.Ordinal).ToList() : [];
                string[] pick = pics.Count == 0 ? [] : [pics[Math.Min(1, pics.Count - 1)], pics[Math.Min(3, pics.Count - 1)], pics[^1]];
                int ox = (k & 1) * (tw * cols + 8), oy = (k >> 1) * th;
                for (int c = 0; c < pick.Length; c++)
                {
                    var px = PngReader.Decode(File.ReadAllBytes(pick[c]), out int w, out int h);
                    for (int y = 0; y < th - 2; y++)
                        for (int x = 0; x < tw - 2; x++)
                            img[(oy + y) * gw + ox + c * tw + x] = px[(y * h / (th - 2)) * w + x * w / (tw - 2)];
                }
            }
            PngWriter.Save(Path.Combine(shots, $"sheet{page + 1:D2}.png"), img, gw, gh);
            File.WriteAllLines(Path.Combine(shots, $"sheet{page + 1:D2}.txt"),
                ordered.Skip(page * perPage).Take(rows).Select((r, k) => $"{(k >> 1) + 1}{((k & 1) == 0 ? "L" : "R")} {r.Title}"));
        }
    }
}
