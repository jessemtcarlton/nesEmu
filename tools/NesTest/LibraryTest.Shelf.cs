using NesCore.Library;
using NesCore.Systems;

/// <summary>The shelf's letter index and play statistics (NesCore.Library.Shelf.cs): the Android library's A-Z picker and its
/// Recent / Most played orders.</summary>
static partial class LibraryTest
{
    static void Shelf()
    {
        Eq("letter: The Legend of Zelda files under L", ShelfLetters.Of("The Legend of Zelda"), 'L');
        Eq("letter: 1942 under #", ShelfLetters.Of("1942"), '#');
        Eq("letter: Élite under E (accent folded)", ShelfLetters.Of("Élite"), 'E');
        Eq("letter: an empty title under #", ShelfLetters.Of(""), '#');
        Eq("letter: '\"Bomberman\"' under B (punctuation skipped)", ShelfLetters.Of("\"Bomberman\""), 'B');
        string[] titles = ["10-Yard Fight", "1942", "Adventure Island", "Air Fortress", "Castlevania", "Contra", "Zelda II"];
        var starts = ShelfLetters.Starts(titles.Length + 1, i => i == 0 ? '\0' : ShelfLetters.Of(titles[i - 1])); // a header first
        Eq("starts: # at the first game after the header", starts[0], 1);
        Eq("starts: A", starts[ShelfLetters.All.IndexOf('A')], 3);
        Eq("starts: C", starts[ShelfLetters.All.IndexOf('C')], 5);
        Eq("starts: B has none", starts[ShelfLetters.All.IndexOf('B')], -1);
        Eq("target: B lands on C", ShelfLetters.Target(starts, ShelfLetters.All.IndexOf('B')), 5);
        Eq("target: Y lands on Z", ShelfLetters.Target(starts, ShelfLetters.All.IndexOf('Y')), 7);
        Eq("target: an empty shelf", ShelfLetters.Target(ShelfLetters.Starts(0, _ => 'A'), 3), -1);
        var tail = ShelfLetters.Starts(2, i => i == 0 ? 'A' : 'C');
        Eq("target: past the last letter lands on the last one", ShelfLetters.Target(tail, ShelfLetters.All.IndexOf('X')), 1);

        var ps = new PlayStats();
        ps.Played("crc:1", 1000);
        ps.Played("crc:1", 3000);
        ps.Played("crc:2", 2000);
        ps.Played("crc:3", 5000);
        Eq("plays: counted", (ps.Plays("crc:1"), ps.Plays("crc:2"), ps.Plays("none")), (2, 1, 0));
        Eq("plays: last kept", ps.Last("crc:1"), 3000L);
        var back = PlayStats.Parse(ps.Serialize() + "bad line\nx\t-1\t5\n");
        Eq("plays: round trip, bad lines skipped", (back.Count, back.Plays("crc:1"), back.Last("crc:3")), (3, 2, 5000L));
        string[] keys = ["crc:0", "crc:1", "crc:2", "crc:3"];
        Eq("order: most played", string.Join(",", ps.Order(keys, ShelfSort.MostPlayed, k => k)), "crc:1,crc:3,crc:2,crc:0");
        Eq("order: recent", string.Join(",", ps.Order(keys, ShelfSort.Recent, k => k)), "crc:3,crc:1,crc:2,crc:0");
        Eq("order: name keeps the list", string.Join(",", ps.Order(keys, ShelfSort.Name, k => k)), "crc:0,crc:1,crc:2,crc:3");
        var many = new PlayStats();
        for (int i = 0; i < PlayStats.Max + 10; i++) many.Played("k" + i, i);
        Check("plays: at most Max games, the oldest dropped", many.Count == PlayStats.Max && many.Plays("k0") == 0 && many.Plays("k" + (PlayStats.Max + 9)) == 1);

        // a play of a game opened by its uri with a CRC key counts under both, once each (LibraryStore.Touch)
        var uk = new PlayStats();
        uk.Played("content://rom/a", "crc:A", 7000);
        Eq("plays: a uri and its key count one play each", (uk.Plays("content://rom/a"), uk.Plays("crc:A")), (1, 1));
        uk.Played("content://rom/b", "content://rom/b", 8000);
        Eq("plays: a key equal to the uri counts once", (uk.Plays("content://rom/b"), uk.Count), (1, 3));
        uk.Played("content://rom/c", null, 9000);
        Eq("plays: no key: the uri only", (uk.Plays("content://rom/c"), uk.Count), (1, 4));
        // a patched game is its own game under its base ROM and patch (LibraryStore.CountPatchedPlay): not the plain ROM's plays
        string patched = PlayStats.PatchKey("content://rom/a", "content://patch/p");
        uk.Played(patched, null, 10000);
        Eq("patched: counted under its own key", (uk.Plays(patched), uk.Plays("crc:A")), (1, 1));
        Check("patched: another patch of the same ROM is another game", PlayStats.PatchKey("r", "p1") != PlayStats.PatchKey("r", "p2"));

        // "Recent" with no stats for a game falls back to the library's own history (its recent entry), never ranking it as unplayed
        var history = new Dictionary<string, long> { ["crc:1"] = 4000, ["crc:2"] = 9000 };
        Eq("order: recent falls back to the history of a game the stats do not know",
            string.Join(",", new PlayStats().Order(keys, ShelfSort.Recent, k => k, k => history.GetValueOrDefault(k))), "crc:2,crc:1,crc:0,crc:3");
        Eq("order: recent keeps the stats over the history",
            string.Join(",", ps.Order(keys, ShelfSort.Recent, k => k, k => history.GetValueOrDefault(k))), "crc:3,crc:1,crc:2,crc:0");
        Eq("order: most played breaks ties (no plays) by the history, then the title order", string.Join(",", new PlayStats().Order(keys, ShelfSort.MostPlayed, k => k, k => history.GetValueOrDefault(k))),
            "crc:2,crc:1,crc:0,crc:3");

        // the system row is built from the Systems view's tiles: the same counts, systems and order, firmware files and the PC Engine CD included
        var entries = new List<SystemEntry>
        {
            new(ConsoleSystem.Nes, false), new(ConsoleSystem.GameBoy, false), new(ConsoleSystem.GameBoy, false), new(ConsoleSystem.PcEngineCd, false),
            new(ConsoleSystem.PcEngine, false), new(ConsoleSystem.Nes, true), new(ConsoleSystem.GameBoyColor, true),
        };
        var tiles = LibrarySystems.Tiles(entries);
        var chips = LibrarySystems.Chips(tiles, null);
        Eq("chips: All systems, then one chip per tile", chips.Count, tiles.Count + 1);
        Eq("chips: All systems counts the games, not the firmware files", (chips[0].System, chips[0].Games), ((ConsoleSystem?)null, 5));
        Eq("chips: the tiles' systems, counts and order", string.Join(",", chips.Skip(1).Select(c => c.System + ":" + c.Games)), string.Join(",", tiles.Select(t => t.System + ":" + t.Games)));
        Check("chips: a firmware-only system has no tile and no chip", !chips.Any(c => c.System == ConsoleSystem.GameBoyColor) && !tiles.Any(t => t.System == ConsoleSystem.GameBoyColor));
        Check("chips: the PC Engine CD has its own chip", chips.Any(c => c.System == ConsoleSystem.PcEngineCd && c.Games == 1));
        var kept = LibrarySystems.Chips(tiles, ConsoleSystem.SegaCd);
        Check("chips: a chosen system without games stays, with 0, in its place", kept.Count == chips.Count + 1
            && kept.Any(c => c.System == ConsoleSystem.SegaCd && c.Games == 0));
        var none = new List<SystemEntry> { new(ConsoleSystem.Nes, true) };
        Eq("chips: a firmware-only library has no games", LibrarySystems.Chips(LibrarySystems.Tiles(none), null).Single().Games, 0);
        // folder views: a one-folder-per-system tree adds no folder buttons; a system's own folders show when it has more than one
        (ConsoleSystem, string)[] tree = [(ConsoleSystem.GameBoy, "Nintendo - Game Boy"), (ConsoleSystem.GameBoy, "Nintendo - Game Boy"),
            (ConsoleSystem.Nes, "FDS"), (ConsoleSystem.Nes, "QD"), (ConsoleSystem.Nes, "QD"), (ConsoleSystem.Nes, "NES")];
        string[] treeOrder = ["NES", "Nintendo - Game Boy", "FDS", "QD"];
        string Views(IEnumerable<(ConsoleSystem, string)> g, ConsoleSystem? s) => string.Join(",", LibrarySystems.FolderViews(g.Select(x => new RomEntry { System = x.Item1, Category = x.Item2 }), treeOrder, s).Select(v => v.Category + ":" + v.Games));
        Eq("folder views: one folder per system, all systems shown: none (the system filter says it)", Views(tree, null), "");
        Eq("folder views: a system with one folder: none", Views(tree, ConsoleSystem.GameBoy), "");
        Eq("folder views: a system with two folders: both, counted within it", Views(tree, ConsoleSystem.Nes), "NES:1,FDS:1,QD:2");
        (ConsoleSystem, string)[] flat = [(ConsoleSystem.Nes, "Games"), (ConsoleSystem.GameBoy, "Games"), (ConsoleSystem.Nes, "Hacks")];
        Eq("folder views: a folder mixing systems shows the folders, all systems shown", Views(flat, null), "Games:2,Hacks:1");
        Eq("folder views: counted within the chosen system", Views(flat, ConsoleSystem.Nes), "Games:1,Hacks:1");
        Eq("folder views: a chosen system in one mixed folder: none", Views(flat, ConsoleSystem.GameBoy), "");
        // a system with only its BIOS / firmware in the library gets a tile (and chip) with 0 games, in its place, so its section is reachable
        var fwTiles = LibrarySystems.WithFirmware(tiles, [ConsoleSystem.GameBoyColor, ConsoleSystem.Nes]);
        Eq("firmware tiles: a 0-game tile for a firmware-only system, in its place", string.Join(",", fwTiles.Select(t => t.System + ":" + t.Games)),
            "Nes:1,GameBoy:2,GameBoyColor:0,PcEngine:1,PcEngineCd:1");
        Check("firmware tiles: Close game counts systems with games only", !LibrarySystems.OpenSystemsAfterClose(LibrarySystems.WithFirmware(tiles.Take(1).ToList(), [ConsoleSystem.GameBoy])));
        Check("firmware tiles: their chips", LibrarySystems.Chips(fwTiles, null).Any(c => c.System == ConsoleSystem.GameBoyColor && c.Games == 0));

        // what a load counts (MainActivity.LoadRomFromUri): a resumed game moves to the top but is no play, the patched and the plain counted apart
        Eq("count: a plain game opened is counted", PlayCount.ForLoad(patched: false, resumed: false), new PlayCount.Load(Plain: true, Patched: false));
        Eq("count: a plain game the start resumed is not", PlayCount.ForLoad(patched: false, resumed: true), new PlayCount.Load(Plain: false, Patched: false));
        Eq("count: a patched game opened counts under its patch", PlayCount.ForLoad(patched: true, resumed: false), new PlayCount.Load(Plain: false, Patched: true));
        Eq("count: a patched game the start resumed does not count", PlayCount.ForLoad(patched: true, resumed: true), new PlayCount.Load(Plain: false, Patched: false));
    }
}
