using System.Runtime.CompilerServices;

namespace Ps1Core;

/// <summary>
/// The enhanced VRAM's rasteriser (Gpu.Enhance.cs): the console's primitives again at <see cref="Scale"/> times its resolution,
/// into pixels of 8 bits a colour channel. Console pixel (x, y) is the block of N x N enhanced pixels from (xN, yN): an enhanced
/// pixel is covered when its top-left point, (x / N, y / N) in console pixels, is inside the primitive (with the console's
/// top-left rule on edges), so at 1x and on whole-number vertices it covers exactly the console's pixels and at N x the same
/// shapes with N times finer edges. Colours and texture coordinates are taken at the point (x + 1/2) / N - 1/2, where an N x N
/// block shows the console's own texel for a pixel; at 1x on whole-number vertices the attribute planes are the console's 16.16
/// ones, so the result is the console's pixel for pixel.
/// <para>Textures: 4- and 8-bit texels and their CLUT colours come from the real VRAM (exact, as uploaded); 15-bit texels from
/// the enhanced VRAM at the texel's own sub-block, so a texture the game drew itself (render to texture) keeps the finer detail.
/// Texture filtering blends the four nearest texels (a 15-bit one's colour from its sub-texel under the point), skips the
/// transparent ones and leaves a pixel out when more than half of its weight is transparent.</para>
/// <para>Colour: in the console's 15-bit look every result is cut to 5 bits a channel (dithered by console pixel as the game
/// asks) and stored widened back to 8 bits, so the picture is the console's colours; with true colour there is no dither and
/// shading, modulation and semi-transparency keep 8 bits.</para>
/// </summary>
public sealed partial class Gpu
{
    /// <summary>The mask bit of an enhanced VRAM pixel (bit 15 of the console's).</summary>
    const uint MaskBit = 0x1000000;
    /// <summary>The bits that make a 15-bit word non-zero (5 colour bits a channel and the mask): a texel without them is the
    /// console's transparent 0000h.</summary>
    const uint Opaque = 0x1F8F8F8;

    /// <summary>A 15-bit word as an enhanced VRAM pixel: each channel widened to 8 bits (c &lt;&lt; 3 | c &gt;&gt; 2), the mask to bit 24.</summary>
    static readonly uint[] Expand15 = MakeExpand();

    /// <summary>The larger picture (<see cref="FrameWidth"/> x <see cref="FrameHeight"/> times the scale), or null at 1x.</summary>
    [NonState] uint[] _hdFrame = [];
    // the line being drawn into the enhanced VRAM: its last point in console pixels
    [NonState] double _hlX, _hlY;

    /// <summary>The picture at the internal resolution (rows of <see cref="FrameWidth"/> x <see cref="Scale"/>), or null at 1x
    /// or with the enhancements off.</summary>
    public uint[]? HdFrame => _hd != null && _n > 1 && _hdFrame.Length > 0 ? _hdFrame : null;

    static uint[] MakeExpand()
    {
        var t = new uint[65536];
        for (int w = 0; w < t.Length; w++)
        {
            uint r = (uint)(w & 0x1F), g = (uint)((w >> 5) & 0x1F), b = (uint)((w >> 10) & 0x1F);
            t[w] = (r << 3 | r >> 2) << 16 | (g << 3 | g >> 2) << 8 | (b << 3 | b >> 2) | ((w & 0x8000) != 0 ? MaskBit : 0);
        }
        return t;
    }

    /// <summary>An enhanced pixel back to the console's 15-bit word.</summary>
    static ushort To15(uint p) => (ushort)(((p >> 19) & 0x1F) | ((p >> 11) & 0x1F) << 5 | ((p >> 3) & 0x1F) << 10 | ((p & MaskBit) != 0 ? 0x8000u : 0));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Ex5(int c5) => c5 << 3 | c5 >> 2;

    /// <summary>The enhanced VRAM as the real one made larger (each pixel an N x N block): power on, a state from elsewhere.</summary>
    void HdFromReal()
    {
        var hd = _hd!;
        int n = _n;
        for (int y = 0; y < VramHeight; y++)
            for (int k = 0; k < n; k++)
            {
                int o = (y * n + k) * _hdW;
                for (int x = 0; x < VramWidth; x++)
                {
                    uint p = Expand15[Vram[y * VramWidth + x]];
                    for (int j = 0; j < n; j++) hd[o + x * n + j] = p;
                }
            }
    }

