using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace NesCore;

/// <summary>One game of the built-in cheat database: one or more RetroArch .cht files with the same title and region
/// (e.g. "Super Mario Bros. 3 (USA)" and "Super Mario Bros. 3 (USA) (Game Genie)").</summary>
public sealed class CheatDbGame
{
    /// <summary>Display name: the file name without ".cht" and without code-kind tags such as "(Game Genie)".</summary>
    public string Name = "";
    /// <summary>The system whose database holds the game (its codes are read with that system's decoder).</summary>
    public Systems.ConsoleSystem System;
    /// <summary>Source file names (without ".cht").</summary>
    public readonly List<string> Files = new();
    internal CheatNameKey Key = null!;
    public override string ToString() => Name;
}

/// <summary>A file / game name broken into a normalised title (for matching) and region / revision tags.</summary>
public sealed class CheatNameKey
{
    /// <summary>Normalised title tokens joined without spaces (articles dropped, roman numerals as digits, '&amp;' = and).</summary>
    public string Compact = "";
    /// <summary>Same for the main title (the part before " - " / ": "), equal to <see cref="Compact"/> without a subtitle.</summary>
    public string MainCompact = "";
    public string[] Tokens = Array.Empty<string>();
    public string[] MainTokens = Array.Empty<string>(), SubTokens = Array.Empty<string>();
    /// <summary>Title without a leading possessive ("Hudson's Adventure Island" -> "adventureisland"); null when there is none.</summary>
    public string? NoPrefixCompact;
    /// <summary>Region bits: 1 USA, 2 Europe, 4 Japan, 8 other; 0 = unknown.</summary>
    public int Regions;
    /// <summary>Tags such as (Proto), (Beta), (Hack), (Unl), [h...] - a weaker match.</summary>
    public bool Unofficial;
    public string Revision = "";

    public bool HasSubtitle => MainCompact != Compact;
}

/// <summary>
/// The cheat files of libretro-database (CC-BY-SA 4.0, see Resources/CheatDb/LICENSE.txt), one embedded gzip text bundle per
/// system (Resources/CheatDb/&lt;id&gt;-cheats.txt.gz, regenerated with <c>NesTest chtdbgen</c>; <see cref="BundleId"/>). Lines
/// <c>#@file NAME.cht</c> start each file, followed by the file's text. Loaded lazily; cheats of a game are parsed on demand with
/// <see cref="CheatImport.ParseRetroArch"/> and the game's system's decoder. Matching works on names: .cht files carry No-Intro
/// names, ROMs may have GoodNES / No-Intro / plain names (see <see cref="Match(string?[])"/>). The overloads without a system are
/// the NES's.
/// </summary>
public static class CheatDatabase
{
    public const string ResourceName = "NesCore.nes-cheats.txt.gz";
    public const string Attribution = "Contains data from libretro-database (https://github.com/libretro/libretro-database), CC-BY-SA 4.0.";

    sealed class Db
    {
        public byte[] Data = [];
        public Dictionary<string, (int off, int len)> Files = new(StringComparer.OrdinalIgnoreCase);
        public List<CheatDbGame> Games = [];
    }

    static readonly Dictionary<string, Db> _dbs = new(StringComparer.Ordinal);
    static readonly object _lock = new();

    /// <summary>The bundle a system's games are in (null: no database for it): the libretro-database folder of the same system.</summary>
    public static string? BundleId(Systems.ConsoleSystem system) => system switch
    {
        Systems.ConsoleSystem.Nes => "nes",
        Systems.ConsoleSystem.GameBoy => "gb",
        Systems.ConsoleSystem.GameBoyColor => "gbc",
        Systems.ConsoleSystem.SuperNes => "snes",
        Systems.ConsoleSystem.GameBoyAdvance => "gba",
        Systems.ConsoleSystem.MegaDrive => "md",
        Systems.ConsoleSystem.Sega32X => "32x",
        Systems.ConsoleSystem.MasterSystem => "sms",
        Systems.ConsoleSystem.GameGear => "gg",
        Systems.ConsoleSystem.Sg1000 => "sg1000",
        Systems.ConsoleSystem.PcEngine => "pce",
        Systems.ConsoleSystem.SuperGrafx => "sgx",
        Systems.ConsoleSystem.VirtualBoy => "vb",
        _ => null,
    };

