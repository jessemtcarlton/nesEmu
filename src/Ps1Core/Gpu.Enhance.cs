using System.Runtime.InteropServices;

namespace Ps1Core;

/// <summary>
/// The optional picture enhancements (Psx.SetEnhancements; all off by default): precise geometry, perspective-correct
/// textures and subpixel rasterising. The real VRAM is always drawn exactly as the console draws it, so everything the CPU can
/// read back (GPUREAD, a VRAM-to-CPU transfer) and the state are the same with them on or off. With precise geometry on, a
/// second VRAM (<see cref="_shadow"/>) gets every write too, and polygons whose vertices came from the GTE are drawn into it
/// from their precise copies (Pgxp.cs); the picture is made from that VRAM. Texture reads in its pass come from it, so a
/// game's render-to-texture effects are enhanced too.
/// <para>The second VRAM is not console state and is not saved. A state saved here keeps a copy of it in memory
/// (<see cref="ShadowSaved"/>), so run-ahead, rewind and netplay rollbacks, which load a state they have just saved, show the
/// enhanced picture straight away; a state from elsewhere (a file, a peer) starts it as a copy of the real VRAM, and the next
/// frames the game draws are enhanced again.</para>
/// </summary>
public sealed partial class Gpu
{
    [NonState] Pgxp? _pg;
    [NonState] bool _perspective, _subpixel;
    /// <summary>The enhanced VRAM (null while precise geometry is off).</summary>
    [NonState] ushort[]? _shadow;
    /// <summary>The VRAM being drawn: <see cref="Vram"/>, or the enhanced one during its pass.</summary>
    [NonState] ushort[] _draw;
    /// <summary>The precise-geometry tag of each word in <see cref="Fifo"/>.</summary>
    [NonState] readonly int[] _fifoTag = new int[16];

    /// <summary>A polygon at most this many pixels wide and high on the console's grid is particle-sized
    /// (<see cref="PreciseOrWhole"/>).</summary>
    const int TinyPolygon = 2;

    // the enhanced VRAM of the last states saved: the machine's clock and a hash of the real VRAM tell which one a load is
    const int ShadowKeep = 8;
    [NonState] readonly ushort[]?[] _keptShadow = new ushort[ShadowKeep][];
    [NonState] readonly long[] _keptCycles = new long[ShadowKeep];
    [NonState] readonly ulong[] _keptHash = new ulong[ShadowKeep];
    [NonState] int _keptNext;

    /// <summary>Polygons drawn from at least one precise vertex since power on (statistics).</summary>
    [NonState] public long PrecisePolygons;

    /// <summary>The enhanced VRAM, or null while precise geometry is off (the picture's source; tests read it).</summary>
    public ushort[]? EnhancedVram => _shadow;

    internal void SetEnhancements(Pgxp? pg, bool perspective, bool subpixel)
    {
        _pg = pg;
        _perspective = perspective;
        _subpixel = subpixel;
        if (pg != null) _shadow ??= (ushort[])Vram.Clone();
        else
        {
            _shadow = null;
            Array.Clear(_keptShadow);
        }
        _draw = Vram;
    }

    /// <summary>Runs a fill, rectangle or VRAM copy again into the enhanced VRAM (nothing there is precise: the same pixels).</summary>
    void ShadowPass(uint c)
    {
        if (_shadow == null) return;
        long kept = PixelsDrawn;
        _draw = _shadow;
        switch (c >> 5)
        {
            case 0: Fill(); break;
            case 3: Rectangle(c); break;
            case 4: CopyVram(); break;
        }
        _draw = Vram;
        PixelsDrawn = kept;
    }

    /// <summary>A state was saved at <paramref name="cycles"/>: its enhanced VRAM is kept for a load of that state.</summary>
    internal void ShadowSaved(long cycles)
    {
        if (_shadow == null) return;
        int i = _keptNext;
        _keptNext = (i + 1) % ShadowKeep;
        var copy = _keptShadow[i] ??= new ushort[_shadow.Length];
        _shadow.CopyTo(copy, 0);
        _keptCycles[i] = cycles;
        _keptHash[i] = VramHash(Vram);
    }

    /// <summary>After a state load at <paramref name="cycles"/>: the enhanced VRAM kept with that state, else the real one.</summary>
    internal void AfterStateLoad(long cycles)
    {
        _draw = Vram;
        if (_shadow == null) return;
        ulong h = VramHash(Vram);
        for (int k = 1; k <= ShadowKeep; k++)
        {
            int i = (_keptNext - k + ShadowKeep) % ShadowKeep; // the newest first: a state saved twice at one moment
            if (_keptShadow[i] is { } kept && _keptCycles[i] == cycles && _keptHash[i] == h)
            {
                kept.CopyTo(_shadow, 0);
                return;
            }
        }
        Vram.CopyTo(_shadow, 0);
    }

