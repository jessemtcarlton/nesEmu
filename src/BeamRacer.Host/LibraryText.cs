using System.Globalization;
using System.Text.RegularExpressions;
using NesCore.Library;

namespace NesEmu;

/// <summary>
/// The library window's words and lookups that are not about a window, shared by the Windows app's LibraryForm and the
/// cross-platform app's LibraryWindow: the mapper names, the "last played" column, the details beside the list, the picture
/// to preview (a same-name picture next to the game, else its newest screenshot) and the screenshot file name both apps save.
/// </summary>
public static partial class LibraryText
{
    /// <summary>The common iNES mapper numbers' board names (the Mapper column and filter).</summary>
    public static readonly IReadOnlyDictionary<int, string> MapperNames = new Dictionary<int, string>
    {
        [0] = "NROM", [1] = "MMC1", [2] = "UxROM", [3] = "CNROM", [4] = "MMC3", [5] = "MMC5", [7] = "AxROM", [9] = "MMC2", [10] = "MMC4",
        [11] = "Color Dreams", [16] = "Bandai FCG", [19] = "Namco 163", [21] = "VRC4", [22] = "VRC2", [23] = "VRC2/4", [24] = "VRC6", [25] = "VRC4",
        [26] = "VRC6", [34] = "BNROM", [66] = "GxROM", [69] = "FME-7", [71] = "Camerica", [85] = "VRC7", [206] = "Namco 108",
    };

    /// <summary>The Mapper column's text ("4  MMC3"; "" for a game with no mapper).</summary>
    public static string MapperColumn(int mapper) => mapper < 0 ? "" : mapper.ToString(CultureInfo.InvariantCulture) + (MapperNames.TryGetValue(mapper, out var n) ? "  " + n : "");

    /// <summary>A mapper filter choice's text with its game count ("4 MMC3  (120)").</summary>
    public static string MapperChoice(int mapper, int games) =>
        string.Create(CultureInfo.InvariantCulture, $"{mapper}{(MapperNames.TryGetValue(mapper, out var n) ? " " + n : "")}  ({games})");

    /// <summary>"1 favourite", "3 favourites".</summary>
    public static string Favourites(int n) => n == 1 ? "1 favourite" : n.ToString(CultureInfo.CurrentCulture) + " favourites";

    /// <summary>The Last played column: today / yesterday with the time, the weekday within a week, else the date.</summary>
    public static string When(long unixMs)
    {
        if (unixMs == 0) return "";
        var t = DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime;
        var days = (DateTime.Today - t.Date).TotalDays;
        return days switch
        {
            0 => "Today " + t.ToString("HH:mm", CultureInfo.CurrentCulture),
            1 => "Yesterday " + t.ToString("HH:mm", CultureInfo.CurrentCulture),
            < 7 => t.ToString("dddd", CultureInfo.CurrentCulture),
            _ => t.ToString("yyyy-MM-dd", CultureInfo.CurrentCulture),
        };
    }

    /// <summary>What is missing of a patched game ("ROM not found: ...", one line each).</summary>
    public static string MissingText(PatchedGame g)
    {
        ArgumentNullException.ThrowIfNull(g);
        var parts = new List<string>();
        if (!File.Exists(g.Rom)) parts.Add("ROM not found: " + g.Rom);
        if (!File.Exists(g.Patch)) parts.Add("Patch not found: " + g.Patch);
        return string.Join("\n", parts);
    }

