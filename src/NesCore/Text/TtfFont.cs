namespace NesCore.Text;

/// <summary>
/// A small reader for TrueType outline fonts (the "glyf" flavour of the bundled fonts in src/NesCore/Branding/Fonts): the
/// character map (formats 4 and 12), advance widths and the quadratic outlines, simple and composite glyphs. No hinting and
/// no kerning; enough to measure and draw the documentation diagrams' labels (NesTest diagrams) and the Lua overlay's smooth
/// text (<see cref="Scripting.SmoothFont"/>) with the app's own fonts. Written from the OpenType specification's table
/// descriptions (cmap, head, hhea, hmtx, loca, glyf, maxp). Only the bundled fonts are read: offsets are not checked
/// against the file's size, so a damaged font throws <see cref="IndexOutOfRangeException"/> rather than being refused.
/// Not thread-safe (outlines are cached): callers that share one lock it.
/// </summary>
public sealed class TtfFont
{
    readonly byte[] _d;
    readonly int _glyf, _loca, _hmtx;
    readonly int _numHMetrics, _numGlyphs;
    readonly bool _longLoca;
    readonly Dictionary<int, int> _cmap = [];
    readonly Dictionary<int, List<List<(float X, float Y, bool On)>>> _outlines = [];

    /// <summary>Design units per em.</summary>
    public int UnitsPerEm { get; }
    /// <summary>Ascender and descender (negative) in design units.</summary>
    public int Ascender { get; }
    public int Descender { get; }
    /// <summary>Extra space between lines in design units (hhea lineGap).</summary>
    public int LineGap { get; }

