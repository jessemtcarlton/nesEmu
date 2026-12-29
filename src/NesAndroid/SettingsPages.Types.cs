using System.Globalization;
using System.Text;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>
/// The Settings screen's pages and rows: the desktop apps' Settings window model (src/BeamRacer.Host/SettingsModel.Rows.cs) as far
/// as the Android app offers it, with the same keys, labels, page ids and titles. The Android app does not reference
/// BeamRacer.Host, so <see cref="All"/> (SettingsPages.cs) is written from the model by <c>NesTest settingspages --write</c>, and
/// androidinputtest fails when it is out of date or when a row has no <c>Bind("key", ...)</c> in MainActivity (or a binding names
/// no row). Plain C# (no Android types): compiled into tools/NesTest too.
/// </summary>
public static partial class SettingsPages
{
    /// <summary>A row: its key (the model's), label, the other words the search finds it by, the model's own description (empty for
    /// a menu row: the binding gives its help), whether a change needs a new console (it waits for Done), and when it is greyed
    /// (<see cref="Limit"/>, the model's SettingLimits).</summary>
    public sealed record Row(string Key, string Label, string Words, string Tip, bool Restarts, Limit Limits = Limit.None);

    /// <summary>When a row is greyed, as the model's SettingLimits (the same values).</summary>
    [Flags]
    public enum Limit { None = 0, Hardcore = 1, Netplay = 2, Movie = 4, HostSets = 8 }

    /// <summary>Why a row is greyed now, in the house wording, or null (the model's LimitReason, in its order).</summary>
    public static string? LimitReason(Limit limits, bool movie, bool netplay, bool guest, bool hardcore) =>
        (limits & Limit.Movie) != 0 && movie ? OffMovie
        : (limits & Limit.Netplay) != 0 && netplay ? OffNetplay
        : (limits & Limit.HostSets) != 0 && guest ? SetByHost
        : (limits & Limit.Hardcore) != 0 && hardcore ? OffHardcore
        : null;

    /// <summary>A page: the list on the left shows <see cref="Title"/>; <see cref="Rows"/> are its own rows, <see cref="Also"/> the keys of
    /// rows of other pages it shows too; <see cref="Systems"/>: a system's page (null for the others).</summary>
    public sealed record Page(string Id, string Title, ConsoleSystem[]? Systems, Row[] Rows, string[] Also)
    {
        /// <summary>Its own rows, then the rows it also shows.</summary>
        public IEnumerable<Row> AllRows => Rows.Concat(Also.Select(Find));
    }

    /// <summary>The row with this key (on its home page).</summary>
    public static Row Find(string key) => All.SelectMany(p => p.Rows).First(r => r.Key == key);

    /// <summary>The home page of a row.</summary>
    public static Page HomeOf(string key) => All.First(p => p.Rows.Any(r => r.Key == key));

    /// <summary>The pages in the screen's order with <paramref name="running"/>'s system page first (null: no game). Every system's
    /// page is there whatever runs.</summary>
    public static IReadOnlyList<Page> For(ConsoleSystem? running)
    {
        var list = All.ToList();
        int at = running is { } r ? list.FindIndex(p => p.Systems != null && p.Systems.Contains(r)) : -1;
        if (at > 0) { var p = list[at]; list.RemoveAt(at); list.Insert(0, p); }
        return list;
    }

    /// <summary>A page's title in the list: the running system's page says so.</summary>
    public static string TitleOf(Page page, ConsoleSystem? running) =>
        running is { } r && page.Systems != null && page.Systems.Contains(r) ? page.Title + " (running)" : page.Title;

    /// <summary>The rows whose label, words or page title hold every word of <paramref name="query"/> (case and accents ignored), in
    /// page order, each once (the model's search, without the descriptions and choices it can read on the desktop).</summary>
    public static IReadOnlyList<(Page Page, Row Row)> Search(string query)
    {
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return [];
        var found = new List<(Page, Row)>();
        foreach (var p in All)
            foreach (var r in p.Rows)
            {
                string hay = Fold(r.Label + " " + r.Words + " " + p.Title + " " + r.Tip);
                if (words.All(w => hay.Contains(w, StringComparison.Ordinal))) found.Add((p, r));
            }
        return found;
    }

    /// <summary>Lower case, accents off, punctuation as spaces (so "pokemon" finds "Pokémon"), as the model's search.</summary>
    static string Fold(string text)
    {
        var d = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (char c in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return sb.ToString();
    }

    /// <summary>The house sentences a row gives beside it (docs/STYLE.md, "Limits").</summary>
    public const string RestartsText = "Restarts the game.", OffHardcore = "Off in hardcore mode.", OffNetplay = "Off in netplay.",
        OffMovie = "Off while a movie plays or records.", SetByHost = "Set by the host.";
}