    /// <summary>The details shown beside the list for the selected game.</summary>
    public static List<string> Details(RomEntry e, LibraryState state, bool missing)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(state);
        long played = state.LastPlayed(e);
        var lines = new List<string> { e.Title };
        if (e.Patched is { } pg)
        {
            lines.Add("Patched game: " + Path.GetFileName(pg.Rom) + " + " + Path.GetFileName(pg.Patch));
            if (missing) lines.Add("⚠ " + MissingText(pg));
            lines.Add("Own saves: \"" + PatchedGame.SaveName(pg.Rom, pg.Patch) + "\"");
        }
        else if (e.Tags.Length > 0) lines.Add(e.Tags);
        lines.Add("");
        lines.Add($"{e.SystemLabel}   ·   {e.CategoryLabel}   ·   {(e.Region.Length > 0 ? e.Region : "no region")}   ·   {(e.Verified ? "verified good dump [!]" : "not verified")}");
        if (e.Mapper >= 0) lines.Add("Mapper " + e.Mapper.ToString(CultureInfo.InvariantCulture) + (MapperNames.TryGetValue(e.Mapper, out var mn) ? " (" + mn + ")" : ""));
        if (e.Crc32NoHeader is uint crc) lines.Add(string.Create(CultureInfo.InvariantCulture, $"CRC32 {crc:X8} (without header)"));
        if (e.Size > 0) lines.Add(string.Create(CultureInfo.CurrentCulture, $"{e.Size / 1024.0:0.#} KB"));
        if (e.Note.Length > 0) lines.Add("Note: " + e.Note);
        lines.Add(played > 0 ? "Last played " + DateTimeOffset.FromUnixTimeMilliseconds(played).LocalDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.CurrentCulture) : "Never played");
        if (state.IsFavourite(e)) lines.Add("★ Favourite");
        lines.Add("");
        lines.Add(e.Patched is { } p2 ? p2.Patch : e.File);
        return lines;
    }

    /// <summary>Box art names to look up for an entry (the base game's for a patched one).</summary>
    public static List<string> BoxArtNames(RomEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var b = e.Patched != null ? e.Base : e;
        return b == null ? [] : BoxArt.Candidates(b.FileName, b.Title, b.Region, b.Category);
    }

    /// <summary>A name made safe for a file name (each character a file name cannot hold becomes '_').</summary>
    public static string SafeName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var bad = Path.GetInvalidFileNameChars();
        return string.Concat(name.Select(c => Array.IndexOf(bad, c) >= 0 ? '_' : c));
    }

    /// <summary>The screenshot file for a game now: "&lt;game&gt;_yyyyMMdd_HHmmss_fff[_filtered].png" in the screenshot folder,
    /// the name <see cref="ScreenshotIndex"/> reads back for the library's preview.</summary>
    public static string ScreenshotPath(string romName, bool filtered) =>
        Path.Combine(Settings.ScreenshotDir, $"{SafeName(romName)}_{DateTime.Now.ToString("yyyyMMdd_HHmmss_fff", CultureInfo.InvariantCulture)}{(filtered ? "_filtered" : "")}.png");

    [GeneratedRegex(@"^(.*)_(\d{8}_\d{6}_\d{3})(_filtered)?\.png$", RegexOptions.IgnoreCase)]
    private static partial Regex ShotName();

    /// <summary>The newest screenshot of each game in the screenshot folder, by its safe name (later names win).</summary>
    public static Dictionary<string, string> ScreenshotIndex()
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists(Settings.ScreenshotDir)) return d;
            foreach (var f in Directory.EnumerateFiles(Settings.ScreenshotDir, "*.png").OrderBy(f => f, StringComparer.Ordinal))
                if (ShotName().Match(Path.GetFileName(f)) is { Success: true } m) d[m.Groups[1].Value] = f;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // no preview: the folder cannot be read
        return d;
    }

    /// <summary>The picture to preview for an entry: a patched game's own screenshot, a same-name .png / .jpg next to the game,
    /// else its newest screenshot; null for none. <paramref name="shots"/> is <see cref="ScreenshotIndex"/>, made once per window.</summary>
    public static string? FindImage(RomEntry e, Func<Dictionary<string, string>> shots)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(shots);
        if (e.FullPath == null) return null;
        if (e.Patched is { } pg && shots().TryGetValue(SafeName(PatchedGame.SaveName(pg.Rom, pg.Patch)), out var ps)) return ps;
        foreach (var ext in new[] { ".png", ".jpg" })
        {
            var p = Path.ChangeExtension(e.FullPath, ext);
            if (File.Exists(p)) return p;
        }
        return shots().TryGetValue(SafeName(Path.GetFileNameWithoutExtension(e.FullPath)), out var s) ? s : null;
    }

    /// <summary>Records a game opened in the play history (its content key, so it matches the library's entry, and its path key).</summary>
    public static void RecordPlayed(Settings settings, string path)
    {
        ArgumentNullException.ThrowIfNull(settings);
        try
        {
            string full = Path.GetFullPath(path);
            settings.Library.State.MarkPlayed(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), 2000, RomIndex.KeyForFile(full), RomIndex.PathKey(full));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { } // history only
    }
}
