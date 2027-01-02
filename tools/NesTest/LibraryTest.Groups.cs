using System.Diagnostics;
using System.Globalization;
using NesCore.Library;
using NesCore.Systems;

// libtest: the library's games with their versions (NesCore.Library.GameGroups, GameVersion, RegionOrder) on names in the No-Intro
// and GoodTools styles, with the traps: sequels and subtitles, disc sets, hacks and translations, bad dumps, prototypes, the
// same title on two systems, the user's default, search and sorts over games; and on the real sets, their counts and speed.
static partial class LibraryTest
{
    static RomEntry Named(string relPath, ConsoleSystem? sys = null)
    {
        var e = RomIndex.ScannedEntry(relPath, sys is { } s ? new RomProbe(s, -1) : null);
        e.FullPath = "/lib/" + relPath;
        RomIndex.Complete(e, "/lib");
        return e;
    }

    static GameGroups Grouper(string order) => new() { Order = RegionOrder.Parse(order) };

    static GameGroup<RomEntry> GroupOf(List<GameGroup<RomEntry>> groups, string title) =>
        groups.First(g => g.Preferred.Title == title || g.Versions.Any(v => v.Title == title));

    static void Groups()
    {
        // titles: one key for the article moved and punctuation, apart for numbers
        Eq("groups: article", GameVersion.TitleKey("Legend of Zelda, The"), GameVersion.TitleKey("The Legend of Zelda"));
        Eq("groups: punctuation", GameVersion.TitleKey("Zelda II - The Adventure of Link"), GameVersion.TitleKey("Zelda II: The Adventure of Link"));
        Check("groups: a sequel is another game", GameVersion.TitleKey("Mega Man") != GameVersion.TitleKey("Mega Man 2"));
        Check("groups: two numbers stay apart", GameVersion.TitleKey("Game 1 2") != GameVersion.TitleKey("Game 12"));
        Check("groups: II is not 2", GameVersion.TitleKey("Final Fantasy II") != GameVersion.TitleKey("Final Fantasy"));

        // the region order: parsed, by locale, ranked
        Eq("regions: parse codes", RegionOrder.Parse("U, E > J").ToString(), "USA, Europe, Japan");
        Eq("regions: en-US", RegionOrder.ForCulture(new CultureInfo("en-US")).Regions[0], "USA");
        Eq("regions: de-DE", string.Join(",", RegionOrder.ForCulture(new CultureInfo("de-DE")).Regions.Take(2)), "Germany,Europe");
        Eq("regions: ja-JP", RegionOrder.ForCulture(new CultureInfo("ja-JP")).Regions[0], "Japan");
        Eq("regions: en-GB", RegionOrder.ForCulture(new CultureInfo("en-GB")).Regions[0], "United Kingdom");
        Eq("regions: invariant", RegionOrder.ForCulture(CultureInfo.InvariantCulture).Regions[0], "World");
        Eq("regions: empty is the locale's", RegionOrder.Parse("", new CultureInfo("ja-JP")).Regions[0], "Japan");
        var eu = RegionOrder.Parse("Europe, USA");
        Check("regions: a country counts for its group, after the group", eu.Rank(["Europe"]) < eu.Rank(["Germany"]) && eu.Rank(["Germany"]) < eu.Rank(["USA"]));
        Check("regions: a version of two regions ranks by the better", eu.Rank(["Japan", "USA"]) == eu.Rank(["USA"]));

        // versions read from names
        var v = GameVersion.Of(Named("Super Mario Bros. 3 (USA) (Rev 1).zip"));
        Check("version: No-Intro name is good", v.Good && v.Tier == 0 && v.Revision == 1 && v.Countries.SequenceEqual(["USA"]), v.Describe());
        v = GameVersion.Of(Named("Super Mario Bros. 3 (U) (PRG1) [!].nes"));
        Check("version: GoodTools [!] with PRG1", v.Good && v.Revision == 1 && v.Countries.SequenceEqual(["USA"]), v.Describe());
        Check("version: GoodTools without [!] is not verified", !GameVersion.Of(Named("Tetris (U).nes")).Good);
        Eq("version: (Rev A) is 1", GameVersion.Of(Named("Kirby (Europe) (Rev A).zip")).Revision, 1.0);
        Eq("version: v1.1 over v1.0", GameVersion.Of(Named("Game (Japan) (v1.1).zip")).Revision, 0.1);
        Eq("version: JU", string.Join(",", GameVersion.Of(Named("1942 (JU) [!].nes")).Countries), "Japan,USA");
        Eq("version: languages are no region", string.Join(",", GameVersion.Of(Named("Asterix (Europe) (En,Fr,De,Es,It).gb")).Countries), "Europe");
        Eq("version: bad", GameVersion.Of(Named("A Ressha de Ikou (J) [b1].nes")).Tier, 2);
        Eq("version: overdump", GameVersion.Of(Named("A Ressha de Ikou (J) [o2].nes")).Tier, 2);
        Eq("version: hack", GameVersion.Of(Named("Abadox (J) [hFFE][p1].nes")).Tier, 3);
        Eq("version: translation", GameVersion.Of(Named("Abadox - The Deadly Inner War (U) [T+Fre1.1_ks151].nes")).Tier, 3);
        Eq("version: translation by folder", GameVersion.Of(Named("_Translations/Akira (J).nes")).Tier, 3);
        Eq("version: trainer", GameVersion.Of(Named("Contra (U) [t1].nes")).Tier, 3);
        Eq("version: proto", GameVersion.Of(Named("Super Mario Bros. 2 (USA) (Beta).zip")).Tier, 1);
        Eq("version: (Proto 2)", GameVersion.Of(Named("Game (USA) (Proto 2).zip")).Tier, 1);
        Check("version: alternate", (GameVersion.Of(Named("Game (U) [a1].nes")).Flags & VersionFlags.Alternate) != 0);
        Eq("version: disc", GameVersion.Of(Named("Parasite Eve (USA) (Disc 2).cue", ConsoleSystem.PlayStation)).Disc, 2);
        Eq("version: disc of", GameVersion.Of(Named("Game (Europe) (Disk 1 of 2).cue", ConsoleSystem.PlayStation)).Disc, 1);
        Eq("version: a date", GameVersion.Of(Named("AIR Demo for MMC5 by KZ-S (20050918) (PD).nes")).Revision, 20050918.0);
        Check("version: describe", GameVersion.Of(Named("Abadox (J) [T+Eng].nes")).Describe().Contains("translation", StringComparison.Ordinal));

        // a game of many versions, No-Intro and GoodTools side by side
        string[] files =
        [
            "Super Mario Bros. (World).zip", "Super Mario Bros. (Europe) (Rev A).zip", "GoodNES/Super Mario Bros. (JU) [!].nes",
            "GoodNES/Super Mario Bros. (JU) [b1].nes", "GoodNES/Super Mario Bros. (JU) [h1].nes", "GoodNES/Super Mario Bros. (E) [T+Ger].nes",
            "Super Mario Bros. 2 (USA).zip", "Super Mario Bros. 2 (USA) (Rev A).zip", "Super Mario Bros. 2 (USA) (Beta).zip",
            "Super Mario Bros. 3 (USA).zip", "Super Mario Bros. + Duck Hunt (USA).zip", "Tetris (USA).zip", "Tetris (World) (Rev 1).gb",
            "Legend of Zelda, The (U) (PRG1) [!].nes", "Legend of Zelda, The (USA) (Rev 1).zip", "Legend of Zelda, The (Europe).zip",
            "Game (USA) (Proto).zip", "Game (Japan).zip", "Thing (U) [b1].nes", "Thing (E) [!].nes",
        ];
        var entries = files.Select(f => Named(f, f.EndsWith(".gb", StringComparison.Ordinal) ? ConsoleSystem.GameBoy : null)).ToList();
        var us = Grouper("USA, World, Europe, Japan");
        var groups = us.Arrange(entries, e => e);
        Eq("groups: count", groups.Count, 9);
        var smb = GroupOf(groups, "Super Mario Bros.");
        Eq("groups: SMB versions", smb.Versions.Count, 6);
        Eq("groups: SMB releases", smb.Releases, 6);
        Check("groups: sequels apart", smb.Versions.All(e => e.Title == "Super Mario Bros."), string.Join(" | ", smb.Versions.Select(e => e.FileName)));
        Eq("groups: USA first prefers (JU) [!]", smb.Preferred.FileName, "Super Mario Bros. (JU) [!].nes");
        Check("groups: hack and translation last", smb.Versions.TakeLast(2).All(e => GameVersion.Of(e).Tier == 3), string.Join(" | ", smb.Versions.Select(e => e.FileName)));
        Eq("groups: bad dump before the hacks", smb.Versions[^3].FileName, "Super Mario Bros. (JU) [b1].nes");
        Eq("groups: region tags", smb.RegionTags, "US World EU JP");
        Eq("groups: Europe first", GroupOf(Grouper("Europe, World, USA, Japan").Arrange(entries, e => e), "Super Mario Bros.").Preferred.FileName, "Super Mario Bros. (Europe) (Rev A).zip");
        Eq("groups: World first", GroupOf(Grouper("World, USA").Arrange(entries, e => e), "Super Mario Bros.").Preferred.FileName, "Super Mario Bros. (World).zip");
        Eq("groups: Japan first", GroupOf(Grouper("Japan, USA").Arrange(entries, e => e), "Super Mario Bros.").Preferred.FileName, "Super Mario Bros. (JU) [!].nes");
        var smb2 = GroupOf(groups, "Super Mario Bros. 2");
        Eq("groups: latest revision", smb2.Preferred.FileName, "Super Mario Bros. 2 (USA) (Rev A).zip");
        Eq("groups: beta last", smb2.Versions[^1].FileName, "Super Mario Bros. 2 (USA) (Beta).zip");
        // the latest revision wins where the file names sort the other way (Rev 1 before Rev 2, PRG0 before PRG1)
        var revs = Grouper("USA").Arrange(new[] { "Zoo (USA) (Rev 1).zip", "Zoo (USA).zip", "Zoo (USA) (Rev 2).zip", "Pinbot (U) (PRG0) [!].nes", "Pinbot (U) (PRG1) [!].nes" }
            .Select(n => Named(n, ConsoleSystem.Nes)).ToList(), e => e);
        Eq("groups: Rev 2 before Rev 1", string.Join(" | ", GroupOf(revs, "Zoo").Versions.Select(e => e.FileName)), "Zoo (USA) (Rev 2).zip | Zoo (USA) (Rev 1).zip | Zoo (USA).zip");
        Eq("groups: PRG1 before PRG0", GroupOf(revs, "Pinbot").Preferred.FileName, "Pinbot (U) (PRG1) [!].nes");
        Eq("groups: SMB3 alone", GroupOf(groups, "Super Mario Bros. 3").Versions.Count, 1);
        Eq("groups: compilation alone", GroupOf(groups, "Super Mario Bros. + Duck Hunt").Versions.Count, 1);
        Eq("groups: same title, two systems", groups.Count(g => g.Preferred.Title == "Tetris"), 2);
        var zelda = GroupOf(groups, "Legend of Zelda, The");
        Eq("groups: zelda versions", zelda.Versions.Count, 3);
        Eq("groups: No-Intro and [!] equal, the path decides", zelda.Preferred.FileName, "Legend of Zelda, The (U) (PRG1) [!].nes");
        Eq("groups: a release before a prototype of the first region", GroupOf(groups, "Game").Preferred.FileName, "Game (Japan).zip");
        Eq("groups: a good dump before a bad one of the first region", GroupOf(groups, "Thing").Preferred.FileName, "Thing (E) [!].nes");
        // input order does not matter
        var shuffled = entries.OrderBy(e => e.File.GetHashCode(StringComparison.Ordinal)).ToList();
        Check("groups: the order of the input does not change a game's versions", us.Arrange(shuffled, e => e).Select(g => g.Key + string.Join("|", g.Versions.Select(x => x.File))).Order(StringComparer.Ordinal)
            .SequenceEqual(groups.Select(g => g.Key + string.Join("|", g.Versions.Select(x => x.File))).Order(StringComparer.Ordinal)));

        // the user's default
        var europe = smb.Versions.First(e => e.FileName.StartsWith("Super Mario Bros. (Europe)", StringComparison.Ordinal));
        us.Defaults = new Dictionary<string, string> { [smb.Key] = europe.PathKey };
        var withDefault = GroupOf(us.Arrange(entries, e => e), "Super Mario Bros.");
        Check("groups: the default comes first", withDefault.Preferred == europe && withDefault.HasDefault, withDefault.Preferred.FileName);
        us.Defaults = new Dictionary<string, string> { [smb.Key] = "path:/gone.nes" };
        Check("groups: a default that is gone is ignored", GroupOf(us.Arrange(entries, e => e), "Super Mario Bros.") is { HasDefault: false } g0 && g0.Preferred.FileName == "Super Mario Bros. (JU) [!].nes");
        us.Defaults = null;

        // disc sets are one release; the playlist first; a sequel apart
        string[] discs =
        [
            "Parasite Eve (USA) (Disc 1).cue", "Parasite Eve (USA) (Disc 2).cue", "Parasite Eve II (USA) (Disc 1).cue", "Parasite Eve II (USA) (Disc 2).cue",
            "Parasite Eve (Japan) (Disc 2).cue", "Parasite Eve (Japan) (Disc 1).cue", "Final Fantasy VII (USA) (Disc 2).cue", "Final Fantasy VII (USA).m3u",
            "Final Fantasy VII (USA) (Disc 1).cue",
        ];
        var dg = us.Arrange(discs.Select(f => Named(f, ConsoleSystem.PlayStation)).ToList(), e => e);
        Eq("discs: groups", dg.Count, 3);
        var pe = GroupOf(dg, "Parasite Eve");
        Eq("discs: versions in order", string.Join(" | ", pe.Versions.Select(e => e.FileName)),
            "Parasite Eve (USA) (Disc 1).cue | Parasite Eve (USA) (Disc 2).cue | Parasite Eve (Japan) (Disc 1).cue | Parasite Eve (Japan) (Disc 2).cue");
        Eq("discs: two releases", pe.Releases, 2);
        Eq("discs: the sequel apart", GroupOf(dg, "Parasite Eve II").Versions.Count, 2);
        var ff = GroupOf(dg, "Final Fantasy VII");
        Check("discs: the playlist first, one release", ff.Preferred.FileName.EndsWith(".m3u", StringComparison.Ordinal) && ff.Releases == 1, string.Join(" | ", ff.Versions.Select(e => e.FileName)));

        // over the query: search matches any version, the favourite and the played version count for the game
        const string csv = "category,game,file,region,verified,crc32_no_header\n" +
            "Games,Abadox,Abadox - The Deadly Inner War (U).nes,U,yes,A0000001\n" +
            "Games,Abadox,Abadox (J).nes,J,yes,A0000002\n" +
            "_Translations,Abadox,_Translations/Abadox (J) [T+Eng].nes,J,,A0000003\n" +
            "Games,Akira,Akira (J).nes,J,yes,A0000004\n";
        var idx = RomIndex.Parse(new StringReader(csv), "/lib");
        var all = idx.Query(new LibraryQuery { Category = null });
        var ig = us.Arrange(all, e => e);
        Eq("index: the game column groups renamed releases", ig.Count, 2);
        Eq("index: Abadox's preferred", GroupOf(ig, "Abadox - The Deadly Inner War").Preferred.FileName, "Abadox - The Deadly Inner War (U).nes");
        var found = us.Arrange(idx.Query(new LibraryQuery { Category = null, Text = "T+Eng" }), e => e);
        Check("search: a version's tags find its game", found.Count == 1 && found[0].Preferred.FileName == "Abadox (J) [T+Eng].nes", string.Join(" | ", found.Select(g => g.Preferred.FileName)));
        var state = new LibraryState();
        state.Played[idx.Entries.First(e => e.FileName == "Abadox (J).nes").Key] = 1000;
        var recent = us.Arrange(idx.Query(new LibraryQuery { Category = null, Sort = LibrarySort.LastPlayed }, state), e => e);
        Eq("sort: the played version puts its game first", recent[0].Key, GroupOf(ig, "Abadox").Key);
        Eq("sort: the game keeps its preferred version", recent[0].Preferred.FileName, "Abadox - The Deadly Inner War (U).nes");
        state.Favourites.Add(idx.Entries.First(e => e.FileName == "Abadox (J) [T+Eng].nes").Key);
        var favs = us.Arrange(idx.Query(new LibraryQuery { Category = null, FavouritesOnly = true }, state), e => e);
        Check("favourites: a favourite version shows its game", favs.Count == 1 && favs[0].Versions.Count == 1);
        Eq("count text", GameGroups.CountText(1234, 5678), 1234.ToString("N0", CultureInfo.CurrentCulture) + " games, " + 5678.ToString("N0", CultureInfo.CurrentCulture) + " files");
        // items without a library entry (an Android recent opened from outside the folders) stay rows of their own
        var mixed = us.Arrange(new List<string> { "a", "b" }, _ => null);
        Check("items without an entry: a group each", mixed.Count == 2 && mixed.All(g => g.Key.Length == 0 && !g.Expandable));
    }

