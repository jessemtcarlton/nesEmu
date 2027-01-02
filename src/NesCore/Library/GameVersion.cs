using System.Globalization;
using System.Text;
using NesCore.NetplayContent;

namespace NesCore.Library;

/// <summary>What a file's name says about the version it is, beside its title.</summary>
[Flags]
public enum VersionFlags
{
    None = 0,
    /// <summary>[!] or the index's verified mark: a known good dump.</summary>
    Verified = 1,
    /// <summary>A No-Intro name (full region names, no GoodTools brackets): No-Intro lists good dumps only.</summary>
    NoIntro = 2,
    /// <summary>[b]: a bad dump.</summary>
    Bad = 4,
    /// <summary>[o]: an overdump.</summary>
    Overdump = 8,
    /// <summary>[h] or (Hack): a hack.</summary>
    Hack = 16,
    /// <summary>[T+...] / [T-...] or the Translations folder: a fan translation.</summary>
    Translation = 32,
    /// <summary>[t]: a trainer added.</summary>
    Trainer = 64,
    /// <summary>[p] or (Pirate): a pirate copy.</summary>
    Pirate = 128,
    /// <summary>[a] or (Alt): an alternate dump.</summary>
    Alternate = 256,
    /// <summary>[f]: fixed to run on emulators or copiers.</summary>
    Fixed = 512,
    /// <summary>(Proto), (Beta), (Demo), (Sample), (Kiosk), (Debug): not the released game.</summary>
    Prerelease = 1024,
    /// <summary>A remembered ROM + patch combination.</summary>
    Patched = 2048,
}

/// <summary>
/// A library entry's place among the versions of its game (<see cref="GameGroups"/>): the group it belongs to (system and title,
/// the title without its tags), the release it is (the tags without a disc number, so the discs of a set are one release), its
/// disc, regions, revision and flags. Read once per entry from its file name (<see cref="RomEntry.Title"/> and
/// <see cref="RomEntry.Tags"/>, split by <see cref="GameNameParts"/>), then kept with the entry.
/// </summary>
public sealed class GameVersion
{
    /// <summary>The group: the system's id and the title (an index.csv's "game" column when it has one) folded, its article moved ("Legend of Zelda, The" and "The Legend of
    /// Zelda" are one), its punctuation dropped ("Zelda II - The..." and "Zelda II: The..." are one).</summary>
    public string GroupKey = "";
    /// <summary>The release: the folder, the tags without the disc tag and (but for discs and playlists) the extension, lower case;
    /// the discs of a set and their playlist share it.</summary>
    public string ReleaseKey = "";
    /// <summary>The disc of a set ("(Disc 2)" is 2); 0 for a game on one medium and for a playlist of the discs (.m3u).</summary>
    public int Disc;
    /// <summary>The regions, as No-Intro names ("USA", "Europe", "Germany"); GoodTools codes are read as their names.</summary>
    public string[] Countries = [];
    /// <summary>The revision as a number to compare: (Rev 1), (Rev A), (PRG1) are 1, (v1.1) is 0.1, a date 2005-07-18 is 20050718.</summary>
    public double Revision;
    /// <summary>The revision as written ("Rev 1", "PRG1", "v1.1"), or "".</summary>
    public string RevisionText = "";
    public VersionFlags Flags;

    /// <summary>The order of kinds: 0 a release, 1 a prototype / beta / demo, 2 a bad or overdumped or pirate copy, 3 a hack,
    /// translation, trainer or patched game (listed last and never the preferred one while a cleaner version is there).</summary>
    public int Tier =>
        (Flags & (VersionFlags.Hack | VersionFlags.Translation | VersionFlags.Trainer | VersionFlags.Patched)) != 0 ? 3
        : (Flags & (VersionFlags.Bad | VersionFlags.Overdump | VersionFlags.Pirate)) != 0 ? 2
        : (Flags & VersionFlags.Prerelease) != 0 ? 1 : 0;

    /// <summary>A known good dump: [!], the index's mark, or a No-Intro name.</summary>
    public bool Good => (Flags & (VersionFlags.Verified | VersionFlags.NoIntro)) != 0;

    /// <summary>The entry's version, read once and kept with it.</summary>
    public static GameVersion Of(RomEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return e.VersionCache ??= Read(e);
    }

