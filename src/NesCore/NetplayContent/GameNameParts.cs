using NesCore.Library;

namespace NesCore.NetplayContent;

/// <summary>Title, region and revision of a game name: a No-Intro name ("Super Mario Bros. (World) (Rev 1)") or a file name with
/// GoodNES tags ("Zelda II (U) (PRG1) [!].nes").</summary>
public readonly record struct GameNameParts(string Title, string Region, string Revision)
{
    static readonly Dictionary<string, string> GoodCodes = new(StringComparer.Ordinal)
    {
        ["U"] = "USA", ["E"] = "Europe", ["J"] = "Japan", ["W"] = "World", ["JU"] = "Japan, USA", ["UE"] = "USA, Europe",
        ["JUE"] = "Japan, USA, Europe", ["JE"] = "Japan, Europe", ["A"] = "Australia", ["F"] = "France", ["G"] = "Germany",
        ["S"] = "Spain", ["I"] = "Italy", ["K"] = "Korea", ["Ch"] = "China", ["PD"] = "Public domain", ["Unl"] = "Unlicensed",
    };

    static readonly string[] Countries =
    {
        "World", "USA", "Europe", "Japan", "Asia", "Australia", "Brazil", "Canada", "China", "France", "Germany", "Hong Kong", "Italy",
        "Korea", "Netherlands", "Russia", "Spain", "Sweden", "Taiwan", "United Kingdom", "Scandinavia", "Unknown",
    };

    /// <summary>Splits a name; the title keeps the text before the first tag; unknown tags are ignored.</summary>
    public static GameNameParts Parse(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string file = name.Contains('.', StringComparison.Ordinal) && RomIndex.IsRom(name) ? name : name + ".x";
        var (title, tags) = RomIndex.SplitTitle(file);
        string region = "", revision = "";
        int i = 0;
        while ((i = tags.IndexOf('(', i)) >= 0)
        {
            int j = tags.IndexOf(')', i + 1);
            if (j < 0) break;
            string t = tags[(i + 1)..j].Trim();
            i = j + 1;
            if (region.Length == 0 && IsRegion(t)) { region = GoodCodes.TryGetValue(t, out var r) ? r : t; continue; }
            if (revision.Length == 0 && IsRevision(t)) revision = t;
        }
        return new GameNameParts(title, region, revision);
    }

    static bool IsRegion(string t)
    {
        if (GoodCodes.ContainsKey(t)) return true;
        var parts = t.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length > 0 && parts.All(p => Countries.Contains(p, StringComparer.OrdinalIgnoreCase));
    }

    static bool IsRevision(string t) =>
        t.StartsWith("Rev ", StringComparison.OrdinalIgnoreCase) || t.StartsWith("PRG", StringComparison.OrdinalIgnoreCase)
        || (t.Length >= 2 && (t[0] == 'v' || t[0] == 'V') && char.IsDigit(t[1]));
}