    // ------------------------------------------------------------------ pixels and texels

    /// <summary>One enhanced pixel at index <paramref name="i"/> (enhanced coordinates <paramref name="sx"/>, <paramref name="sy"/>):
    /// modulation, dither, semi-transparency and the mask as <see cref="Shade"/>, in 8 bits with true colour. <paramref name="t"/>
    /// is the texel when textured.</summary>
    void HdPut(int i, int sx, int sy, int r, int g, int b, uint t)
    {
        var hd = _hd!;
        uint old = hd[i];
        if (CheckMask && (old & MaskBit) != 0) return;
        bool semi = _semi, mask = false;
        int r8, g8, b8;
        if (_textured)
        {
            mask = (t & MaskBit) != 0;
            semi &= mask;
            int tr = (int)(t >> 16) & 0xFF, tg = (int)(t >> 8) & 0xFF, tb = (int)t & 0xFF;
            if (_raw)
            {
                if (_trueColour) { r8 = tr; g8 = tg; b8 = tb; }
                else { r8 = Ex5(tr >> 3); g8 = Ex5(tg >> 3); b8 = Ex5(tb >> 3); }
            }
            else if (_trueColour)
            {
                r8 = Math.Min(255, tr * r >> 7); g8 = Math.Min(255, tg * g >> 7); b8 = Math.Min(255, tb * b >> 7);
            }
            else
            {
                int rr = (tr >> 3) * r >> 4, gg = (tg >> 3) * g >> 4, bb = (tb >> 3) * b >> 4;
                if (_dither) { int d = HdDither(sx, sy); rr += d; gg += d; bb += d; }
                r8 = Ex5(Sat5(rr)); g8 = Ex5(Sat5(gg)); b8 = Ex5(Sat5(bb));
            }
        }
        else if (_trueColour) { r8 = r; g8 = g; b8 = b; }
        else
        {
            if (_dither) { int d = HdDither(sx, sy); r += d; g += d; b += d; }
            r8 = Ex5(Sat5(r)); g8 = Ex5(Sat5(g)); b8 = Ex5(Sat5(b));
        }
        if (semi)
        {
            int br = (int)(old >> 16) & 0xFF, bg = (int)(old >> 8) & 0xFF, bb = (int)old & 0xFF;
            if (_trueColour)
            {
                switch (_semiMode)
                {
                    case 0: r8 = (br + r8) >> 1; g8 = (bg + g8) >> 1; b8 = (bb + b8) >> 1; break;
                    case 1: r8 = Math.Min(255, br + r8); g8 = Math.Min(255, bg + g8); b8 = Math.Min(255, bb + b8); break;
                    case 2: r8 = Math.Max(0, br - r8); g8 = Math.Max(0, bg - g8); b8 = Math.Max(0, bb - b8); break;
                    default: r8 = Math.Min(255, br + (r8 >> 2)); g8 = Math.Min(255, bg + (g8 >> 2)); b8 = Math.Min(255, bb + (b8 >> 2)); break;
                }
            }
            else
            {
                int r5 = r8 >> 3, g5 = g8 >> 3, b5 = b8 >> 3;
                br >>= 3; bg >>= 3; bb >>= 3;
                switch (_semiMode)
                {
                    case 0: r5 = (br + r5) >> 1; g5 = (bg + g5) >> 1; b5 = (bb + b5) >> 1; break;
                    case 1: r5 = Math.Min(31, br + r5); g5 = Math.Min(31, bg + g5); b5 = Math.Min(31, bb + b5); break;
                    case 2: r5 = Math.Max(0, br - r5); g5 = Math.Max(0, bg - g5); b5 = Math.Max(0, bb - b5); break;
                    default: r5 = Math.Min(31, br + (r5 >> 2)); g5 = Math.Min(31, bg + (g5 >> 2)); b5 = Math.Min(31, bb + (b5 >> 2)); break;
                }
                r8 = Ex5(r5); g8 = Ex5(g5); b8 = Ex5(b5);
            }
        }
        hd[i] = (uint)(r8 << 16 | g8 << 8 | b8) | (mask || SetMask ? MaskBit : 0);
    }