    public TtfFont(byte[] data)
    {
        _d = data;
        int n = U16(4);
        var tables = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < n; i++)
        {
            int e = 12 + 16 * i;
            string tag = new([(char)_d[e], (char)_d[e + 1], (char)_d[e + 2], (char)_d[e + 3]]);
            tables[tag] = (int)U32(e + 8);
        }
        foreach (var need in new[] { "head", "hhea", "hmtx", "loca", "glyf", "maxp", "cmap" })
            if (!tables.ContainsKey(need)) throw new InvalidDataException("font has no " + need + " table (only TrueType outlines are read)");
        int head = tables["head"], hhea = tables["hhea"];
        UnitsPerEm = U16(head + 18);
        _longLoca = S16(head + 50) != 0;
        Ascender = S16(hhea + 4);
        Descender = S16(hhea + 6);
        LineGap = S16(hhea + 8);
        _numHMetrics = U16(hhea + 34);
        _numGlyphs = U16(tables["maxp"] + 4);
        _hmtx = tables["hmtx"]; _loca = tables["loca"]; _glyf = tables["glyf"];
        ReadCmap(tables["cmap"]);
    }

    int U16(int o) => (_d[o] << 8) | _d[o + 1];
    short S16(int o) => (short)U16(o);
    uint U32(int o) => (uint)((_d[o] << 24) | (_d[o + 1] << 16) | (_d[o + 2] << 8) | _d[o + 3]);

    void ReadCmap(int cmap)
    {
        int n = U16(cmap + 2), best = -1, bestFormat = 0;
        for (int i = 0; i < n; i++)
        {
            int rec = cmap + 4 + 8 * i, platform = U16(rec), encoding = U16(rec + 2);
            int sub = cmap + (int)U32(rec + 4), format = U16(sub);
            bool unicode = platform == 0 || (platform == 3 && (encoding == 1 || encoding == 10));
            if (!unicode) continue;
            if (format == 12 && bestFormat != 12) { best = sub; bestFormat = 12; }
            else if (format == 4 && bestFormat == 0) { best = sub; bestFormat = 4; }
        }
        if (best < 0) throw new InvalidDataException("font has no Unicode character map");
        if (bestFormat == 4)
        {
            int segs = U16(best + 6) / 2;
            int ends = best + 14, starts = ends + 2 * segs + 2, deltas = starts + 2 * segs, offsets = deltas + 2 * segs;
            for (int s = 0; s < segs; s++)
            {
                int end = U16(ends + 2 * s), start = U16(starts + 2 * s), delta = S16(deltas + 2 * s), ro = U16(offsets + 2 * s);
                for (int c = start; c <= end && c != 0xFFFF; c++)
                {
                    int g;
                    if (ro == 0) g = (c + delta) & 0xFFFF;
                    else
                    {
                        int at = offsets + 2 * s + ro + 2 * (c - start);
                        g = U16(at);
                        if (g != 0) g = (g + delta) & 0xFFFF;
                    }
                    if (g != 0) _cmap[c] = g;
                }
            }
        }
        else
        {
            uint groups = U32(best + 12);
            for (uint i = 0; i < groups; i++)
            {
                int gr = best + 16 + (int)(12 * i);
                uint start = U32(gr), end = U32(gr + 4), g0 = U32(gr + 8);
                for (uint c = start; c <= end && c - start < 0x10000; c++) _cmap[(int)c] = (int)(g0 + c - start);
            }
        }
    }

    /// <summary>The glyph of a character (0, the missing-glyph box, if the font lacks it).</summary>
    public int Glyph(int codepoint) => _cmap.TryGetValue(codepoint, out int g) ? g : 0;

    /// <summary>Advance width of a glyph in design units.</summary>
    public int Advance(int glyph)
    {
        int i = Math.Min(glyph, _numHMetrics - 1);
        return U16(_hmtx + 4 * i);
    }

    int GlyphOffset(int glyph, out int length)
    {
        if (glyph < 0 || glyph >= _numGlyphs) { length = 0; return 0; }
        int a, b;
        if (_longLoca) { a = (int)U32(_loca + 4 * glyph); b = (int)U32(_loca + 4 * glyph + 4); }
        else { a = U16(_loca + 2 * glyph) * 2; b = U16(_loca + 2 * glyph + 2) * 2; }
        length = b - a;
        return _glyf + a;
    }

    /// <summary>The glyph's contours in design units (y up), as on- and off-curve points.</summary>
    public List<List<(float X, float Y, bool On)>> Outline(int glyph)
    {
        if (_outlines.TryGetValue(glyph, out var cached)) return cached;
        var result = new List<List<(float, float, bool)>>();
        ReadGlyph(glyph, result, 1, 0, 0, 1, 0, 0, 0);
        _outlines[glyph] = result;
        return result;
    }

    void ReadGlyph(int glyph, List<List<(float, float, bool)>> into, float a, float b, float c, float d, float dx, float dy, int depth)
    {
        if (depth > 8) return;
        int o = GlyphOffset(glyph, out int len);
        if (len <= 0) return;
        int contours = S16(o);
        if (contours >= 0)
        {
            int endPts = o + 10;
            int points = contours == 0 ? 0 : U16(endPts + 2 * (contours - 1)) + 1;
            int ins = endPts + 2 * contours;
            int p = ins + 2 + U16(ins);
            var flags = new byte[points];
            for (int i = 0; i < points;)
            {
                byte f = _d[p++];
                flags[i++] = f;
                if ((f & 8) != 0) { int rep = _d[p++]; while (rep-- > 0 && i < points) flags[i++] = f; }
            }
            var xs = new int[points]; var ys = new int[points];
            int v = 0;
            for (int i = 0; i < points; i++)
            {
                byte f = flags[i];
                if ((f & 2) != 0) { int dv = _d[p++]; v += (f & 16) != 0 ? dv : -dv; }
                else if ((f & 16) == 0) { v += S16(p); p += 2; }
                xs[i] = v;
            }
            v = 0;
            for (int i = 0; i < points; i++)
            {
                byte f = flags[i];
                if ((f & 4) != 0) { int dv = _d[p++]; v += (f & 32) != 0 ? dv : -dv; }
                else if ((f & 32) == 0) { v += S16(p); p += 2; }
                ys[i] = v;
            }
            int start = 0;
            for (int k = 0; k < contours; k++)
            {
                int end = U16(endPts + 2 * k);
                var contour = new List<(float, float, bool)>(end - start + 1);
                for (int i = start; i <= end; i++)
                    contour.Add((a * xs[i] + c * ys[i] + dx, b * xs[i] + d * ys[i] + dy, (flags[i] & 1) != 0));
                if (contour.Count > 0) into.Add(contour);
                start = end + 1;
            }
            return;
        }
        int q = o + 10;
        while (true)
        {
            int flagsC = U16(q), g = U16(q + 2);
            q += 4;
            float e, f;
            if ((flagsC & 1) != 0) { e = S16(q); f = S16(q + 2); q += 4; }
            else { e = (sbyte)_d[q]; f = (sbyte)_d[q + 1]; q += 2; }
            if ((flagsC & 2) == 0) { e = 0; f = 0; } // point matching: not used by the bundled fonts
            float ca = 1, cb = 0, cc = 0, cd = 1;
            if ((flagsC & 8) != 0) { ca = cd = F2Dot14(q); q += 2; }
            else if ((flagsC & 0x40) != 0) { ca = F2Dot14(q); cd = F2Dot14(q + 2); q += 4; }
            else if ((flagsC & 0x80) != 0) { ca = F2Dot14(q); cb = F2Dot14(q + 2); cc = F2Dot14(q + 4); cd = F2Dot14(q + 6); q += 8; }
            // component transform, then the parent's
            float na = a * ca + c * cb, nb = b * ca + d * cb, nc = a * cc + c * cd, nd = b * cc + d * cd;
            float ndx = a * e + c * f + dx, ndy = b * e + d * f + dy;
            ReadGlyph(g, into, na, nb, nc, nd, ndx, ndy, depth + 1);
            if ((flagsC & 0x20) == 0) break;
        }
    }

    float F2Dot14(int o) => S16(o) / 16384f;

    /// <summary>A contour's quadratic curves as short lines (design units), <paramref name="steps"/> lines per curve. Two
    /// off-curve points in a row imply an on-curve point half way between them.</summary>
    public static List<(float X, float Y)> Flatten(List<(float X, float Y, bool On)> c, int steps)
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
}