    /// <summary>The embedded resource of a bundle.</summary>
    public static string ResourceOf(string bundleId) => "NesCore." + bundleId + "-cheats.txt.gz";

    /// <summary>The system has a database with at least one game.</summary>
    public static bool HasDatabase(Systems.ConsoleSystem system) => GamesOf(system).Count > 0;

    /// <summary>All NES games (sorted by name).</summary>
    public static IReadOnlyList<CheatDbGame> Games => GamesOf(Systems.ConsoleSystem.Nes);

    /// <summary>All games of a system's database (sorted by name; empty when it has none).</summary>
    public static IReadOnlyList<CheatDbGame> GamesOf(Systems.ConsoleSystem system) => For(system).Games;

    /// <summary>For tests / tools: load the NES bundle from a stream instead of the embedded resource.</summary>
    public static void LoadFrom(Stream gz) => LoadFrom(Systems.ConsoleSystem.Nes, gz);

    /// <summary>For tests / tools: load a system's bundle from a stream instead of the embedded resource.</summary>
    public static void LoadFrom(Systems.ConsoleSystem system, Stream gz)
    {
        string id = BundleId(system) ?? throw new ArgumentException("no cheat database for " + system, nameof(system));
        var db = Build(gz, system);
        lock (_lock) _dbs[id] = db;
    }

    static Db For(Systems.ConsoleSystem system)
    {
        string? id = BundleId(system);
        if (id == null) return new Db();
        lock (_lock)
        {
            if (_dbs.TryGetValue(id, out var db)) return db;
            using var s = typeof(CheatDatabase).Assembly.GetManifestResourceStream(ResourceOf(id));
            db = s == null ? new Db() : Build(s, system);
            _dbs[id] = db;
            return db;
        }
    }

    static Db Build(Stream gzStream, Systems.ConsoleSystem system)
    {
        using var gz = new GZipStream(gzStream, CompressionMode.Decompress);
        using var ms = new MemoryStream();
        gz.CopyTo(ms);
        var data = ms.ToArray();
        var files = new Dictionary<string, (int, int)>(StringComparer.OrdinalIgnoreCase);
        var marker = "#@file "u8;
        string? cur = null;
        int start = 0;
        for (int pos = 0; pos < data.Length;)
        {
            int nl = Array.IndexOf(data, (byte)'\n', pos);
            int end = nl < 0 ? data.Length : nl;
            if (data.AsSpan(pos, end - pos).StartsWith(marker))
            {
                if (cur != null) files[cur] = (start, pos - start);
                cur = Encoding.UTF8.GetString(data, pos + marker.Length, end - pos - marker.Length).Trim();
                if (cur.EndsWith(".cht", StringComparison.OrdinalIgnoreCase)) cur = cur[..^4];
                start = end + 1;
            }
            pos = end + 1;
        }
        if (cur != null) files[cur] = (start, Math.Max(0, data.Length - start));

        var groups = new Dictionary<string, CheatDbGame>();
        foreach (var name in files.Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
        {
            var key = ParseName(name);
            string display = name;
            foreach (var v in VariantTags) display = RemoveTag(display, v);
            string gk = key.Compact + "|" + key.Regions + "|" + key.Unofficial + "|" + key.Revision;
            if (!groups.TryGetValue(gk, out var g)) groups[gk] = g = new CheatDbGame { Name = display, Key = key, System = system };
            g.Files.Add(name);
        }
        return new Db { Data = data, Files = files, Games = groups.Values.OrderBy(g => g.Name, StringComparer.OrdinalIgnoreCase).ToList() };
    }

    /// <summary>File-name tags that only say which kind of codes a file holds; such files are merged with the game's other files.</summary>
    static readonly string[] VariantTags = { "(Game Genie)", "(Action Replay)", "(Pro Action Replay)", "(diff)", "(diff2)" };

    static string RemoveTag(string s, string tag)
    {
        int i = s.IndexOf(tag, StringComparison.OrdinalIgnoreCase);
        return i < 0 ? s : (s[..i] + s[(i + tag.Length)..]).Replace("  ", " ").Trim();
    }

    /// <summary>Raw .cht text of one source file (name without ".cht") of a system's database (the NES's by default), or null.</summary>
    public static string? FileText(string name, Systems.ConsoleSystem system = Systems.ConsoleSystem.Nes)
    {
        var db = For(system);
        return db.Files.TryGetValue(name, out var f) ? Encoding.UTF8.GetString(db.Data, f.off, f.len) : null;
    }

    /// <summary>All cheats of a game (every source file; duplicates by code removed). None are enabled.</summary>
    public static List<Cheat> Cheats(CheatDbGame game)
    {
        var list = new List<Cheat>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in game.Files)
        {
            var text = FileText(f, game.System);
            if (text == null) continue;
            foreach (var c in CheatImport.ParseRetroArch(text, game.System).Cheats)
            {
                if (!seen.Add(c.Code)) continue;
                c.Enabled = false;
                list.Add(c);
            }
        }
        return list;
    }

