using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

// The priority-mode pages (docs/site/modes/<set>.md and modes/index.md) from the sweeps' mode logs (docs/site/data/modes, LayerModes.cs).
static partial class DocSite
{
    static void ModePages(string site, string data)
    {
        string dir = Path.Combine(data, "modes");
        if (!Directory.Exists(dir)) return;
        var logs = Directory.GetFiles(dir, "*.json").Select(Load).OrderBy(l => Str(l, "name"), StringComparer.Ordinal).ToList();
        if (logs.Count == 0) return;
        Directory.CreateDirectory(Path.Combine(site, "modes"));
        var index = new StringBuilder($"# Priority and mixing modes games use\n\n{Generated}\n\n");
        index.Append("[All platforms](../index.md) · [hidden-layer check](../layercheck.md)\n\n");
        index.Append("The sweeps log the rarely used priority, mixing, blending and window modes each game sets (the cores name them while they draw; ");
        index.Append("`NesTest compat --json`, `snessweep --json`, `gbatest --part library --json`). Each page lists every mode of a set with the games ");
        index.Append("that use it, so a mode only a few games depend on, and the games flagged by the hidden-layer check, can be reviewed.\n\n");
        index.Append("| Set | Swept | Games | Modes |\n|---|---|---|---|\n");
        foreach (var log in logs)
        {
            string set = Str(log, "set");
            index.Append(CultureInfo.InvariantCulture, $"| [{Cell(Str(log, "name"))}]({set}.md) | {Str(log, "date")} | {(int?)log["games"] ?? 0} | {Arr(log, "modes").Count} |\n");
            WriteFile(Path.Combine(site, "modes", set + ".md"), ModePage(log));
        }
        WriteFile(Path.Combine(site, "modes", "index.md"), index.ToString());
    }

    static string ModePage(JsonObject log)
    {
        var sb = new StringBuilder();
        string name = Str(log, "name");
        sb.Append(CultureInfo.InvariantCulture, $"# {name}: priority and mixing modes\n\n{Generated}\n\n");
        sb.Append("[All sets](index.md) · [hidden-layer check](../layercheck.md)\n\n");
        sb.Append(CultureInfo.InvariantCulture, $"Swept {Str(log, "date")} with {Str(log, "tool")}; the layer report was on for one frame in {(int?)log["sampleEvery"] ?? 4}. ");
        sb.Append("Frames are sampled frames in which the mode was in effect on at least one line; share is of the game's sampled frames; ");
        sb.Append("shown is the share of each layer's opaque pixels that reached the screen while the mode was in effect, holes the share of front sprite pixels ");
        sb.Append("that showed a layer from behind. A game is flagged when the sweep's check found something (see the compatibility page).\n\n");
        var modes = Arr(log, "modes").OrderBy(m => Arr(m, "games").Count).ThenBy(m => Str(m, "mode"), StringComparer.Ordinal).ToList();
        if (modes.Count == 0) { sb.Append("No game in the set used a mode this core logs.\n"); return sb.ToString(); }
        sb.Append("| Mode | Games | Flagged |\n|---|---|---|\n");
        foreach (var m in modes)
        {
            var games = Arr(m, "games");
            // the hidden-layer check's flags only (a crash or a blank screen is another column's business)
            int flagged = games.Count(g => Arr(g, "flags").Count > 0);
            sb.Append(CultureInfo.InvariantCulture, $"| [{Cell(Str(m, "mode"))}](#{Slug(Str(m, "mode"))}) | {games.Count} | {flagged} |\n");
        }
        sb.Append('\n');
        foreach (var m in modes)
        {
            var games = Arr(m, "games");
            sb.Append(CultureInfo.InvariantCulture, $"## {Str(m, "mode")}\n\n{games.Count} game{(games.Count == 1 ? "" : "s")}.\n\n");
            sb.Append("| Title | Frames | Share | From frame | Shown | Holes | Status |\n|---|---|---|---|---|---|---|\n");
            foreach (var g in games.OrderByDescending(g => Str(g, "status") != "ok").ThenBy(g => Str(g, "title"), StringComparer.OrdinalIgnoreCase))
            {
                var shown = g?["shown"] as JsonObject;
                string sh = shown == null ? "" : string.Join(", ", shown.Select(p => FormattableString.Invariant($"{p.Key} {(double?)p.Value ?? 0:0.#}%")));
                string holes = g?["holes"] is JsonNode h ? FormattableString.Invariant($"{(double)h:0.#}%") : "";
                string status = Str(g, "status") == "ok" ? "ok" : Str(g, "status") + ": " + Str(g, "check") + (Arr(g, "flags").Count > 0 ? " (" + string.Join("; ", Arr(g, "flags").Select(f => f!.GetValue<string>())) + ")" : "");
                sb.Append(CultureInfo.InvariantCulture, $"| {Cell(Str(g, "title"))} | {(int?)g?["frames"] ?? 0} | {(double?)g?["share"] ?? 0:0.#}% | {(int?)g?["first"] ?? 0} | {Cell(sh)} | {holes} | {Cell(status)} |\n");
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
