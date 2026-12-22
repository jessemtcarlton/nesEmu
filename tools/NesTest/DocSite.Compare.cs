using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

/// <summary>The "vs reference cores" parts of the site: data/compare/&lt;set&gt;.json, written by <c>NesTest lrcompare run --json</c>.</summary>
static partial class DocSite
{
    /// <summary>The comparison sets by id (filled by <see cref="Run"/>).</summary>
    static readonly Dictionary<string, JsonObject> Compare = new(StringComparer.Ordinal);

    static readonly string[] CompareStatuses = ["match", "close", "diverges", "ref-failed", "ours-failed", "error"];

    /// <summary>A platform's comparison sets: its "compare" list, else its compatibility sets.</summary>
    static List<string> CompareSets(JsonObject p) =>
        [.. (p["compare"] as JsonArray ?? Arr(p, "compat")).Select(s => s!.GetValue<string>()).Where(Compare.ContainsKey)];

    static Dictionary<string, int> CompareTally(JsonObject c)
    {
        var t = CompareStatuses.ToDictionary(s => s, _ => 0, StringComparer.Ordinal);
        foreach (var g in Arr(c, "titles")) t[Str(g, "status")] = t.GetValueOrDefault(Str(g, "status")) + 1;
        return t;
    }

    /// <summary>The index column: per set, how many of the sampled titles match the reference core.</summary>
    static string CompareCell(JsonObject p)
    {
        var parts = new List<string>();
        foreach (var id in CompareSets(p))
        {
            var t = CompareTally(Compare[id]);
            int n = Arr(Compare[id], "titles").Count;
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"{(CompareSets(p).Count > 1 ? id + ": " : "")}{t["match"]} match, {t["close"]} close of {n}"));
        }
        return parts.Count == 0 ? "-" : string.Join("; ", parts);
    }

    /// <summary>The section of a compatibility page.</summary>
    static string CompareSection(JsonObject p)
    {
        var sets = CompareSets(p);
        if (sets.Count == 0) return "";
        var sb = new StringBuilder("## Compared with reference libretro cores\n\n");
        sb.Append("A sample of each set ran from power-on in BeamRacer and in a public libretro core, run as a black box, with the same scripted input (`NesTest lrcompare`; the cores, versions and rules are in [the reference-core list](../../cleanroom/LIBRETRO-REFERENCE.md)). ");
        sb.Append("Columns: picture likeness (mean SSIM of the luma at 160x120, 1 = the same), system-RAM likeness (share of identical blocks of 1/2048 of the RAM, at least 16 bytes, frame by frame) and sound likeness (spectral correlation per second), each at the best frame offset within ±10 frames (the picture also at the best shift within ±12 pixels of 160x120, as cores show different overscan and borders). ");
        sb.Append("**match**: picture >= 0.97, sound >= 0.85, RAM >= 0.95; **close**: picture >= 0.85; **diverges**: less. A difference is not a verdict: the verdict column says, after a look, whose behaviour it is (ours: a bug of ours; theirs: the reference core's; boot: power-on or boot timing only; unknown).\n\n");
        foreach (var id in sets)
        {
            var c = Compare[id];
            var t = CompareTally(c);
            int n = Arr(c, "titles").Count;
            sb.Append(CultureInfo.InvariantCulture, $"### {Str(c, "name")} against {Str(c, "reference")}\n\n");
            sb.Append(CultureInfo.InvariantCulture, $"Run {Str(c, "date")} with {Str(c, "tool")}; {n} titles spread over the set.\n\n");
            if (Arr(c, "triage") is { Count: > 0 } triage)
            {
                sb.Append("Findings:\n\n");
                foreach (var f in triage) sb.Append(CultureInfo.InvariantCulture, $"- {f}\n");
                sb.Append('\n');
            }
            sb.Append("| Result | Titles |\n|---|---|\n");
            foreach (var s in CompareStatuses.Where(s => t[s] > 0)) sb.Append(CultureInfo.InvariantCulture, $"| {s} | {t[s]} |\n");
            sb.Append("\n| Title | Result | Picture | Frame offset | RAM | Sound | Verdict | Note |\n|---|---|---|---|---|---|---|---|\n");
            foreach (var g in Arr(c, "titles").OrderBy(g => Array.IndexOf(CompareStatuses, Str(g, "status"))).ThenBy(g => Str(g, "title"), StringComparer.OrdinalIgnoreCase))
            {
                string note = Str(g, "note");
                if (note.Length == 0) note = Str(g, "error");
                sb.Append(CultureInfo.InvariantCulture, $"| {Cell(Str(g, "title"))} | {Str(g, "status")} | {Num(g, "ssim")} | {Num(g, "videoOffset")} | {Num(g, "ram")} | {Num(g, "audio")} | {Cell(Str(g, "verdict"))} | {Cell(note)} |\n");
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    static string Num(JsonNode? g, string key) => g?[key] is JsonValue v && v.TryGetValue(out double d)
        ? d.ToString(d == Math.Floor(d) && Math.Abs(d) > 1.5 ? "0" : "0.###", CultureInfo.InvariantCulture) : "-";
}