    static GameVersion Read(RomEntry e)
    {
        var v = new GameVersion();
        string tags = e.Tags;
        if (e.Patched != null) v.Flags |= VersionFlags.Patched;
        if (e.Verified) v.Flags |= VersionFlags.Verified;
        if (e.Category.Equals("_Translations", StringComparison.OrdinalIgnoreCase)) v.Flags |= VersionFlags.Translation;
        if (e.Category.Equals("_Prototypes", StringComparison.OrdinalIgnoreCase)) v.Flags |= VersionFlags.Prerelease;
        // GameNameParts reads the revision the netplay offers use too
        var parts = GameNameParts.Parse(e.FileName);
        v.RevisionText = parts.Revision;
        v.Revision = RevisionValue(parts.Revision);
        bool brackets = false, fullNames = false;
        var release = new StringBuilder(tags.Length);
        int i = 0;
        while (i < tags.Length)
        {
            char open = tags[i];
            if (open != '(' && open != '[') { i++; continue; }
            char close = open == '(' ? ')' : ']';
            int j = tags.IndexOf(close, i + 1);
            if (j < 0) break;
            string t = tags[(i + 1)..j].Trim();
            i = j + 1;
            if (open == '[') { brackets = true; v.Flags |= BracketFlags(t); release.Append('[').Append(t).Append(']'); continue; }
            if (DiscNumber(t) is int disc) { v.Disc = disc; continue; }
            release.Append('(').Append(t).Append(')');
            if (ParenFlags(t) is var f && f != VersionFlags.None) { v.Flags |= f; continue; }
            if (v.RevisionText.Length == 0 && DateValue(t) is double date) { v.Revision = date; continue; }
            if (v.Countries.Length == 0 && Regions(t) is { } regions)
            {
                v.Countries = regions;
                fullNames = regions.Length > 0 && t.Length > 3 || t is "USA" or "Asia";
            }
        }
        if (fullNames && !brackets) v.Flags |= VersionFlags.NoIntro;
        if (v.Countries.Length == 0 && e.Region.Length > 0) v.Countries = Regions(e.Region.Replace(' ', ',')) ?? [];
        string folder = e.File.LastIndexOf('/') is int slash and > 0 ? e.File[..slash] : "";
        // the extension tells two files of one release apart (a .zip and a .nes), except a disc set's (the .cue files and the
        // playlist of them are one release)
        string ext = Path.GetExtension(e.FileName);
        bool playlist = ext.Equals(".m3u", StringComparison.OrdinalIgnoreCase);
        v.ReleaseKey = (folder + "|" + release + (v.Disc > 0 || playlist ? "" : ext)).ToLowerInvariant();
        v.GroupKey = e.Patched != null ? "patched:" + e.Key + "|" + e.Title : Systems.Platforms.IdOf(e.System) + ":" + TitleKey(e.Game.Length > 0 ? e.Game : e.Title); // an index's game column names the game
        return v;
    }

    /// <summary>The title part of a group key: folded, article moved (<see cref="RomIndex.SortKey"/>), letters and digits only,
    /// with a space kept between two numbers ("Game 1 2" stays apart from "Game 12").</summary>
    public static string TitleKey(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        string s = RomIndex.SortKey(title);
        var sb = new StringBuilder(s.Length);
        bool gap = false;
        foreach (char c in s)
        {
            if (!char.IsLetterOrDigit(c)) { gap = sb.Length > 0; continue; }
            if (gap && char.IsDigit(c) && char.IsDigit(sb[^1])) sb.Append(' ');
            sb.Append(c);
            gap = false;
        }
        return sb.Length > 0 ? sb.ToString() : s;
    }

    /// <summary>"Disc 2", "Disk 1 of 2", "CD 3" -&gt; the disc number; null for any other tag.</summary>
    static int? DiscNumber(string t)
    {
        foreach (var word in (ReadOnlySpan<string>)["Disc ", "Disk ", "CD "])
        {
            if (!t.StartsWith(word, StringComparison.OrdinalIgnoreCase)) continue;
            string rest = t[word.Length..];
            int sp = rest.IndexOf(' ');
            string n = sp > 0 ? rest[..sp] : rest;
            if (int.TryParse(n, NumberStyles.None, CultureInfo.InvariantCulture, out int d) && d is > 0 and < 100) return d;
            if (n.Length == 1 && char.IsAsciiLetterUpper(n[0])) return n[0] - 'A' + 1; // "Disc A"
        }
        return null;
    }

    static VersionFlags BracketFlags(string t)
    {
        if (t.Length == 0) return VersionFlags.None;
        if (t[0] == '!' && t != "!p") return VersionFlags.Verified; // [!], not [!p] (pending)
        bool numbered = t.Length == 1 || char.IsDigit(t[1]) || t[1] is ' ' or '+' or '-';
        return t[0] switch
        {
            'b' when numbered => VersionFlags.Bad,
            'o' when numbered => VersionFlags.Overdump,
            'h' => VersionFlags.Hack, // [h1], [hM04], [hFFE], [h1C]
            'T' when t.Length > 1 && t[1] is '+' or '-' => VersionFlags.Translation,
            't' when numbered => VersionFlags.Trainer,
            'p' when numbered => VersionFlags.Pirate,
            'a' when numbered => VersionFlags.Alternate,
            'f' when numbered => VersionFlags.Fixed,
            _ => VersionFlags.None,
        };
    }