    /// <summary>The real sets grouped: games and files, the time and allocation of a regroup (what each keystroke costs).</summary>
    static void GroupsReal(string name, RomIndex idx, double scanMs)
    {
        var grouper = new GameGroups { Order = RegionOrder.Parse("USA, World, Europe, Japan") };
        var rows = idx.Query(new LibraryQuery { Category = null });
        var sw = Stopwatch.StartNew();
        var first = grouper.Arrange(rows, e => e); // reads every name once
        double firstMs = sw.Elapsed.TotalMilliseconds;
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        sw.Restart();
        var groups = grouper.Arrange(rows, e => e);
        double ms = sw.Elapsed.TotalMilliseconds;
        long alloc = GC.GetAllocatedBytesForCurrentThread() - a0;
        int multi = groups.Count(g => g.Versions.Count > 1), biggest = groups.Max(g => g.Versions.Count);
        var big = groups.OrderByDescending(g => g.Versions.Count).First();
        Console.WriteLine($"libtest: {name}: {GameGroups.CountText(groups.Count, rows.Count)}; {multi} games with more than one file (most: {biggest}, {big.Preferred.Title}); " +
                          $"grouped in {firstMs:0.0} ms the first time, {ms:0.0} ms again ({alloc >> 10} KB); the scan took {scanMs:0} ms");
        Eq(name + ": every file in one game", groups.Sum(g => g.Versions.Count), rows.Count);
        Eq(name + ": the same groups again", groups.Count, first.Count);
        Check(name + ": grouping is quick", ms < Math.Max(150, scanMs / 20), $"{ms:0.0} ms");
        Check(name + ": no group mixes systems or titles", groups.All(g => g.Versions.All(e => e.System == g.Preferred.System && GameVersion.Of(e).GroupKey == g.Key)));
        Check(name + ": a hack is never preferred over a clean version", groups.All(g => GameVersion.Of(g.Preferred).Tier <= g.Versions.Min(e => GameVersion.Of(e).Tier)));
    }

