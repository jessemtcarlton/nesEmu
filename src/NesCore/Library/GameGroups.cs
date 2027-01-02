namespace NesCore.Library;

/// <summary>One game of the library's grouped list: every version of it that the filters let through, the preferred one first.</summary>
/// <typeparam name="T">The apps' row item: a <see cref="RomEntry"/> on the desktop, the Android library's entry there.</typeparam>
public sealed class GameGroup<T> where T : class
{
    /// <summary>The group's key (<see cref="GameVersion.GroupKey"/>), also the key of its remembered default; "" for an item
    /// without a library entry (a group of its own).</summary>
    public string Key = "";
    /// <summary>The versions, the preferred one first (<see cref="GameGroups.Compare"/>), hacks and translations last; the discs
    /// of a set follow each other.</summary>
    public List<T> Versions = new(1);
    /// <summary>The versions counting a disc set once (what the row's "N versions" says).</summary>
    public int Releases;
    /// <summary>The regions of the versions as short tags in the region order ("US EU JP"), hacks and translations left out.</summary>
    public string RegionTags = "";
    /// <summary>The user's default is one of the versions (it is the first).</summary>
    public bool HasDefault;

    /// <summary>The version the row plays.</summary>
    public T Preferred => Versions[0];
    /// <summary>More than one file: the row can be expanded.</summary>
    public bool Expandable => Versions.Count > 1;
}

/// <summary>
/// Groups the library's rows by game (<see cref="GameVersion.GroupKey"/>: one system, one title without its tags) and orders each
/// game's versions. The rows come filtered and sorted (<see cref="RomIndex.Query"/>); a game takes the place of its first version,
/// so every sort works on games as it did on files (the most recently played version puts its game first). Each version's
/// name is read once (<see cref="GameVersion.Of"/>); grouping 25,000 rows is a few milliseconds and allocates only the groups.
/// </summary>
public sealed class GameGroups
{
    /// <summary>The preferred regions.</summary>
    public RegionOrder Order { get; set; } = RegionOrder.ForCulture(System.Globalization.CultureInfo.CurrentCulture);
    /// <summary>The user's default version per game: group key -&gt; the version's <see cref="RomEntry.PathKey"/> (kept in the
    /// library settings).</summary>
    public IReadOnlyDictionary<string, string>? Defaults { get; set; }

