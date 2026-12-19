using System.Runtime.CompilerServices;

namespace NesCore.Display;

/// <summary>A straight-alpha colour with float channels (0..1), used while painting TV frames.</summary>
readonly record struct Rgba(float R, float G, float B, float A)
{
    public static Rgba Hex(int rgb, float a = 1) => new(((rgb >> 16) & 255) / 255f, ((rgb >> 8) & 255) / 255f, (rgb & 255) / 255f, a);
    public static readonly Rgba Clear = new(0, 0, 0, 0);
    public Rgba WithA(float a) => new(R, G, B, a);
    /// <summary>Brightness times k (alpha kept).</summary>
    public Rgba Mul(float k) => new(R * k, G * k, B * k, A);
    /// <summary>Adds k to every channel (lighten / darken, alpha kept).</summary>
    public Rgba Add(float k) => new(R + k, G + k, B + k, A);
    public static Rgba Lerp(Rgba x, Rgba y, float t) => new(x.R + (y.R - x.R) * t, x.G + (y.G - x.G) * t, x.B + (y.B - x.B) * t, x.A + (y.A - x.A) * t);
    /// <summary>Paints c over this colour (straight alpha source-over; builds a colour from layers inside one shader).</summary>
    public Rgba Over(Rgba c)
    {
        float ca = Math.Clamp(c.A, 0, 1), k = A * (1 - ca), oa = ca + k;
        if (oa <= 1e-6f) return Clear;
        return new((c.R * ca + R * k) / oa, (c.G * ca + G * k) / oa, (c.B * ca + B * k) / oa, oa);
    }
}

/// <summary>
/// The small CPU rasterizer behind <see cref="TvFrame"/>: shapes are signed distance functions (negative inside, in pixels)
/// and colours are per-pixel shaders, blended source-over into a premultiplied ARGB buffer, rows in parallel. Coverage comes
/// from the distance (one-pixel antialiasing at any size); a tiny ordered dither on store keeps dark gradients free of bands.
/// </summary>
sealed class TvPainter(uint[]? px, int w, int h)
{
    public readonly int W = w, H = h;
    readonly uint[] _px = px ?? [];

    /// <summary>No pixel buffer: nothing is painted, only the parts are recorded (<see cref="TvFrame.PartsOf"/>; layout checks).</summary>
    public bool Dry => px == null;

    /// <summary>The named boxes of a frame's parts, recorded while painting (<see cref="Part"/>), for the layout checks.</summary>
    public List<TvPart>? Parts;

    /// <summary>Records a part's box (everything it paints, tick marks included) and the part it must stay inside.</summary>
    public void Part(string name, string parent, float x0, float y0, float x1, float y1) =>
        Parts?.Add(new TvPart(name, parent, x0, y0, x1, y1));
    static readonly ParallelOptions Par = new() { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };

    /// <summary>Colour (straight alpha, coverage included) at a pixel centre.</summary>
    public delegate Rgba Shader(float x, float y);

    // The helpers below run millions of times during one generation: AggressiveOptimization skips the slow first JIT tier,
    // which would otherwise make the first frame after start-up several times slower than later ones.