    /// <summary>Games whose name contains every word of <paramref name="query"/> (case/punctuation-insensitive), best match first.</summary>
    public static List<CheatDbGame> Search(string query, int max = 200) => Search(Systems.ConsoleSystem.Nes, query, max);

    /// <summary>The same in a system's database.</summary>
    public static List<CheatDbGame> Search(Systems.ConsoleSystem system, string query, int max = 200)
    {
        var games = GamesOf(system);
        var words = Fold(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return games.Take(max).ToList();
        var r = new List<CheatDbGame>();
        foreach (var g in games)
        {
            string f = Fold(g.Name);
            string squashed = f.Replace(" ", "");
            if (words.All(w => f.Contains(w, StringComparison.Ordinal) || squashed.Contains(w, StringComparison.Ordinal))) r.Add(g);
        }
        string q = Fold(query);
        return r.OrderBy(g => Fold(g.Name).StartsWith(q, StringComparison.Ordinal) ? 0 : 1).ThenBy(g => g.Name, StringComparer.OrdinalIgnoreCase).Take(max).ToList();
    }

    // ------------------------------------------------------------------ matching

    /// <summary>A candidate game with its match score (100 = same normalised title and region).</summary>
    public readonly record struct MatchResult(CheatDbGame Game, int Score, string How);

    /// <summary>
    /// Finds the database games matching a loaded ROM, best first. <paramref name="names"/> are what we know about the ROM (file name,
    /// zip entry name, library / game DB title); null or empty ones are ignored. Matching tiers: same normalised title; one side without
    /// subtitle ("1943" = "1943 - The Battle of Midway"); without a trailing " 1"; then a token-overlap fuzzy match that never accepts
    /// different numbers ("Mega Man 2" never matches "Mega Man 3"). Among equal titles the same region wins, then USA, then official releases.
    /// </summary>
    public static List<MatchResult> Match(params string?[] names) => Match(Systems.ConsoleSystem.Nes, names);

    /// <summary>The same in a system's database.</summary>
    public static List<MatchResult> Match(Systems.ConsoleSystem system, params string?[] names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var games = GamesOf(system);
        var keys = names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => ParseName(Path.GetFileName(n!.Trim()))).Where(k => k.Compact.Length > 0).ToList();
        var best = new Dictionary<CheatDbGame, MatchResult>();
        if (keys.Count == 0) return new();
        int regions = keys.Aggregate(0, (r, k) => r | k.Regions);
        bool unofficial = keys.Any(k => k.Unofficial);
        foreach (var g in games)
        {
            foreach (var q in keys)
            {
                var (score, how) = TitleScore(q, g.Key);
                if (score == 0) continue;
                // region: same > USA (most cheats target US releases) > other
                if (regions != 0 && (g.Key.Regions & regions) != 0) score += 6;
                else if (regions == 0 && (g.Key.Regions & 1) != 0) score += 4;
                else if (g.Key.Regions == 0) score += 1;
                if (g.Key.Unofficial == unofficial) score += 2;
                if (g.Key.Revision.Length == 0 || keys.Any(k => k.Revision == g.Key.Revision)) score += 1;
                if (!best.TryGetValue(g, out var prev) || prev.Score < score) best[g] = new MatchResult(g, score, how);
            }
        }
        return best.Values.OrderByDescending(m => m.Score).ThenBy(m => m.Game.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Best match or null (only matches at or above the fuzzy threshold are returned by <see cref="Match(string?[])"/>).</summary>
    public static CheatDbGame? BestMatch(params string?[] names) => Match(names).FirstOrDefault().Game;

    static (int score, string how) TitleScore(CheatNameKey q, CheatNameKey g)
    {
        if (q.Compact == g.Compact) return (90, "title");
        if (q.Compact == g.MainCompact || q.MainCompact == g.Compact) return (80, "main title");
        string q1 = StripTrailingOne(q), g1 = StripTrailingOne(g);
        if (q1 == g.Compact || g1 == q.Compact || (q1 != q.Compact && q1 == g.MainCompact)) return (75, "without ' 1'");
        if (q.HasSubtitle && g.HasSubtitle && q.MainCompact == g.MainCompact && q.MainCompact.Length >= 6)
        {
            double ds = OrderedSimilarity(q.Tokens, g.Tokens);
            if (ds >= 0.6 && SameNumbers(q.Tokens, g.Tokens)) return (60, "main title, similar subtitle");
        }
        if (!SameNumbers(q.Tokens, g.Tokens)) return (0, "");
        // series / publisher prefix: "Base Wars" = "Cyber Stadium Series - Base Wars", "Hudson's Adventure Island" = "Adventure Island"
        if (SubtitleIs(q, g) || SubtitleIs(g, q)) return (55, "series prefix");
        if ((q.NoPrefixCompact is { Length: >= 8 } qn && qn == g.Compact) || (g.NoPrefixCompact is { Length: >= 8 } gn && gn == q.Compact)) return (55, "possessive prefix");
        // title and subtitle swapped: "Startropics II - Zoda's Revenge" = "Zoda's Revenge - StarTropics II"
        if (q.SubTokens.Length > 0 && g.SubTokens.Length > 0 && q.MainTokens.SequenceEqual(g.SubTokens) && q.SubTokens.SequenceEqual(g.MainTokens)) return (55, "swapped");
        // fuzzy: ordered token overlap (spelling variants of one or two words), numbers must agree
        double d = OrderedSimilarity(q.Tokens, g.Tokens);
        if (d > 0.8 && Math.Min(q.Tokens.Length, g.Tokens.Length) >= 2) return (40 + (int)(d * 10), "fuzzy");
        return (0, "");
    }

    /// <summary>The longer name's subtitle is the whole shorter title (at least 2 words or 8 letters).</summary>
    static bool SubtitleIs(CheatNameKey longer, CheatNameKey shorter)
        => longer.SubTokens.Length > 0 && (shorter.Tokens.Length >= 2 || shorter.Compact.Length >= 8) && longer.SubTokens.SequenceEqual(shorter.Tokens);

    /// <summary>2 * LCS(tokens) / (|a| + |b|).</summary>
    static double OrderedSimilarity(string[] a, string[] b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        var dp = new int[a.Length + 1, b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                dp[i, j] = a[i - 1] == b[j - 1] ? dp[i - 1, j - 1] + 1 : Math.Max(dp[i - 1, j], dp[i, j - 1]);
        return 2.0 * dp[a.Length, b.Length] / (a.Length + b.Length);
    }

    static string StripTrailingOne(CheatNameKey k)
        => k.Tokens.Length > 1 && k.Tokens[^1] == "1" ? string.Concat(k.Tokens[..^1]) : k.Compact;

    static bool SameNumbers(string[] a, string[] b)
    {
        var na = a.Where(IsNumber).ToHashSet();
        var nb = b.Where(IsNumber).ToHashSet();
        return na.SetEquals(nb);
    }
    static bool IsNumber(string t) => t.Length > 0 && t.All(char.IsDigit);


    // ------------------------------------------------------------------ name normalisation

    static readonly Dictionary<string, int> RegionWords = new(StringComparer.OrdinalIgnoreCase)
    {
        ["usa"] = 1, ["us"] = 1, ["u"] = 1, ["america"] = 1, ["canada"] = 1,
        ["europe"] = 2, ["e"] = 2, ["pal"] = 2, ["uk"] = 2, ["germany"] = 2, ["g"] = 2, ["france"] = 2, ["f"] = 2, ["spain"] = 2, ["s"] = 2,
        ["italy"] = 2, ["i"] = 2, ["sweden"] = 2, ["netherlands"] = 2, ["scandinavia"] = 2, ["australia"] = 2, ["a"] = 2,
        ["japan"] = 4, ["j"] = 4, ["world"] = 7, ["w"] = 7, ["ju"] = 5, ["uj"] = 5, ["ue"] = 3, ["eu"] = 3, ["je"] = 6,
        ["asia"] = 8, ["korea"] = 8, ["k"] = 8, ["china"] = 8, ["ch"] = 8, ["taiwan"] = 8, ["brazil"] = 8, ["b"] = 8, ["hong kong"] = 8, ["russia"] = 8,
    };

    static readonly string[] UnofficialTags = { "proto", "beta", "demo", "sample", "hack", "unl", "pirate", "aftermarket", "homebrew", "pd", "bootleg", "translation", "t+", "t-", "multicart" };

    static readonly Dictionary<string, string> Roman = new()
    {
        ["ii"] = "2", ["iii"] = "3", ["iv"] = "4", ["v"] = "5", ["vi"] = "6", ["vii"] = "7", ["viii"] = "8", ["ix"] = "9", ["x"] = "10",
    };

    static readonly Dictionary<string, string> Synonyms = new()
    {
        ["brothers"] = "bros", ["versus"] = "vs", ["mister"] = "mr", ["doctor"] = "dr", ["saint"] = "st", ["junior"] = "jr",
        ["one"] = "1", ["two"] = "2", ["three"] = "3", ["four"] = "4",
    };

    /// <summary>Parses a file or game name ("Addams Family, The - Pugsley's Scavenger Hunt (U) [!].nes") into a matching key.</summary>
    public static CheatNameKey ParseName(string name)
    {
        string s = name.Trim();
        foreach (var ext in new[] { ".cht", ".nes", ".zip", ".unf", ".unif", ".fds", ".7z", ".nsf" })
            if (s.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) { s = s[..^ext.Length]; break; }
        var key = new CheatNameKey();
        // tags: (...) and [...] anywhere
        var title = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch == '(' || ch == '[')
            {
                char close = ch == '(' ? ')' : ']';
                int j = s.IndexOf(close, i + 1);
                if (j < 0) { title.Append(s, i, s.Length - i); break; }
                Tag(key, s[(i + 1)..j], ch == '[');
                i = j;
                continue;
            }
            title.Append(ch);
        }
        string t = title.ToString().Trim();
        // "Title, The - Subtitle" / "Title, The" (also ", A" / ", An")
        string main = t, sub = "";
        int dash = IndexOfSubtitle(t);
        if (dash >= 0) { main = t[..dash]; sub = t[dash..]; }
        foreach (var art in new[] { ", The", ", A", ", An" })
            if (main.TrimEnd().EndsWith(art, StringComparison.OrdinalIgnoreCase)) { main = art[2..] + " " + main.TrimEnd()[..^art.Length]; break; }
        var mainTokens = Tokens(main);
        var subTokens = Tokens(sub);
        var allTokens = mainTokens.Concat(subTokens).ToArray();
        key.Tokens = allTokens;
        key.MainTokens = mainTokens;
        key.SubTokens = subTokens;
        // leading possessive within the first three words: "Hudson's ...", "David Crane's ...", "Jim Henson's ..."
        var pm = System.Text.RegularExpressions.Regex.Match(main, @"^\s*(?:\S+\s+){0,2}?\S+['\u2019]s\s+(?=\S)");
        if (pm.Success)
        {
            var rest = Tokens(main[pm.Length..]).Concat(subTokens).ToArray();
            if (rest.Length > 0) key.NoPrefixCompact = string.Concat(rest);
        }
        key.Compact = string.Concat(allTokens);
        key.MainCompact = string.Concat(mainTokens);
        return key;
    }

    static int IndexOfSubtitle(string t)
    {
        int a = t.IndexOf(" - ", StringComparison.Ordinal);
        int b = t.IndexOf(": ", StringComparison.Ordinal);
        if (a < 0) return b;
        if (b < 0) return a;
        return Math.Min(a, b);
    }

    static void Tag(CheatNameKey key, string tag, bool square)
    {
        string t = tag.Trim();
        if (t.Length == 0) return;
        string low = t.ToLowerInvariant();
        if (square)
        {   // GoodNES: [!] verified, [b] bad, [h] hack, [o] overdump, [T+Eng] translation, [p] pirate
            if (low.StartsWith('h') || low.StartsWith('t') || low.StartsWith('p') || low.StartsWith('b')) key.Unofficial = true;
            return;
        }
        var parts = t.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && parts.All(p => RegionWords.ContainsKey(p)))
        {
            foreach (var p in parts) key.Regions |= RegionWords[p];
            return;
        }
        if (low.StartsWith("rev", StringComparison.Ordinal) || low.StartsWith("prg", StringComparison.Ordinal) || (low.StartsWith('v') && low.Length > 1 && char.IsDigit(low[1]))) { key.Revision = low.Replace(" ", ""); return; }
        if (UnofficialTags.Any(u => low.StartsWith(u, StringComparison.Ordinal))) key.Unofficial = true;
    }

