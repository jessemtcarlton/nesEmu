using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Feasibility;

/// <summary>A triangle for the raster kernels: screen x / y, depth z (0-1), w (perspective), texture u / v in texels,
/// shade RGBA 0-255. 3 vertices x 10 floats, laid out as the GPU kernels read them.</summary>
public static class TriData
{
    public const int Floats = 30;

    /// <summary>Random triangles of about <paramref name="area"/> pixels each, inside a <paramref name="w"/> x
    /// <paramref name="h"/> screen.</summary>
    public static float[] Make(int count, double area, int w, int h, int seed, int texSize)
    {
        var rng = new Random(seed);
        var t = new float[count * Floats];
        double side = Math.Sqrt(area * 2);
        for (int i = 0; i < count; i++)
        {
            double cx = rng.NextDouble() * (w - side) + side / 2, cy = rng.NextDouble() * (h - side) + side / 2;
            for (int v = 0; v < 3; v++)
            {
                // a right triangle of the wanted area, jittered and turned so every orientation occurs
                double ang = rng.NextDouble() * 0.6 + v * 2.094 + i;
                int o = i * Floats + v * 10;
                t[o] = (float)(cx + Math.Cos(ang) * side * 0.62);
                t[o + 1] = (float)(cy + Math.Sin(ang) * side * 0.62);
                t[o + 2] = (float)rng.NextDouble();
                t[o + 3] = (float)(0.5 + rng.NextDouble());
                t[o + 4] = (float)(rng.NextDouble() * texSize);
                t[o + 5] = (float)(rng.NextDouble() * texSize);
                t[o + 6] = rng.Next(64, 256);
                t[o + 7] = rng.Next(64, 256);
                t[o + 8] = rng.Next(64, 256);
                t[o + 9] = rng.Next(96, 256);
            }
        }
        return t;
    }

    /// <summary>The pixels the triangles cover (the area of each, summed).</summary>
    public static double Coverage(float[] t)
    {
        ArgumentNullException.ThrowIfNull(t);
        double sum = 0;
        for (int o = 0; o < t.Length; o += Floats)
            sum += Math.Abs((t[o + 10] - t[o]) * (t[o + 21] - t[o + 1]) - (t[o + 11] - t[o + 1]) * (t[o + 20] - t[o])) / 2;
        return sum;
    }
}

/// <summary>
/// CPU render kernels, one thread, plain C#: the per-pixel work of an N64 RDP-style triangle (perspective-correct texture,
/// bilinear filter, shade modulation, alpha blend, 16-bit Z), a PS2 GS-style triangle and sprite (32-bit colour, point
/// sampling, alpha blend, Z), Saturn VDP1 distorted quads (drawn as lines, as the VDP1 does) and 3DO CEL quads (forward
/// mapped, source pixel by source pixel). These model the work per pixel, not every mode of the chips.
/// </summary>
public static class RasterCpu
{
    // ---------------------------------------------------------------- triangles

