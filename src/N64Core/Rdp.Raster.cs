using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The RDP's rasteriser and pixel pipeline: triangles from their edge coefficients (the major edge from YH, the minor edges
/// from YH to YM and YM to YL, four sub-scanlines a line, eight coverage samples a pixel), shade / texture / Z attributes
/// stepped from (XH, floor(YH)) by their edge and X derivatives, the perspective divide, texture and fill rectangles, the
/// fill and copy modes, the colour combiner ((A - B) x C + D, one or two cycles), alpha compare, the Z buffer (18-bit depth
/// stored in 14 bits plus the hidden bits), the blender ((P x A + M x B), with coverage), dithering, and 16 / 32-bit
/// framebuffers.
/// <para>Sources: n64brew "RDP", "RDP commands", "Color Combiner", "Blender", "Z buffer", and the public RDP programming
/// notes; where they leave a detail open the choice is marked unverified (docs/cleanroom/N64.md).</para>
/// </summary>
public sealed partial class Rdp
{
    /// <summary>Pixels the pipeline has run (the speed report).</summary>
    [NonState] public long PixelCount;

    int CycleType => (int)(OtherModes >> 52) & 3;

    // ------------------------------------------------------------------ the pixel's inputs

    // the attributes of the pixel being drawn (the pipeline's working set, not state between commands)
    [NonState] int _r, _g, _b, _a, _cvg, _lodFrac;
    [NonState] long _z;
    [NonState] uint _tex0, _tex1;

    // ------------------------------------------------------------------ triangles

    static int Sx(long v, int bits) => (int)((v << (64 - bits)) >> (64 - bits));

    static int Attr(ulong intWord, ulong fracWord, int lane)
    {
        int sh = 48 - 16 * lane;
        return (int)((uint)((intWord >> sh) & 0xFFFF) << 16 | (uint)((fracWord >> sh) & 0xFFFF));
    }