    /// <summary>The console's dither offset for the console pixel that enhanced pixel (<paramref name="sx"/>, <paramref name="sy"/>)
    /// belongs to (the 15-bit look keeps the console's 4 x 4 pattern at its size).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    int HdDither(int sx, int sy) => DitherTable[(sy / _n & 3) * 4 + (sx / _n & 3)];

    /// <summary>The enhanced VRAM index of 15-bit texel (<paramref name="u"/>, <paramref name="v"/>) of the current texture page
    /// (the texture window applied) at sub-texel (<paramref name="su"/>, <paramref name="sv"/>).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    int HdTexIndex(int u, int su, int v, int sv)
    {
        u = ((u & 0xFF) & _winAndU) | _winOrU;
        v = ((v & 0xFF) & _winAndV) | _winOrV;
        return ((((_tpY + v) & 511) * _n) + sv) * _hdW + (((_tpX + u) & 1023) * _n) + su;
    }

    /// <summary>The nearest texel at texture coordinates (<paramref name="tu"/>, <paramref name="tv"/>) (texel i covers
    /// i - 1/2 to i + 1/2): false when it is transparent.</summary>
    bool HdTexel(double tu, double tv, out uint t)
    {
        double fu = Math.Floor(tu + 0.5), fv = Math.Floor(tv + 0.5);
        int u = (int)fu, v = (int)fv;
        if (_tpDepth < 2)
        {
            ushort w = Texel(u, v);
            t = Expand15[w];
            return w != 0;
        }
        int n = _n;
        int su = Math.Clamp((int)((tu + 0.5 - fu) * n), 0, n - 1), sv = Math.Clamp((int)((tv + 0.5 - fv) * n), 0, n - 1);
        t = _hd![HdTexIndex(u, su, v, sv)];
        return (t & Opaque) != 0;
    }

    /// <summary>The texture filtered at (<paramref name="tu"/>, <paramref name="tv"/>): the four nearest texels blended by
    /// distance, transparent ones left out; false when more than half the weight is transparent. A 15-bit texel's colour is its
    /// sub-texel where the point falls in its own texel (a texture the game drew keeps its detail). The mask (semi-transparency)
    /// bit is the heaviest opaque texel's.</summary>
    bool HdTexelSmooth(double tu, double tv, out uint t)
    {
        Span<uint> px = stackalloc uint[4];
        Span<bool> opaque = stackalloc bool[4];
        double bu = Math.Floor(tu), bv = Math.Floor(tv);
        int u0 = (int)bu, v0 = (int)bv;
        int ix = (int)((tu - bu) * 256), iy = (int)((tv - bv) * 256);
        if (_tpDepth < 2)
            for (int k = 0; k < 4; k++)
            {
                ushort w = Texel(u0 + (k & 1), v0 + (k >> 1));
                px[k] = Expand15[w];
                opaque[k] = w != 0;
            }
        else
        {
            int n = _n;
            double nu = Math.Floor(tu + 0.5), nv = Math.Floor(tv + 0.5);
            int su = Math.Clamp((int)((tu + 0.5 - nu) * n), 0, n - 1), sv = Math.Clamp((int)((tv + 0.5 - nv) * n), 0, n - 1);
            for (int k = 0; k < 4; k++)
            {
                uint p = _hd![HdTexIndex(u0 + (k & 1), su, v0 + (k >> 1), sv)];
                px[k] = p;
                opaque[k] = (p & Opaque) != 0;
            }
        }
        int wsum = 0, r = 0, g = 0, b = 0, best = -1, bestW = -1;
        for (int k = 0; k < 4; k++)
        {
            int w = ((k & 1) != 0 ? ix : 256 - ix) * ((k >> 1) != 0 ? iy : 256 - iy);
            if (!opaque[k]) continue;
            uint p = px[k];
            wsum += w;
            r += w * (int)((p >> 16) & 0xFF); g += w * (int)((p >> 8) & 0xFF); b += w * (int)(p & 0xFF);
            if (w > bestW) { bestW = w; best = k; }
        }
        if (wsum * 2 < 65536 || best < 0) { t = 0; return false; }
        int half = wsum >> 1;
        t = (uint)((r + half) / wsum << 16 | (g + half) / wsum << 8 | (b + half) / wsum) | (px[best] & MaskBit);
        return true;
    }

