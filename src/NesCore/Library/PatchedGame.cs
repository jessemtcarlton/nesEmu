namespace NesCore.Library;

/// <summary>
/// A remembered ROM + patch combination ("patched game"): its own library entry, recent-files entry, play history, favourite flag
/// and its own per-game files (battery save, save states, cheats, ...; see <see cref="SaveName"/>). Identity = (Rom, Patch) paths.
/// The desktop host keeps a list of these in settings.json.
/// </summary>
public sealed class PatchedGame
{
    /// <summary>Full path of the unpatched ROM.</summary>
    public string Rom { get; set; } = "";
    /// <summary>Full path of the IPS / UPS / BPS patch.</summary>
    public string Patch { get; set; } = "";
    /// <summary>Display name (library title, window title); <see cref="DefaultName"/> until renamed.</summary>
    public string Name { get; set; } = "";
    /// <summary>Last played, unix milliseconds (0 = never).</summary>
    public long LastPlayed { get; set; }
    public bool Favourite { get; set; }

    /// <summary>Favourite / history / identity key: "patch:" + rom path key + "|" + patch path key.</summary>
    public string KeyOf() => KeyFor(Rom, Patch);
    public bool Is(string rom, string patch) => KeyOf() == KeyFor(rom, patch);

    public static string KeyFor(string rom, string patch) => "patch:" + Norm(rom) + "|" + Norm(patch);
    static string Norm(string p) => p.Replace('\\', '/').ToLowerInvariant();

    /// <summary>"Legend of Zelda, The (U).nes" + "Zelda Redux.ips" -> "Legend of Zelda, The [Zelda Redux]".</summary>
    public static string DefaultName(string rom, string patch) => RomIndex.SplitTitle(Path.GetFileName(rom)).title + " [" + Path.GetFileNameWithoutExtension(patch) + "]";

    /// <summary>
    /// Base name of the patched game's own files (battery .sav, save states, .cht, .ramwatch.json, .fds.sav, screenshots):
    /// "&lt;rom file name&gt; + &lt;patch file name&gt;" (both without extension), so a patched game never shares a save with the unpatched ROM.
    /// </summary>
    public static string SaveName(string rom, string patch) => Path.GetFileNameWithoutExtension(rom) + " + " + Path.GetFileNameWithoutExtension(patch);

    /// <summary>
    /// Recent-files encoding: a plain path for an unpatched ROM, "rom|patch" for a patched game ('|' cannot occur in a Windows path, so
    /// older versions just see a missing file instead of failing to read the settings).
    /// </summary>
    public const char RecentSeparator = '|';
    public static string EncodeRecent(string rom, string? patch) => string.IsNullOrEmpty(patch) ? rom : rom + RecentSeparator + patch;
    public static (string rom, string? patch) DecodeRecent(string item)
    {
        int i = item.IndexOf(RecentSeparator);
        return i < 0 ? (item, null) : (item[..i], item[(i + 1)..]);
    }

    /// <summary>
    /// Library entries for remembered patched games: a copy of the base ROM's entry (category, region, mapper, CRC, ...) when the ROM is in
    /// <paramref name="index"/> (matched by path), else an entry made from the file name. Title = <see cref="Name"/>, tags start with "Patched".
    /// The entries sort right after the base ROM (default names) and match a search for "patched" or the patch file name.
    /// </summary>
    public static List<RomEntry> Entries(IEnumerable<PatchedGame> games, RomIndex? index)
    {
        Dictionary<string, RomEntry>? byPath = null;
        var res = new List<RomEntry>();
        foreach (var g in games)
        {
            if (g.Rom.Length == 0 || g.Patch.Length == 0) continue;
            if (byPath == null)
            {
                byPath = new(StringComparer.Ordinal);
                if (index != null)
                    foreach (var e in index.Entries) if (e.PathKey.Length > 0) byPath.TryAdd(e.PathKey, e);
            }
            string full;
            try { full = Path.GetFullPath(g.Rom); } catch { full = g.Rom; }
            byPath.TryGetValue(RomIndex.PathKey(full), out var b);
            string name = g.Name.Length > 0 ? g.Name : DefaultName(g.Rom, g.Patch);
            var p = new RomEntry
            {
                Patched = g,
                Base = b,
                FullPath = g.Rom,
                File = (b?.File ?? Path.GetFileName(g.Rom)) + RecentSeparator + Path.GetFileName(g.Patch),
                Title = name,
                Category = b?.Category ?? "Games",
                Region = b?.Region ?? RomIndex.RegionFromFileName(Path.GetFileName(g.Rom)),
                Verified = false,
                Mapper = b?.Mapper ?? RomIndex.ReadMapper(g.Rom),
                Crc32 = b?.Crc32, Crc32NoHeader = b?.Crc32NoHeader,
                Size = b?.Size ?? 0,
                Note = b?.Note ?? "",
                Game = b?.Game ?? "",
                Key = g.KeyOf(),
                PathKey = "",
            };
            string baseTags = b?.Tags ?? RomIndex.SplitTitle(Path.GetFileName(g.Rom)).tags;
            p.Tags = "Patched: " + Path.GetFileName(g.Patch) + (baseTags.Length > 0 ? "  " + baseTags : "");
            p.Regions = RomIndex.ParseRegion(p.Region);
            string baseTitle = b?.Title ?? RomIndex.SplitTitle(Path.GetFileName(g.Rom)).title;
            p.SortTitle = name.StartsWith(baseTitle, StringComparison.OrdinalIgnoreCase)
                ? (b?.SortTitle ?? RomIndex.SortKey(baseTitle)) + RomIndex.Fold(name[baseTitle.Length..])
                : RomIndex.SortKey(name);
            RomIndex.SetSearchText(p, name + " " + p.Tags + " patched " + Path.GetFileNameWithoutExtension(g.Patch));
            res.Add(p);
        }
        return res;
    }
}
