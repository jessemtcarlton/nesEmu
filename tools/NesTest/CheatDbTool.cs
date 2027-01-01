using System.IO.Compression;
using System.Text;
using NesCore;

/// <summary>
/// Built-in cheat database tools.
/// `chtdbgen &lt;cht folder&gt; &lt;out.txt.gz&gt; [source note]`: bundles one system's libretro-database .cht files into an embedded resource.
/// `chtmatch [--list out.tsv] &lt;folder or file&gt;...`: measures how many ROMs (zip / nes) find a database game by name.
/// `chtdbtest`: database load + matching checks.
/// </summary>
static class CheatDbTool
{
    public static int Gen(string[] a)
    {
        if (a.Length < 3) { Console.WriteLine("usage: chtdbgen <cht folder> <out.txt.gz> [source note]"); return 2; }
        // "(Rumbles)" files hold RetroArch rumble triggers, not cheats
        var files = Directory.GetFiles(a[1], "*.cht").Where(f => !Path.GetFileName(f).Contains("(Rumbles)", StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToArray();
        var sb = new StringBuilder();
        sb.Append("# Cheats from libretro-database cht/").Append(Path.GetFileName(Path.TrimEndingDirectorySeparator(a[1]))).Append(", CC-BY-SA 4.0").Append('\n');
        if (a.Length > 3) sb.Append("# ").Append(a[3]).Append('\n');
        foreach (var f in files)
        {
            sb.Append("#@file ").Append(Path.GetFileName(f)).Append('\n');
            var text = File.ReadAllText(f).Replace("\r\n", "\n").Replace('\r', '\n').TrimEnd('\n');
            sb.Append(text).Append('\n');
        }
        var bytes = new UTF8Encoding(false).GetBytes(sb.ToString());
        using (var fs = File.Create(a[2]))
        using (var gz = new GZipStream(fs, CompressionLevel.SmallestSize))
            gz.Write(bytes);
        Console.WriteLine($"chtdbgen: {files.Length} files, {bytes.Length} bytes -> {new FileInfo(a[2]).Length} bytes gzip");
        return 0;
    }

    /// <summary>Names we know for a ROM file: the file name and, for zips, the ROM entry inside.</summary>
    public static string[] NamesFor(string path)
    {
        var names = new List<string> { Path.GetFileName(path) };
        if (path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var z = ZipFile.OpenRead(path);
                var e = z.Entries.FirstOrDefault(x => RomIndexIsRom(x.Name));
                if (e != null) names.Add(e.Name);
            }
            catch { }
        }
        return names.ToArray();
    }

    static bool RomIndexIsRom(string n) => n.EndsWith(".nes", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".fds", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".unf", StringComparison.OrdinalIgnoreCase);

    public static int Match(string[] a)
    {
        string? listOut = null;
        var inputs = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--list" && i + 1 < a.Length) listOut = a[++i];
            else inputs.Add(a[i]);
        }
        if (inputs.Count == 0) inputs.AddRange(new[] { @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)", @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Definitive" });
        Console.WriteLine($"cheat database: {CheatDatabase.Games.Count} games");
        var report = new StringBuilder("file\tscore\thow\tmatch\n");
        foreach (var input in inputs)
        {
            var files = File.Exists(input) ? new[] { input }
                : Directory.GetFiles(input).Where(f => f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".nes", StringComparison.OrdinalIgnoreCase)).OrderBy(f => f).ToArray();
            int matched = 0, licensed = 0, licensedMatched = 0;
            var tiers = new Dictionary<string, int>();
            foreach (var f in files)
            {
                var m = CheatDatabase.Match(NamesFor(f));
                bool ok = m.Count > 0;
                var key = CheatDatabase.ParseName(Path.GetFileName(f));
                bool lic = !key.Unofficial;
                if (lic) licensed++;
                if (ok)
                {
                    matched++;
                    if (lic) licensedMatched++;
                    tiers[m[0].How] = tiers.GetValueOrDefault(m[0].How) + 1;
                }
                report.Append(Path.GetFileName(f)).Append('\t').Append(ok ? m[0].Score : 0).Append('\t').Append(ok ? m[0].How : "-").Append('\t').Append(ok ? m[0].Game.Name : "").Append('\n');
            }
            Console.WriteLine($"{input}: {matched}/{files.Length} matched ({100.0 * matched / Math.Max(1, files.Length):0.0}%); " +
                              $"excluding unlicensed/hack/proto-tagged names {licensedMatched}/{licensed} ({100.0 * licensedMatched / Math.Max(1, licensed):0.0}%)");
            Console.WriteLine("  by tier: " + string.Join(", ", tiers.OrderByDescending(t => t.Value).Select(t => $"{t.Key} {t.Value}")));
        }
        if (listOut != null) { File.WriteAllText(listOut, report.ToString()); Console.WriteLine("list: " + listOut); }
        return 0;
    }

    static int _fail;

    /// <summary>The other systems' bundles: each loads, every game's codes parse with its system's decoder (most of them: the
    /// device types BeamRacer does not take are skipped, docs/site/tools/cheat-codes.md), and a game is found by its name.</summary>
    static void Systems()
    {
        // the least share of a bundle's codes that must decode (the rest are device types not taken, or typing errors in the files)
        var floor = new Dictionary<NesCore.Systems.ConsoleSystem, double>
        {
            [NesCore.Systems.ConsoleSystem.GameBoy] = 0.9, [NesCore.Systems.ConsoleSystem.GameBoyColor] = 0.9,
            [NesCore.Systems.ConsoleSystem.SuperNes] = 0.9, [NesCore.Systems.ConsoleSystem.GameBoyAdvance] = 0.6,
            [NesCore.Systems.ConsoleSystem.MegaDrive] = 0.9, [NesCore.Systems.ConsoleSystem.Sega32X] = 0.8,
            [NesCore.Systems.ConsoleSystem.MasterSystem] = 0.9, [NesCore.Systems.ConsoleSystem.GameGear] = 0.9,
            [NesCore.Systems.ConsoleSystem.Sg1000] = 0.8, [NesCore.Systems.ConsoleSystem.PcEngine] = 0.9,
            [NesCore.Systems.ConsoleSystem.SuperGrafx] = 0.5, [NesCore.Systems.ConsoleSystem.VirtualBoy] = 0.8,
        };
        foreach (var (sys, min) in floor)
        {
            var games = CheatDatabase.GamesOf(sys);
            int total = 0, skipped = 0, files = 0, empty = 0;
            foreach (var g in games)
                foreach (var f in g.Files)
                {
                    files++;
                    string text = CheatDatabase.FileText(f, sys)!;
                    var r = CheatImport.ParseRetroArch(text, sys);
                    total += r.Cheats.Count;
                    skipped += r.Skipped;
                    // entries with no code (placeholders, and RetroArch's own address cheats): not codes of the system
                    empty += System.Text.RegularExpressions.Regex.Count(text, @"cheat\d+_code\s*=\s*""\s*""");
                }
            double share = (double)total / Math.Max(1, total + skipped - empty);
            Check(games.Count > 0 && share >= min, $"{sys}: {games.Count} games, {files} files, {total} cheats read, {skipped - empty} codes skipped, {empty} entries without a code ({100 * share:0.0}% of the codes read, at least {100 * min:0}%)");
            Check(games.All(g => g.System == sys), $"{sys}: the games carry their system");
            if (games.Count > 0)
            {
                var first = games[games.Count / 2];
                var m = CheatDatabase.Match(sys, first.Name + ".zip");
                Check(m.Any(x => x.Game == first), $"{sys}: '{first.Name}.zip' finds its game" + (m.Count > 0 && m[0].Game != first ? $" (best match '{m[0].Game.Name}')" : ""));
                Check(CheatDatabase.Cheats(first).All(c => !c.Enabled), $"{sys}: database cheats come disabled");
            }
        }
        Check(CheatDatabase.GamesOf(NesCore.Systems.ConsoleSystem.Msx).Count == 0 && !CheatDatabase.HasDatabase(NesCore.Systems.ConsoleSystem.Atari8Bit),
            "no database for the systems whose files hold RetroArch address cheats only (MSX, Atari)");
        Check(CheatDatabase.Search(NesCore.Systems.ConsoleSystem.GameBoy, "zzzz qqqq xxxx").Count == 0, "a search with no match finds nothing");
    }
    static void Check(bool ok, string what) { if (!ok) _fail++; Console.WriteLine((ok ? "ok   " : "FAIL ") + what); }

    public static int Test(string[] a)
    {
        Check(CheatDatabase.Games.Count > 1500, $"database loaded: {CheatDatabase.Games.Count} games");
        void Expect(string name, string expected)
        {
            var m = CheatDatabase.Match(name);
            string got = m.Count > 0 ? m[0].Game.Name : "(none)";
            Check(got == expected, $"'{name}' -> '{got}'" + (m.Count > 0 ? $" ({m[0].How}, {m[0].Score})" : "") + (got == expected ? "" : $", expected '{expected}'"));
        }
        void NoMatch(string name)
        {
            var m = CheatDatabase.Match(name);
            Check(m.Count == 0, $"'{name}' has no match" + (m.Count > 0 ? $" (got '{m[0].Game.Name}' {m[0].How})" : ""));
        }
        Expect("Super Mario Bros. 3 (U) (PRG1) [!].nes", "Super Mario Bros. 3 (USA)");
        Expect("Super Mario Bros. 3.zip", "Super Mario Bros. 3 (USA)");
        Expect("Addams Family, The (U).nes", "Addams Family, The (USA)");
        Expect("1943 (U).nes", "1943 - The Battle of Midway (USA)");
        Expect("Legend of Zelda, The (U) (PRG1) [!].nes", CheatDatabase.Match("Legend of Zelda, The (USA)")[0].Game.Name);
        Expect("Mega Man 2 (U).nes", CheatDatabase.Match("Mega Man 2 (USA)")[0].Game.Name);
        // numbers must agree
        var mm3 = CheatDatabase.Match("Mega Man 3 (U).nes");
        Check(mm3.Count > 0 && mm3[0].Game.Name.Contains("Mega Man 3"), "Mega Man 3 -> " + (mm3.Count > 0 ? mm3[0].Game.Name : "none"));
        NoMatch("Totally Unknown Game Title Xyz (U).nes");
        // region preference
        var jp = CheatDatabase.Match("Super Mario Bros. 3 (J).nes");
        Check(jp.Count > 0, "SMB3 (J) matches something: " + (jp.Count > 0 ? jp[0].Game.Name : "none"));
        // cheats parse
        var smb3 = CheatDatabase.Match("Super Mario Bros. 3 (USA)")[0].Game;
        var cheats = CheatDatabase.Cheats(smb3);
        Check(cheats.Count > 50 && cheats.All(c => !c.Enabled), $"SMB3 cheats: {cheats.Count}, none enabled; files {string.Join(" + ", smb3.Files)}");
        Check(cheats.Any(c => c.Parts != null), "multi-code cheats present");
        // whole database parses
        int total = 0, skipped = 0;
        foreach (var g in CheatDatabase.Games)
            foreach (var f in g.Files) { var r = CheatImport.ParseRetroArch(CheatDatabase.FileText(f)!); total += r.Cheats.Count; skipped += r.Skipped; }
        Check(total > 40000, $"whole database parses: {total} cheats, {skipped} entries skipped ({100.0 * skipped / Math.Max(1, total + skipped):0.0}%)");
        var s = CheatDatabase.Search("mario bros 3");
        Check(s.Any(g => g.Name.StartsWith("Super Mario Bros. 3")), "search 'mario bros 3' finds SMB3 (" + s.Count + " results)");
        Systems();
        Console.WriteLine(_fail == 0 ? "chtdbtest: all passed" : $"chtdbtest: {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