    // ------------------------------------------------------------------ triangles

    /// <summary>A triangle from vertices in console pixels (fractional or whole) at the internal resolution, with the console's
    /// fill rule; <paramref name="smooth"/>: texture filtering. Attributes come from the plane through the three vertices (as
    /// value / depth and 1 / depth with perspective correction and a depth on all three). Returns the enhanced pixels covered;
    /// <paramref name="countOnly"/> counts them without drawing.</summary>
    int HdTriangle(PreciseVertex a, PreciseVertex b, PreciseVertex c, bool gouraud, bool smooth, bool countOnly)
    {
        double minX = Math.Min(a.X, Math.Min(b.X, c.X)), maxX = Math.Max(a.X, Math.Max(b.X, c.X));
        double minY = Math.Min(a.Y, Math.Min(b.Y, c.Y)), maxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        if (maxX - minX > 1023 || maxY - minY > 511) return 0;
        int n = _n;
        double area0 = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (area0 == 0) return 0;
        if (area0 < 0) (b, c) = (c, b);
        double ax = a.X * n, ay = a.Y * n, bx = b.X * n, by = b.Y * n, cx = c.X * n, cy = c.Y * n;
        double area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        int x0 = Math.Max((int)Math.Ceiling(minX * n), DrawX1 * n), x1 = Math.Min((int)Math.Floor(maxX * n), DrawX2 * n + n - 1);
        int y0 = Math.Max((int)Math.Ceiling(minY * n), DrawY1 * n), y1 = Math.Min((int)Math.Floor(maxY * n), DrawY2 * n + n - 1);
        if (x0 > x1 || y0 > y1) return 0;

        // edge functions as in Triangle, unbiased; the top-left rule decides the points exactly on an edge
        double abX = bx - ax, abY = by - ay, bcX = cx - bx, bcY = cy - by, caX = ax - cx, caY = ay - cy;
        bool abTl = (abY == 0 && abX > 0) || abY < 0, bcTl = (bcY == 0 && bcX > 0) || bcY < 0, caTl = (caY == 0 && caX > 0) || caY < 0;
        int covered = 0;
        if (countOnly)
        {
            for (int y = y0; y <= y1; y++)
            {
                double eab = abX * (y - ay) - abY * (x0 - ax), ebc = bcX * (y - by) - bcY * (x0 - bx), eca = caX * (y - cy) - caY * (x0 - cx);
                for (int x = x0; x <= x1; x++, eab -= abY, ebc -= bcY, eca -= caY)
                    if (Inside(eab, ebc, eca, abTl, bcTl, caTl)) covered++;
            }
            return covered;
        }

        bool persp = _perspective && a.W > 0 && b.W > 0 && c.W > 0;
        // 1x on whole-number vertices: the console's 16.16 attribute planes, so the pixels are the console's
        bool exact = n == 1 && !persp && Whole(a) && Whole(b) && Whole(c);
        double qa = persp ? 1 / a.W : 1, qb = persp ? 1 / b.W : 1, qc = persp ? 1 / c.W : 1;
        // the attributes' sample point: (x + 1/2) / N - 1/2 console pixels, x + (1 - N) / 2 enhanced ones
        double d = 0.5 * (1 - n);
        bool tex = _textured;
        Grad(qa, qb, qc, out double qdx, out double qdy);
        Grad(a.R * qa, b.R * qb, c.R * qc, out double rdx, out double rdy);
        Grad(a.G * qa, b.G * qb, c.G * qc, out double gdx, out double gdy);
        Grad(a.B * qa, b.B * qb, c.B * qc, out double bdx, out double bdy);
        double udx = 0, udy = 0, vdx = 0, vdy = 0;
        if (tex)
        {
            Grad(a.U * qa, b.U * qb, c.U * qc, out udx, out udy);
            Grad(a.V * qa, b.V * qb, c.V * qc, out vdx, out vdy);
        }
        for (int y = y0; y <= y1; y++)
        {
            double eab = abX * (y - ay) - abY * (x0 - ax), ebc = bcX * (y - by) - bcY * (x0 - bx), eca = caX * (y - cy) - caY * (x0 - cx);
            double rx = x0 + d - ax, ry = y + d - ay;
            double qv = qa + qdx * rx + qdy * ry;
            double rv = a.R * qa + rdx * rx + rdy * ry, gv = a.G * qa + gdx * rx + gdy * ry, bv = a.B * qa + bdx * rx + bdy * ry;
            double uv = a.U * qa + udx * rx + udy * ry, vv = a.V * qa + vdx * rx + vdy * ry;
            int row = y * _hdW;
            for (int x = x0; x <= x1; x++, eab -= abY, ebc -= bcY, eca -= caY, qv += qdx, rv += rdx, gv += gdx, bv += bdx, uv += udx, vv += vdx)
            {
                if (!Inside(eab, ebc, eca, abTl, bcTl, caTl)) continue;
                covered++;
                double inv = persp ? 1 / qv : 1;
                int r, g, bl;
                if (gouraud) { r = Round8(rv * inv); g = Round8(gv * inv); bl = Round8(bv * inv); }
                else { r = a.R; g = a.G; bl = a.B; }
                uint t = 0;
                if (tex)
                {
                    double tu = uv * inv, tv = vv * inv;
                    bool shown = smooth
                        ? HdTexelSmooth(Math.Clamp(tu, 0, 255), Math.Clamp(tv, 0, 255), out t)
                        : HdTexel(Math.Clamp(tu, -0.5, 255.49), Math.Clamp(tv, -0.5, 255.49), out t);
                    if (!shown) continue;
                }
                HdPut(row + x, x, y, r, g, bl, t);
            }
        }
        return covered;

        // the plane through (a, b, c) of an attribute: its steps per enhanced pixel across and down
        void Grad(double fa, double fb, double fc, out double gx, out double gy)
        {
            if (exact)
            {
                // Plane in Gpu.Raster.cs: the console's truncated 16.16 steps
                long db = (long)fb - (long)fa, dc = (long)fc - (long)fa;
                long ibx = (long)(bx - ax), iby = (long)(by - ay), icx = (long)(cx - ax), icy = (long)(cy - ay), iarea = (long)area;
                gx = ((db * icy - dc * iby) << 16) / iarea / 65536.0;
                gy = ((dc * ibx - db * icx) << 16) / iarea / 65536.0;
                return;
            }
            gx = ((fb - fa) * (cy - ay) - (fc - fa) * (by - ay)) / area;
            gy = ((fc - fa) * (bx - ax) - (fb - fa) * (cx - ax)) / area;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static bool Inside(double eab, double ebc, double eca, bool abTl, bool bcTl, bool caTl) =>
        eab >= 0 && ebc >= 0 && eca >= 0 && (eab != 0 || abTl) && (ebc != 0 || bcTl) && (eca != 0 || caTl);

    static bool Whole(PreciseVertex v) => v.X == Math.Floor(v.X) && v.Y == Math.Floor(v.Y);

    // ------------------------------------------------------------------ rectangles, fills, copies, uploads

    /// <summary>The rectangle just drawn into the real VRAM (its texture state is still set) into the enhanced one: each
    /// console pixel an N x N block of its texel's sub-texels (filtered without "keep 2D sharp").</summary>
    void HdRectangle(uint c)
    {
        int w = 1;
        uint pos = Fifo[w++];
        int x = Sx(pos) + OffsetX, y = Sy(pos) + OffsetY;
        int u0 = 0, v0 = 0;
        if (_textured)
        {
            uint uv = Fifo[w++];
            u0 = (int)(uv & 0xFF); v0 = (int)((uv >> 8) & 0xFF);
        }
        int width, height;
        switch ((c >> 3) & 3)
        {
            case 1: width = height = 1; break;
            case 2: width = height = 8; break;
            case 3: width = height = 16; break;
            default:
                {
                    uint s = Fifo[w];
                    width = (int)(s & 0x3FF); height = (int)((s >> 16) & 0x1FF);
                    break;
                }
        }
        int r = (int)(Fifo[0] & 0xFF), g = (int)((Fifo[0] >> 8) & 0xFF), b = (int)((Fifo[0] >> 16) & 0xFF);
        int su = (TexPage & 0x1000) != 0 ? -1 : 1, sv = (TexPage & 0x2000) != 0 ? -1 : 1;
        int n = _n;
        int xs = Math.Max(x * n, DrawX1 * n), xe = Math.Min((x + width) * n - 1, DrawX2 * n + n - 1);
        int ys = Math.Max(y * n, DrawY1 * n), ye = Math.Min((y + height) * n - 1, DrawY2 * n + n - 1);
        bool smooth = _textured && _filter && !_sharp2D;
        for (int py = ys; py <= ye; py++)
        {
            double tv = v0 + sv * ((py + 0.5) / n - y - 0.5);
            int row = py * _hdW;
            for (int px = xs; px <= xe; px++)
            {
                uint t = 0;
                if (_textured)
                {
                    double tu = u0 + su * ((px + 0.5) / n - x - 0.5);
                    if (!(smooth ? HdTexelSmooth(tu, tv, out t) : HdTexel(tu, tv, out t))) continue;
                }
                HdPut(row + px, px, py, r, g, b, t);
            }
        }
    }

    /// <summary>The fill just done (GP0 02h) in the enhanced VRAM: with true colour in the command's 24-bit colour.</summary>
    void HdFill()
    {
        uint col = Fifo[0];
        uint p = _trueColour ? (col & 0xFF) << 16 | (col & 0xFF00) | ((col >> 16) & 0xFF)
            : Expand15[((col >> 3) & 0x1F) | ((col >> 11) & 0x1F) << 5 | ((col >> 19) & 0x1F) << 10];
        int x0 = (int)(Fifo[1] & 0x3F0), y0 = (int)((Fifo[1] >> 16) & 0x1FF);
        int w = (int)(((Fifo[2] & 0x3FF) + 0xF) & ~0xFu), h = (int)((Fifo[2] >> 16) & 0x1FF);
        var hd = _hd!;
        int n = _n;
        for (int y = 0; y < h; y++)
        {
            int row = (y0 + y) & 511;
            for (int k = 0; k < n; k++)
            {
                var line = hd.AsSpan((row * n + k) * _hdW, _hdW);
                int end = x0 + w;
                if (end <= VramWidth) line.Slice(x0 * n, w * n).Fill(p);
                else
                {
                    line[(x0 * n)..].Fill(p);
                    line[..((end - VramWidth) * n)].Fill(p);
                }
            }
        }
    }

    /// <summary>The VRAM-to-VRAM copy just done, block by block in the console's order (an overlapping copy smears alike).</summary>
    void HdCopy()
    {
        int sx = (int)(Fifo[1] & 0x3FF), sy = (int)((Fifo[1] >> 16) & 0x1FF);
        int dx = (int)(Fifo[2] & 0x3FF), dy = (int)((Fifo[2] >> 16) & 0x1FF);
        int w = (int)(((Fifo[3] & 0xFFFF) - 1) & 0x3FF) + 1, h = (int)(((Fifo[3] >> 16) - 1) & 0x1FF) + 1;
        var hd = _hd!;
        int n = _n;
        uint set = SetMask ? MaskBit : 0;
        for (int y = 0; y < h; y++)
        {
            int srow = ((sy + y) & 511) * n, drow = ((dy + y) & 511) * n;
            for (int x = 0; x < w; x++)
            {
                int scol = ((sx + x) & 1023) * n, dcol = ((dx + x) & 1023) * n;
                for (int k = 0; k < n; k++)
                {
                    int s = (srow + k) * _hdW + scol, dd = (drow + k) * _hdW + dcol;
                    for (int j = 0; j < n; j++)
                    {
                        uint p = hd[s + j];
                        if (CheckMask && (hd[dd + j] & MaskBit) != 0) continue;
                        hd[dd + j] = p | set;
                    }
                }
            }
        }
    }

    /// <summary>A pixel the CPU sent (GP0 A0h) at console (<paramref name="x"/>, <paramref name="y"/>): its N x N block.</summary>
    void HdUpload(int x, int y, ushort p)
    {
        var hd = _hd!;
        int n = _n;
        uint v = Expand15[p | (SetMask ? 0x8000 : 0)];
        for (int k = 0; k < n; k++)
        {
            int o = (y * n + k) * _hdW + x * n;
            for (int j = 0; j < n; j++)
                if (!CheckMask || (hd[o + j] & MaskBit) == 0) hd[o + j] = v;
        }
    }

    // ------------------------------------------------------------------ lines

    /// <summary>A line's first point: the precise vertex of <paramref name="tag"/> when it still holds <paramref name="word"/>,
    /// else the word's integer point.</summary>
    void HdLineStart(int tag, uint word) => (_hlX, _hlY) = LinePoint(tag, word);

    /// <summary>The line from the last point to <paramref name="word"/>'s point (precise when its tag matches), colours
    /// <paramref name="c0"/> to <paramref name="c1"/>; its end becomes the last point.</summary>
    void HdLineTo(int tag, uint word, uint c0, uint c1)
    {
        var (x1, y1) = LinePoint(tag, word);
        HdLine(_hlX, _hlY, c0, x1, y1, c1);
        _hlX = x1; _hlY = y1;
    }

    (double X, double Y) LinePoint(int tag, uint word) =>
        _pg != null && _pg.Matches(tag, word) ? PrecisePoint(_pg, tag) : (Sx(word) + OffsetX, Sy(word) + OffsetY);

    /// <summary>A line in the enhanced VRAM. At 1x on whole-number ends, the console's (<see cref="DrawLine"/>); else a line one
    /// console pixel thick (N enhanced pixels) through the centres of its end pixels, from the first end pixel's near edge to
    /// the last one's far edge along its longer axis, colours blended along it.</summary>
    void HdLine(double x0, double y0, uint c0, double x1, double y1, uint c1)
    {
        double dx = x1 - x0, dy = y1 - y0;
        if (Math.Abs(dx) > 1023 || Math.Abs(dy) > 511) return;
        int r0 = (int)(c0 & 0xFF), g0 = (int)((c0 >> 8) & 0xFF), b0 = (int)((c0 >> 16) & 0xFF);
        int r1 = (int)(c1 & 0xFF), g1 = (int)((c1 >> 8) & 0xFF), b1 = (int)((c1 >> 16) & 0xFF);
        int n = _n;
        if (n == 1 && x0 == Math.Floor(x0) && y0 == Math.Floor(y0) && x1 == Math.Floor(x1) && y1 == Math.Floor(y1))
        {
            int ix0 = (int)x0, iy0 = (int)y0, idx = (int)dx, idy = (int)dy;
            int steps = Math.Max(Math.Abs(idx), Math.Abs(idy));
            long fx = ((long)ix0 << 16) + 0x8000, fy = ((long)iy0 << 16) + 0x8000;
            long sx = steps == 0 ? 0 : ((long)idx << 16) / steps, sy = steps == 0 ? 0 : ((long)idy << 16) / steps;
            for (int i = 0; i <= steps; i++)
            {
                int x = (int)(fx >> 16), y = (int)(fy >> 16);
                if (x >= DrawX1 && x <= DrawX2 && y >= DrawY1 && y <= DrawY2)
                {
                    int r = steps == 0 ? r0 : r0 + (r1 - r0) * i / steps;
                    int g = steps == 0 ? g0 : g0 + (g1 - g0) * i / steps;
                    int b = steps == 0 ? b0 : b0 + (b1 - b0) * i / steps;
                    HdPut(y * _hdW + x, x, y, r, g, b, 0);
                }
                fx += sx; fy += sy;
            }
            return;
        }
        bool xMajor = Math.Abs(dx) >= Math.Abs(dy);
        // in enhanced pixels: the centres of the end pixels, along the major axis (m) and across it (k)
        double m0 = ((xMajor ? x0 : y0) + 0.5) * n, k0 = ((xMajor ? y0 : x0) + 0.5) * n;
        double m1 = ((xMajor ? x1 : y1) + 0.5) * n, k1 = ((xMajor ? y1 : x1) + 0.5) * n;
        if (m1 < m0) { (m0, m1) = (m1, m0); (k0, k1) = (k1, k0); (r0, r1) = (r1, r0); (g0, g1) = (g1, g0); (b0, b1) = (b1, b0); }
        int start = (int)Math.Floor(m0 - n / 2.0 + 0.5), end = (int)Math.Floor(m1 + n / 2.0 - 0.5);
        int cx0 = DrawX1 * n, cx1 = DrawX2 * n + n - 1, cy0 = DrawY1 * n, cy1 = DrawY2 * n + n - 1;
        double len = m1 - m0;
        for (int m = start; m <= end; m++)
        {
            double t = len == 0 ? 0 : Math.Clamp((m + 0.5 - m0) / len, 0, 1);
            int across = (int)Math.Floor(k0 + t * (k1 - k0) - n / 2.0 + 0.5);
            int r = r0 + (int)((r1 - r0) * t), g = g0 + (int)((g1 - g0) * t), b = b0 + (int)((b1 - b0) * t);
            for (int k = across; k < across + n; k++)
            {
                int x = xMajor ? m : k, y = xMajor ? k : m;
                if (x < cx0 || x > cx1 || y < cy0 || y > cy1) continue;
                HdPut(y * _hdW + x, x, y, r, g, b, 0);
            }
        }
    }

    // ------------------------------------------------------------------ the picture

    /// <summary>The display area of the enhanced VRAM (15-bit display): the larger picture at the internal resolution and the
    /// console-sized one (<see cref="FrameBuffer"/>, each pixel the centre of its block) beside it. <paramref name="w"/>: dots a
    /// line (640 is shown as 320, each pixel the mean of two); <paramref name="step"/>: VRAM lines a picture line.</summary>
    void HdPicture(int w, int h, int step, int outW)
    {
        var hd = _hd!;
        int n = _n, hw = outW * n, hh = h * n;
        var fb = FrameBuffer;
        uint[] dst = fb;
        if (n > 1)
        {
            if (_hdFrame.Length != hw * hh) _hdFrame = new uint[hw * hh];
            dst = _hdFrame;
        }
        int dxs = DisplayX * n;
        for (int oy = 0; oy < hh; oy++)
        {
            int vy = ((DisplayY + oy / n * step) & 511) * n + oy % n;
            int row = vy * _hdW, o = oy * hw;
            if (w > 512)
                for (int ox = 0; ox < hw; ox++)
                {
                    int ca = dxs + 2 * ox, cb = ca + 1;
                    if (ca >= _hdW) ca -= _hdW;
                    if (cb >= _hdW) cb -= _hdW;
                    uint a = hd[row + ca], b = hd[row + cb];
                    dst[o + ox] = 0xFF000000 | (((a & 0xFEFEFE) >> 1) + ((b & 0xFEFEFE) >> 1));
                }
            else
                for (int ox = 0; ox < hw; ox++)
                {
                    int col = dxs + ox;
                    if (col >= _hdW) col -= _hdW;
                    dst[o + ox] = 0xFF000000 | (hd[row + col] & 0xFFFFFF);
                }
        }
        if (n == 1) return;
        int mid = n / 2;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < outW; x++) fb[y * outW + x] = _hdFrame[(y * n + mid) * hw + x * n + mid];
    }

    /// <summary>The display is off: the larger picture is black too.</summary>
    void HdBlank(int outW, int h)
    {
        if (_n == 1) return;
        int size = outW * _n * h * _n;
        if (_hdFrame.Length != size) _hdFrame = new uint[size];
        Array.Fill(_hdFrame, 0xFF000000u);
    }

    /// <summary>A 24-bit picture (a movie, made from the real VRAM's bytes): the larger picture is it made larger.</summary>
    void HdFromFrame(int outW, int h)
    {
        int n = _n;
        if (n == 1) return;
        int hw = outW * n;
        if (_hdFrame.Length != hw * h * n) _hdFrame = new uint[hw * h * n];
        for (int y = 0; y < h * n; y++)
        {
            int s = y / n * outW, o = y * hw;
            for (int x = 0; x < hw; x++) _hdFrame[o + x] = FrameBuffer[s + x / n];
        }
    }
}