    static ulong VramHash(ushort[] vram)
    {
        ulong h = 14695981039346656037;
        foreach (ulong w in MemoryMarshal.Cast<ushort, ulong>(vram.AsSpan())) h = (h ^ w) * 1099511628211;
        return h;
    }

    // ------------------------------------------------------------------ polygons from precise vertices

    /// <summary>A polygon vertex for the enhanced pass: the position in pixels (fractional with subpixel rasterising), the
    /// view depth (0: none) and the attributes.</summary>
    struct PreciseVertex
    {
        public double X, Y, W;
        public int R, G, B, U, V;
    }

    /// <summary>Draws the polygon just drawn into the real VRAM again into the enhanced one: from the precise copies of the
    /// vertices that have one, the integer vertex for the rest (a polygon with none is drawn exactly as on the console). The
    /// integer vertices of a polygon that has both are moved by the precise ones' mean offset from their integers: a sprite
    /// made from one projected point and corners the game adds to its integer word (Silent Hill's snowflakes) keeps its shape
    /// and size and moves with the point.</summary>
    void EnhancedPolygon(ReadOnlySpan<Vertex> v, uint c)
    {
        bool gouraud = (c & 0x10) != 0, quad = (c & 0x08) != 0;
        int n = quad ? 4 : 3, per = _textured ? 2 : 1;
        Span<PreciseVertex> p = stackalloc PreciseVertex[4], whole = stackalloc PreciseVertex[4];
        bool any = false;
        int matched = 0, got = 0; // got: bit i for a precise vertex i
        double offX = 0, offY = 0;
        var pg = _pg!;
        for (int i = 0; i < n; i++)
        {
            int at = 1 + i * per + (gouraud ? i : 0); // the FIFO word of vertex i's position
            ref var q = ref p[i];
            q.X = v[i].X; q.Y = v[i].Y; q.W = 0;
            q.R = v[i].R; q.G = v[i].G; q.B = v[i].B; q.U = v[i].U; q.V = v[i].V;
            whole[i] = q;
            int tag = _fifoTag[at];
            if (!pg.Matches(tag, Fifo[at])) continue;
            double x = pg.X[tag] + OffsetX, y = pg.Y[tag] + OffsetY;
            if (!_subpixel) { x = Math.Floor(x + 0.5); y = Math.Floor(y + 0.5); }
            offX += x - q.X; offY += y - q.Y; matched++; got |= 1 << i;
            q.X = x; q.Y = y; q.W = pg.W[tag];
            any = true;
        }
        if (any && matched < n)
        {
            offX /= matched; offY /= matched;
            for (int i = 0; i < n; i++)
            {
                if ((got & 1 << i) != 0) continue;
                p[i].X += offX; p[i].Y += offY;
            }
        }
        int minX = v[0].X, maxX = v[0].X, minY = v[0].Y, maxY = v[0].Y;
        for (int i = 1; i < n; i++)
        {
            minX = Math.Min(minX, v[i].X); maxX = Math.Max(maxX, v[i].X);
            minY = Math.Min(minY, v[i].Y); maxY = Math.Max(maxY, v[i].Y);
        }
        bool tiny = maxX - minX <= TinyPolygon && maxY - minY <= TinyPolygon;
        long kept = PixelsDrawn;
        _draw = _shadow!;
        if (!any)
        {
            Triangle(v[0], v[1], v[2], gouraud);
            if (quad) Triangle(v[1], v[2], v[3], gouraud);
        }
        else
        {
            PrecisePolygons++;
            PreciseOrWhole(p[0], p[1], p[2], whole[0], whole[1], whole[2], v[0], v[1], v[2], gouraud, tiny);
            if (quad) PreciseOrWhole(p[1], p[2], p[3], whole[1], whole[2], whole[3], v[1], v[2], v[3], gouraud, tiny);
        }
        _draw = Vram;
        PixelsDrawn = kept;
    }

