using System.Globalization;

namespace NesCore.Library;

/// <summary>
/// The regions the library prefers, best first ("USA, World, Europe, Japan"): a game's row shows the version of the first of
/// these it was released in (<see cref="GameGroups"/>). Stored as that text; empty means the system's locale
/// (<see cref="ForCulture"/>). Names are No-Intro's ("USA", "Europe", "Japan", "World", "Germany", "Korea", ...); a country
/// counts for its group too (a German release is a European one), one step after the group's own releases.
/// </summary>
public sealed class RegionOrder
{
    /// <summary>The regions, best first.</summary>
    public IReadOnlyList<string> Regions { get; }

    RegionOrder(IReadOnlyList<string> regions) => Regions = regions;

    /// <summary>The choices the settings offer besides Auto (the locale's order): one per home region.</summary>
    public static readonly string[] Presets =
    [
        "USA, World, Europe, Japan",
        "Europe, World, USA, Japan",
        "Japan, World, USA, Europe",
        "World, USA, Europe, Japan",
    ];

    /// <summary>Parses "USA, Europe, Japan" (commas or "&gt;" between names; GoodTools codes U, E, J, W too); empty or null: the
    /// locale's order.</summary>
    public static RegionOrder Parse(string? text, CultureInfo? culture = null)
    {
        if (string.IsNullOrWhiteSpace(text)) return ForCulture(culture ?? CultureInfo.CurrentCulture);
        var list = new List<string>();
        foreach (var raw in text.Split([',', '>', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string name = GameVersion.CountryName(raw) ?? raw;
            if (!list.Contains(name, StringComparer.OrdinalIgnoreCase)) list.Add(name);
        }
        return list.Count == 0 ? ForCulture(culture ?? CultureInfo.CurrentCulture) : new RegionOrder(list);
    }

    /// <summary>The order for a locale: the user's country first (when No-Intro names it), its region, World, then the other big
    /// three. An unknown or invariant locale gives "World, USA, Europe, Japan".</summary>
    public static RegionOrder ForCulture(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        string code = "";
        try { if (culture.Name.Length > 0) code = new RegionInfo(culture.Name).TwoLetterISORegionName; }
        catch (ArgumentException) { } // a neutral culture ("en") has no region: the default order
        string[] order = code switch
        {
            "US" or "CA" or "MX" => ["USA", "World", "Europe", "Japan"],
            "BR" => ["Brazil", "USA", "World", "Europe", "Japan"],
            "JP" => ["Japan", "World", "USA", "Europe"],
            "KR" => ["Korea", "Asia", "World", "Japan", "USA", "Europe"],
            "CN" => ["China", "Asia", "World", "Japan", "USA", "Europe"],
            "TW" => ["Taiwan", "Asia", "World", "Japan", "USA", "Europe"],
            "HK" => ["Hong Kong", "Asia", "World", "Japan", "USA", "Europe"],
            _ when EuropeanCountries.TryGetValue(code, out var country) => country.Length > 0 ? [country, "Europe", "World", "USA", "Japan"] : ["Europe", "World", "USA", "Japan"],
            _ => ["World", "USA", "Europe", "Japan"],
        };
        return new RegionOrder(order);
    }

    // ISO code -> No-Intro country name ("" = counted as Europe only); Australia and New Zealand get PAL releases
    static readonly Dictionary<string, string> EuropeanCountries = new(StringComparer.Ordinal)
    {
        ["DE"] = "Germany", ["AT"] = "Germany", ["FR"] = "France", ["ES"] = "Spain", ["IT"] = "Italy", ["GB"] = "United Kingdom",
        ["SE"] = "Sweden", ["NL"] = "Netherlands", ["AU"] = "Australia", ["NZ"] = "Australia", ["IE"] = "", ["BE"] = "", ["CH"] = "",
        ["DK"] = "Scandinavia", ["NO"] = "Scandinavia", ["FI"] = "Scandinavia", ["PT"] = "Portugal", ["GR"] = "Greece", ["PL"] = "Poland",
        ["RU"] = "Russia", ["CZ"] = "", ["HU"] = "", ["LU"] = "",
    };

    /// <summary>The text stored in the settings ("USA, World, Europe, Japan").</summary>
    public override string ToString() => string.Join(", ", Regions);

    /// <summary>How far down the order a version's regions come (lower is better): a region named in the order gives twice its
    /// place, a country of a group named there (Germany for Europe) one more; none of them 1000, no region at all 999.</summary>
    public int Rank(IReadOnlyList<string> countries)
    {
        ArgumentNullException.ThrowIfNull(countries);
        if (countries.Count == 0) return 999;
        int best = 1000;
        foreach (var c in countries)
        {
            for (int i = 0; i < Regions.Count && 2 * i < best; i++)
            {
                if (string.Equals(Regions[i], c, StringComparison.OrdinalIgnoreCase)) { best = 2 * i; break; }
                if (2 * i + 1 < best && GameVersion.IsIn(c, Regions[i])) best = 2 * i + 1;
            }
        }
        return best;
    }
}