    static VersionFlags ParenFlags(string t)
    {
        string w = t.Split(' ', 2)[0];
        return w.ToLowerInvariant() switch
        {
            "proto" or "prototype" or "beta" or "alpha" or "demo" or "sample" or "kiosk" or "debug" or "preview" or "promo" => VersionFlags.Prerelease,
            "hack" => VersionFlags.Hack,
            "pirate" => VersionFlags.Pirate,
            "alt" => VersionFlags.Alternate,
            "translated" or "translation" => VersionFlags.Translation,
            _ => VersionFlags.None,
        };
    }

    static double RevisionValue(string rev)
    {
        if (rev.Length == 0) return 0;
        string r = rev.StartsWith("Rev ", StringComparison.OrdinalIgnoreCase) ? rev[4..].Trim()
            : rev.StartsWith("PRG", StringComparison.OrdinalIgnoreCase) ? rev[3..].Trim() : "";
        if (r.Length > 0)
        {
            if (double.TryParse(r, NumberStyles.Float, CultureInfo.InvariantCulture, out double n)) return n;
            if (r.Length == 1 && char.IsAsciiLetter(r[0])) return char.ToUpperInvariant(r[0]) - 'A' + 1;
            return 0;
        }
        // v1.0 is the first release: v1.1 is 0.1 later, v2.0 one whole version
        var nums = rev[1..].Split('.');
        if (nums.Length > 0 && int.TryParse(nums[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major))
        {
            double minor = nums.Length > 1 && int.TryParse(nums[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m) ? m / 100.0 * (nums[1].Length == 1 ? 10 : 1) : 0;
            return Math.Max(0, major - 1 + minor);
        }
        return 0;
    }

    /// <summary>"2005-07-18", "20050718", "1993-05" -&gt; the date as a number (yyyymmdd), or null.</summary>
    static double? DateValue(string t)
    {
        string d = t.Replace("-", "", StringComparison.Ordinal);
        if (d.Length is not (8 or 6) || !d.All(char.IsAsciiDigit)) return null;
        if (d.Length == 6) d += "00";
        int year = int.Parse(d.AsSpan(0, 4), CultureInfo.InvariantCulture);
        return year is >= 1970 and <= 2100 ? double.Parse(d, CultureInfo.InvariantCulture) : null;
    }

    // GoodTools codes -> No-Intro names
    static readonly Dictionary<string, string[]> Codes = new(StringComparer.Ordinal)
    {
        ["U"] = ["USA"], ["E"] = ["Europe"], ["J"] = ["Japan"], ["W"] = ["World"], ["JU"] = ["Japan", "USA"], ["UE"] = ["USA", "Europe"],
        ["EU"] = ["Europe", "USA"], ["JE"] = ["Japan", "Europe"], ["JUE"] = ["Japan", "USA", "Europe"], ["UJ"] = ["USA", "Japan"],
        ["A"] = ["Australia"], ["F"] = ["France"], ["G"] = ["Germany"], ["S"] = ["Spain"], ["I"] = ["Italy"], ["K"] = ["Korea"],
        ["C"] = ["China"], ["Ch"] = ["China"], ["B"] = ["Brazil"], ["R"] = ["Russia"], ["HK"] = ["Hong Kong"], ["Sw"] = ["Sweden"],
        ["NL"] = ["Netherlands"], ["UK"] = ["United Kingdom"], ["Gr"] = ["Greece"], ["FN"] = ["Finland"], ["Tw"] = ["Taiwan"],
        ["PAL"] = ["Europe"], ["As"] = ["Asia"],
    };

    static readonly HashSet<string> EuropeGroup = new(StringComparer.OrdinalIgnoreCase)
    {
        "Europe", "Australia", "Germany", "France", "Spain", "Italy", "Sweden", "Netherlands", "Scandinavia", "UK", "United Kingdom",
        "Denmark", "Norway", "Finland", "Portugal", "Greece", "Austria", "Switzerland", "Belgium", "Ireland", "Poland", "New Zealand", "Russia",
    };

    static readonly HashSet<string> AsiaGroup = new(StringComparer.OrdinalIgnoreCase) { "Asia", "Korea", "China", "Taiwan", "Hong Kong" };

    static readonly HashSet<string> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        "USA", "Japan", "World", "Europe", "Asia", "Australia", "Brazil", "Canada", "China", "France", "Germany", "Hong Kong", "Italy",
        "Korea", "Netherlands", "Russia", "Spain", "Sweden", "Taiwan", "United Kingdom", "UK", "Scandinavia", "Denmark", "Norway",
        "Finland", "Portugal", "Greece", "Austria", "Switzerland", "Belgium", "Ireland", "Poland", "New Zealand", "Latin America",
        "Mexico", "Argentina", "India", "Unknown",
    };

    /// <summary>A region name or GoodTools code as its No-Intro name ("U" -&gt; "USA", "europe" -&gt; "Europe"), or null.</summary>
    public static string? CountryName(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        if (Codes.TryGetValue(code, out var c) && c.Length == 1) return c[0];
        return Names.TryGetValue(code, out var n) ? n : null;
    }

    /// <summary>True when <paramref name="country"/> counts as <paramref name="group"/>: a European country as Europe, an Asian
    /// one as Asia; every region counts as World's, and World as every region's (one release for all).</summary>
    public static bool IsIn(string country, string group)
    {
        ArgumentNullException.ThrowIfNull(country);
        ArgumentNullException.ThrowIfNull(group);
        if (group.Equals("Europe", StringComparison.OrdinalIgnoreCase)) return EuropeGroup.Contains(country);
        if (group.Equals("Asia", StringComparison.OrdinalIgnoreCase)) return AsiaGroup.Contains(country);
        if (group.Equals("USA", StringComparison.OrdinalIgnoreCase)) return country.Equals("Canada", StringComparison.OrdinalIgnoreCase);
        return false;
    }

    /// <summary>A region tag's names: "USA, Europe" (No-Intro), "JU" (GoodTools), "U,PD"; null when the tag is no region.</summary>
    static string[]? Regions(string t)
    {
        if (Codes.TryGetValue(t, out var c)) return c;
        var list = new List<string>();
        bool any = false;
        foreach (var p in t.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (Codes.TryGetValue(p, out var pc)) { list.AddRange(pc); any = true; }
            else if (Names.TryGetValue(p, out var n)) { list.Add(n == "UK" ? "United Kingdom" : n); any = true; }
            else if (p is "PD" or "Unl" or "Unk" or "VS" or "HES") any = true; // GoodTools marks in the region's place
            else return null;
        }
        return any ? list.Distinct().ToArray() : null;
    }

    static readonly Dictionary<string, string> Short = new(StringComparer.OrdinalIgnoreCase)
    {
        ["USA"] = "US", ["Europe"] = "EU", ["Japan"] = "JP", ["World"] = "World", ["Germany"] = "DE", ["France"] = "FR", ["Spain"] = "ES",
        ["Italy"] = "IT", ["Korea"] = "KR", ["China"] = "CN", ["Brazil"] = "BR", ["Australia"] = "AU", ["Sweden"] = "SE",
        ["Netherlands"] = "NL", ["United Kingdom"] = "UK", ["Canada"] = "CA", ["Hong Kong"] = "HK", ["Taiwan"] = "TW", ["Russia"] = "RU",
        ["Asia"] = "Asia", ["Scandinavia"] = "Scand.", ["Finland"] = "FI", ["Greece"] = "GR", ["Portugal"] = "PT", ["Poland"] = "PL",
    };

    /// <summary>A region's tag on a game's row ("USA" -&gt; "US", "Europe" -&gt; "EU").</summary>
    public static string ShortName(string country) => Short.TryGetValue(country, out var s) ? s : country;

    /// <summary>The version in words for its row in a game's list: regions, revision or date, disc, and what it is ("USA, Rev 1,
    /// verified"; "Japan, translation"; "USA, bad dump").</summary>
    public string Describe()
    {
        var parts = new List<string>(4);
        if (Countries.Length > 0) parts.Add(string.Join(" / ", Countries));
        if (RevisionText.Length > 0) parts.Add(RevisionText);
        if (Disc > 0) parts.Add("disc " + Disc.ToString(CultureInfo.InvariantCulture));
        if ((Flags & VersionFlags.Patched) != 0) parts.Add("patched");
        if ((Flags & VersionFlags.Hack) != 0) parts.Add("hack");
        if ((Flags & VersionFlags.Translation) != 0) parts.Add("translation");
        if ((Flags & VersionFlags.Trainer) != 0) parts.Add("trainer");
        if ((Flags & VersionFlags.Prerelease) != 0) parts.Add("prototype / beta");
        if ((Flags & VersionFlags.Bad) != 0) parts.Add("bad dump");
        if ((Flags & VersionFlags.Overdump) != 0) parts.Add("overdump");
        if ((Flags & VersionFlags.Pirate) != 0) parts.Add("pirate");
        if ((Flags & VersionFlags.Alternate) != 0) parts.Add("alternate");
        if ((Flags & VersionFlags.Fixed) != 0) parts.Add("fixed");
        if (Tier == 0 && Good) parts.Add("verified");
        return parts.Count == 0 ? "no tags" : string.Join(", ", parts);
    }
}
