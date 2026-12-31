using System.Runtime.CompilerServices;

namespace Ps1Core;

/// <summary>
/// The software rasteriser: triangles (a quad is two, vertices 1-2-3 and 2-3-4) with the top-left fill rule (the right and
/// bottom edges are left out), flat or Gouraud colour, affine texture coordinates; lines with both ends drawn; rectangles;
/// 4-, 8- (through a CLUT) and 15-bit textures, the texture window, texture colour 0 transparent, modulation (colour x texel
/// / 128, saturated) or raw texels, the four semi-transparency modes (on texels with bit 15 when textured), the 4 x 4
/// dither on shaded and modulated polygons and on lines, the mask bit (set and check), the drawing area clip and offset,
/// and the size limit (1023 x 511) beyond which a primitive is not drawn.
/// <para>Attributes are interpolated in 16.16 fixed point from the plane through the three vertices, so a result does not
/// depend on the scan order. Source: psx-spx "GPU Render Polygon / Line / Rectangle Commands", "GPU Rendering Attributes",
/// "GPU Dithering", "Texture Bitmaps".</para>
/// </summary>
public sealed partial class Gpu
{
    // the primitive being drawn
    int _tpX, _tpY, _tpDepth, _clutX, _clutY, _semiMode;
    bool _textured, _raw, _semi, _dither;
    int _winAndU, _winOrU, _winAndV, _winOrV;
    // polyline state: the last vertex and whether it is Gouraud / semi-transparent
    int _plX, _plY, _plR, _plG, _plB, _plWords;
    uint _plCmd;
    uint _plColor;

    static readonly int[] DitherTable =
    [
        -4, 0, -3, 1,
        2, -2, 3, -1,
        -3, 1, -4, 0,
        3, -1, 2, -2,
    ];

    struct Vertex
    {
        public int X, Y, R, G, B, U, V;
    }

    static int Sx(uint w) => ((int)(w << 21)) >> 21;
    static int Sy(uint w) => ((int)(w << 5)) >> 21;

