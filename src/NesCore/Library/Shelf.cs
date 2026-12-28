using System.Globalization;
using System.Text;

namespace NesCore.Library;

/// <summary>How a front end's shelf is ordered.</summary>
public enum ShelfSort
{
    /// <summary>By title (the sort key: "The Legend of Zelda" under L).</summary>
    Name,
    /// <summary>Most recently played first; never played last, by title.</summary>
    Recent,
    /// <summary>Most often played first; never played last, by title.</summary>
    MostPlayed,
}

/// <summary>
/// The shelf's A-Z index: the letter a title files under (its <see cref="RomIndex.SortKey"/>'s first character: "The Legend of
/// Zelda" under L, digits and anything else under #) and, for a list in that order, where each letter starts, for a letter
/// picker or fast-scroll index.
/// </summary>
public static class ShelfLetters
{
    /// <summary>The picker's letters: # (digits and the rest), then A to Z.</summary>
    public const string All = "#ABCDEFGHIJKLMNOPQRSTUVWXYZ";

    /// <summary>The letter a title files under ('#' for a digit or anything that is not A-Z after folding accents).</summary>
    public static char Of(string title)
    {
        string k = RomIndex.SortKey(title ?? "");
        if (k.Length == 0) return '#';
        char c = char.ToUpperInvariant(k[0]);
        return c is >= 'A' and <= 'Z' ? c : '#';
    }

    /// <summary>For items in title order: the first position of each letter of <see cref="All"/> (-1 when none files under it).
    /// <paramref name="letterAt"/> gives an item's letter, or '\0' for one that does not count (a header).</summary>
    public static int[] Starts(int count, Func<int, char> letterAt)
    {
        ArgumentNullException.ThrowIfNull(letterAt);
        var starts = new int[All.Length];
        Array.Fill(starts, -1);
        for (int i = 0; i < count; i++)
        {
            char c = letterAt(i);
            if (c == '\0') continue;
            int at = All.IndexOf(c, StringComparison.Ordinal);
            if (at >= 0 && starts[at] < 0) starts[at] = i;
        }
        return starts;
    }

    /// <summary>Where a jump to letter <paramref name="index"/> of <see cref="All"/> lands: its first item, else the next letter's
    /// that has one, else the last letter's before it (-1 for an empty list).</summary>
    public static int Target(int[] starts, int index)
    {
        ArgumentNullException.ThrowIfNull(starts);
        index = Math.Clamp(index, 0, starts.Length - 1);
        for (int i = index; i < starts.Length; i++) if (starts[i] >= 0) return starts[i];
        for (int i = index - 1; i >= 0; i--) if (starts[i] >= 0) return starts[i];
        return -1;
    }
}

/// <summary>
/// How often and when each game was played, by its library key (RomIndex.KeyForRom, or the path for a game without one), for the
/// "Most played" and "Recent" orders. Kept as text, one game a line: key, plays, last played (unix ms), tab-separated; at most
/// <see cref="Max"/> games (the least recently played go first).
/// </summary>
public sealed class PlayStats
{
    /// <summary>Most games remembered.</summary>
    public const int Max = 5000;
    readonly Dictionary<string, (int Plays, long Last)> _games = new(StringComparer.Ordinal);

    public int Count => _games.Count;

    /// <summary>Times played (0 = never).</summary>
    public int Plays(string? key) => key != null && _games.TryGetValue(key, out var g) ? g.Plays : 0;

    /// <summary>Last played, unix ms (0 = never).</summary>
    public long Last(string? key) => key != null && _games.TryGetValue(key, out var g) ? g.Last : 0;

    /// <summary>Counts a play now (<paramref name="unixMs"/>) under the key.</summary>
    public void Played(string key, long unixMs)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var g = _games.GetValueOrDefault(key);
        _games[key] = (g.Plays + 1, Math.Max(g.Last, unixMs));
        if (_games.Count > Max)
            foreach (var old in _games.OrderBy(p => p.Value.Last).Take(_games.Count - Max).Select(p => p.Key).ToList()) _games.Remove(old);
    }

    /// <summary>Counts a play of a game the library knows by its uri and, when it has one, its CRC key (a game opened another way
    /// still counts on its index entry). The uri and the key are one game: counted once under each, never twice under one.</summary>
    public void Played(string uri, string? key, long unixMs)
    {
        ArgumentException.ThrowIfNullOrEmpty(uri);
        Played(uri, unixMs);
        if (key != null && key != uri) Played(key, unixMs);
    }

    /// <summary>The key a patched game's plays count under: its base ROM and its patch, apart from the unpatched ROM (a patched
    /// game is another game for the library's orders).</summary>
    public static string PatchKey(string romUri, string patchUri) => "patch:" + romUri + "|" + patchUri;

    public string Serialize()
    {
        var sb = new StringBuilder();
        foreach (var (k, (plays, last)) in _games.OrderByDescending(p => p.Value.Last))
            sb.Append(k.Replace('\t', ' ').Replace('\n', ' ')).Append('\t').Append(plays.ToString(CultureInfo.InvariantCulture))
              .Append('\t').Append(last.ToString(CultureInfo.InvariantCulture)).Append('\n');
        return sb.ToString();
    }

    /// <summary>Reads <see cref="Serialize"/>'s text; lines that do not parse are skipped.</summary>
    public static PlayStats Parse(string? text)
    {
        var s = new PlayStats();
        if (string.IsNullOrEmpty(text)) return s;
        foreach (var line in text.Split('\n'))
        {
            var f = line.Split('\t');
            if (f.Length < 3 || f[0].Length == 0) continue;
            if (!int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int plays) || plays < 0) continue;
            if (!long.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long last)) continue;
            if (s._games.Count < Max) s._games[f[0]] = (plays, last);
        }
        return s;
    }

    /// <summary>Orders items for a shelf: <see cref="ShelfSort.Name"/> leaves them as they are (already in title order);
    /// Recent and MostPlayed put played games first, the rest after in their original order (a stable sort).
    /// <paramref name="lastBefore"/> gives an item's last play from the front end's own history (its recent list) for an item
    /// the stats do not know yet, so a game played before the stats existed still sorts as played.</summary>
    public List<T> Order<T>(IEnumerable<T> items, ShelfSort sort, Func<T, string?> key, Func<T, long>? lastBefore = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(key);
        var list = items.ToList();
        if (sort == ShelfSort.Name) return list;
        var ranked = list.Select((item, i) => (item, i, plays: Plays(key(item)), last: LastOrFallback(item, key, lastBefore))).ToList();
        ranked.Sort((a, b) =>
        {
            int c = sort == ShelfSort.MostPlayed ? b.plays.CompareTo(a.plays) : 0;
            if (c == 0) c = b.last.CompareTo(a.last);
            return c != 0 ? c : a.i.CompareTo(b.i);
        });
        return ranked.Select(r => r.item).ToList();
    }

    /// <summary>The item's last play: the stats' when they know it, else the front end's own (0 = never).</summary>
    long LastOrFallback<T>(T item, Func<T, string?> key, Func<T, long>? lastBefore)
    {
        long last = Last(key(item));
        return last == 0 && lastBefore != null ? lastBefore(item) : last;
    }
}