    static string[] Tokens(string s)
    {
        s = s.Replace("AD&D", "Advanced Dungeons & Dragons", StringComparison.OrdinalIgnoreCase);
        var sb = new StringBuilder(s.Length + 8);
        foreach (char ch0 in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch0) == UnicodeCategory.NonSpacingMark) continue;
            char ch = char.ToLowerInvariant(ch0);
            if (ch == '\'' || ch == '’' || ch == '.') continue;            // "Pugsley's" = "pugsleys", "Bros." = "bros"
            if (ch == '&') { sb.Append(" and "); continue; }
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        var r = new List<string>();
        var words = sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            // articles and "and" are dropped ("&" is written "_" in the database's file names)
            if (w is "the" or "a" or "an" or "and") continue;
            if (w == "i" && i == words.Length - 1 && r.Count > 0) w = "1";   // "Final Fantasy I"
            if (Roman.TryGetValue(w, out var n)) w = n;
            else if (Synonyms.TryGetValue(w, out var syn)) w = syn;
            r.Add(w);
        }
        return r.ToArray();
    }

    /// <summary>Lower-case, accents removed, punctuation as spaces (for search).</summary>
    static string Fold(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char ch0 in s.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch0) == UnicodeCategory.NonSpacingMark) continue;
            if (ch0 == '\'' || ch0 == '.') continue;
            char ch = char.ToLowerInvariant(ch0);
            sb.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }
}