    /// <summary>Groups <paramref name="items"/> in their order; <paramref name="entry"/> gives an item's library entry (null: the
    /// item is a group of its own).</summary>
    public List<GameGroup<T>> Arrange<T>(IReadOnlyList<T> items, Func<T, RomEntry?> entry) where T : class
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(entry);
        var result = new List<GameGroup<T>>();
        var byKey = new Dictionary<string, GameGroup<T>>(items.Count, StringComparer.Ordinal);
        foreach (var it in items)
        {
            var e = entry(it);
            if (e == null) { result.Add(new GameGroup<T> { Versions = { it }, Releases = 1 }); continue; }
            string key = GameVersion.Of(e).GroupKey;
            if (!byKey.TryGetValue(key, out var g))
            {
                g = new GameGroup<T> { Key = key };
                byKey.Add(key, g);
                result.Add(g);
            }
            g.Versions.Add(it);
        }
        foreach (var g in result)
        {
            if (g.Key.Length == 0) continue;
            Finish(g, entry);
        }
        return result;
    }

    void Finish<T>(GameGroup<T> g, Func<T, RomEntry?> entry) where T : class
    {
        string? want = Defaults != null && Defaults.TryGetValue(g.Key, out var d) ? d : null;
        if (g.Versions.Count > 1) g.Versions.Sort((a, b) => Compare(entry(a)!, entry(b)!, want));
        var first = entry(g.Versions[0])!;
        g.HasDefault = want != null && first.PathKey == want;
        var releases = new HashSet<string>(StringComparer.Ordinal);
        var regions = new List<string>(4);
        foreach (var it in g.Versions)
        {
            var v = GameVersion.Of(entry(it)!);
            releases.Add(v.ReleaseKey);
            if (v.Tier == 3) continue;
            foreach (var c in v.Countries) if (!regions.Contains(c)) regions.Add(c);
        }
        g.Releases = releases.Count;
        if (regions.Count > 1) regions.Sort((a, b) => Order.Rank([a]).CompareTo(Order.Rank([b])) is var c && c != 0 ? c : string.CompareOrdinal(a, b));
        g.RegionTags = string.Join(" ", regions.Select(GameVersion.ShortName));
    }

    /// <summary>
    /// The order of a game's versions, best first: the user's default (<paramref name="defaultKey"/>, a path key); then the kind
    /// (a release, a prototype, a bad / overdumped / pirate dump, a hack or translation: <see cref="GameVersion.Tier"/>); the region
    /// order; a verified good dump ([!] or a No-Intro name); the latest revision; no alternate / fixed mark; a playlist before the
    /// discs and the discs of a set in their order; then the file's path, so the order never depends on the input's.
    /// </summary>
    public int Compare(RomEntry a, RomEntry b, string? defaultKey = null)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (ReferenceEquals(a, b)) return 0;
        if (defaultKey != null)
        {
            bool da = a.PathKey == defaultKey, db = b.PathKey == defaultKey;
            if (da != db) return da ? -1 : 1;
        }
        var va = GameVersion.Of(a);
        var vb = GameVersion.Of(b);
        int c = va.Tier.CompareTo(vb.Tier);
        if (c != 0) return c;
        c = Order.Rank(va.Countries).CompareTo(Order.Rank(vb.Countries));
        if (c != 0) return c;
        c = vb.Good.CompareTo(va.Good);
        if (c != 0) return c;
        c = vb.Revision.CompareTo(va.Revision);
        if (c != 0) return c;
        const VersionFlags minor = VersionFlags.Alternate | VersionFlags.Fixed;
        c = ((va.Flags & minor) != 0).CompareTo((vb.Flags & minor) != 0);
        if (c != 0) return c;
        c = string.CompareOrdinal(va.ReleaseKey, vb.ReleaseKey);
        if (c != 0) return c;
        c = va.Disc.CompareTo(vb.Disc);
        if (c != 0) return c;
        return string.CompareOrdinal(a.File, b.File);
    }

    /// <summary>What a game's row says of its versions: "3 versions: US EU JP", "2 versions (4 files)", "" for one file.</summary>
    public static string VersionsText<T>(GameGroup<T> g) where T : class
    {
        ArgumentNullException.ThrowIfNull(g);
        if (g.Versions.Count < 2) return "";
        string n = g.Releases == 1 ? "1 version" : g.Releases.ToString(System.Globalization.CultureInfo.CurrentCulture) + " versions";
        if (g.Releases != g.Versions.Count) n += " (" + g.Versions.Count.ToString(System.Globalization.CultureInfo.CurrentCulture) + " files)";
        return g.RegionTags.Length > 0 ? n + ": " + g.RegionTags : n;
    }

    /// <summary>The library settings' text for a region order choice: "" is Auto with the locale's order.</summary>
    public static string RegionChoiceName(string order) =>
        string.IsNullOrWhiteSpace(order) ? "Auto (" + RegionOrder.ForCulture(System.Globalization.CultureInfo.CurrentCulture) + ")" : order;

    /// <summary>The region order choices the settings offer: Auto, then <see cref="RegionOrder.Presets"/>.</summary>
    public static readonly string[] RegionChoices = ["", .. RegionOrder.Presets];

    /// <summary>"1,234 games, 5,678 files" for the status line.</summary>
    public static string CountText(int games, int files)
    {
        var ci = System.Globalization.CultureInfo.CurrentCulture;
        return (games == 1 ? "1 game" : games.ToString("N0", ci) + " games") + ", " + (files == 1 ? "1 file" : files.ToString("N0", ci) + " files");
    }
}