    void Triangle(ReadOnlySpan<ulong> c, bool shade, bool tex, bool zbuf)
    {
        ulong w0 = c[0];
        bool lft = ((w0 >> 55) & 1) != 0;
        int level = (int)(w0 >> 51) & 7, tile = (int)(w0 >> 48) & 7;
        int yl = Sx((long)(w0 >> 32), 14), ym = Sx((long)(w0 >> 16), 14), yh = Sx((long)w0, 14);
        long xl = Sx((long)(c[1] >> 32), 28), dxl = Sx((long)c[1], 30);
        long xh = Sx((long)(c[2] >> 32), 28), dxh = Sx((long)c[2], 30);
        long xm = Sx((long)(c[3] >> 32), 28), dxm = Sx((long)c[3], 30);

        Span<long> a0 = stackalloc long[8], dx = stackalloc long[8], de = stackalloc long[8];
        // lanes: 0-3 shade R G B A, 4-6 S T W, 7 Z
        int at = 4;
        if (shade)
        {
            for (int k = 0; k < 4; k++)
            {
                a0[k] = Attr(c[at], c[at + 2], k);
                dx[k] = Attr(c[at + 1], c[at + 3], k);
                de[k] = Attr(c[at + 4], c[at + 6], k);
            }
            at += 8;
        }
        if (tex)
        {
            for (int k = 0; k < 3; k++)
            {
                a0[4 + k] = Attr(c[at], c[at + 2], k);
                dx[4 + k] = Attr(c[at + 1], c[at + 3], k);
                de[4 + k] = Attr(c[at + 4], c[at + 6], k);
            }
            at += 8;
        }
        if (zbuf)
        {
            a0[7] = (int)(c[at] >> 32);
            dx[7] = (int)c[at];
            de[7] = (int)(c[at + 1] >> 32);
        }
        int cycle = CycleType;
        int y0 = yh >> 2;
        int yTop = Math.Max(yh, ScissorYh), yBottom = Math.Min(yl, ScissorYl);
        int clipL = ScissorXh >> 2, clipR = ScissorXl >> 2;
        int first = yTop >> 2, last = (yBottom - 1) >> 2;
        if (last - first > 1024) last = first + 1024;
        Span<long> left = stackalloc long[4], right = stackalloc long[4];
        bool persp = ((OtherModes >> 51) & 1) != 0;
        for (int y = first; y <= last; y++)
        {
            if (ScissorField && (y & 1) != (ScissorOdd ? 1 : 0)) continue;
            long minX = long.MaxValue, maxX = long.MinValue;
            for (int s = 0; s < 4; s++)
            {
                int ys = y * 4 + s;
                if (ys < yh || ys >= yl || ys < ScissorYh || ys >= ScissorYl) { left[s] = 1; right[s] = 0; continue; }
                long major = xh + dxh * (ys - (yh & ~3)) / 4;
                long minor = ys < ym ? xm + dxm * (ys - (yh & ~3)) / 4 : xl + dxl * (ys - ym) / 4;
                long l = lft ? major : minor, r = lft ? minor : major;
                left[s] = l; right[s] = r;
                if (l < r) { if (l < minX) minX = l; if (r > maxX) maxX = r; }
            }
            if (minX >= maxX) continue;
            int x0 = (int)(minX >> 16), x1 = (int)((maxX + 0xFFFF) >> 16);
            x0 = Math.Max(x0, clipL);
            x1 = Math.Min(x1, clipR);
            if (x1 - x0 > 2048) x1 = x0 + 2048;
            long majorY = xh + dxh * (y * 4 - (yh & ~3)) / 4; // the major edge at this line's top: the X origin of the attributes
            long dy = y - y0;
            for (int x = x0; x < x1; x++)
            {
                // eight samples: two per sub-scanline, a quarter and three quarters across
                int cvg = 0;
                long xa = ((long)x << 16) + 0x4000, xb = ((long)x << 16) + 0xC000;
                for (int s = 0; s < 4; s++)
                {
                    if (xa >= left[s] && xa < right[s]) cvg++;
                    if (xb >= left[s] && xb < right[s]) cvg++;
                }
                if (cvg == 0) continue;
                long ox = ((long)x << 16) - majorY;
                if (shade)
                {
                    _r = Clamp9((int)((a0[0] + de[0] * dy + ((dx[0] * ox) >> 16)) >> 16));
                    _g = Clamp9((int)((a0[1] + de[1] * dy + ((dx[1] * ox) >> 16)) >> 16));
                    _b = Clamp9((int)((a0[2] + de[2] * dy + ((dx[2] * ox) >> 16)) >> 16));
                    _a = Clamp9((int)((a0[3] + de[3] * dy + ((dx[3] * ox) >> 16)) >> 16));
                }
                else _r = _g = _b = _a = 0;
                if (zbuf) _z = a0[7] + de[7] * dy + ((dx[7] * ox) >> 16);
                if (tex)
                {
                    long ss = a0[4] + de[4] * dy + ((dx[4] * ox) >> 16);
                    long tt = a0[5] + de[5] * dy + ((dx[5] * ox) >> 16);
                    long ww = a0[6] + de[6] * dy + ((dx[6] * ox) >> 16);
                    int s105, t105;
                    if (persp) { s105 = PerspDiv(ss, ww); t105 = PerspDiv(tt, ww); }
                    else { s105 = (int)(ss >> 16); t105 = (int)(tt >> 16); }
                    int lodTile = tile;
                    _lodFrac = 0;
                    if (((OtherModes >> 48) & 1) != 0)
                    {
                        // LOD from the texel step to the next pixel and the next line
                        long s2 = ss + (dx[4]), t2 = tt + (dx[5]), w2 = ww + (dx[6]);
                        long s3 = ss + de[4], t3 = tt + de[5], w3 = ww + de[6];
                        int sx1, tx1, sy1, ty1;
                        if (persp) { sx1 = PerspDiv(s2, w2); tx1 = PerspDiv(t2, w2); sy1 = PerspDiv(s3, w3); ty1 = PerspDiv(t3, w3); }
                        else { sx1 = (int)(s2 >> 16); tx1 = (int)(t2 >> 16); sy1 = (int)(s3 >> 16); ty1 = (int)(t3 >> 16); }
                        int d = Math.Max(Math.Max(Math.Abs(sx1 - s105), Math.Abs(tx1 - t105)), Math.Max(Math.Abs(sy1 - s105), Math.Abs(ty1 - t105)));
                        lodTile = LodTile(tile, level, d);
                    }
                    _tex0 = Sample(lodTile, s105, t105);
                    _tex1 = cycle == 1 ? Sample((lodTile + 1) & 7, s105, t105) : _tex0;
                }
                _cvg = cvg;
                Pixel(x, y, zbuf);
            }
        }
    }