    /// <summary>A triangle from its precise vertices, except a particle-sized one (a snowflake, a spark) that would cover fewer
    /// pixels than on the console: it is drawn from the integer vertices, so it does not shrink or vanish. A tiny triangle in
    /// a model covers about as many either way and stays precise.</summary>
    void PreciseOrWhole(PreciseVertex a, PreciseVertex b, PreciseVertex c, PreciseVertex wa, PreciseVertex wb, PreciseVertex wc,
        Vertex va, Vertex vb, Vertex vc, bool gouraud, bool tiny)
    {
        if (tiny && TriangleF(a, b, c, gouraud, true) < TriangleF(wa, wb, wc, gouraud, true)) Triangle(va, vb, vc, gouraud);
        else TriangleF(a, b, c, gouraud, false);
    }

    /// <summary>A triangle from fractional vertices with the console's rules: pixel (x, y) is drawn when the point (x, y) is
    /// inside, or on a top or left edge (so whole-number vertices cover exactly the pixels <see cref="Triangle"/> covers); the
    /// attributes come from the point's barycentric weights, rounded as the console rounds them. With perspective correction
    /// and a depth on all three vertices, texture coordinates and colours are interpolated as value / depth and 1 / depth.
    /// Returns the pixels covered; <paramref name="countOnly"/> counts them without drawing.</summary>
    int TriangleF(PreciseVertex a, PreciseVertex b, PreciseVertex c, bool gouraud, bool countOnly)
    {
        double minX = Math.Min(a.X, Math.Min(b.X, c.X)), maxX = Math.Max(a.X, Math.Max(b.X, c.X));
        double minY = Math.Min(a.Y, Math.Min(b.Y, c.Y)), maxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        if (maxX - minX > 1023 || maxY - minY > 511) return 0;
        double area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (area == 0) return 0;
        if (area < 0) { (b, c) = (c, b); area = -area; }
        int x0 = Math.Max((int)Math.Ceiling(minX), DrawX1), x1 = Math.Min((int)Math.Floor(maxX), DrawX2);
        int y0 = Math.Max((int)Math.Ceiling(minY), DrawY1), y1 = Math.Min((int)Math.Floor(maxY), DrawY2);
        if (x0 > x1 || y0 > y1) return 0;
        int covered = 0;

        // edge functions as in Triangle, unbiased; the top-left rule decides the points exactly on an edge
        double abX = b.X - a.X, abY = b.Y - a.Y, bcX = c.X - b.X, bcY = c.Y - b.Y, caX = a.X - c.X, caY = a.Y - c.Y;
        bool abTl = (abY == 0 && abX > 0) || abY < 0, bcTl = (bcY == 0 && bcX > 0) || bcY < 0, caTl = (caY == 0 && caX > 0) || caY < 0;
        bool persp = _perspective && a.W > 0 && b.W > 0 && c.W > 0;
        double qa = persp ? 1 / a.W : 1, qb = persp ? 1 / b.W : 1, qc = persp ? 1 / c.W : 1;
        double inv = 1 / area;
        for (int y = y0; y <= y1; y++)
        {
            if (!RowDrawn(y)) continue;
            double eab = abX * (y - a.Y) - abY * (x0 - a.X);
            double ebc = bcX * (y - b.Y) - bcY * (x0 - b.X);
            double eca = caX * (y - c.Y) - caY * (x0 - c.X);
            for (int x = x0; x <= x1; x++, eab -= abY, ebc -= bcY, eca -= caY)
            {
                if (eab < 0 || ebc < 0 || eca < 0) continue;
                if ((eab == 0 && !abTl) || (ebc == 0 && !bcTl) || (eca == 0 && !caTl)) continue;
                covered++;
                if (countOnly) continue;
                // weights of a, b, c: the edge opposite each vertex over the area
                double wa = ebc * inv * qa, wb = eca * inv * qb, wc = eab * inv * qc;
                double norm = 1 / (wa + wb + wc);
                wa *= norm; wb *= norm; wc *= norm;
                int r, g, bl;
                if (gouraud)
                {
                    r = Round8(wa * a.R + wb * b.R + wc * c.R);
                    g = Round8(wa * a.G + wb * b.G + wc * c.G);
                    bl = Round8(wa * a.B + wb * b.B + wc * c.B);
                }
                else { r = a.R; g = a.G; bl = a.B; }
                int u = 0, tv = 0;
                if (_textured) { u = Round8(wa * a.U + wb * b.U + wc * c.U); tv = Round8(wa * a.V + wb * b.V + wc * c.V); }
                Shade(x, y, r, g, bl, u, tv);
            }
        }
        return covered;
    }

    /// <summary>An interpolated attribute rounded to the nearest whole value and held to 0-255, as <see cref="Interp"/> does.</summary>
    static int Round8(double v)
    {
        int r = (int)Math.Floor(v + 0.5);
        return r < 0 ? 0 : r > 255 ? 255 : r;
    }
}
