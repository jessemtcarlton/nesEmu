using System.Diagnostics;
using System.Text;
using NesCore.Library;

/// <summary>
/// "libtest [folder]": NesCore.Library.RomIndex - CSV parsing (quoting), titles / sort keys / regions, search, filters, sort,
/// favourites keyed by CRC, and the fallback folder scan (temp folder with dummy files). With the real Definitive set present
/// (default X:\Emulators\Console\NES\Roms\Definitive) also checks its per-category counts and a few lookups.
/// </summary>
static class LibraryTest
{
    static int _fail, _pass;
    static void Check(string what, bool ok, string detail = "")
    {
        if (ok) { _pass++; return; }
        _fail++; Console.WriteLine($"FAIL  {what}{(detail.Length > 0 ? ": " + detail : "")}");
    }
    static void Eq<T>(string what, T got, T exp) => Check(what, EqualityComparer<T>.Default.Equals(got, exp), $"expected {exp}, got {got}");

    public static int Run(string[] args)
    {
        string real = args.Length > 1 ? args[1] : @"X:\Emulators\Console\NES\Roms\Definitive";
        Unit();
        Synthetic();
        FallbackScan();
        if (File.Exists(Path.Combine(real, RomIndex.IndexFileName))) Real(real);
        else Console.WriteLine($"libtest: {real}\\index.csv not found, real-set checks skipped");
        Console.WriteLine($"libtest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static void Unit()
    {
        Eq("split zelda", RomIndex.SplitTitle("Legend of Zelda, The (U) (PRG1).nes"), ("Legend of Zelda, The", "(U) (PRG1)"));
        Eq("split translation", RomIndex.SplitTitle("Akira (J) [T+Eng0.995b_DankTrans].nes"), ("Akira", "(J) [T+Eng0.995b_DankTrans]"));
        Eq("split mid tags kept", RomIndex.SplitTitle("San Guo (Orochi) (NJ099) (Ch).nes").title, "San Guo");
        Eq("split no tags", RomIndex.SplitTitle("Tetris.nes"), ("Tetris", ""));
        Eq("split all tags", RomIndex.SplitTitle("(Demo).nes").title, "(Demo)");
        Eq("sort The", RomIndex.SortKey("The Legend of Zelda"), "legend of zelda, the");
        Eq("sort The with subtitle", RomIndex.SortKey("The Addams Family - Pugsley"), "addams family, the - pugsley");
        Eq("sort A", RomIndex.SortKey("A Boy and His Blob"), "boy and his blob, a");
        Eq("sort keeps 'A Ressha'?", RomIndex.SortKey("Abadox"), "abadox");
        Eq("sort punctuation", RomIndex.SortKey("'89 Dennou"), "89 dennou");
        Eq("fold", RomIndex.Fold("Pokémon ÉLAN"), "pokemon elan");
        Eq("region JU", RomIndex.ParseRegion("JU"), RegionGroup.Japan | RegionGroup.Usa);
        Eq("region R,PD", RomIndex.ParseRegion("R,PD"), RegionGroup.Other);
        Eq("region PD,PAL", RomIndex.ParseRegion("PD,PAL"), RegionGroup.Europe);
        Eq("region empty", RomIndex.ParseRegion(""), RegionGroup.Other);
        Eq("region W", RomIndex.ParseRegion("W"), RegionGroup.World);
        Eq("region from name", RomIndex.RegionFromFileName("Super Mario Bros. (JU) (PRG0) [!].nes"), "JU");
        Eq("region from name 2", RomIndex.RegionFromFileName("Zounds by Roni (2009-02-27) (R) (PD).nes"), "R,PD");
        Eq("region from name none", RomIndex.RegionFromFileName("Tetris.nes"), "");
        var rows = RomIndex.ReadCsv(new StringReader("a,b,c\r\n\"x, y\",\"he said \"\"hi\"\"\",\"multi\nline\"\r\n1,,3\n"));
        Eq("csv rows", rows.Count, 3);
        Eq("csv quoted comma", rows[1][0], "x, y");
        Eq("csv doubled quote", rows[1][1], "he said \"hi\"");
        Eq("csv newline in quotes", rows[1][2], "multi\nline");
        Eq("csv empty field", rows[2][1], "");
        var ines = new byte[16 + 32]; "NES\x1A"u8.CopyTo(ines); ines[16] = 0xAB;
        var body = ines.AsSpan(16).ToArray();
        Eq("body crc skips header", RomIndex.BodyCrc(ines), NesCore.RomPatcher.Crc32(body));
    }

    static void Synthetic()
    {
        const string csv =
            "category,game,file,source,region,verified,note,mapper,crc32,crc32_no_header,size\n" +
            "Games,\"Legend of Zelda, The\",\"Legend of Zelda, The (U) (PRG1).nes\",src,U,yes,,1,11111111,AAAA0001,131088\n" +
            "Games,Zelda II,Zelda II - The Adventure of Link (U).nes,src,U,yes,,1,22222222,AAAA0002,262160\n" +
            "Games,Pokemon,Pokémon Fake (J).nes,src,J,,,4,33333333,AAAA0003,1000\n" +
            "Games,Duck,Duck Maze (HES).nes,src,HES,yes,,0,44444444,AAAA0004,1000\n" +
            "_Homebrew,Public Domain,_Homebrew/The Zelda Demo by X (PD).nes,src,PD,,,0,55555555,AAAA0005,1000\n" +
            "_Translations,Akira,_Translations/Akira (J) [T+Eng0.995b_DankTrans].nes,src,J,,,4,66666666,AAAA0006,1000\n" +
            "Games,Mega Man,Mega Man (U).nes,src,U,yes,\"best available, no clean dump\",2,77777777,AAAA0007,1000\n";
        var idx = RomIndex.Parse(new StringReader(csv), "/lib");
        Eq("syn count", idx.Entries.Count, 7);
        Eq("syn categories", string.Join("|", idx.Categories), "Games|_Translations|_Homebrew");
        var mm = idx.Entries.Single(e => e.Title == "Mega Man");
        Eq("syn quoted note", mm.Note, "best available, no clean dump");
        Eq("syn key crc", mm.Key, "crc:AAAA0007");
        Eq("syn mapper", mm.Mapper, 2);
        var q = new LibraryQuery { Text = "zelda" };
        Eq("search games", string.Join("|", idx.Query(q).Select(e => e.Title)), "Legend of Zelda, The|Zelda II - The Adventure of Link");
        q.Category = null;
        Eq("search all", idx.Query(q).Count, 3);
        Eq("search ranks games first", idx.Query(q)[2].Category, "_Homebrew");
        Eq("search AND", idx.Query(new LibraryQuery { Category = null, Text = "zelda link" }).Count, 1);
        Eq("search case/diacritics", idx.Query(new LibraryQuery { Category = null, Text = "POKEMON" }).Count, 1);
        Eq("search squashed", idx.Query(new LibraryQuery { Category = null, Text = "megaman" }).Count, 1);
        Eq("search no hit", idx.Query(new LibraryQuery { Category = null, Text = "zelda metroid" }).Count, 0);
        Eq("filter region J", idx.Query(new LibraryQuery { Category = null, Regions = RegionGroup.Japan }).Count, 2);
        Eq("filter region Other", idx.Query(new LibraryQuery { Category = null, Regions = RegionGroup.Other }).Count, 2);
        Eq("filter mapper 1", idx.Query(new LibraryQuery { Category = null, Mapper = 1 }).Count, 2);
        Eq("filter category", idx.Query(new LibraryQuery { Category = "_Homebrew" }).Single().Title, "The Zelda Demo by X");
        var allT = idx.Query(new LibraryQuery { Category = null }).Select(e => e.Title).ToList();
        Check("sort title article", allT.IndexOf("Legend of Zelda, The") < allT.IndexOf("The Zelda Demo by X") && allT.IndexOf("The Zelda Demo by X") < allT.IndexOf("Zelda II - The Adventure of Link"), string.Join("|", allT));
        var st = new LibraryState();
        var zelda = idx.Entries[0];
        st.ToggleFavourite(zelda);
        st.MarkPlayed(1000, 100, mm.Key);
        st.MarkPlayed(2000, 100, "crc:AAAA0004");
        Eq("fav only", idx.Query(new LibraryQuery { Category = null, FavouritesOnly = true }, st).Single().Title, "Legend of Zelda, The");
        var recent = idx.Query(new LibraryQuery { Category = null, PlayedOnly = true, Sort = LibrarySort.LastPlayed }, st);
        Eq("recent order", string.Join("|", recent.Select(e => e.Title)), "Duck Maze|Mega Man");
        Eq("sort region first is U", idx.Query(new LibraryQuery { Category = "Games", Sort = LibrarySort.Region }).First().Regions, RegionGroup.Usa);
        // a re-parse (e.g. the file was renamed and the index regenerated) keeps the favourite: keyed by CRC
        var renamed = RomIndex.Parse(new StringReader(csv.Replace("Legend of Zelda, The (U) (PRG1).nes", "Zelda 1 (U).nes")), "/elsewhere");
        Check("favourite survives rename", st.IsFavourite(renamed.Entries.First(e => e.Crc32NoHeader == 0xAAAA0001)));
        st.MarkPlayed(3000, 2, "a", "b");
        Eq("history cap", st.Played.Count, 2);
    }

    static void FallbackScan()
    {
        string dir = Path.Combine(Path.GetTempPath(), "nes-libtest-" + Environment.ProcessId);
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(Path.Combine(dir, "_Homebrew", "deep"));
            Directory.CreateDirectory(Path.Combine(dir, "Hacks"));
            byte[] Ines(int mapper) { var b = new byte[16 + 16384 + 8192]; "NES\x1A"u8.CopyTo(b); b[4] = 1; b[5] = 1; b[6] = (byte)(mapper << 4); b[7] = (byte)(mapper & 0xF0); b[20] = (byte)mapper; return b; }
            File.WriteAllBytes(Path.Combine(dir, "Super Mario Bros. (JU) (PRG0) [!].nes"), Ines(0));
            File.WriteAllBytes(Path.Combine(dir, "The Guardian Legend (U).nes"), Ines(2));
            File.WriteAllBytes(Path.Combine(dir, "Kirby (E).nes"), Ines(4));
            File.WriteAllBytes(Path.Combine(dir, "_Homebrew", "deep", "Demo by Someone (PD).nes"), Ines(0));
            File.WriteAllBytes(Path.Combine(dir, "Hacks", "Thing (Hack).zip"), new byte[] { (byte)'P', (byte)'K', 3, 4 });
            File.WriteAllBytes(Path.Combine(dir, "Hacks", "readme.txt"), new byte[1]);
            File.WriteAllBytes(Path.Combine(dir, "Disk Game (J).fds"), new byte[16]);
            var idx = RomIndex.Load(dir);
            Eq("scan not index", idx.FromIndex, false);
            Eq("scan count", idx.Entries.Count, 6);
            Eq("scan categories", string.Join("|", idx.Categories), "Games|_Homebrew|Hacks");
            var smb = idx.Entries.Single(e => e.Title == "Super Mario Bros.");
            Eq("scan region", smb.Region, "JU");
            Eq("scan verified", smb.Verified, true);
            Eq("scan mapper", idx.Entries.Single(e => e.Title == "Kirby").Mapper, 4);
            Eq("scan mapper fds", idx.Entries.Single(e => e.Title == "Disk Game").Mapper, -1);
            Eq("scan deep category", idx.Entries.Single(e => e.Title == "Demo by Someone").Category, "_Homebrew");
            Check("scan full path", File.Exists(smb.FullPath));
            Check("scan key is path", smb.Key.StartsWith("path:"));
            Eq("scan sort article", string.Join("|", idx.Query(new LibraryQuery()).Select(e => e.Title)), "Disk Game|The Guardian Legend|Kirby|Super Mario Bros.");
            Eq("scan region filter", idx.Query(new LibraryQuery { Regions = RegionGroup.Europe }).Single().Title, "Kirby");
            Eq("scan key for file", RomIndex.KeyForFile(smb.FullPath!), RomIndex.CrcKey(NesCore.RomPatcher.Crc32(Ines(0).AsSpan(16))));
            var st = new LibraryState();
            st.MarkPlayed(5, 10, RomIndex.KeyForFile(smb.FullPath!), RomIndex.PathKey(smb.FullPath!));
            Eq("scan history via path key", st.LastPlayed(smb), 5L);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static void Real(string folder)
    {
        var sw = Stopwatch.StartNew();
        var idx = RomIndex.Load(folder);
        double first = sw.Elapsed.TotalMilliseconds;
        // warm timing (JIT done): median of 5 loads
        var times = new List<double>();
        for (int i = 0; i < 5; i++) { sw.Restart(); RomIndex.Load(folder); times.Add(sw.Elapsed.TotalMilliseconds); }
        times.Sort();
        Console.WriteLine($"libtest: {folder}: {idx.Entries.Count} entries, load {first:0.0} ms cold (incl. JIT), {times[2]:0.0} ms warm");
        Eq("real from index", idx.FromIndex, true);
        Eq("real total", idx.Entries.Count, 3156);
        var counts = idx.Entries.GroupBy(e => e.Category).ToDictionary(g => g.Key, g => g.Count());
        Console.WriteLine("libtest: categories: " + string.Join(", ", idx.Categories.Select(c => $"{c} {counts[c]}")));
        foreach (var (cat, n) in new[] { ("Games", 1719), ("_Translations", 210), ("_Homebrew", 912), ("_Asia Unlicensed", 216), ("_Arcade", 73), ("_Prototypes", 26) })
            Eq("real count " + cat, counts.GetValueOrDefault(cat), n);
        sw.Restart();
        var zelda = idx.Query(new LibraryQuery { Text = "zelda" });
        double qms = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"libtest: \"zelda\" in Games ({qms:0.00} ms): " + string.Join(" | ", zelda.Select(e => e.FileName)));
        Check("real zelda found", zelda.Any(e => e.FileName == "Legend of Zelda, The (U) (PRG1).nes"));
        Eq("real zelda first", zelda.FirstOrDefault()?.FileName, "Legend of Zelda, The (U) (PRG1).nes");
        var zAll = idx.Query(new LibraryQuery { Category = null, Text = "zelda" });
        Console.WriteLine("libtest: \"zelda\" in All (ranked): " + string.Join(" | ", zAll.Take(4).Select(e => e.FileName)) + " ...");
        Eq("real zelda All top hit", zAll.FirstOrDefault()?.FileName, "Legend of Zelda, The (U) (PRG1).nes");
        Check("real zelda all cats > games", idx.Query(new LibraryQuery { Category = null, Text = "ZELDA" }).Count > zelda.Count);
        Check("real files exist", idx.Entries.Take(50).All(e => File.Exists(e.FullPath)));
        Check("real all crc keys", idx.Entries.All(e => e.Key.StartsWith("crc:")));
        var usa = idx.Query(new LibraryQuery { Regions = RegionGroup.Usa });
        var jp = idx.Query(new LibraryQuery { Regions = RegionGroup.Japan });
        Console.WriteLine($"libtest: Games by region: USA {usa.Count}, Japan {jp.Count}, Europe {idx.Query(new LibraryQuery { Regions = RegionGroup.Europe }).Count}, World {idx.Query(new LibraryQuery { Regions = RegionGroup.World }).Count}, Other {idx.Query(new LibraryQuery { Regions = RegionGroup.Other }).Count}");
        Check("real region U", usa.Count > 500 && usa.All(e => e.Region.Contains('U')));
        Check("real region J", jp.Count > 500);
        var m4 = idx.Query(new LibraryQuery { Category = null, Mapper = 4 });
        Check("real mapper 4", m4.Count > 500 && m4.All(e => e.Mapper == 4), m4.Count.ToString());
        Eq("real translations", idx.Query(new LibraryQuery { Category = "_Translations" }).Count, 210);
        // key of a real file matches the index CRC (so history recorded from File > Open lines up with library entries)
        var smb = idx.Entries.First(e => e.Category == "Games" && e.Mapper == 0 && e.Verified);
        Eq("real key for file", RomIndex.KeyForFile(smb.FullPath!), smb.Key);
        sw.Restart();
        for (int i = 0; i < 100; i++) idx.Query(new LibraryQuery { Category = null, Text = "super mario" });
        Console.WriteLine($"libtest: query over all {idx.Entries.Count}: {sw.Elapsed.TotalMilliseconds / 100:0.00} ms");
        var sorted = idx.Query(new LibraryQuery { Category = "Games" });
        Console.WriteLine("libtest: first Games by title: " + string.Join(" | ", sorted.Take(5).Select(e => e.Title)));
    }
}
