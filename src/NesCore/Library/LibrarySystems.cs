using NesCore.Firmware;
using NesCore.Systems;

namespace NesCore.Library;

/// <summary>One tile of the library's Systems view: a system with games in the library folders.</summary>
public readonly record struct SystemTile(ConsoleSystem System, string Name, int Games);

/// <summary>One library file for the system views: its system, and whether it is a firmware (BIOS) file rather than a game.</summary>
public readonly record struct SystemEntry(ConsoleSystem System, bool Firmware);

/// <summary>One chip of the library's system row: All systems (System null) or one system, with its game count.</summary>
public readonly record struct SystemChip(ConsoleSystem? System, string Name, int Games);

/// <summary>
/// The library's Systems view and its system row, shared by both apps: one tile per system that has games in the user's folders
/// (plugin platforms included), in the registry's order (built-in systems, then plugins), with the game count. Choosing a tile
/// filters the library to that system; Close game lands here when the library holds more than one system. Firmware files are
/// not games and count for no tile or chip; both views are built from the same entries, so their counts and order agree.
/// </summary>
public static class LibrarySystems
{
    /// <summary>
    /// The folder (category) views worth a button next to Favourites / Recent / All, with their game counts, in the given order. A
    /// library kept one folder per system (a No-Intro or Redump tree) would otherwise show every system twice, once in the system
    /// filter and once as a folder. So with a system chosen, its folders show only when it has more than one (the Famicom Disk
    /// System's FDS and QD sets, a hacks folder); with all systems shown, folders show only when one of them mixes systems (a
    /// flat "Games" folder), since then the system filter does not say what the folders do. Counts are of the games shown.
    /// </summary>
    /// <summary>The folder buttons of a view (the categories of the games shown, with their counts). A folder's systems are its games' consoles;
    /// its music rips count as Music only where the folder holds no games of its own, so a folder of NES games with an NSF is one system, and a
    /// folder of music rips of several consoles is one system (Music). With a system chosen, the games shown are those under it
    /// (<see cref="RomIndex.ShowsUnder"/>). The buttons appear only when they say more than the system filter.</summary>
    public static List<(string Category, int Games)> FolderViews(IEnumerable<RomEntry> games, IEnumerable<string> order, ConsoleSystem? shown)
    {
        ArgumentNullException.ThrowIfNull(games);
        return FolderViewsOf(games.Select(e => (e.System, e.Category, e.IsMusic)), order, shown);
    }

    /// <summary>The folder buttons for (system, folder) pairs: every game counts as a game (not a music rip).</summary>
    public static List<(string Category, int Games)> FolderViews(IEnumerable<(ConsoleSystem System, string Category)> games, IEnumerable<string> order, ConsoleSystem? shown)
    {
        ArgumentNullException.ThrowIfNull(games);
        return FolderViewsOf(games.Select(g => (g.System, g.Category, false)), order, shown);
    }

    static List<(string Category, int Games)> FolderViewsOf(IEnumerable<(ConsoleSystem System, string Category, bool Music)> games, IEnumerable<string> order, ConsoleSystem? shown)
    {
        ArgumentNullException.ThrowIfNull(order);
        var all = games.ToList();
        var systemsOf = all.GroupBy(g => g.Category).ToDictionary(g => g.Key, g => SystemsOfFolder(g.ToList()));
        var inView = shown is { } s ? all.Where(g => g.System == s || (s == ConsoleSystem.Music && g.Music)).ToList() : all;
        var counts = inView.GroupBy(g => g.Category).ToDictionary(g => g.Key, g => g.Count());
        bool show = shown != null ? counts.Count > 1 : systemsOf.Values.Any(n => n > 1);
        if (!show) return new();
        var names = order.Concat(counts.Keys).Distinct().Where(counts.ContainsKey);
        return names.Select(c => (c, counts[c])).ToList();
    }

    /// <summary>A folder's number of systems: its games' consoles; a folder of music rips alone is one system (Music).</summary>
    static int SystemsOfFolder(List<(ConsoleSystem System, string Category, bool Music)> rows)
    {
        int games = rows.Where(g => !g.Music).Select(g => g.System).Distinct().Count();
        return games > 0 ? games : 1;
    }

