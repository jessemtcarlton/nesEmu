using NesCore.Text;

namespace NesCore.Scripting;

/// <summary>Faces of the overlay's smooth text (<see cref="SmoothFont"/>): the app's bundled fonts.</summary>
public enum SmoothFace : byte
{
    /// <summary>Chakra Petch Medium.</summary>
    Sans,
    /// <summary>Chakra Petch Bold.</summary>
    SansBold,
    /// <summary>JetBrains Mono Regular (fixed width: numbers line up).</summary>
    Mono,
    /// <summary>JetBrains Mono, emboldened by drawing it twice a little apart (the app bundles no bold mono file).</summary>
    MonoBold,
}

/// <summary>
/// Smooth (anti-aliased) overlay text from the bundled TrueType fonts (src/NesCore/Branding/Fonts, SIL Open Font License,
/// see THIRD-PARTY-NOTICES.txt), drawn by <see cref="OverlayRenderer"/> at the view's own resolution, so it looks the same on
/// every host (Direct3D, GDI, the cross-platform app, Android, headless pictures). Sizes are the font's em in the caller's
/// units; widths are exact multiples of the size (no hinting), so a measurement does not depend on the window.
/// Glyph masks are cached per face, pixel size (quarter pixels) and quarter-pixel phase; every member is thread-safe
/// (the overlay is drawn on the present thread, screenshots on others).
/// </summary>
public static class SmoothFont
{
    /// <summary>One glyph's coverage (0-255) with its top-left corner relative to the pen position on the baseline.</summary>
    public sealed class Mask(int left, int top, int width, int height, byte[] alpha)
    {
        public readonly int Left = left, Top = top, Width = width, Height = height;
        public readonly byte[] Alpha = alpha;
    }

    const int CacheMax = 4096;
    static readonly Lock _lock = new();
    static readonly Dictionary<(SmoothFace, int, int, int), Mask?> _cache = [];
    static readonly string[] Files = ["ChakraPetch-Medium.ttf", "ChakraPetch-Bold.ttf", "JetBrainsMono-Regular.ttf"];
    static readonly TtfFont?[] _loaded = new TtfFont?[3];

    /// <summary>The font file a face is drawn from.</summary>
    public static string FileOf(SmoothFace face) => Files[FileIndex(face)];

    static int FileIndex(SmoothFace face) => face switch { SmoothFace.SansBold => 1, SmoothFace.Mono or SmoothFace.MonoBold => 2, _ => 0 };

    static TtfFont Font(SmoothFace face)
    {
        int i = FileIndex(face);
        if (_loaded[i] is { } f) return f;
        using var s = typeof(SmoothFont).Assembly.GetManifestResourceStream("NesCore.Fonts." + Files[i])
            ?? throw new InvalidOperationException("the bundled font " + Files[i] + " is missing from NesCore");
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return _loaded[i] = new TtfFont(ms.ToArray());
    }

    /// <summary>Distance from the top of a line to its baseline, for a font of <paramref name="size"/>.</summary>
    public static float Ascent(SmoothFace face, float size)
    {
        lock (_lock) { var f = Font(face); return f.Ascender * size / f.UnitsPerEm; }
    }

    /// <summary>Height of one line of text (ascender to descender), without the gap to the next line.</summary>
    public static float TextHeight(SmoothFace face, float size)
    {
        lock (_lock) { var f = Font(face); return (f.Ascender - f.Descender) * size / f.UnitsPerEm; }
    }

    /// <summary>Distance from one line's top to the next one's.</summary>
    public static float LineStep(SmoothFace face, float size)
    {
        lock (_lock) { var f = Font(face); return (f.Ascender - f.Descender + Math.Max(0, f.LineGap)) * size / f.UnitsPerEm; }
    }

