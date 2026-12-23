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

    /// <summary>The system row: All systems first (with every game), then the tiles' systems in their order. A chosen system
    /// that has no games now stays in the row with 0 (a filter stays visible until it is cleared).</summary>
    public static List<SystemChip> Chips(IReadOnlyList<SystemTile> tiles, ConsoleSystem? chosen)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        var list = tiles.ToList();
        if (chosen is { } c && list.All(t => t.System != c)) // Rank puts it where its tile would be
        {
            list.Add(new SystemTile(c, ConsoleSystems.Name(c), 0));
            list = list.OrderBy(t => Rank(t.System)).ToList();
        }
        var chips = new List<SystemChip>(list.Count + 1) { new(null, "All systems", list.Sum(t => t.Games)) };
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

    /// <summary>Where Close game takes the user: the Systems view when the library holds games of more than one system.</summary>
    public static bool OpenSystemsAfterClose(IReadOnlyCollection<SystemTile> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        return tiles.Count > 1;
    }
}