    /// <summary>"libtest --groups &lt;folder&gt; [words]": the folder's games (by names only, no file opened) with their versions in
    /// order, the preferred one first; with words, only the games they find. For looking at what the grouping makes of a set.</summary>
    static int ListGroups(string folder, string words)
    {
        var idx = RomIndex.Scan(folder, readHeaders: false);
        var grouper = new GameGroups { Order = RegionOrder.Parse("USA, World, Europe, Japan") };
        var groups = grouper.Arrange(idx.Query(new LibraryQuery { Category = null, Text = words }), e => e);
        foreach (var g in groups)
        {
            Console.WriteLine($"{g.Preferred.Title}  [{g.Key}]  {GameGroups.VersionsText(g)}");
            foreach (var v in g.Versions) Console.WriteLine($"    {v.File}  -  {GameVersion.Of(v).Describe()}");
        }
        Console.WriteLine($"libtest: {GameGroups.CountText(groups.Count, groups.Sum(g => g.Versions.Count))}");
        return 0;
    }

    /// <summary>The other No-Intro sets under <paramref name="root"/> grouped by their names only (no file is opened).</summary>
    static void GroupsOtherSets(string root, IReadOnlySet<string> done)
    {
        foreach (var dir in Directory.EnumerateDirectories(root).Order(StringComparer.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(dir);
            if (done.Contains(name) || RomIndex.FolderHint(name).System == null) continue;
            var sw = Stopwatch.StartNew();
            var idx = RomIndex.Scan(dir, readHeaders: false);
            double ms = sw.Elapsed.TotalMilliseconds;
            if (idx.Entries.Count > 0) GroupsReal(name + " (names)", idx, ms);
        }
    }
}