    /// <summary>Width of one line (no line breaks) for a font of <paramref name="size"/>.</summary>
    public static float LineWidth(SmoothFace face, string line, float size)
    {
        lock (_lock)
        {
            var f = Font(face);
            long units = 0;
            foreach (var r in line.EnumerateRunes())
            {
                if (r.Value is '\r' or '\n') continue;
                units += f.Advance(f.Glyph(r.Value));
            }
            return units * size / f.UnitsPerEm;
        }
    }

    /// <summary>Width (the widest line) and height (lines' tops to the last line's descender) of text that may hold line breaks.</summary>
    public static (float W, float H) Measure(SmoothFace face, string text, float size)
    {
        float w = 0;
        int lines = 0;
        foreach (var line in text.Split('\n'))
        {
            lines++;
            w = Math.Max(w, LineWidth(face, line, size));
        }
        return (w, (lines - 1) * LineStep(face, size) + TextHeight(face, size));
    }

    /// <summary>Advance of one character in pixels at <paramref name="px"/> pixels per em.</summary>
    public static float Advance(SmoothFace face, int codepoint, float px)
    {
        lock (_lock) { var f = Font(face); return f.Advance(f.Glyph(codepoint)) * px / f.UnitsPerEm; }
    }

    /// <summary>The coverage of one character at <paramref name="px"/> pixels per em, shifted right by
    /// <paramref name="phase"/> quarter pixels; null for an empty glyph (a space).</summary>
    public static Mask? Glyph(SmoothFace face, int codepoint, float px, int phase)
    {
        int q = Math.Clamp((int)MathF.Round(px * 4), 1, 4 * 512);
        var key = (face, codepoint, q, phase & 3);
        lock (_lock)
        {
            if (_cache.TryGetValue(key, out var m)) return m;
            if (_cache.Count >= CacheMax) _cache.Clear(); // a script cycling through many sizes: start again rather than grow
            m = Rasterize(Font(face), face == SmoothFace.MonoBold, codepoint, q / 4f, (phase & 3) / 4f);
            _cache[key] = m;
            return m;
        }
    }

    static Mask? Rasterize(TtfFont f, bool embolden, int codepoint, float px, float shift)
    {
        float s = px / f.UnitsPerEm;
        int steps = Math.Clamp((int)(px / 3), 2, 10);
        var contours = new List<List<(float X, float Y)>>();
        var outline = f.Outline(f.Glyph(codepoint));
        int copies = embolden ? 2 : 1;
        float bold = Math.Max(0.6f, px * 0.05f);
        for (int k = 0; k < copies; k++)
            foreach (var c in outline)
            {
                var pts = TtfFont.Flatten(c, steps);
                if (pts.Count < 3) continue;
                var outC = new List<(float, float)>(pts.Count);
                foreach (var (x, y) in pts) outC.Add((x * s + shift + k * bold, -y * s));
                contours.Add(outC);
            }
        if (contours.Count == 0) return null;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var c in contours)
            foreach (var (x, y) in c) { minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y); }
        int left = (int)MathF.Floor(minX), top = (int)MathF.Floor(minY);
        int w = (int)MathF.Ceiling(maxX) - left + 2, h = (int)MathF.Ceiling(maxY) - top + 1;
        if (w <= 0 || h <= 0 || (long)w * h > 1 << 22) return null;
        var acc = new float[w * h];
        foreach (var c in contours)
            for (int i = 0; i < c.Count; i++)
            {
                var a = c[i]; var b = c[(i + 1) % c.Count];
                Coverage.AddEdge(acc, w, h, a.X - left, a.Y - top, b.X - left, b.Y - top);
            }
        var alpha = new byte[w * h];
        for (int y = 0; y < h; y++)
        {
            float sum = 0;
            for (int x = 0; x < w; x++)
            {
                sum += acc[y * w + x];
                alpha[y * w + x] = (byte)(Math.Min(1f, Math.Abs(sum)) * 255 + 0.5f);
            }
        }
        return new Mask(left, top, w, h, alpha);
    }
}
