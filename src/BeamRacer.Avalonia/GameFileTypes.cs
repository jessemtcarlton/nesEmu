using NesCore.Systems;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The Open game dialog's file types, from the registered platforms (built-in and plugins): one "Games" entry with every
/// extension (and .zip, .7z), then one per system, music rips and playlists, then all files. The app finds the system from the file itself, so the
/// choice only filters the list (a raw Atari computer cartridge, .rom / .bin, has its own command).
/// </summary>
static class GameFileTypes
{
    public static List<(string Name, string[] Patterns)> All()
    {
        var list = new List<(string, string[])>();
        var every = new SortedSet<string>(StringComparer.OrdinalIgnoreCase) { "*.zip", "*.7z" };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in Platforms.All)
        {
            var exts = p.Extensions.Count > 0 ? p.Extensions : RomFiles.Extensions(p.System);
            var patterns = exts.Select(e => "*" + e.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToArray();
            if (patterns.Length == 0 || !seen.Add(p.Name)) continue;
            foreach (var x in patterns) every.Add(x);
            list.Add(($"{p.Name} ({string.Join(", ", patterns)})", patterns));
        }
        // music rips and playlists (the music player), as in the Windows app's dialog
        string[] music = [.. NesCore.Music.MusicFormats.Extensions.Append(".m3u").Select(e => "*" + e)];
        foreach (var x in music) every.Add(x);
        list.Add(($"Music and playlists ({string.Join(", ", music)})", music));
        list.Insert(0, ("Games", [.. every]));
        list.Add(("All files", ["*.*"]));
        return list;
    }
}
