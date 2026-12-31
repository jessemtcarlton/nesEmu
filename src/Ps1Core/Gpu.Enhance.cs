using System.Runtime.InteropServices;

namespace Ps1Core;

/// <summary>
/// The optional picture enhancements (Psx.SetEnhancements; all off by default): precise geometry, perspective-correct
/// textures, subpixel rasterising, a higher internal resolution, true colour, widescreen and texture filtering. The real VRAM is
/// always drawn exactly as the console draws it, so everything the CPU can read back (GPUREAD, a VRAM-to-CPU transfer) and the
/// state are the same with them on or off. With any of them on, an enhanced VRAM (<see cref="_hd"/>, <see cref="Scale"/> times
/// the console's in each direction, 8 bits per colour channel) gets every write too, drawn by its own rasteriser (Gpu.Hd.cs):
/// polygons whose vertices came from the GTE from their precise copies (Pgxp.cs), everything else from the console's integer
/// vertices at the finer grid. The picture is made from it. Texture reads in its pass come from it for 15-bit textures, so a
/// game's render-to-texture effects are enhanced too; 4- and 8-bit textures and their CLUTs are read from the real VRAM.
/// <para>The enhanced VRAM is not console state and is not saved. A state saved here keeps a copy of it in memory
/// (<see cref="ShadowSaved"/>), so run-ahead, rewind and netplay rollbacks, which load a state they have just saved, show the
/// enhanced picture straight away; a state from elsewhere (a file, a peer) starts it as the real VRAM made larger, and the next
/// frames the game draws are enhanced again.</para>
/// </summary>
public sealed partial class Gpu
{
    [NonState] Pgxp? _pg;
    [NonState] bool _perspective, _subpixel, _trueColour, _widescreen, _filter, _sharp2D;
    /// <summary>The enhanced VRAM: <see cref="_hdW"/> x 512 N pixels of 0x0MRRGGBB (M: the mask bit), null while every
    /// enhancement is off.</summary>
    [NonState] uint[]? _hd;
    /// <summary>The internal resolution N and the enhanced VRAM's width (1024 N).</summary>
    [NonState] int _n = 1, _hdW = VramWidth;
    /// <summary>The precise-geometry tag of each word in <see cref="Fifo"/>.</summary>
    [NonState] readonly int[] _fifoTag = new int[16];

    /// <summary>A polygon at most this many pixels wide and high on the console's grid is particle-sized
    /// (<see cref="PreciseOrWhole"/>).</summary>
    const int TinyPolygon = 2;

    // the enhanced VRAM of the last states saved: the machine's clock and a hash of the real VRAM tell which one a load is; as
    // many as fit in KeepBudget (8 at 1x and 2x, 4 at 4x, 1 at 8x), or in a 32nd of the memory this process may use when that
    // is less, at least one
    const int ShadowKeep = 8;
    const long KeepBudget = 128L << 20;
    [NonState] readonly uint[]?[] _keptShadow = new uint[ShadowKeep][];
    [NonState] readonly long[] _keptCycles = new long[ShadowKeep];
    [NonState] readonly ulong[] _keptHash = new ulong[ShadowKeep];
    [NonState] int _keptNext, _keep = ShadowKeep;

    /// <summary>Polygons drawn from at least one precise vertex since power on (statistics).</summary>
    [NonState] public long PrecisePolygons;

    /// <summary>The enhanced VRAM (0x0MRRGGBB, <see cref="Scale"/> x 1024 pixels a row), or null while the enhancements are
    /// off (the picture's source; tests read it).</summary>
    public uint[]? EnhancedVram => _hd;

    /// <summary>The internal resolution drawn: 1 (the console's) to 8.</summary>
    public int Scale => _hd == null ? 1 : _n;

    /// <summary>Widescreen is drawn (it needs precise geometry).</summary>
    public bool WidescreenOn => _hd != null && _widescreen;

    /// <summary>The 15-bit word of enhanced VRAM pixel (<paramref name="hx"/>, <paramref name="hy"/>) (its colour cut to 5 bits a
    /// channel, as the console stores it), or 0 while the enhancements are off.</summary>
    public ushort EnhancedWord(int hx, int hy) =>
        _hd == null || (uint)hx >= (uint)_hdW || (uint)hy >= (uint)(VramHeight * _n) ? (ushort)0 : To15(_hd[hy * _hdW + hx]);

    /// <summary>The bytes of an enhanced VRAM at <paramref name="scale"/> (8 MB times the scale squared: 128 MB at 8x).</summary>
    public static long HdBytes(int scale) => (long)VramWidth * VramHeight * scale * scale * sizeof(uint);

    /// <summary>The highest scale up to <paramref name="requested"/> whose enhanced VRAM, its picture and one copy kept for a
    /// state fit in a quarter of the memory this process may use (8x needs about 1.6 GB available).</summary>
    public static int AllowedScale(int requested)
    {
        long avail = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        for (int n = Math.Min(requested, PictureOptions.MaxScale); n > 1; n--)
            if (HdBytes(n) * 3 <= avail / 4) return n;
        return 1;
    }