    /// <summary>The tiles for the systems of a library's entries (firmware files left out).</summary>
    public static List<SystemTile> Tiles(IEnumerable<SystemEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        return Tiles(entries.Where(e => !e.Firmware).Select(e => e.System));
    }

    /// <summary>The tiles for the systems of a library's games (one value per game).</summary>
    public static List<SystemTile> Tiles(IEnumerable<ConsoleSystem> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        var counts = new Dictionary<ConsoleSystem, int>();
        foreach (var s in games) counts[s] = counts.GetValueOrDefault(s) + 1;
        var tiles = new List<SystemTile>();
        foreach (var e in Platforms.All)
            if (counts.Remove(e.System, out int n)) tiles.Add(new SystemTile(e.System, e.Name, n));
        foreach (var (s, n) in counts.OrderBy(kv => (int)kv.Key)) tiles.Add(new SystemTile(s, ConsoleSystems.Name(s), n)); // not in the registry (the PC Engine CD)
        return tiles;
    }

    /// <summary>
    /// The tiles plus a tile with 0 games for each system whose BIOS / firmware the library holds but none of its games, in its
    /// place: the system's BIOS / firmware section is reached by choosing it (it is hidden only for a system without firmware found).
    /// </summary>
    public static List<SystemTile> WithFirmware(IReadOnlyList<SystemTile> tiles, IEnumerable<ConsoleSystem> firmwareSystems)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        ArgumentNullException.ThrowIfNull(firmwareSystems);
        var list = tiles.ToList();
        bool added = false;
        foreach (var s in firmwareSystems)
            if (list.TrueForAll(t => t.System != s)) { list.Add(new SystemTile(s, NameOf(s), 0)); added = true; }
        return added ? list.OrderBy(t => Rank(t.System)).ToList() : list;
    }

    /// <summary>The systems with some of their BIOS / firmware in the library (what <see cref="WithFirmware"/> adds tiles for).</summary>
    public static List<ConsoleSystem> FirmwareSystems(FirmwareIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        return FirmwareCatalog.Platforms.SelectMany(p => p.Systems).Distinct().Where(s => FirmwareReport.Summary(s, index) != null).ToList();
    }

    /// <summary>A system's name as its tile shows it: the registry's, else its own.</summary>
    static string NameOf(ConsoleSystem s)
    {
        foreach (var e in Platforms.All) if (e.System == s) return e.Name;
        return ConsoleSystems.Name(s);
    }

    /// <summary>The system row: All systems first (with every game), then the tiles' systems in their order. A chosen system
    /// that has no games now stays in the row with 0 (a filter stays visible until it is cleared).</summary>
    public static List<SystemChip> Chips(IReadOnlyList<SystemTile> tiles, ConsoleSystem? chosen, int? allGames = null)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var list = tiles.ToList();
        if (chosen is { } c && list.All(t => t.System != c)) // Rank puts it where its tile would be
        {
            list.Add(new SystemTile(c, ConsoleSystems.Name(c), 0));
            list = list.OrderBy(t => Rank(t.System)).ToList();
        }
        // the games each once (allGames): a music rip is in its console's tile and in Music's, but it is one game
        var chips = new List<SystemChip>(list.Count + 1) { new(null, "All systems", allGames ?? list.Sum(t => t.Games)) };
        foreach (var t in list) chips.Add(new SystemChip(t.System, t.Name, t.Games));
        return chips;
    }

    /// <summary>A system's place in the Systems view: its registry index, the unregistered systems after the registry's.</summary>
    static int Rank(ConsoleSystem s)
    {
        int i = 0;
        foreach (var e in Platforms.All) { if (e.System == s) return i; i++; }
        return 1000 + (int)s;
    }

    /// <summary>Where Close game takes the user: the Systems view when the library holds games of more than one system (a
    /// firmware-only tile is no system's games).</summary>
    public static bool OpenSystemsAfterClose(IReadOnlyCollection<SystemTile> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        return tiles.Count(t => t.Games > 0) > 1;
    }
}