    /// <summary>N64 RDP style: RGBA5551 frame buffer, 16-bit Z, 32x32 RGBA5551 texture, bilinear, perspective.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static long Rdp(float[] tris, ushort[] fb, ushort[] zb, int w, int h, ushort[] tex)
    {
        ArgumentNullException.ThrowIfNull(tris);
        ArgumentNullException.ThrowIfNull(fb);
        ArgumentNullException.ThrowIfNull(zb);
        ArgumentNullException.ThrowIfNull(tex);
        long pixels = 0;
        for (int o = 0; o < tris.Length; o += TriData.Floats)
        {
            Setup(tris, o, w, h, out var s);
            if (s.Area == 0) continue;
            for (int y = s.Y0; y <= s.Y1; y++)
            {
                float py = y + 0.5f;
                for (int x = s.X0; x <= s.X1; x++)
                {
                    float px = x + 0.5f;
                    float e0 = s.A0 * px + s.B0 * py + s.C0, e1 = s.A1 * px + s.B1 * py + s.C1, e2 = s.A2 * px + s.B2 * py + s.C2;
                    if (e0 < 0 || e1 < 0 || e2 < 0) continue;
                    float b0 = e0 * s.InvArea, b1 = e1 * s.InvArea, b2 = 1 - b0 - b1;
                    int z = (int)((b0 * s.Z0 + b1 * s.Z1 + b2 * s.Z2) * 65535);
                    int i = y * w + x;
                    pixels++;
                    if (z >= zb[i]) continue;
                    float iw = b0 * s.Iw0 + b1 * s.Iw1 + b2 * s.Iw2;
                    float rw = 1 / iw;
                    float u = (b0 * s.U0 + b1 * s.U1 + b2 * s.U2) * rw, v = (b0 * s.V0 + b1 * s.V1 + b2 * s.V2) * rw;
                    // bilinear over four texels (RGBA5551), 8-bit fractions
                    int ui = (int)(u * 256), vi = (int)(v * 256), fu = ui & 255, fv = vi & 255;
                    int tx = (ui >> 8) & 31, ty = (vi >> 8) & 31, tx1 = (tx + 1) & 31, ty1 = (ty + 1) & 31;
                    int t00 = tex[ty * 32 + tx], t01 = tex[ty * 32 + tx1], t10 = tex[ty1 * 32 + tx], t11 = tex[ty1 * 32 + tx1];
                    int r = Bilerp(t00 >> 11 & 31, t01 >> 11 & 31, t10 >> 11 & 31, t11 >> 11 & 31, fu, fv);
                    int g = Bilerp(t00 >> 6 & 31, t01 >> 6 & 31, t10 >> 6 & 31, t11 >> 6 & 31, fu, fv);
                    int bl = Bilerp(t00 >> 1 & 31, t01 >> 1 & 31, t10 >> 1 & 31, t11 >> 1 & 31, fu, fv);
                    // combiner: texel x shade; blender: alpha with the frame buffer
                    int sr = r * (int)(b0 * s.R0 + b1 * s.R1 + b2 * s.R2) >> 8, sg = g * (int)(b0 * s.G0 + b1 * s.G1 + b2 * s.G2) >> 8;
                    int sb = bl * (int)(b0 * s.Bc0 + b1 * s.Bc1 + b2 * s.Bc2) >> 8, a = (int)(b0 * s.Al0 + b1 * s.Al1 + b2 * s.Al2);
                    int d = fb[i];
                    int dr = d >> 11 & 31, dg = d >> 6 & 31, db = d >> 1 & 31;
                    dr += (sr - dr) * a >> 8;
                    dg += (sg - dg) * a >> 8;
                    db += (sb - db) * a >> 8;
                    fb[i] = (ushort)(dr << 11 | dg << 6 | db << 1 | 1);
                    zb[i] = (ushort)z;
                }
            }
        }
        return pixels;
    }

    static int Bilerp(int a, int b, int c, int d, int fu, int fv)
    {
        int top = a * 256 + (b - a) * fu, bottom = c * 256 + (d - c) * fu;
        return (top * 256 + (bottom - top) * fv) >> 16;
    }

    /// <summary>PS2 GS style triangle: RGBA8888 frame buffer, 32-bit Z, 64x64 RGBA8888 texture, point sampled, perspective,
    /// alpha blend (Cs - Cd) x As + Cd.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static long Gs(float[] tris, uint[] fb, uint[] zb, int w, int h, uint[] tex)
    {
        ArgumentNullException.ThrowIfNull(tris);
        ArgumentNullException.ThrowIfNull(fb);
        ArgumentNullException.ThrowIfNull(zb);
        ArgumentNullException.ThrowIfNull(tex);
        long pixels = 0;
        for (int o = 0; o < tris.Length; o += TriData.Floats)
        {
            Setup(tris, o, w, h, out var s);
            if (s.Area == 0) continue;
            for (int y = s.Y0; y <= s.Y1; y++)
            {
                float py = y + 0.5f;
                for (int x = s.X0; x <= s.X1; x++)
                {
                    float px = x + 0.5f;
                    float e0 = s.A0 * px + s.B0 * py + s.C0, e1 = s.A1 * px + s.B1 * py + s.C1, e2 = s.A2 * px + s.B2 * py + s.C2;
                    if (e0 < 0 || e1 < 0 || e2 < 0) continue;
                    float b0 = e0 * s.InvArea, b1 = e1 * s.InvArea, b2 = 1 - b0 - b1;
                    uint z = (uint)((b0 * s.Z0 + b1 * s.Z1 + b2 * s.Z2) * 16777215);
                    int i = y * w + x;
                    pixels++;
                    if (z >= zb[i]) continue;
                    float rw = 1 / (b0 * s.Iw0 + b1 * s.Iw1 + b2 * s.Iw2);
                    int u = (int)((b0 * s.U0 + b1 * s.U1 + b2 * s.U2) * rw) & 63, v = (int)((b0 * s.V0 + b1 * s.V1 + b2 * s.V2) * rw) & 63;
                    uint t = tex[v * 64 + u];
                    int a = (int)(b0 * s.Al0 + b1 * s.Al1 + b2 * s.Al2);
                    fb[i] = Blend32(Modulate(t, (int)(b0 * s.R0 + b1 * s.R1 + b2 * s.R2), (int)(b0 * s.G0 + b1 * s.G1 + b2 * s.G2),
                        (int)(b0 * s.Bc0 + b1 * s.Bc1 + b2 * s.Bc2)), fb[i], a);
                    zb[i] = z;
                }
            }
        }
        return pixels;
    }

