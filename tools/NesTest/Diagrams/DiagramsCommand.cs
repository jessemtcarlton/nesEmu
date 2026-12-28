using NesCore.Branding;
using NesCore.Display;

namespace DocDiagrams;

/// <summary>
/// diagrams [--root &lt;repo&gt;] [--check] [--only &lt;name&gt;]: draws every block diagram of the documentation from its text
/// source (docs/site/diagrams/&lt;name&gt;.txt, format in <see cref="Diagram"/>) to docs/site/img/diagrams/&lt;name&gt;.png and
/// .svg, with the app's own fonts and Night Drive colours and no other library. It fails on a layout problem (boxes that
/// overlap, an arrow through a box, a label with no free place, a picture wider than the text column) and on a colour pair
/// under the WCAG minimum. --check draws in memory and fails if a picture is missing, out of date with its source, or has
/// no source; `docsite` runs the same check.
/// </summary>
static class DiagramsCommand
{
    public static int Run(string[] a)
    {
        string root = FindRoot(Directory.GetCurrentDirectory());
        bool check = false;
        string? only = null;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root" && i + 1 < a.Length) root = Path.GetFullPath(a[++i]);
            else if (a[i] == "--check") check = true;
            else if (a[i] == "--only" && i + 1 < a.Length) only = a[++i];
        }
        if (check)
        {
            var stale = Check(root);
            foreach (var s in stale) Console.WriteLine("  " + s);
            Console.WriteLine(stale.Count == 0 ? "diagrams: every picture matches its source" : $"diagrams: {stale.Count} problem(s); run NesTest diagrams");
            return stale.Count == 0 ? 0 : 1;
        }
        int bad = ContrastProblems();
        string outDir = Path.Combine(root, "docs", "site", "img", "diagrams");
        Directory.CreateDirectory(outDir);
        int n = 0;
        foreach (var (name, png, svg, problems) in RenderAll(root, only))
        {
            foreach (var p in problems) { Console.WriteLine("  PROBLEM " + p); bad++; }
            if (png.Length == 0) continue;
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), png);
            File.WriteAllText(Path.Combine(outDir, name + ".svg"), svg);
            n++;
        }
        Console.WriteLine($"diagrams: {n} drawn to {Path.GetRelativePath(root, outDir).Replace('\\', '/')}, {bad} problem(s)");
        return bad == 0 ? 0 : 1;
    }

    static int ContrastProblems()
    {
        int bad = 0;
        foreach (var (what, fg, bg, min) in Look.ContrastPairs())
        {
            double r = Theme.Contrast(fg, bg);
            if (r < min) { Console.WriteLine($"  PROBLEM contrast {what}: {r:0.00} < {min}"); bad++; }
        }
        return bad;
    }

    /// <summary>Every source drawn in memory: its PNG bytes, its SVG text and its layout problems.</summary>
    static IEnumerable<(string Name, byte[] Png, string Svg, List<string> Problems)> RenderAll(string root, string? only)
    {
        string src = Path.Combine(root, "docs", "site", "diagrams");
        if (!Directory.Exists(src)) yield break;
        var look = new Look(Path.Combine(root, "src", "NesCore", "Branding", "Fonts"));
        foreach (var f in Directory.GetFiles(src, "*.txt").Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            if (only != null && name != only) continue;
            Diagram d;
            Painter painter;
            string? failed = null;
            try
            {
                d = Diagram.Parse(name, File.ReadAllText(f));
                painter = new Painter(d, look);
                painter.Prepare();
            }
            catch (InvalidDataException e) { failed = e.Message; d = null!; painter = null!; }
            if (failed != null) { yield return (name, [], "", [failed]); continue; }
            var canvas = new Canvas(painter.Width, painter.Height, Look.Background);
            painter.Paint(new PixelSurface(canvas));
            using var ms = new MemoryStream();
            PngWriter.Write(ms, canvas.Pixels, canvas.Width, canvas.Height);
            var svg = new SvgSurface(painter.Width, painter.Height);
            painter.Paint(svg);
            yield return (name, ms.ToArray(), svg.Finish(d.Title), painter.Problems.ToList());
        }
    }

    /// <summary>What is out of date: a picture missing or different from what its source draws now (pixels compared, so a
    /// different zlib gives no false alarm; two levels of rounding allowed per channel), or a picture without a source.</summary>
    public static List<string> Check(string root)
    {
        var res = new List<string>();
        string outDir = Path.Combine(root, "docs", "site", "img", "diagrams");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (name, png, svg, problems) in RenderAll(root, null))
        {
            seen.Add(name);
            res.AddRange(problems);
            if (png.Length == 0) continue;
            string p = Path.Combine(outDir, name + ".png"), s = Path.Combine(outDir, name + ".svg");
            if (!File.Exists(p) || !File.Exists(s)) { res.Add($"{name}: no picture (docs/site/img/diagrams/{name}.png / .svg)"); continue; }
            var want = PngReader.Decode(png, out int ww, out int wh);
            var have = PngReader.Decode(File.ReadAllBytes(p), out int hw, out int hh);
            if (ww != hw || wh != hh) res.Add($"{name}.png: {hw}x{hh}, its source draws {ww}x{wh}");
            else
            {
                int diff = 0;
                for (int i = 0; i < want.Length; i++)
                {
                    uint x = want[i], y = have[i];
                    for (int sh = 0; sh < 24; sh += 8)
                        if (Math.Abs((int)((x >> sh) & 0xFF) - (int)((y >> sh) & 0xFF)) > 2) { diff++; break; }
                }
                if (diff > 0) res.Add($"{name}.png: {diff} pixels differ from what its source draws");
            }
            if (File.ReadAllText(s).Replace("\r\n", "\n", StringComparison.Ordinal) != svg) res.Add($"{name}.svg: differs from what its source draws");
        }
        if (Directory.Exists(outDir))
            foreach (var f in Directory.GetFiles(outDir))
            {
                string n = Path.GetFileNameWithoutExtension(f);
                if (!seen.Contains(n)) res.Add($"{Path.GetFileName(f)}: no source docs/site/diagrams/{n}.txt");
            }
        return res;
    }

    static string FindRoot(string dir)
    {
        for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "NesEmu.slnx"))) return d.FullName;
        return dir;
    }
}