    internal void SetEnhancements(Pgxp? pg, bool any, bool perspective, bool subpixel, int scale, bool trueColour, bool widescreen,
        bool filter, bool sharp2D)
    {
        _pg = pg;
        _perspective = perspective;
        _subpixel = subpixel;
        _trueColour = trueColour;
        _widescreen = widescreen;
        _filter = filter;
        _sharp2D = sharp2D;
        if (!any)
        {
            _hd = null;
            _hdFrame = [];
            _n = 1; _hdW = VramWidth;
            Array.Clear(_keptShadow);
            _keptNext = 0;
            return;
        }
        scale = Math.Clamp(scale, 1, PictureOptions.MaxScale);
        if (_hd == null || _n != scale)
        {
            _n = scale;
            _hdW = VramWidth * scale;
            _hd = null;
            Array.Clear(_keptShadow);
            _keptNext = 0;
            _hd = new uint[_hdW * VramHeight * scale];
            long budget = Math.Min(KeepBudget, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / 32);
            _keep = (int)Math.Clamp(budget / HdBytes(scale), 1, ShadowKeep);
            _hdFrame = [];
            HdFromReal();
        }
    }

    /// <summary>Runs a fill, rectangle or VRAM copy again into the enhanced VRAM (Gpu.Hd.cs).</summary>
    void HdPass(uint c)
    {
        if (_hd == null) return;
        switch (c >> 5)
        {
            case 0: HdFill(); break;
            case 3: HdRectangle(c); break;
            case 4: HdCopy(); break;
        }
    }

    /// <summary>A state was saved at <paramref name="cycles"/>: its enhanced VRAM is kept for a load of that state.</summary>
    internal void ShadowSaved(long cycles)
    {
        if (_hd == null) return;
        int i = _keptNext;
        _keptNext = (i + 1) % _keep;
        var copy = _keptShadow[i];
        if (copy == null || copy.Length != _hd.Length) _keptShadow[i] = copy = new uint[_hd.Length];
        _hd.CopyTo(copy, 0);
        _keptCycles[i] = cycles;
        _keptHash[i] = VramHash(Vram);
    }

    /// <summary>After a state load at <paramref name="cycles"/>: the enhanced VRAM kept with that state, else the real one made
    /// larger.</summary>
    internal void AfterStateLoad(long cycles)
    {
        if (_hd == null) return;
        ulong h = VramHash(Vram);
        for (int k = 1; k <= _keep; k++)
        {
            int i = (_keptNext - k + _keep) % _keep; // the newest first: a state saved twice at one moment
            if (_keptShadow[i] is { } kept && kept.Length == _hd.Length && _keptCycles[i] == cycles && _keptHash[i] == h)
            {
                kept.CopyTo(_hd, 0);
                return;
            }
        }
        HdFromReal();
    }

    static ulong VramHash(ushort[] vram)
    {
        ulong h = 14695981039346656037;
        foreach (ulong w in MemoryMarshal.Cast<ushort, ulong>(vram.AsSpan())) h = (h ^ w) * 1099511628211;
        return h;
    }

    // ------------------------------------------------------------------ polygons from precise vertices

    /// <summary>A polygon vertex for the enhanced pass: the position in console pixels (fractional from a precise vertex with
    /// subpixel rasterising), the view depth (0: none) and the attributes.</summary>
    struct PreciseVertex
    {
        public double X, Y, W;
        public int R, G, B, U, V;
    }

