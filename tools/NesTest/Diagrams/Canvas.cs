using NesCore.Text;

namespace DocDiagrams;

/// <summary>
/// An opaque 0xAARRGGBB picture with anti-aliased filling of polygons (signed-area coverage accumulation,
/// <see cref="Coverage"/>), so shapes and text use one fill routine. Everything is plain floating-point arithmetic with no trigonometry, so a picture is the same on
/// every machine.
/// </summary>
sealed class Canvas
{
    public readonly int Width, Height;
    public readonly uint[] Pixels;

    public Canvas(int width, int height, uint background)
    {
        Width = width; Height = height;
        Pixels = new uint[width * height];
        Array.Fill(Pixels, background);
    }

    /// <summary>Fills the shape made of the closed contours (nonzero-like: overlapping parts are filled once).</summary>
    public void Fill(IReadOnlyList<IReadOnlyList<(float X, float Y)>> contours, uint color)
    {
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        foreach (var c in contours)
            foreach (var (x, y) in c)
            {
                minX = Math.Min(minX, x); minY = Math.Min(minY, y); maxX = Math.Max(maxX, x); maxY = Math.Max(maxY, y);
            }
        if (minX > maxX) return;
        int x0 = Math.Max(0, (int)Math.Floor(minX)), y0 = Math.Max(0, (int)Math.Floor(minY));
        int x1 = Math.Min(Width, (int)Math.Ceiling(maxX) + 1), y1 = Math.Min(Height, (int)Math.Ceiling(maxY) + 1);
        if (x1 <= x0 || y1 <= y0) return;
        int w = x1 - x0 + 2, h = y1 - y0;
        var acc = new float[w * h];
        foreach (var c in contours)
            for (int i = 0; i < c.Count; i++)
            {
                var a = c[i]; var b = c[(i + 1) % c.Count];
                Coverage.AddEdge(acc, w, h, a.X - x0, a.Y - y0, b.X - x0, b.Y - y0);
            }
        float alpha = (color >> 24) / 255f;
        for (int y = 0; y < h; y++)
        {
            float sum = 0;
            int row = (y + y0) * Width;
            for (int x = 0; x < w; x++)
            {
                sum += acc[y * w + x];
                float cov = Math.Min(1f, Math.Abs(sum)) * alpha;
                int px = x + x0;
                if (cov <= 0.002f || px >= x1) continue;
                Blend(ref Pixels[row + px], color, cov);
            }
        }
    }

    static void Blend(ref uint dst, uint src, float a)
    {
        uint r = Mix((dst >> 16) & 0xFF, (src >> 16) & 0xFF, a), g = Mix((dst >> 8) & 0xFF, (src >> 8) & 0xFF, a),
            b = Mix(dst & 0xFF, src & 0xFF, a);
        dst = 0xFF000000u | (r << 16) | (g << 8) | b;
    }

    static uint Mix(uint d, uint s, float a) => (uint)Math.Clamp((int)(d + (s - (float)d) * a + 0.5f), 0, 255);

    /// <summary>A filled axis-aligned rectangle.</summary>
    public void Rect(float x, float y, float w, float h, uint color) =>
        Fill([[(x, y), (x + w, y), (x + w, y + h), (x, y + h)]], color);

    /// <summary>The outline of a polygon: the band between it and its inset.</summary>
    public void Outline(IReadOnlyList<(float X, float Y)> outer, IReadOnlyList<(float X, float Y)> inner, uint color)
    {
        var rev = new List<(float, float)>(inner);
        rev.Reverse();
        Fill([outer, rev], color);
    }
}