    /// <summary>Blends the shader's colour over every pixel of the box (x0, y0)-(x1, y1).</summary>
    public void Fill(float x0, float y0, float x1, float y1, Shader shade)
    {
        if (Dry) return;
        int ix0 = Math.Max(0, (int)MathF.Floor(x0)), iy0 = Math.Max(0, (int)MathF.Floor(y0));
        int ix1 = Math.Min(W, (int)MathF.Ceiling(x1)), iy1 = Math.Min(H, (int)MathF.Ceiling(y1));
        if (ix0 >= ix1 || iy0 >= iy1) return;
        Parallel.For(iy0, iy1, Par, y => FillRow(y, ix0, ix1, shade));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    void FillRow(int y, int x0, int x1, Shader shade)
    {
        int row = y * W;
        for (int x = x0; x < x1; x++)
        {
            var c = shade(x + 0.5f, y + 0.5f);
            if (c.A > 0.0005f) Blend(ref _px[row + x], c, x, y);
        }
    }

    /// <summary>Fills the whole view.</summary>
    public void FillAll(Shader shade) => Fill(0, 0, W, H, shade);

    /// <summary>Erases (to transparent) the inside of a shape in the box: dst *= 1 - coverage.</summary>
    public void Erase(float x0, float y0, float x1, float y1, Func<float, float, float> sdf)
    {
        if (Dry) return;
        int ix0 = Math.Max(0, (int)MathF.Floor(x0)), iy0 = Math.Max(0, (int)MathF.Floor(y0));
        int ix1 = Math.Min(W, (int)MathF.Ceiling(x1)), iy1 = Math.Min(H, (int)MathF.Ceiling(y1));
        if (ix0 >= ix1 || iy0 >= iy1) return;
        Parallel.For(iy0, iy1, Par, y =>
        {
            int row = y * W;
            for (int x = ix0; x < ix1; x++)
            {
                float k = 1 - Cov(sdf(x + 0.5f, y + 0.5f));
                if (k >= 1) continue;
                uint d = _px[row + x];
                if (k <= 0) { _px[row + x] = 0; continue; }
                uint a = (uint)((d >> 24) * k + 0.5f), r = (uint)(((d >> 16) & 255) * k + 0.5f), g = (uint)(((d >> 8) & 255) * k + 0.5f), b = (uint)((d & 255) * k + 0.5f);
                _px[row + x] = a << 24 | r << 16 | g << 8 | b;
            }
        });
    }

    // 4x4 Bayer matrix, centred: +-0.5 of one 8-bit step
    static readonly float[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Blend(ref uint dst, Rgba c, int x, int y)
    {
        float a = Math.Clamp(c.A, 0, 1);
        float dither = (Bayer[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f;
        float ia = 1 - a;
        uint d = dst;
        float da = (d >> 24) / 255f, dr = ((d >> 16) & 255) / 255f, dg = ((d >> 8) & 255) / 255f, db = (d & 255) / 255f;
        float oa = a + da * ia;
        float or = Math.Clamp(c.R, 0, 1) * a + dr * ia, og = Math.Clamp(c.G, 0, 1) * a + dg * ia, ob = Math.Clamp(c.B, 0, 1) * a + db * ia;
        uint A = Q(oa, dither), R = Math.Min(A, Q(or, dither)), G = Math.Min(A, Q(og, dither)), B = Math.Min(A, Q(ob, dither));
        dst = A << 24 | R << 16 | G << 8 | B;
    }

    static uint Q(float v, float dither) => (uint)Math.Clamp((int)(v * 255f + dither), 0, 255);

    // ------------------------------------------------------------------ shape and shading helpers

    /// <summary>Antialiased coverage of a signed distance (pixels).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Cov(float d) => Math.Clamp(0.5f - d, 0, 1);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Smooth(float e0, float e1, float x)
    {
        float t = Math.Clamp((x - e0) / (e1 - e0), 0, 1);
        return t * t * (3 - 2 * t);
    }

    /// <summary>Signed distance to a rounded box (centre cx, cy, half sizes hw, hh, corner radius r).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float RoundBox(float x, float y, float cx, float cy, float hw, float hh, float r)
    {
        r = Math.Min(r, Math.Min(hw, hh));
        float qx = MathF.Abs(x - cx) - (hw - r), qy = MathF.Abs(y - cy) - (hh - r);
        float ox = MathF.Max(qx, 0), oy = MathF.Max(qy, 0);
        return MathF.Sqrt(ox * ox + oy * oy) + MathF.Min(MathF.Max(qx, qy), 0) - r;
    }

    /// <summary>Rounded box given by its corner (x0, y0) and size.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Box(float x, float y, float x0, float y0, float bw, float bh, float r) =>
        RoundBox(x, y, x0 + bw / 2, y0 + bh / 2, bw / 2, bh / 2, r);

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Circle(float x, float y, float cx, float cy, float r)
    {
        float dx = x - cx, dy = y - cy;
        return MathF.Sqrt(dx * dx + dy * dy) - r;
    }

    /// <summary>Distance to the segment (ax, ay)-(bx, by) minus a half thickness.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Segment(float x, float y, float ax, float ay, float bx, float by, float halfW)
    {
        float px = x - ax, py = y - ay, vx = bx - ax, vy = by - ay;
        float len2 = vx * vx + vy * vy;
        float t = len2 > 0 ? Math.Clamp((px * vx + py * vy) / len2, 0, 1) : 0;
        float dx = px - vx * t, dy = py - vy * t;
        return MathF.Sqrt(dx * dx + dy * dy) - halfW;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static uint Hash(int x, int y, int seed)
    {
        uint h = unchecked((uint)x * 374761393u + (uint)y * 668265263u + (uint)seed * 1442695041u);
        h = (h ^ (h >> 13)) * 1274126177u;
        return h ^ (h >> 16);
    }

    /// <summary>White noise 0..1 per integer cell.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Rand(int x, int y, int seed = 0) => (Hash(x, y, seed) & 0xFFFFFF) / 16777216f;

    /// <summary>Smooth value noise 0..1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Noise(float x, float y, int seed = 0)
    {
        int ix = (int)MathF.Floor(x), iy = (int)MathF.Floor(y);
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
        float a = Rand(ix, iy, seed), b = Rand(ix + 1, iy, seed), c = Rand(ix, iy + 1, seed), d = Rand(ix + 1, iy + 1, seed);
        return a + (b - a) * fx + (c - a) * fy + (a - b - c + d) * fx * fy;
    }

    /// <summary>Fractal value noise 0..1 (octaves of halving amplitude).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float Fbm(float x, float y, int octaves, int seed = 0)
    {
        float sum = 0, amp = 0.5f, norm = 0;
        for (int i = 0; i < octaves; i++)
        {
            sum += Noise(x, y, seed + i * 17) * amp;
            norm += amp;
            x *= 2.03f; y *= 2.03f; amp *= 0.5f;
        }
        return sum / norm;
    }
}

/// <summary>One part of a TV frame: its box in view pixels and the part it sits on ("view" for the outermost). Parts with
/// the same parent must not overlap, and each must stay inside its parent (TvFrame.PartsOf, checked by tvframetest).</summary>
public readonly record struct TvPart(string Name, string Parent, float X0, float Y0, float X1, float Y1);
