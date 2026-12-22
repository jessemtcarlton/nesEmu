using NesCore.Systems;

namespace NesCore.Library;

/// <summary>One tile of the library's Systems view: a system with games in the library folders.</summary>
public readonly record struct SystemTile(ConsoleSystem System, string Name, int Games);

/// <summary>
/// The library's Systems view, shared by both apps: one tile per system that has games in the user's folders (plugin platforms
/// included), in the registry's order (built-in systems, then plugins), with the game count. Choosing a tile filters the library
/// to that system; Close game lands here when the library holds more than one system.
/// </summary>
public static class LibrarySystems
{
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

    /// <summary>Where Close game takes the user: the Systems view when the library holds games of more than one system.</summary>
    public static bool OpenSystemsAfterClose(IReadOnlyCollection<SystemTile> tiles)
    {
        ArgumentNullException.ThrowIfNull(tiles);
        return tiles.Count > 1;
    }
}
