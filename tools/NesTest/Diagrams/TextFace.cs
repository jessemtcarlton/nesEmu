namespace DocDiagrams;

/// <summary>One font at one pixel size: measures a line of text and turns it into contours for <see cref="Canvas.Fill"/>
/// or SVG path data.</summary>
sealed class TextFace(TtfFont font, float size, string fileName)
{
    public readonly TtfFont Font = font;
    public readonly float Size = size;
    /// <summary>The font file's name (for the SVG copy's comment).</summary>
    public readonly string FileName = fileName;

    float Scale => Size / Font.UnitsPerEm;
    /// <summary>Distance from the top of a line to its baseline, and the line's height.</summary>
    public float Ascent => Font.Ascender * Scale;
    public float LineHeight => (Font.Ascender - Font.Descender) * Scale;

    public float Measure(string text)
    {
        float w = 0;
        foreach (var r in text.EnumerateRunes()) w += Font.Advance(Font.Glyph(r.Value)) * Scale;
        return w;
    }

    /// <summary>The text's contours with its baseline starting at (x, baseline), in pixels (y down).</summary>
    public List<List<(float X, float Y)>> Contours(string text, float x, float baseline)
    {
        var all = new List<List<(float, float)>>();
        float s = Scale;
        foreach (var r in text.EnumerateRunes())
        {
            int g = Font.Glyph(r.Value);
            foreach (var c in Font.Outline(g))
            {
                var pts = Flatten(c);
                var outC = new List<(float, float)>(pts.Count);
                foreach (var (px, py) in pts) outC.Add((x + px * s, baseline - py * s));
                if (outC.Count >= 3) all.Add(outC);
            }
            x += Font.Advance(g) * s;
        }
        return all;
    }

    /// <summary>A contour's quadratic curves as short lines (design units). Two off-curve points in a row imply an on-curve
    /// point half way between them.</summary>
    List<(float X, float Y)> Flatten(List<(float X, float Y, bool On)> c)
    {
        var res = new List<(float, float)>();
        int n = c.Count;
        if (n == 0) return res;
        int first = c.FindIndex(p => p.On);
        (float X, float Y) start;
        if (first < 0) { start = Mid(c[0], c[1 % n]); first = 0; }
        else start = (c[first].X, c[first].Y);
        res.Add(start);
        var prev = start;
        (float X, float Y)? ctrl = null;
        int steps = Math.Clamp((int)(Size / 3), 3, 10);
        for (int k = 1; k <= n; k++)
        {
            var p = c[(first + k) % n];
            if (p.On)
            {
                var pt = (p.X, p.Y);
                if (ctrl is { } q) { Quad(res, prev, q, pt, steps); ctrl = null; }
                else res.Add(pt);
                prev = pt;
            }
            else
            {
                if (ctrl is { } q)
                {
                    var mid = Mid((q.X, q.Y, false), p);
                    Quad(res, prev, q, mid, steps);
                    prev = mid;
                }
                ctrl = (p.X, p.Y);
            }
        }
        if (ctrl is { } last) Quad(res, prev, last, start, steps);
        return res;
    }

    static (float X, float Y) Mid((float X, float Y, bool On) a, (float X, float Y, bool On) b) => ((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    static void Quad(List<(float, float)> res, (float X, float Y) p0, (float X, float Y) p1, (float X, float Y) p2, int steps)
    {
        for (int i = 1; i <= steps; i++)
        {
            float t = (float)i / steps, u = 1 - t;
            res.Add((u * u * p0.X + 2 * u * t * p1.X + t * t * p2.X, u * u * p0.Y + 2 * u * t * p1.Y + t * t * p2.Y));
        }
    }

    /// <summary>Word-wraps text to a width; a word wider than the width stays on its own line.</summary>
    public List<string> Wrap(string text, float width)
    {
        var lines = new List<string>();
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string cur = "";
        foreach (var w in words)
        {
            string t = cur.Length == 0 ? w : cur + " " + w;
            if (cur.Length > 0 && Measure(t) > width) { lines.Add(cur); cur = w; }
            else cur = t;
        }
        if (cur.Length > 0) lines.Add(cur);
        return lines;
    }
}