    static uint Modulate(uint t, int r, int g, int b) =>
        (uint)(((int)(t & 255) * r >> 8) | (((int)(t >> 8) & 255) * g >> 8) << 8 | (((int)(t >> 16) & 255) * b >> 8) << 16);

    static uint Blend32(uint s, uint d, int a)
    {
        int r = (int)(d & 255), g = (int)(d >> 8) & 255, b = (int)(d >> 16) & 255;
        r += ((int)(s & 255) - r) * a >> 8;
        g += (((int)(s >> 8) & 255) - g) * a >> 8;
        b += (((int)(s >> 16) & 255) - b) * a >> 8;
        return (uint)(r | g << 8 | b << 16) | 0xFF000000;
    }

    /// <summary>PS2 GS style sprites: axis-aligned, textured, alpha-blended rectangles (particles, 2D layers): the fill rate.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static long GsSprites(int count, int size, uint[] fb, int w, int h, uint[] tex, int seed)
    {
        ArgumentNullException.ThrowIfNull(fb);
        ArgumentNullException.ThrowIfNull(tex);
        var rng = new Random(seed);
        long pixels = 0;
        for (int n = 0; n < count; n++)
        {
            int x0 = rng.Next(w - size), y0 = rng.Next(h - size), a = rng.Next(64, 200);
            for (int y = 0; y < size; y++)
            {
                int row = (y0 + y) * w + x0, trow = (y & 63) * 64;
                for (int x = 0; x < size; x++) fb[row + x] = Blend32(tex[trow + (x & 63)], fb[row + x], a);
            }
            pixels += size * size;
        }
        return pixels;
    }

    struct Setup3
    {
        public int X0, X1, Y0, Y1;
        public float A0, B0, C0, A1, B1, C1, A2, B2, C2, Area, InvArea;
        public float Z0, Z1, Z2, Iw0, Iw1, Iw2, U0, U1, U2, V0, V1, V2, R0, R1, R2, G0, G1, G2, Bc0, Bc1, Bc2, Al0, Al1, Al2;
    }

