using NesCore.Text;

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
                var pts = TtfFont.Flatten(c, Math.Clamp((int)(Size / 3), 3, 10));
                var outC = new List<(float, float)>(pts.Count);
                foreach (var (px, py) in pts) outC.Add((x + px * s, baseline - py * s));
                if (outC.Count >= 3) all.Add(outC);
            }
            x += Font.Advance(g) * s;
        }
        return all;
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