    /// <summary>Draws the polygon just drawn into the real VRAM again into the enhanced one: from the precise copies of the
    /// vertices that have one, the integer vertex for the rest (a polygon with none is drawn as on the console, at the finer
    /// grid). The integer vertices of a polygon that has both are moved by the precise ones' mean offset from their integers: a
    /// sprite made from one projected point and corners the game adds to its integer word (Silent Hill's snowflakes) keeps its
    /// shape and size and moves with the point. With widescreen the precise vertices are narrowed by 3/4 about the centre of
    /// the projection they came from (the GTE's OFX).</summary>
    void HdPolygon(ReadOnlySpan<Vertex> v, uint c)
    {
        bool gouraud = (c & 0x10) != 0, quad = (c & 0x08) != 0;
        int n = quad ? 4 : 3, per = _textured ? 2 : 1;
        Span<PreciseVertex> p = stackalloc PreciseVertex[4], whole = stackalloc PreciseVertex[4];
        bool any = false;
        int matched = 0, got = 0; // got: bit i for a precise vertex i
        double offX = 0, offY = 0;
        var pg = _pg;
        for (int i = 0; i < n; i++)
        {
            int at = 1 + i * per + (gouraud ? i : 0); // the FIFO word of vertex i's position
            ref var q = ref p[i];
            q.X = v[i].X; q.Y = v[i].Y; q.W = 0;
            q.R = v[i].R; q.G = v[i].G; q.B = v[i].B; q.U = v[i].U; q.V = v[i].V;
            whole[i] = q;
            if (pg == null) continue;
            int tag = _fifoTag[at];
            if (!pg.Matches(tag, Fifo[at])) continue;
            var (x, y) = PrecisePoint(pg, tag);
            offX += x - q.X; offY += y - q.Y; matched++; got |= 1 << i;
            q.X = x; q.Y = y; q.W = pg.W[tag];
            any = true;
        }
        if (any)
        {
            offX /= matched; offY /= matched;
            for (int i = 0; i < n; i++)
            {
                if ((got & 1 << i) != 0) continue;
                p[i].X += offX; p[i].Y += offY;
            }
            if (_widescreen)
            {
                // a particle drawn from its integer corners (PreciseOrWhole) still moves to the narrowed place, by whole pixels
                double wx = Math.Round(offX), wy = Math.Round(offY);
                for (int i = 0; i < n; i++) { whole[i].X += wx; whole[i].Y += wy; }
            }
        }
        int minX = v[0].X, maxX = v[0].X, minY = v[0].Y, maxY = v[0].Y;
        for (int i = 1; i < n; i++)
        {
            minX = Math.Min(minX, v[i].X); maxX = Math.Max(maxX, v[i].X);
            minY = Math.Min(minY, v[i].Y); maxY = Math.Max(maxY, v[i].Y);
        }
        bool tiny = maxX - minX <= TinyPolygon && maxY - minY <= TinyPolygon;
        // texture filtering: 3D polygons; a 2D one (no precise vertex, texels laid 1:1 on the screen) only without "keep 2D sharp"
        bool smooth = _filter && _textured && (any || !_sharp2D || !Is2DTexture(v[0], v[1], v[2]));
        if (!any)
        {
            HdTriangle(whole[0], whole[1], whole[2], gouraud, smooth, false);
            if (quad) HdTriangle(whole[1], whole[2], whole[3], gouraud, smooth, false);
        }
        else
        {
            PrecisePolygons++;
            PreciseOrWhole(p[0], p[1], p[2], whole[0], whole[1], whole[2], gouraud, tiny, smooth);
            if (quad) PreciseOrWhole(p[1], p[2], p[3], whole[1], whole[2], whole[3], gouraud, tiny, smooth);
        }
    }

    /// <summary>The screen position of precise vertex <paramref name="tag"/> with the drawing offset: narrowed for widescreen,
    /// snapped to whole pixels without subpixel rasterising.</summary>
    (double X, double Y) PrecisePoint(Pgxp pg, int tag)
    {
        double x = pg.X[tag], y = pg.Y[tag];
        if (_widescreen) x = pg.Cx[tag] + (x - pg.Cx[tag]) * 0.75;
        x += OffsetX; y += OffsetY;
        if (!_subpixel) { x = Math.Floor(x + 0.5); y = Math.Floor(y + 0.5); }
        return (x, y);
    }

    /// <summary>A triangle from its precise vertices, except a particle-sized one (a snowflake, a spark) that would cover fewer
    /// pixels than on the console: it is drawn from the integer vertices, so it does not shrink or vanish. A tiny triangle in
    /// a model covers about as many either way and stays precise.</summary>
    void PreciseOrWhole(PreciseVertex a, PreciseVertex b, PreciseVertex c, PreciseVertex wa, PreciseVertex wb, PreciseVertex wc,
        bool gouraud, bool tiny, bool smooth)
    {
        if (tiny && HdTriangle(a, b, c, gouraud, smooth, true) < HdTriangle(wa, wb, wc, gouraud, smooth, true))
            HdTriangle(wa, wb, wc, gouraud, smooth, false);
        else HdTriangle(a, b, c, gouraud, smooth, false);
    }

    /// <summary>Whether a triangle's texture is laid on the screen texel for pixel, unturned (a 2D sprite or background drawn
    /// as polygons): u changes by one a pixel across and not down, v by one a pixel down and not across.</summary>
    static bool Is2DTexture(Vertex a, Vertex b, Vertex c)
    {
        long bx = b.X - a.X, by = b.Y - a.Y, cx = c.X - a.X, cy = c.Y - a.Y;
        long area = bx * cy - by * cx;
        if (area == 0) return true;
        long bu = b.U - a.U, cu = c.U - a.U, bv = b.V - a.V, cv = c.V - a.V;
        long dudx = bu * cy - cu * by, dudy = cu * bx - bu * cx, dvdx = bv * cy - cv * by, dvdy = cv * bx - bv * cx;
        long abs = Math.Abs(area);
        return dudy == 0 && dvdx == 0 && Math.Abs(dudx) == abs && Math.Abs(dvdy) == abs;
    }

    /// <summary>An interpolated attribute rounded to the nearest whole value and held to 0-255, as <see cref="Interp"/> does.</summary>
    static int Round8(double v)
    {
        int r = (int)(v + 0.5); // toward zero: only differs from rounding down below zero, which is held to 0 anyway
        return r < 0 ? 0 : r > 255 ? 255 : r;
    }
}