    /// <summary>Sets the texture state of a primitive from a texture page attribute and a CLUT attribute.</summary>
    void SetupTexture(uint page, uint clut)
    {
        _tpX = (int)(page & 0xF) * 64;
        _tpY = (int)((page >> 4) & 1) * 256;
        _tpDepth = (int)((page >> 7) & 3);
        if (_tpDepth == 3) _tpDepth = 2;
        _clutX = (int)(clut & 0x3F) * 16;
        _clutY = (int)((clut >> 6) & 0x1FF);
        NoteClut(_clutX, _clutY, _tpDepth); // the viewers' palettes (Gpu.Inspect.cs)
        int mx = (int)(TexWindow & 0x1F), my = (int)((TexWindow >> 5) & 0x1F), ox = (int)((TexWindow >> 10) & 0x1F), oy = (int)((TexWindow >> 15) & 0x1F);
        _winAndU = ~(mx * 8) & 0xFF; _winOrU = (ox & mx) * 8;
        _winAndV = ~(my * 8) & 0xFF; _winOrV = (oy & my) * 8;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    ushort Texel(int u, int v)
    {
        u = ((u & 0xFF) & _winAndU) | _winOrU;
        v = ((v & 0xFF) & _winAndV) | _winOrV;
        int row = ((_tpY + v) & 511) * VramWidth;
        var vram = Vram;
        switch (_tpDepth)
        {
            case 0:
                {
                    ushort w = vram[row + ((_tpX + (u >> 2)) & 1023)];
                    int idx = (w >> ((u & 3) * 4)) & 0xF;
                    return vram[_clutY * VramWidth + ((_clutX + idx) & 1023)];
                }
            case 1:
                {
                    ushort w = vram[row + ((_tpX + (u >> 1)) & 1023)];
                    int idx = (w >> ((u & 1) * 8)) & 0xFF;
                    return vram[_clutY * VramWidth + ((_clutX + idx) & 1023)];
                }
            default: return vram[row + ((_tpX + u) & 1023)];
        }
    }

    /// <summary>Whether row <paramref name="y"/> is drawn (in 480-line interlace without drawing to the display area, the
    /// field on screen is left alone).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    // GP0(E1h) bit 10 "drawing to display area prohibited" is not modelled: psx-spx gives no rule for it, and skipping the
    // displayed field's lines in 480-line mode striped the BIOS logo (it draws every second field). (unverified)
    static bool RowDrawn(int y) { _ = y; return true; }

    /// <summary>One pixel: texture, modulation, dither, semi-transparency, mask. <paramref name="r"/>..<paramref name="b"/>
    /// are the 8-bit shading colour.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Shade(int x, int y, int r, int g, int b, int u, int v)
    {
        int i = y * VramWidth + x;
        var vram = Vram;
        ushort old = vram[i];
        if (CheckMask && (old & 0x8000) != 0) return;
        int r5, g5, b5;
        bool semi = _semi, mask;
        if (_textured)
        {
            ushort t = Texel(u, v);
            if (t == 0) return;
            semi &= (t & 0x8000) != 0;
            mask = (t & 0x8000) != 0;
            if (_raw)
            {
                r5 = t & 0x1F; g5 = (t >> 5) & 0x1F; b5 = (t >> 10) & 0x1F;
            }
            else
            {
                // texel (5 bits) x colour / 128, as an 8-bit value, then dithered down to 5 bits
                int r8 = (t & 0x1F) * r >> 4, g8 = ((t >> 5) & 0x1F) * g >> 4, b8 = ((t >> 10) & 0x1F) * b >> 4;
                if (_dither) { int d = DitherTable[(y & 3) * 4 + (x & 3)]; r8 += d; g8 += d; b8 += d; }
                r5 = Sat5(r8); g5 = Sat5(g8); b5 = Sat5(b8);
            }
        }
        else
        {
            mask = false;
            if (_dither) { int d = DitherTable[(y & 3) * 4 + (x & 3)]; r += d; g += d; b += d; }
            r5 = Sat5(r); g5 = Sat5(g); b5 = Sat5(b);
        }
        if (semi)
        {
            int br = old & 0x1F, bg = (old >> 5) & 0x1F, bb = (old >> 10) & 0x1F;
            switch (_semiMode)
            {
                case 0: r5 = (br + r5) >> 1; g5 = (bg + g5) >> 1; b5 = (bb + b5) >> 1; break;
                case 1: r5 = Math.Min(31, br + r5); g5 = Math.Min(31, bg + g5); b5 = Math.Min(31, bb + b5); break;
                case 2: r5 = Math.Max(0, br - r5); g5 = Math.Max(0, bg - g5); b5 = Math.Max(0, bb - b5); break;
                default: r5 = Math.Min(31, br + (r5 >> 2)); g5 = Math.Min(31, bg + (g5 >> 2)); b5 = Math.Min(31, bb + (b5 >> 2)); break;
            }
        }
        vram[i] = (ushort)(r5 | g5 << 5 | b5 << 10 | (mask || SetMask ? 0x8000 : 0));
        PixelsDrawn++;
    }

    /// <summary>An 8-bit colour (after dither) to 5 bits, saturated.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Sat5(int c8) => c8 < 0 ? 0 : c8 > 255 ? 31 : c8 >> 3;

    // ------------------------------------------------------------------ polygons

    void Polygon(uint c)
    {
        bool gouraud = (c & 0x10) != 0, quad = (c & 0x08) != 0;
        _textured = (c & 0x04) != 0;
        _semi = (c & 0x02) != 0;
        _raw = (c & 0x01) != 0;
        int n = quad ? 4 : 3;
        Span<Vertex> v = stackalloc Vertex[4];
        int w = 1;
        uint page = TexPage, clut = 0;
        for (int i = 0; i < n; i++)
        {
            uint col = i == 0 || !gouraud ? Fifo[0] : Fifo[w++];
            uint pos = Fifo[w++];
            v[i].X = Sx(pos) + OffsetX;
            v[i].Y = Sy(pos) + OffsetY;
            v[i].R = (int)(col & 0xFF); v[i].G = (int)((col >> 8) & 0xFF); v[i].B = (int)((col >> 16) & 0xFF);
            if (_textured)
            {
                uint uv = Fifo[w++];
                v[i].U = (int)(uv & 0xFF); v[i].V = (int)((uv >> 8) & 0xFF);
                if (i == 0) clut = uv >> 16;
                if (i == 1) page = uv >> 16;
            }
        }
        if (_textured)
        {
            // the polygon's page attribute replaces the page bits of the drawing mode (not dither or display-area drawing)
            TexPage = (TexPage & ~0x9FFu) | (page & 0x9FF);
            SetupTexture(TexPage, clut);
        }
        _semiMode = (int)((TexPage >> 5) & 3);
        _dither = (TexPage & 0x200) != 0 && (gouraud || (_textured && !_raw));
        if (!gouraud)
        {
            for (int i = 1; i < n; i++) { v[i].R = v[0].R; v[i].G = v[0].G; v[i].B = v[0].B; }
        }
        Triangle(v[0], v[1], v[2], gouraud);
        if (quad) Triangle(v[1], v[2], v[3], gouraud);
        if (_hd != null) HdPolygon(v, c);
    }

    void Triangle(Vertex a, Vertex b, Vertex c, bool gouraud)
    {
        int minX = Math.Min(a.X, Math.Min(b.X, c.X)), maxX = Math.Max(a.X, Math.Max(b.X, c.X));
        int minY = Math.Min(a.Y, Math.Min(b.Y, c.Y)), maxY = Math.Max(a.Y, Math.Max(b.Y, c.Y));
        if (maxX - minX > 1023 || maxY - minY > 511) return;
        long area = (long)(b.X - a.X) * (c.Y - a.Y) - (long)(b.Y - a.Y) * (c.X - a.X);
        if (area == 0) return;
        if (area < 0) { (b, c) = (c, b); area = -area; }
        int x0 = Math.Max(minX, DrawX1), x1 = Math.Min(maxX, DrawX2);
        int y0 = Math.Max(minY, DrawY1), y1 = Math.Min(maxY, DrawY2);
        if (x0 > x1 || y0 > y1) return;

        // edge functions E(p) = (v1.x - v0.x)(p.y - v0.y) - (v1.y - v0.y)(p.x - v0.x), positive inside; a pixel on an edge
        // is drawn only for a top edge (horizontal, left to right) or a left edge (going up)
        EdgeSetup(a, b, out long ab0, out long abDx, out long abDy, x0, y0);
        EdgeSetup(b, c, out long bc0, out long bcDx, out long bcDy, x0, y0);
        EdgeSetup(c, a, out long ca0, out long caDx, out long caDy, x0, y0);

        // attribute planes: value(x, y) = value(a) + dx * (x - a.x) + dy * (y - a.y), 16.16
        long bx = b.X - a.X, by = b.Y - a.Y, cx = c.X - a.X, cy = c.Y - a.Y;
        Plane(a.R, b.R, c.R, bx, by, cx, cy, area, out long rdx, out long rdy);
        Plane(a.G, b.G, c.G, bx, by, cx, cy, area, out long gdx, out long gdy);
        Plane(a.B, b.B, c.B, bx, by, cx, cy, area, out long bdx, out long bdy);
        long udx = 0, udy = 0, vdx = 0, vdy = 0;
        if (_textured)
        {
            Plane(a.U, b.U, c.U, bx, by, cx, cy, area, out udx, out udy);
            Plane(a.V, b.V, c.V, bx, by, cx, cy, area, out vdx, out vdy);
        }
        for (int y = y0; y <= y1; y++, ab0 += abDy, bc0 += bcDy, ca0 += caDy)
        {
            if (!RowDrawn(y)) continue;
            long e0 = ab0, e1 = bc0, e2 = ca0;
            long ry = y - a.Y;
            for (int x = x0; x <= x1; x++, e0 += abDx, e1 += bcDx, e2 += caDx)
            {
                if ((e0 | e1 | e2) < 0) continue;
                long rx = x - a.X;
                int r, g, bl;
                if (gouraud)
                {
                    r = Interp(a.R, rdx, rdy, rx, ry); g = Interp(a.G, gdx, gdy, rx, ry); bl = Interp(a.B, bdx, bdy, rx, ry);
                }
                else { r = a.R; g = a.G; bl = a.B; }
                int u = 0, v = 0;
                if (_textured) { u = Interp(a.U, udx, udy, rx, ry); v = Interp(a.V, vdx, vdy, rx, ry); }
                Shade(x, y, r, g, bl, u, v);
            }
        }
    }

    /// <summary>An edge's function at (x0, y0) and its steps, biased by one where the edge is not top-left (so the test is
    /// "not negative" everywhere).</summary>
    static void EdgeSetup(Vertex v0, Vertex v1, out long e, out long dx, out long dy, int x0, int y0)
    {
        long ex = v1.X - v0.X, ey = v1.Y - v0.Y;
        e = ex * (y0 - v0.Y) - ey * (x0 - v0.X);
        dx = -ey;
        dy = ex;
        bool topLeft = (ey == 0 && ex > 0) || ey < 0;
        if (!topLeft) e -= 1;
    }

    static void Plane(int a, int b, int c, long bx, long by, long cx, long cy, long area, out long dx, out long dy)
    {
        long db = b - a, dc = c - a;
        dx = ((db * cy - dc * by) << 16) / area;
        dy = ((dc * bx - db * cx) << 16) / area;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Interp(int a, long dx, long dy, long rx, long ry)
    {
        long v = ((long)a << 16) + dx * rx + dy * ry + 0x8000;
        int r = (int)(v >> 16);
        return r < 0 ? 0 : r > 255 ? 255 : r;
    }

    // ------------------------------------------------------------------ rectangles

    void Rectangle(uint c)
    {
        _textured = (c & 0x04) != 0;
        _semi = (c & 0x02) != 0;
        _raw = (c & 0x01) != 0;
        _dither = false;
        _semiMode = (int)((TexPage >> 5) & 3);
        int w = 1;
        uint pos = Fifo[w++];
        int x = Sx(pos) + OffsetX, y = Sy(pos) + OffsetY;
        int u0 = 0, v0 = 0;
        if (_textured)
        {
            uint uv = Fifo[w++];
            u0 = (int)(uv & 0xFF); v0 = (int)((uv >> 8) & 0xFF);
            SetupTexture(TexPage, uv >> 16);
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
        bool flipX = (TexPage & 0x1000) != 0, flipY = (TexPage & 0x2000) != 0;
        int xs = Math.Max(x, DrawX1), xe = Math.Min(x + width - 1, DrawX2);
        int ys = Math.Max(y, DrawY1), ye = Math.Min(y + height - 1, DrawY2);
        for (int py = ys; py <= ye; py++)
        {
            if (!RowDrawn(py)) continue;
            int dv = py - y;
            int tv = flipY ? v0 - dv : v0 + dv;
            for (int px = xs; px <= xe; px++)
            {
                int du = px - x;
                Shade(px, py, r, g, b, flipX ? u0 - du : u0 + du, tv);
            }
        }
    }

    // ------------------------------------------------------------------ lines

    void Line2(uint c)
    {
        _textured = false;
        _semi = (c & 0x02) != 0;
        _semiMode = (int)((TexPage >> 5) & 3);
        _dither = (TexPage & 0x200) != 0;
        bool gouraud = (c & 0x10) != 0;
        uint c0 = Fifo[0];
        uint p0 = Fifo[1];
        uint c1 = gouraud ? Fifo[2] : c0;
        int at1 = gouraud ? 3 : 2;
        uint p1 = Fifo[at1];
        DrawLine(Sx(p0) + OffsetX, Sy(p0) + OffsetY, c0, Sx(p1) + OffsetX, Sy(p1) + OffsetY, c1);
        if (_hd != null)
        {
            // the enhanced VRAM's line, from precise ends where they came from the GTE (Gpu.Hd.cs)
            HdLineStart(_fifoTag[1], p0);
            HdLineTo(_fifoTag[at1], p1, c0, c1);
        }
    }

    void DrawFirstPolylineSegment()
    {
        uint c = Fifo[0] >> 24;
        Line2(c);
        bool gouraud = (c & 0x10) != 0;
        uint p1 = Fifo[gouraud ? 3 : 2];
        _plX = Sx(p1) + OffsetX; _plY = Sy(p1) + OffsetY;
        uint c1 = gouraud ? Fifo[2] : Fifo[0];
        _plR = (int)(c1 & 0xFF); _plG = (int)((c1 >> 8) & 0xFF); _plB = (int)((c1 >> 16) & 0xFF);
        _plCmd = c;
        _plWords = 0;
        FifoCount = 0;
        InPolyline = true;
    }

    /// <summary>A polyline's next word: a vertex (Gouraud: colour then vertex) or the end mark (5xxx5xxxh where a vertex or
    /// colour would start).</summary>
    void PolylineWord(uint v)
    {
        bool gouraud = (_plCmd & 0x10) != 0;
        if (_plWords == 0 && (v & 0xF000F000) == 0x50005000) { InPolyline = false; return; }
        if (gouraud && _plWords == 0) { _plColor = v; _plWords = 1; return; }
        uint col = gouraud ? _plColor : (uint)(_plR | _plG << 8 | _plB << 16);
        uint prev = (uint)(_plR | _plG << 8 | _plB << 16);
        int nx = Sx(v) + OffsetX, ny = Sy(v) + OffsetY;
        _textured = false;
        _semi = (_plCmd & 0x02) != 0;
        _semiMode = (int)((TexPage >> 5) & 3);
        _dither = (TexPage & 0x200) != 0;
        DrawLine(_plX, _plY, prev, nx, ny, col);
        if (_hd != null) HdLineTo(_pg?.Incoming ?? 0, v, prev, col);
        _plX = nx; _plY = ny;
        if (gouraud) { _plR = (int)(col & 0xFF); _plG = (int)((col >> 8) & 0xFF); _plB = (int)((col >> 16) & 0xFF); }
        _plWords = 0;
    }

    /// <summary>A line from (x0, y0) to (x1, y1), both ends drawn, colours interpolated along it.</summary>
    void DrawLine(int x0, int y0, uint c0, int x1, int y1, uint c1)
    {
        int dx = x1 - x0, dy = y1 - y0;
        if (Math.Abs(dx) > 1023 || Math.Abs(dy) > 511) return;
        int steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
        int r0 = (int)(c0 & 0xFF), g0 = (int)((c0 >> 8) & 0xFF), b0 = (int)((c0 >> 16) & 0xFF);
        int r1 = (int)(c1 & 0xFF), g1 = (int)((c1 >> 8) & 0xFF), b1 = (int)((c1 >> 16) & 0xFF);
        long fx = ((long)x0 << 16) + 0x8000, fy = ((long)y0 << 16) + 0x8000;
        long sx = steps == 0 ? 0 : ((long)dx << 16) / steps, sy = steps == 0 ? 0 : ((long)dy << 16) / steps;
        for (int i = 0; i <= steps; i++)
        {
            int x = (int)(fx >> 16), y = (int)(fy >> 16);
            if (x >= DrawX1 && x <= DrawX2 && y >= DrawY1 && y <= DrawY2 && RowDrawn(y))
            {
                int r = steps == 0 ? r0 : r0 + (r1 - r0) * i / steps;
                int g = steps == 0 ? g0 : g0 + (g1 - g0) * i / steps;
                int b = steps == 0 ? b0 : b0 + (b1 - b0) * i / steps;
                Shade(x, y, r, g, b, 0, 0);
            }
            fx += sx; fy += sy;
        }
    }
}