    /// <summary>The perspective divide: S / W in the texture's s10.5 coordinates (W near 1.0 is about 7FFFh in its top half).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int PerspDiv(long s, long w)
    {
        if (w <= 0) w = 1; // behind the eye: clamped (unverified)
        long q = (s << 15) / w;
        return (int)Math.Clamp(q, int.MinValue / 2, int.MaxValue / 2);
    }

    /// <summary>The mipmap tile for a texel step of <paramref name="d"/> (s10.5), with the LOD fraction for the combiner.</summary>
    int LodTile(int tile, int maxLevel, int d)
    {
        // d is in 1/32 texel: one texel per pixel is LOD 0
        if (d < 32)
        {
            _lodFrac = ((OtherModes >> 49) & 3) != 0 ? d * 8 : 0; // sharpen / detail magnify (simplified, unverified)
            return tile;
        }
        int lod = 0;
        int v = d;
        while (v >= 64 && lod < 7) { v >>= 1; lod++; }
        _lodFrac = Math.Min(255, ((v - 32) * 256) / 32);
        if (lod >= maxLevel) { lod = maxLevel; _lodFrac = 0xFF; }
        if (lod < PrimMinLevel) lod = Math.Min(PrimMinLevel, maxLevel);
        return (tile + lod) & 7;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Clamp9(int v)
    {
        v &= 0x1FF;
        if ((v & 0x100) != 0) return (v & 0x80) != 0 ? 0 : 255;
        return v;
    }

    /// <summary>The filtered texel at s10.5 coordinates: the tile's shift and origin, then point sampling or the RDP's
    /// three-texel bilinear filter (the lower or upper triangle of the four texels by the fractions' sum).</summary>
    uint Sample(int tile, int s, int t)
    {
        int shs = TileShiftS[tile], sht = TileShiftT[tile];
        if (shs != 0) s = shs < 11 ? s >> shs : s << (16 - shs);
        if (sht != 0) t = sht < 11 ? t >> sht : t << (16 - sht);
        s -= TileSl[tile] << 3;
        t -= TileTl[tile] << 3;
        bool bilinear = ((OtherModes >> 45) & 1) != 0 && CycleType != 2;
        int si = s >> 5, ti = t >> 5;
        if (!bilinear) return Texel(tile, si, ti);
        int sf = s & 31, tf = t & 31;
        uint t00 = Texel(tile, si, ti), t10 = Texel(tile, si + 1, ti), t01 = Texel(tile, si, ti + 1);
        if (((OtherModes >> 44) & 1) != 0) { sf = tf = 16; } // mid-texel (unverified detail)
        if (sf + tf < 32) return Tri(t00, t10, t01, sf, tf);
        uint t11 = Texel(tile, si + 1, ti + 1);
        return Tri(t11, t01, t10, 32 - sf, 32 - tf);
    }

    static uint Tri(uint c0, uint cs, uint ct, int fs, int ft)
    {
        uint r = 0;
        for (int sh = 0; sh < 32; sh += 8)
        {
            int a = (int)((c0 >> sh) & 255), b = (int)((cs >> sh) & 255), c = (int)((ct >> sh) & 255);
            int v = a + (((b - a) * fs + (c - a) * ft + 16) >> 5);
            r |= (uint)Math.Clamp(v, 0, 255) << sh;
        }
        return r;
    }

    // ------------------------------------------------------------------ rectangles

    void FillRectangle(ulong w)
    {
        int xl = (int)(w >> 44) & 0xFFF, yl = (int)(w >> 32) & 0xFFF, xh = (int)(w >> 12) & 0xFFF, yh = (int)w & 0xFFF;
        int cycle = CycleType;
        bool inclusive = cycle >= 2;
        int x0 = Math.Max(xh, ScissorXh) >> 2, y0 = Math.Max(yh, ScissorYh) >> 2;
        int x1 = inclusive ? (xl >> 2) + 1 : (xl + 3) >> 2, y1 = inclusive ? (yl >> 2) + 1 : (yl + 3) >> 2;
        x1 = Math.Min(x1, (ScissorXl + 3) >> 2);
        y1 = Math.Min(y1, (ScissorYl + 3) >> 2);
        if (x1 - x0 > 4096) x1 = x0 + 4096;
        if (y1 - y0 > 4096) y1 = y0 + 4096;
        for (int y = y0; y < y1; y++)
        {
            if (ScissorField && (y & 1) != (ScissorOdd ? 1 : 0)) continue;
            for (int x = x0; x < x1; x++)
            {
                if (cycle == 3) { FillPixel(x, y); continue; }
                _r = _g = _b = _a = 0;
                _tex0 = _tex1 = 0;
                _cvg = 8;
                _lodFrac = 0;
                Pixel(x, y, false);
            }
        }
    }

    void TextureRectangle(ulong w, ulong w1, bool flip)
    {
        int xl = (int)(w >> 44) & 0xFFF, yl = (int)(w >> 32) & 0xFFF, tile = (int)(w >> 24) & 7, xh = (int)(w >> 12) & 0xFFF, yh = (int)w & 0xFFF;
        int s0 = (short)(w1 >> 48), t0 = (short)(w1 >> 32), dsdx = (short)(w1 >> 16), dtdy = (short)w1;
        int cycle = CycleType;
        bool inclusive = cycle >= 2;
        if (cycle == 2) dsdx >>= 2; // copy mode draws four pixels a cycle: the step is per four
        int x0 = Math.Max(xh, ScissorXh) >> 2, y0 = Math.Max(yh, ScissorYh) >> 2;
        int x1 = inclusive ? (xl >> 2) + 1 : (xl + 3) >> 2, y1 = inclusive ? (yl >> 2) + 1 : (yl + 3) >> 2;
        x1 = Math.Min(x1, (ScissorXl + 3) >> 2);
        y1 = Math.Min(y1, (ScissorYl + 3) >> 2);
        if (x1 - x0 > 4096) x1 = x0 + 4096;
        if (y1 - y0 > 4096) y1 = y0 + 4096;
        int ox = xh >> 2, oy = yh >> 2;
        for (int y = y0; y < y1; y++)
        {
            if (ScissorField && (y & 1) != (ScissorOdd ? 1 : 0)) continue;
            for (int x = x0; x < x1; x++)
            {
                int dxp = x - ox, dyp = y - oy;
                int s = s0 + ((flip ? dsdx * dyp : dsdx * dxp) >> 5);
                int t = t0 + ((flip ? dtdy * dxp : dtdy * dyp) >> 5);
                if (cycle == 2)
                {
                    CopyPixel(x, y, Sample(tile, s, t));
                    continue;
                }
                _tex0 = Sample(tile, s, t);
                _tex1 = cycle == 1 ? Sample((tile + 1) & 7, s, t) : _tex0;
                _r = _g = _b = _a = 0;
                _cvg = 8;
                _lodFrac = 0;
                Pixel(x, y, false);
            }
        }
    }

    // ------------------------------------------------------------------ framebuffer

    uint PixelAddr(int x, int y, int bytes) => ColorAddr + (uint)((y * ColorWidth + x) * bytes);

    void FillPixel(int x, int y)
    {
        if (x < 0 || y < 0 || x >= ColorWidth) return;
        PixelCount++;
        switch (ColorSize)
        {
            case 1: _ram[PixelAddr(x, y, 1) & (N64.RdramMax - 1)] = (byte)(FillColor >> ((3 - (x & 3)) * 8)); break;
            case 2:
                {
                    uint a = PixelAddr(x, y, 2);
                    ushort v = (x & 1) == 0 ? (ushort)(FillColor >> 16) : (ushort)FillColor;
                    SetRamHalf(a, v);
                    Hidden[(a >> 1) & (N64.RdramMax / 2 - 1)] = (byte)((v & 1) != 0 ? 3 : 0);
                    break;
                }
            case 3: SetRamWord(PixelAddr(x, y, 4), FillColor); break;
        }
    }

    void CopyPixel(int x, int y, uint texel)
    {
        if (x < 0 || y < 0 || x >= ColorWidth) return;
        bool alphaCompare = (OtherModes & 1) != 0;
        if (alphaCompare && (texel & 0xFF) < 0x80) return;
        PixelCount++;
        switch (ColorSize)
        {
            case 1: _ram[PixelAddr(x, y, 1) & (N64.RdramMax - 1)] = (byte)(texel >> 24); break;
            case 2:
                {
                    uint a = PixelAddr(x, y, 2);
                    SetRamHalf(a, To5551(texel));
                    Hidden[(a >> 1) & (N64.RdramMax / 2 - 1)] = (byte)((texel & 0x80) != 0 ? 3 : 0);
                    break;
                }
            case 3: SetRamWord(PixelAddr(x, y, 4), texel); break;
        }
    }

    static ushort To5551(uint c) => (ushort)(((c >> 27) & 31) << 11 | ((c >> 19) & 31) << 6 | ((c >> 11) & 31) << 1 | ((c & 0x80) != 0 ? 1u : 0u));

    // ------------------------------------------------------------------ Z buffer: 18-bit depth as 3-bit exponent and 11-bit mantissa

    static readonly int[] ZBase = [0, 0x20000, 0x30000, 0x38000, 0x3C000, 0x3E000, 0x3F000, 0x3F800];
    static readonly int[] ZShift = [6, 5, 4, 3, 2, 1, 0, 0];

    /// <summary>Compresses an 18-bit depth: the count of leading ones (up to 7) and the 11 bits after them.</summary>
    public static int ZEncode(int z)
    {
        z = Math.Clamp(z, 0, 0x3FFFF);
        int e = 0;
        while (e < 7 && z >= ZBase[e + 1]) e++;
        int m = ((z - ZBase[e]) >> ZShift[e]) & 0x7FF;
        return e << 11 | m;
    }

    public static int ZDecode(int c) => ZBase[(c >> 11) & 7] + ((c & 0x7FF) << ZShift[(c >> 11) & 7]);

    // ------------------------------------------------------------------ the pixel pipeline

    static readonly byte[] MagicSquare = [0, 6, 1, 7, 4, 2, 5, 3, 1, 7, 0, 6, 5, 3, 4, 2];
    static readonly byte[] Bayer = [0, 4, 1, 5, 4, 0, 5, 1, 3, 7, 2, 6, 7, 3, 6, 2];

    uint NextNoise()
    {
        Noise = Noise * 1103515245 + 12345;
        return Noise >> 16;
    }

    void Pixel(int x, int y, bool hasZ)
    {
        if (x < 0 || y < 0 || x >= ColorWidth) return;
        ulong om = OtherModes;
        int cycle = CycleType;
        PixelCount++;
        // the combiner: cycle 1's inputs in one-cycle mode, both cycles in two-cycle mode
        int cr, cg, cb, ca;
        if (cycle == 1)
        {
            CombineCycle(0, 0, 0, 0, 0, out int r0, out int g0, out int b0, out int a0);
            CombineCycle(1, r0, g0, b0, a0, out cr, out cg, out cb, out ca);
        }
        else CombineCycle(1, 0, 0, 0, 0, out cr, out cg, out cb, out ca);

        int cvg = _cvg;
        // cvg_x_alpha: the coverage times the combiner's alpha; a pixel left with no coverage is not written (a texture's
        // transparent texels on a sprite's edge mode)
        if (((om >> 12) & 1) != 0) { cvg = cvg * (ca + 1) >> 8; if (cvg == 0) return; }
        int alpha = ((om >> 13) & 1) != 0 ? Math.Min(255, cvg * 32) : ca; // alpha_cvg_sel
        if ((om & 1) != 0)
        {
            int threshold = ((om >> 1) & 1) != 0 ? (int)(NextNoise() & 0xFF) : (int)(BlendColor & 0xFF);
            if (alpha < threshold) return;
        }
        // Z
        int bytes = ColorSize == 3 ? 4 : ColorSize == 2 ? 2 : 1;
        uint za = ZAddr + (uint)((y * ColorWidth + x) * 2);
        int depth = 0;
        bool zSourcePrim = ((om >> 2) & 1) != 0;
        if (zSourcePrim) depth = PrimZ << 3;
        else if (hasZ) depth = (int)Math.Clamp(_z >> 13, 0, 0x3FFFF);
        bool zCompare = ((om >> 4) & 1) != 0 && (hasZ || zSourcePrim);
        bool zUpdate = ((om >> 5) & 1) != 0 && (hasZ || zSourcePrim);
        if (zCompare)
        {
            int stored = RamHalf(za);
            int zmem = ZDecode(stored >> 2);
            int mode = (int)(om >> 10) & 3;
            bool pass = mode switch
            {
                3 => Math.Abs(depth - zmem) <= 0x40, // decal: within the surface's own depth (simplified, unverified)
                _ => depth <= zmem,
            };
            if (!pass) return;
        }
        // the blender
        uint fa = PixelAddr(x, y, bytes);
        int mr = 0, mg = 0, mb = 0, memCvg = 7;
        bool read = ((om >> 6) & 1) != 0;
        if (read) ReadMemory(fa, out mr, out mg, out mb, out memCvg);
        int pr = cr, pg = cg, pb = cb;
        bool aa = ((om >> 3) & 1) != 0, force = ((om >> 14) & 1) != 0;
        // antialiasing blends a pixel with memory only while the coverages do not overflow (a second triangle sharing the
        // pixel's edge); a pixel that overflows is a new surface over the old and is written as it is (programming manual,
        // "Antialiasing"; the exact rule unverified)
        bool overflow = !read || cvg + memCvg + 1 > 8;
        bool edgeBlend = force || (aa && !overflow);
        if (cycle == 1)
        {
            Blend(0, pr, pg, pb, alpha, ca, mr, mg, mb, memCvg, out pr, out pg, out pb);
            if (edgeBlend) Blend(1, pr, pg, pb, alpha, ca, mr, mg, mb, memCvg, out pr, out pg, out pb);
        }
        else if (edgeBlend) Blend(0, pr, pg, pb, alpha, ca, mr, mg, mb, memCvg, out pr, out pg, out pb);
        else SelectP(0, ref pr, ref pg, ref pb);

        // coverage
        int cvgDest = (int)(om >> 8) & 3;
        int outCvg = cvgDest switch
        {
            0 => !overflow ? Math.Min(7, cvg + memCvg) : cvg - 1,
            1 => (cvg - 1 + memCvg + 1) & 7,
            2 => 7,
            _ => memCvg,
        };
        bool colorOnCvg = ((om >> 7) & 1) != 0 && !overflow;
        if (zUpdate) SetRamHalf(za, (ushort)(ZEncode(depth) << 2));
        WriteColor(fa, x, y, pr, pg, pb, outCvg, colorOnCvg);
    }

    void ReadMemory(uint a, out int r, out int g, out int b, out int cvg)
    {
        switch (ColorSize)
        {
            case 2:
                {
                    ushort v = RamHalf(a);
                    int r5 = (v >> 11) & 31, g5 = (v >> 6) & 31, b5 = (v >> 1) & 31;
                    r = r5 << 3 | r5 >> 2; g = g5 << 3 | g5 >> 2; b = b5 << 3 | b5 >> 2;
                    cvg = (v & 1) << 2 | (Hidden[(a >> 1) & (N64.RdramMax / 2 - 1)] & 3);
                    break;
                }
            case 3:
                {
                    uint v = RamWord(a);
                    r = (int)(v >> 24); g = (int)(v >> 16) & 255; b = (int)(v >> 8) & 255;
                    cvg = (int)(v >> 5) & 7;
                    break;
                }
            default:
                r = g = b = RamByte(a); cvg = 7;
                break;
        }
    }

    void WriteColor(uint a, int x, int y, int r, int g, int b, int cvg, bool cvgOnly)
    {
        switch (ColorSize)
        {
            case 2:
                {
                    int ditherSel = (int)(OtherModes >> 38) & 3;
                    int d = ditherSel switch
                    {
                        0 => MagicSquare[(y & 3) * 4 + (x & 3)],
                        1 => Bayer[(y & 3) * 4 + (x & 3)],
                        2 => (int)(NextNoise() & 7),
                        _ => -1,
                    };
                    int r5 = Dither(r, d), g5 = Dither(g, d), b5 = Dither(b, d);
                    ushort old = RamHalf(a);
                    ushort v = cvgOnly ? (ushort)((old & ~1) | ((cvg >> 2) & 1)) : (ushort)(r5 << 11 | g5 << 6 | b5 << 1 | ((cvg >> 2) & 1));
                    SetRamHalf(a, v);
                    Hidden[(a >> 1) & (N64.RdramMax / 2 - 1)] = (byte)(cvg & 3);
                    break;
                }
            case 3:
                {
                    uint v = cvgOnly ? (RamWord(a) & 0xFFFFFF00) | (uint)(cvg << 5) : (uint)(r << 24 | g << 16 | b << 8 | cvg << 5);
                    SetRamWord(a, v);
                    break;
                }
            default:
                _ram[a & (N64.RdramMax - 1)] = (byte)r;
                break;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Dither(int c, int d)
    {
        int v = c >> 3;
        if (d >= 0 && (c & 7) > d && v < 31) v++;
        return v;
    }

    /// <summary>The colour combiner for one cycle: (A - B) x C + D on RGB and alpha, with the RDP's 9-bit wrap and clamp.</summary>
    void CombineCycle(int cyc, int pr, int pg, int pb, int pa, out int r, out int g, out int b, out int a)
    {
        ulong cm = Combine;
        int sa, sb, sc, sd, aa, ab, ac, ad;
        if (cyc == 0)
        {
            sa = (int)(cm >> 52) & 15; sc = (int)(cm >> 47) & 31; aa = (int)(cm >> 44) & 7; ac = (int)(cm >> 41) & 7;
            sb = (int)(cm >> 28) & 15; sd = (int)(cm >> 15) & 7; ab = (int)(cm >> 12) & 7; ad = (int)(cm >> 9) & 7;
        }
        else
        {
            sa = (int)(cm >> 37) & 15; sc = (int)(cm >> 32) & 31; sb = (int)(cm >> 24) & 15; aa = (int)(cm >> 21) & 7;
            ac = (int)(cm >> 18) & 7; sd = (int)(cm >> 6) & 7; ab = (int)(cm >> 3) & 7; ad = (int)cm & 7;
        }
        uint noise = (sa == 7 || sa == 7) ? NextNoise() & 0xFF : 0;
        r = Mix(InA(sa, 24, pr, noise), InB(sb, 24, pr, 0), InC(sc, 24, pr, pa), InD(sd, 24, pr));
        g = Mix(InA(sa, 16, pg, noise), InB(sb, 16, pg, 1), InC(sc, 16, pg, pa), InD(sd, 16, pg));
        b = Mix(InA(sa, 8, pb, noise), InB(sb, 8, pb, 2), InC(sc, 8, pb, pa), InD(sd, 8, pb));
        a = Mix(InAlpha(aa, pa), InAlpha(ab, pa), InAlphaC(ac, pa), InAlpha(ad, pa));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Mix(int a, int b, int c, int d)
    {
        int v = ((a - b) * c + (d << 8) + 0x80) >> 8;
        return Clamp9(v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Ch(uint c, int sh) => (int)(c >> sh) & 255;

    int Shade(int sh) => sh switch { 24 => _r, 16 => _g, _ => _b };

    int InA(int sel, int sh, int combined, uint noise) => sel switch
    {
        0 => combined,
        1 => Ch(_tex0, sh),
        2 => Ch(_tex1, sh),
        3 => Ch(PrimColor, sh),
        4 => Shade(sh),
        5 => Ch(EnvColor, sh),
        6 => 256,
        7 => (int)noise,
        _ => 0,
    };

    int InB(int sel, int sh, int combined, int channel) => sel switch
    {
        0 => combined,
        1 => Ch(_tex0, sh),
        2 => Ch(_tex1, sh),
        3 => Ch(PrimColor, sh),
        4 => Shade(sh),
        5 => Ch(EnvColor, sh),
        6 => channel switch { 0 => KeyCenterR, 1 => KeyCenterG, _ => KeyCenterB },
        7 => K4,
        _ => 0,
    };

    int InC(int sel, int sh, int combined, int combinedAlpha) => sel switch
    {
        0 => combined,
        1 => Ch(_tex0, sh),
        2 => Ch(_tex1, sh),
        3 => Ch(PrimColor, sh),
        4 => Shade(sh),
        5 => Ch(EnvColor, sh),
        6 => sh switch { 24 => KeyScaleR, 16 => KeyScaleG, _ => KeyScaleB },
        7 => combinedAlpha,
        8 => (int)(_tex0 & 255),
        9 => (int)(_tex1 & 255),
        10 => (int)(PrimColor & 255),
        11 => _a,
        12 => (int)(EnvColor & 255),
        13 => _lodFrac,
        14 => PrimLodFrac,
        15 => K5,
        _ => 0,
    };

    int InD(int sel, int sh, int combined) => sel switch
    {
        0 => combined,
        1 => Ch(_tex0, sh),
        2 => Ch(_tex1, sh),
        3 => Ch(PrimColor, sh),
        4 => Shade(sh),
        5 => Ch(EnvColor, sh),
        6 => 256,
        _ => 0,
    };

    int InAlpha(int sel, int combined) => sel switch
    {
        0 => combined,
        1 => (int)(_tex0 & 255),
        2 => (int)(_tex1 & 255),
        3 => (int)(PrimColor & 255),
        4 => _a,
        5 => (int)(EnvColor & 255),
        6 => 256,
        _ => 0,
    };

    int InAlphaC(int sel, int combined) => sel switch
    {
        0 => _lodFrac,
        1 => (int)(_tex0 & 255),
        2 => (int)(_tex1 & 255),
        3 => (int)(PrimColor & 255),
        4 => _a,
        5 => (int)(EnvColor & 255),
        6 => PrimLodFrac,
        _ => combined & 0,
    };

    /// <summary>The blender for one cycle: (P x A + M x B), P and M from the pixel, memory, blend or fog colour, A from the
    /// pixel's, the fog's or the shade's alpha, B from 1 - A, the memory's coverage, 1 or 0.</summary>
    void Blend(int cyc, int pr, int pg, int pb, int pixelAlpha, int combinedAlpha, int mr, int mg, int mb, int memCvg,
        out int r, out int g, out int b)
    {
        ulong om = OtherModes;
        int shift = cyc == 0 ? 0 : 2;
        int psel = (int)(om >> (30 - shift)) & 3, asel = (int)(om >> (26 - shift)) & 3, msel = (int)(om >> (22 - shift)) & 3, bsel = (int)(om >> (18 - shift)) & 3;
        _ = combinedAlpha;
        int a = asel switch { 0 => pixelAlpha, 1 => (int)(FogColor & 255), 2 => _a, _ => 0 };
        int bb = bsel switch { 0 => 255 - a, 1 => memCvg * 32 + 31, 2 => 255, _ => 0 };
        BlendInput(psel, pr, pg, pb, mr, mg, mb, out int p0, out int p1, out int p2);
        BlendInput(msel, pr, pg, pb, mr, mg, mb, out int m0, out int m1, out int m2);
        // n64brew "Reality Display Processor/Commands", Set Other Modes: the blender gives P x A + M x B, or with force_blend
        // off and antialiasing on (edge pixels) (P x A + M x B) / (A + B). A sum of 0 gives P (unverified).
        int sum = (OtherModes & (1UL << 14)) != 0 ? 255 : a + bb;
        if (sum == 0) { r = p0; g = p1; b = p2; return; }
        r = Math.Min(255, (p0 * a + m0 * bb + sum / 2) / sum);
        g = Math.Min(255, (p1 * a + m1 * bb + sum / 2) / sum);
        b = Math.Min(255, (p2 * a + m2 * bb + sum / 2) / sum);
    }

    void BlendInput(int sel, int pr, int pg, int pb, int mr, int mg, int mb, out int r, out int g, out int b)
    {
        switch (sel)
        {
            case 0: r = pr; g = pg; b = pb; break;
            case 1: r = mr; g = mg; b = mb; break;
            case 2: r = Ch(BlendColor, 24); g = Ch(BlendColor, 16); b = Ch(BlendColor, 8); break;
            default: r = Ch(FogColor, 24); g = Ch(FogColor, 16); b = Ch(FogColor, 8); break;
        }
    }

    /// <summary>Without blending the colour written is the blender's first input (P) of cycle <paramref name="cyc"/>.</summary>
    void SelectP(int cyc, ref int r, ref int g, ref int b)
    {
        int psel = (int)(OtherModes >> (30 - (cyc == 0 ? 0 : 2))) & 3;
        if (psel == 0) return;
        BlendInput(psel, r, g, b, r, g, b, out r, out g, out b);
    }
}