    static void Setup(float[] t, int o, int w, int h, out Setup3 s)
    {
        s = default;
        float x0 = t[o], y0 = t[o + 1], x1 = t[o + 10], y1 = t[o + 11], x2 = t[o + 20], y2 = t[o + 21];
        float area = (x1 - x0) * (y2 - y0) - (y1 - y0) * (x2 - x0);
        if (area == 0) return;
        if (area < 0)
        {
            // make the winding counter-clockwise by swapping vertices 1 and 2
            (x1, x2) = (x2, x1);
            (y1, y2) = (y2, y1);
            area = -area;
            Attr(ref s, t, o, o + 20, o + 10);
        }
        else Attr(ref s, t, o, o + 10, o + 20);
        s.Area = area;
        s.InvArea = 1 / area;
        // e0: opposite vertex 0 (edge 1 -> 2), e1: opposite vertex 1 (edge 2 -> 0), e2: edge 0 -> 1
        s.A0 = -(y2 - y1); s.B0 = x2 - x1; s.C0 = -(s.A0 * x1 + s.B0 * y1);
        s.A1 = -(y0 - y2); s.B1 = x0 - x2; s.C1 = -(s.A1 * x2 + s.B1 * y2);
        s.A2 = -(y1 - y0); s.B2 = x1 - x0; s.C2 = -(s.A2 * x0 + s.B2 * y0);
        s.X0 = Math.Max(0, (int)MathF.Floor(MathF.Min(x0, MathF.Min(x1, x2))));
        s.X1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(x0, MathF.Max(x1, x2))));
        s.Y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(y0, MathF.Min(y1, y2))));
        s.Y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(y0, MathF.Max(y1, y2))));
    }

    static void Attr(ref Setup3 s, float[] t, int a, int b, int c)
    {
        s.Z0 = t[a + 2]; s.Z1 = t[b + 2]; s.Z2 = t[c + 2];
        s.Iw0 = 1 / t[a + 3]; s.Iw1 = 1 / t[b + 3]; s.Iw2 = 1 / t[c + 3];
        s.U0 = t[a + 4] * s.Iw0; s.U1 = t[b + 4] * s.Iw1; s.U2 = t[c + 4] * s.Iw2;
        s.V0 = t[a + 5] * s.Iw0; s.V1 = t[b + 5] * s.Iw1; s.V2 = t[c + 5] * s.Iw2;
        s.R0 = t[a + 6]; s.R1 = t[b + 6]; s.R2 = t[c + 6];
        s.G0 = t[a + 7]; s.G1 = t[b + 7]; s.G2 = t[c + 7];
        s.Bc0 = t[a + 8]; s.Bc1 = t[b + 8]; s.Bc2 = t[c + 8];
        s.Al0 = t[a + 9]; s.Al1 = t[b + 9]; s.Al2 = t[c + 9];
    }

    // ---------------------------------------------------------------- quads

    /// <summary>Saturn VDP1 style distorted sprites: each quad (A, B, C, D) drawn as lines from edge A-D to edge B-C, as many
    /// as the longer edge is long, each line stepping through one texture row; transparent texels skipped, half-transparency
    /// (average with the frame buffer) on every other quad. 16-bit frame buffer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static long Vdp1(int count, int size, ushort[] fb, int w, int h, ushort[] tex, int texW, int texH, int seed)
    {
        ArgumentNullException.ThrowIfNull(fb);
        ArgumentNullException.ThrowIfNull(tex);
        var rng = new Random(seed);
        long pixels = 0;
        Span<float> q = stackalloc float[8];
        for (int n = 0; n < count; n++)
        {
            float cx = rng.Next(size, w - size), cy = rng.Next(size, h - size);
            for (int k = 0; k < 4; k++)
            {
                double ang = k * Math.PI / 2 + rng.NextDouble() * 0.4 + n;
                q[k * 2] = cx + (float)(Math.Cos(ang) * size * 0.7);
                q[k * 2 + 1] = cy + (float)(Math.Sin(ang) * size * 0.7);
            }
            bool half = (n & 1) != 0;
            float ax = q[0], ay = q[1], bx = q[2], by = q[3], ccx = q[4], ccy = q[5], dx = q[6], dy = q[7];
            int lines = (int)Math.Max(Math.Max(Math.Abs(dx - ax), Math.Abs(dy - ay)), Math.Max(Math.Abs(ccx - bx), Math.Abs(ccy - by))) + 1;
            for (int l = 0; l < lines; l++)
            {
                float t = l / (float)lines;
                float px = ax + (dx - ax) * t, py = ay + (dy - ay) * t, qx = bx + (ccx - bx) * t, qy = by + (ccy - by) * t;
                int trow = (int)(t * texH) * texW;
                int steps = (int)Math.Max(Math.Abs(qx - px), Math.Abs(qy - py)) + 1;
                float sx = (qx - px) / steps, sy = (qy - py) / steps, su = texW / (float)steps;
                float x = px, y = py, u = 0;
                for (int s = 0; s < steps; s++)
                {
                    int ix = (int)x, iy = (int)y;
                    if ((uint)ix < (uint)w && (uint)iy < (uint)h)
                    {
                        ushort texel = tex[trow + ((int)u & (texW - 1))];
                        if (texel != 0)
                        {
                            int i = iy * w + ix;
                            fb[i] = half ? (ushort)(((fb[i] & 0x7BDE) >> 1) + ((texel & 0x7BDE) >> 1) | 0x8000) : texel;
                            pixels++;
                        }
                    }
                    x += sx;
                    y += sy;
                    u += su;
                }
            }
        }
        return pixels;
    }

    /// <summary>3DO CEL style: each cel's source pixels mapped forward (row start X + r * VD, then + c * HD per pixel; the
    /// corner engine's per-row HD change and its quad fill of enlarged pixels are not modelled), blended 50 % with the frame
    /// buffer (PIXC), transparent zero skipped. 16-bit frame buffer.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static long Cel(int count, int srcSize, double scale, ushort[] fb, int w, int h, ushort[] tex, int seed)
    {
        ArgumentNullException.ThrowIfNull(fb);
        ArgumentNullException.ThrowIfNull(tex);
        var rng = new Random(seed);
        long pixels = 0;
        int span = (int)(srcSize * scale * 1.5) + 2;
        for (int n = 0; n < count; n++)
        {
            double ang = rng.NextDouble() * Math.PI * 2;
            float hdx = (float)(Math.Cos(ang) * scale), hdy = (float)(Math.Sin(ang) * scale), vdx = -hdy, vdy = hdx;
            float x0 = rng.Next(span, w - span), y0 = rng.Next(span, h - span);
            for (int r = 0; r < srcSize; r++)
            {
                float x = x0 + r * vdx, y = y0 + r * vdy;
                int trow = r * srcSize;
                for (int c = 0; c < srcSize; c++)
                {
                    int ix = (int)x, iy = (int)y;
                    ushort texel = tex[trow + c];
                    if (texel != 0 && (uint)ix < (uint)w && (uint)iy < (uint)h)
                    {
                        int i = iy * w + ix;
                        fb[i] = (ushort)(((fb[i] & 0x7BDE) >> 1) + ((texel & 0x7BDE) >> 1));
                        pixels++;
                    }
                    x += hdx;
                    y += hdy;
                }
            }
        }
        return pixels;
    }

    // ---------------------------------------------------------------- the suite

    public sealed class Result
    {
        public required string Name { get; init; }
        /// <summary>Median, min and max of million pixels per second over the runs.</summary>
        public double Mpix, MpixMin, MpixMax;
        /// <summary>Million primitives per second (median).</summary>
        public double Mprims;
        public string Line() => string.Create(CultureInfo.InvariantCulture,
            $"{Name,-58} {Mpix,8:F1} Mpixel/s ({MpixMin:F1}-{MpixMax:F1})  {Mprims,7:F3} Mprims/s");
    }

    static Result Time(string name, int reps, long prims, Func<long> run)
    {
        run();
        var list = new List<double>();
        double mprims = 0;
        for (int r = 0; r < reps; r++)
        {
            var sw = Stopwatch.StartNew();
            long px = run();
            double s = sw.Elapsed.TotalSeconds;
            list.Add(px / s / 1e6);
            mprims += prims / s / 1e6;
        }
        list.Sort();
        return new Result { Name = name, Mpix = list[reps / 2], MpixMin = list[0], MpixMax = list[^1], Mprims = mprims / reps };
    }

    /// <summary>Runs every kernel <paramref name="reps"/> times on a fixed batch.</summary>
    public static List<Result> Run(int reps, Action<string> log)
    {
        ArgumentNullException.ThrowIfNull(log);
        var results = new List<Result>();
        var tex16 = new ushort[64 * 64];
        var tex32 = new uint[64 * 64];
        var rng = new Random(5);
        for (int i = 0; i < tex16.Length; i++) { tex16[i] = (ushort)(rng.Next(1, 0x10000) | 1); tex32[i] = (uint)rng.Next() | 0xFF000000; }

        var fb16 = new ushort[320 * 240];
        var z16 = new ushort[320 * 240];
        var rdpTris = TriData.Make(3000, 60, 320, 240, 1, 32);
        results.Add(Time("N64 RDP-style tri 320x240, 3000 x ~60 px", reps, 3000, () =>
        {
            Array.Fill(z16, (ushort)0xFFFF);
            return Rdp(rdpTris, fb16, z16, 320, 240, tex16);
        }));
        log(results[^1].Line());

        var fb32 = new uint[640 * 448];
        var z32 = new uint[640 * 448];
        var gsTris = TriData.Make(10000, 100, 640, 448, 2, 64);
        results.Add(Time("PS2 GS-style tri 640x448, 10000 x ~100 px", reps, 10000, () =>
        {
            Array.Fill(z32, 0xFFFFFFFFu);
            return Gs(gsTris, fb32, z32, 640, 448, tex32);
        }));
        log(results[^1].Line());
        results.Add(Time("PS2 GS-style alpha sprites 640x448, 2000 x 32x32", reps, 2000, () => GsSprites(2000, 32, fb32, 640, 448, tex32, 3)));
        log(results[^1].Line());

        var fbV = new ushort[352 * 240];
        results.Add(Time("Saturn VDP1-style distorted quads 352x240, 1500 x ~32x32", reps, 1500, () => Vdp1(1500, 32, fbV, 352, 240, tex16, 32, 32, 4)));
        log(results[^1].Line());
        results.Add(Time("3DO CEL-style quads 320x240, 1500 x 32x32 src", reps, 1500, () => Cel(1500, 32, 1.2, fb16, 320, 240, tex16, 5)));
        log(results[^1].Line());
        return results;
    }
}
