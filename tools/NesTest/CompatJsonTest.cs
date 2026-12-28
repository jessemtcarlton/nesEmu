using System.Text.Json.Nodes;
using MdCore;

// compatjsontest [--dir <folder>] [--verbose]
//   The compat sweep's documentation data (CompatJson.cs). A collection folder holding a Sega CD disc, the BIOS files (bios_CD_U.bin
//   at the top, bios_CD_E.bin in a "BIOS Files" folder, and two more files firmware-like: us_scd1_9210.bin beside the disc and an
//   unknown name in the folder) is swept with --recursive into segacd.json alone: the BIOS files are not run
//   as Mega Drive games (which would replace md.json). A run that found fewer than half the titles a file holds does not replace the
//   file unless --replace is given. The sweep is in-process (CompatTest.Run) on a disc of SegaCdTestDisc, under --dir (default: the
//   temp folder). Nothing outside that folder is written.
static class CompatJsonTest
{
    public static int Run(string[] a)
    {
        string? dirArg = null;
        bool verbose = false;
        for (int i = 1; i < a.Length; i++)
            switch (a[i])
            {
                case "--dir": dirArg = a[++i]; break;
                case "--verbose": verbose = true; break;
            }
        int failed = 0;
        void Check(bool ok, string what)
        {
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        }
        string root = Path.Combine(dirArg ?? Path.GetTempPath(), "compatjson-" + Environment.ProcessId);
        string input = Path.Combine(root, "in"), output = Path.Combine(root, "out"), refused = Path.Combine(root, "refused");
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            Directory.CreateDirectory(input);
            // the disc as a cue sheet and its track file: the track is the sheet's disc, not a game of its own
            string work = Path.Combine(root, "work");
            Directory.CreateDirectory(work);
            SegaCdTestDisc.WriteDisc(work);
            foreach (var name in new[] { "BRTEST.cue", "BRTEST.bin" }) File.Copy(Path.Combine(work, name), Path.Combine(input, name));
            Directory.Delete(work, recursive: true);
            var bios = new byte[McdBios.Size];
            File.WriteAllBytes(Path.Combine(input, "bios_CD_U.bin"), bios);
            File.WriteAllBytes(Path.Combine(input, "us_scd1_9210.bin"), bios); // a boot ROM under a name the finder knows, beside the disc: not a game
            Directory.CreateDirectory(Path.Combine(input, "BIOS Files"));
            File.WriteAllBytes(Path.Combine(input, "BIOS Files", "bios_CD_E.bin"), bios);
            File.WriteAllBytes(Path.Combine(input, "BIOS Files", "unknown_firmware.bin"), bios); // in a BIOS folder: not a game, whatever its name

            // the sweep with the BIOS files beside the disc, recursively
            int code = CompatTest.Run(["compat", input, "--recursive", "--frames", "60", "--jobs", "1", "--json", output]);
            var written = Directory.Exists(output) ? Directory.GetFiles(output).Select(f => Path.GetFileName(f)).ToArray() : Array.Empty<string>();
            Check(code == 0 && written.Length == 1 && written[0] == "segacd.json",
                $"compat --json on a Sega CD disc with the BIOS files writes only segacd.json (code {code}, files: {string.Join(", ", written)})");
            var seg = File.Exists(Path.Combine(output, "segacd.json")) ? JsonNode.Parse(File.ReadAllText(Path.Combine(output, "segacd.json"))) : null;
            var games = seg?["games"] as JsonArray;
            Check(games is { Count: 1 } && games[0]?["title"]?.GetValue<string>() == "BRTEST",
                $"the one game is the disc ({games?.Count ?? -1} titles)");
            Check(seg?["name"]?.GetValue<string>() == "Sega CD / Mega-CD (built-in BIOS)" && seg?["tool"]?.GetValue<string>().EndsWith(", built-in BIOS", StringComparison.Ordinal) == true,
                "the built-in BIOS set is labelled as such, by name and in the tool text");

            // a run that found fewer than half the titles a file holds is refused, unless --replace
            var ten = Enumerable.Range(1, 10).Select(i => new CompatJson.Entry("Title " + i, "ok", "")).ToList();
            CompatJson.Write(Path.Combine(refused, "md.json"), "md", "Mega Drive", "test", "test", null, ten);
            string before = File.ReadAllText(Path.Combine(refused, "md.json"));
            // a run's result for one Mega Drive ROM; only the number of results matters here
            CompatTest.Result Stub(int i) => new(Path.Combine(input, "game" + i + ".md"), "MD", "", 0, -1, "ok", "", 0, 0, 0, 0, 0, 0, 0, 0, 0);
            bool okSmall = CompatJson.WriteSystems(refused, [Stub(1)], "test");
            Check(!okSmall && File.ReadAllText(Path.Combine(refused, "md.json")) == before,
                "a run of 1 title does not replace a file of 10: refused, the file as it was");
            Check(!CompatJson.WriteSystems(refused, [Stub(1)], "test", replace: false) && File.ReadAllText(Path.Combine(refused, "md.json")) == before,
                "the refusal holds on a second run");
            bool okHalf = CompatJson.WriteSystems(refused, Enumerable.Range(1, 6).Select(Stub).ToList(), "test");
            Check(okHalf && JsonNode.Parse(File.ReadAllText(Path.Combine(refused, "md.json")))?["games"] is JsonArray { Count: 6 },
                "a run of 6 of the 10 titles (not fewer than half) replaces the file");
            CompatJson.Write(Path.Combine(refused, "md.json"), "md", "Mega Drive", "test", "test", null, ten);
            bool forced = CompatJson.WriteSystems(refused, [Stub(1)], "test", replace: true);
            Check(forced && JsonNode.Parse(File.ReadAllText(Path.Combine(refused, "md.json")))?["games"] is JsonArray { Count: 1 },
                "--replace (replace: true) writes the smaller run");
        }
        finally
        {
            try { Directory.Delete(root, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
        Console.WriteLine($"compatjsontest: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }
}
