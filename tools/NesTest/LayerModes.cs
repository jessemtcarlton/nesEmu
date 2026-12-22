using System.Globalization;
using System.Text.Json.Nodes;

/// <summary>
/// The priority-mode log of a sweep (docs/site/data/modes/&lt;set&gt;.json): for every rarely used priority, mixing, blending or
/// window mode a core names (<see cref="NesCore.Systems.LayerStats.Mode(string)"/>), the games of the set that used it, in how
/// many sampled frames and from which frame, the layers' shown share and the holes while it was in effect, and whether the
/// game was flagged. `docsite` turns it into docs/site/modes/&lt;set&gt;.md, so every rare mode a game depends on can be reviewed.
/// </summary>
static class LayerModes
{
    /// <summary>One game of a sweep: its title, its sweep status (the runner's word) and its layer check.</summary>
    internal sealed record Game(string Title, string Check, LayerCheck Layers);

    /// <summary>Writes the mode log of set <paramref name="set"/> into <paramref name="dir"/>.</summary>
    public static void Write(string dir, string set, string name, string tool, IEnumerable<Game> games)
    {
        var byMode = new SortedDictionary<string, List<JsonObject>>(StringComparer.Ordinal);
        int count = 0;
        foreach (var g in games.OrderBy(g => g.Title, StringComparer.OrdinalIgnoreCase))
        {
            count++;
            var flags = g.Layers.Flags();
            foreach (var (mode, use) in g.Layers.Modes)
            {
                var shown = new JsonObject();
                for (int i = 0; i < use.Drawn.Length; i++)
                    if (use.Drawn[i] > 0) shown[g.Layers.Names[i]] = Math.Round(100.0 * use.Shown[i] / use.Drawn[i], 1);
                var o = new JsonObject
                {
                    ["title"] = g.Title,
                    ["frames"] = use.Frames,
                    ["share"] = g.Layers.Sampled == 0 ? 0 : Math.Round(100.0 * use.Frames / g.Layers.Sampled, 1),
                    ["first"] = use.First,
                    ["status"] = CompatJson.Map(g.Check),
                    ["check"] = g.Check,
                    ["shown"] = shown,
                };
                if (use.Front > 0) o["holes"] = Math.Round(100.0 * use.Holes / use.Front, 1);
                if (flags.Count > 0) o["flags"] = new JsonArray(flags.Select(f => (JsonNode)f).ToArray());
                if (!byMode.TryGetValue(mode, out var list)) byMode[mode] = list = [];
                list.Add(o);
            }
        }
        var modes = new JsonArray();
        foreach (var (mode, list) in byMode) modes.Add(new JsonObject { ["mode"] = mode, ["games"] = new JsonArray(list.Select(o => (JsonNode)o).ToArray()) });
        var doc = new JsonObject
        {
            ["set"] = set,
            ["name"] = name,
            ["date"] = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["tool"] = tool,
            ["games"] = count,
            ["sampleEvery"] = LayerCheck.Every,
            ["modes"] = modes,
        };
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, set + ".json");
        File.WriteAllText(path, doc.ToJsonString(CompatJson.Options) + "\n");
        Console.WriteLine($"mode log: {path} ({byMode.Count} modes)");
    }

    /// <summary>The modes folder next to a compat data folder (data/compat -> data/modes).</summary>
    public static string DirFor(string compatDir)
    {
        string full = Path.GetFullPath(compatDir);
        string? parent = Path.GetDirectoryName(full.TrimEnd(Path.DirectorySeparatorChar));
        return parent != null && Path.GetFileName(full.TrimEnd(Path.DirectorySeparatorChar)) == "compat" ? Path.Combine(parent, "modes") : Path.Combine(full, "modes");
    }

    /// <summary>`compat --json &lt;dir&gt;`: one mode log per system found in the run.</summary>
    public static void WriteSystems(string compatDir, IEnumerable<CompatTest.Result> results, string tool)
    {
        foreach (var sys in results.Where(r => r.Layers != null).GroupBy(r => r.System))
        {
            var (id, name) = CompatJson.SetOf(sys.Key);
            Write(DirFor(compatDir), id, name, tool, sys.Select(r => new Game(Path.GetFileNameWithoutExtension(r.Rom), r.Status, r.Layers!)));
        }
    }
}
