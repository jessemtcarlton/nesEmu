namespace SaturnCore;

/// <summary>
/// VDP1, the Saturn's sprite and polygon chip (VDP1 User's Manual ST-013): 512 KB of VRAM holding the command tables, the
/// characters, colour lookup tables and Gouraud tables; two 256 KB frame buffers, one drawn while the other is shown through
/// VDP2's sprite screen; the registers at 25D00000h.
/// <list type="bullet">
/// <item>The command list: normal, scaled (the two-corner form and the zoom-point form) and distorted sprites, polygons,
/// polylines and lines; user clipping (inside or outside), system clipping and local coordinates; the jump modes (next, assign,
/// call, return and their skip forms) and the end bit.</item>
/// <item>Colour modes 0-5 (16-colour bank, 16-colour lookup table, 64 / 128 / 256-colour banks, RGB), transparent dots and the
/// end codes (each disabled by SPD / ECD), character flips; the colour calculations replace, shadow, half-luminance,
/// half-transparency and Gouraud shading (with half-luminance or half-transparency), mesh and MSB-on.</item>
/// <item>Quadrilaterals are drawn as VDP1 draws them, as lines stepped from the left edge (A to D) to the right edge (B to C), so
/// a distorted sprite or polygon leaves no gaps; lines and polylines with one dot per step of the longer axis.</item>
/// <item>The frame buffers with 16- or 8-bit dots, the 1-cycle mode (change every field, the new drawing buffer erased), the
/// manual erase, change and erase-and-change modes, the plot trigger (on PTMR write or at frame change), the erase / write
/// colour and area.</item>
/// <item>Time: a command list is drawn at once, but its end (EDSR, the sprite draw end interrupt) comes after the time the
/// drawing would take, a few states per dot and per command (unverified: an estimate, not measured), so a program that waits
/// for the end of drawing waits.</item>
/// </list>
/// <para>Not yet: the high-speed shrink (HSS), pre-clipping (PCLP) differences, the double-interlace draw line selection, the
/// rotated frame buffer modes (TVM 2 / 3) and HDTV.</para>
/// </summary>
public sealed class Vdp1
{
    public const int VramSize = 512 * 1024, FbWords = 128 * 1024;

    [NonState] readonly SaturnBus _m;
    public readonly byte[] Vram = new byte[VramSize];
    public readonly ushort[] Fb0 = new ushort[FbWords], Fb1 = new ushort[FbWords];
    /// <summary>The buffer being drawn (0 or 1); the other is displayed.</summary>
    public int DrawIndex;
    public ushort Tvmr, Fbcr, Ptmr, Ewdr, Ewlr, Ewrr, Edsr, Lopr, Copr;
    /// <summary>FBCR as it takes effect (updated at each field change).</summary>
    ushort _fbcrLatched;
    bool _fbcrWritten;
    /// <summary>The master clock at which the current drawing ends (0: none in progress).</summary>
    public long DrawEndsAt;
    bool _drawing;
    // clipping and local coordinates
    public int SysClipX = 319, SysClipY = 223, UserX1, UserY1, UserX2 = 319, UserY2 = 223, LocalX, LocalY;

    internal Vdp1(SaturnBus m) => _m = m;

    public ushort[] DrawBuffer => DrawIndex == 0 ? Fb0 : Fb1;
    public ushort[] DisplayBuffer => DrawIndex == 0 ? Fb1 : Fb0;
    public bool EightBitPixels => (Tvmr & 1) != 0;
    public bool TallFrameBuffer => false;

    public void Reset()
    {
        Tvmr = Fbcr = Ptmr = Ewdr = 0;
        Ewlr = 0;
        Ewrr = 0;
        Edsr = Lopr = Copr = 0;
        _fbcrLatched = 0;
        _fbcrWritten = false;
        DrawEndsAt = 0;
        _drawing = false;
        SysClipX = 319; SysClipY = 223;
        UserX1 = UserY1 = 0; UserX2 = 319; UserY2 = 223;
        LocalX = LocalY = 0;
    }

    public bool IsConsistent() => Vram.Length == VramSize && Fb0.Length == FbWords && Fb1.Length == FbWords && DrawIndex is 0 or 1;

    // ------------------------------------------------------------------ CPU access

    public ushort ReadVram16(uint a) { int o = (int)(a & (VramSize - 2)); return (ushort)(Vram[o] << 8 | Vram[o + 1]); }
    public void WriteVram16(uint a, ushort v) { int o = (int)(a & (VramSize - 2)); Vram[o] = (byte)(v >> 8); Vram[o + 1] = (byte)v; }
    public void WriteVram8(uint a, byte v) => Vram[a & (VramSize - 1)] = v;

    public ushort ReadFb16(uint a) => DrawBuffer[(a >> 1) & (FbWords - 1)];
    public void WriteFb16(uint a, ushort v) => DrawBuffer[(a >> 1) & (FbWords - 1)] = v;
    public void WriteFb8(uint a, byte v)
    {
        ref ushort w = ref DrawBuffer[(a >> 1) & (FbWords - 1)];
        w = (a & 1) == 0 ? (ushort)(w & 0xFF | v << 8) : (ushort)(w & 0xFF00 | v);
    }

    public ushort ReadReg16(uint a) => (a & 0x1E) switch
    {
        0x10 => Edsr,
        0x12 => Lopr,
        0x14 => Copr,
        0x16 => (ushort)(0x1000 | (Ptmr & 3) << 8 | (_fbcrLatched & 0x1F) << 3 & 0xF8 | (Tvmr & 0xF)),
        _ => 0,
    };

    public void WriteReg16(uint a, ushort v)
    {
        switch (a & 0x1E)
        {
            case 0x00: Tvmr = (ushort)(v & 0xF); break;
            case 0x02: Fbcr = (ushort)(v & 0x1F); _fbcrWritten = true; break;
            case 0x04:
                Ptmr = (ushort)(v & 3);
                if (Ptmr == 1) StartDrawing();
                break;
            case 0x06: Ewdr = v; break;
            case 0x08: Ewlr = v; break;
            case 0x0A: Ewrr = v; break;
            case 0x0C: // ENDR: drawing stops
                if (_drawing) { _drawing = false; DrawEndsAt = 0; Edsr |= 2; }
                break;
        }
    }

    // ------------------------------------------------------------------ frame change (at V-blank-in, or as V-blank ends)

    /// <summary>The field change at V-blank-in (called by the machine): FBCR as written by then takes effect; the 1-cycle mode
    /// changes the buffers here (the new drawing buffer erased) and the manual erase erases the displayed one.</summary>
    public void VBlankIn()
    {
        Latch();
        bool fcm = (_fbcrLatched & 2) != 0, fct = (_fbcrLatched & 1) != 0;
        if (!fcm) Change(eraseDrawing: true);             // 1-cycle mode
        else if (!fct) Erase(DisplayBuffer);             // manual erase
    }

    /// <summary>The end of V-blank, before the V-blank-out interrupt (called by the machine): the manual change (FCM and FCT 1),
    /// with the displayed buffer erased first when VBE is 1 (erase and change). The VDP1 manual has erase and change set just
    /// after the V-blank-in interrupt, the erase during that V-blank, and "at the end of V-blank, erase/write is interrupted and
    /// the frame is changed"; a manual change is made "in the next specified field"; FBCR written after V-blank-in takes effect
    /// here ("updated at the time of a field change"). SimCity 2000 and Quake (erase and change) and Alone in the Dark (change)
    /// start drawing in the next field and wait for EDSR's CEF, which a change at the following V-blank-in cleared first; the
    /// 1-cycle mode stays at V-blank-in, where Battle Arena Toshinden needs it (the split is from these games: unverified).</summary>
    public void VBlankOut()
    {
        Latch();
        bool fcm = (_fbcrLatched & 2) != 0, fct = (_fbcrLatched & 1) != 0, vbe = (Tvmr & 8) != 0;
        if (!(fcm && fct)) return;
        if (vbe) Erase(DisplayBuffer);
        Change(eraseDrawing: false);
        _fbcrLatched &= unchecked((ushort)~1); // the trigger counts for one frame
    }

    void Latch()
    {
        if (_fbcrWritten) { _fbcrLatched = Fbcr; _fbcrWritten = false; }
    }

    void Change(bool eraseDrawing)
    {
        DrawIndex ^= 1;
        if (eraseDrawing) Erase(DrawBuffer);
        // the previous drawing's status moves to "before"
        Edsr = (ushort)((Edsr & 2) != 0 ? 1 : 0);
        Lopr = Copr;
        if (Ptmr == 2) StartDrawing();
    }

    void Erase(ushort[] fb)
    {
        bool eight = EightBitPixels;
        int unit = eight ? 16 : 8;
        int x1 = ((Ewlr >> 9) & 0x3F) * unit, y1 = Ewlr & 0x1FF;
        int x3 = ((Ewrr >> 9) & 0x7F) * unit, y3 = Ewrr & 0x1FF;
        int w = 512;
        x1 = eight ? x1 >> 1 : x1;
        x3 = eight ? x3 >> 1 : x3;
        for (int y = y1; y <= Math.Min(y3, 255); y++)
            for (int x = x1; x < Math.Min(x3, w); x++)
                fb[y * w + x] = Ewdr;
    }

    // ------------------------------------------------------------------ the command list

    internal void Run(long now)
    {
        if (_drawing && now >= DrawEndsAt)
        {
            _drawing = false;
            Edsr |= 2;
            _m.Scu.Raise(Scu.IrqSpriteEnd);
        }
    }

    /// <summary>Statistics of the last list: commands and dots drawn.</summary>
    public int LastCommands, LastDots;

    void StartDrawing()
    {
        Edsr &= unchecked((ushort)~2);
        _dots = 0;
        int commands = 0;
        int addr = 0;
        int ret = -1;
        for (int guard = 0; guard < 20000; guard++)
        {
            Copr = (ushort)(addr >> 3);
            ushort ctrl = V16(addr);
            if ((ctrl & 0x8000) != 0) break;
            commands++;
            int jp = (ctrl >> 12) & 7;
            if ((jp & 4) == 0) Command(addr, ctrl);
            int link = V16(addr + 2) << 3;
            switch (jp & 3)
            {
                case 0: addr += 32; break;
                case 1: addr = link; break;
                case 2: if (ret < 0) ret = addr + 32; addr = link; break;
                default: if (ret >= 0) { addr = ret; ret = -1; } else addr += 32; break;
            }
            addr &= VramSize - 1;
        }
        LastCommands = commands;
        LastDots = _dots;
        _drawing = true;
        DrawEndsAt = _m.Now + 200 + commands * 40L + _dots * 2L;
    }

    [NonState] int _dots;

    ushort V16(int a) { a &= VramSize - 2; return (ushort)(Vram[a] << 8 | Vram[a + 1]); }
    static int Coord(ushort v) => (short)(v << 3) >> 3;

    void Command(int a, ushort ctrl)
    {
        int comm = ctrl & 15;
        switch (comm)
        {
            case 0: NormalSprite(a, ctrl); break;
            case 1: ScaledSprite(a, ctrl); break;
            case 2: case 3: DistortedSprite(a, ctrl); break;
            case 4: Polygon(a); break;
            case 5: case 7: Polyline(a); break;
            case 6: Line(a); break;
            case 8: case 11:
                UserX1 = V16(a + 0x0C) & 0x3FF; UserY1 = V16(a + 0x0E) & 0x1FF;
                UserX2 = V16(a + 0x14) & 0x3FF; UserY2 = V16(a + 0x16) & 0x1FF;
                break;
            case 9:
                SysClipX = V16(a + 0x14) & 0x3FF; SysClipY = V16(a + 0x16) & 0x1FF;
                break;
            case 10:
                LocalX = Coord(V16(a + 0x0C)); LocalY = Coord(V16(a + 0x0E));
                break;
        }
    }

    // a point of a command: vertex n (A 0 .. D 3) plus the local coordinates
    (int X, int Y) Vertex(int a, int n) => (Coord(V16(a + 0x0C + n * 4)) + LocalX, Coord(V16(a + 0x0E + n * 4)) + LocalY);

    void NormalSprite(int a, ushort ctrl)
    {
        var (x, y) = Vertex(a, 0);
        ushort size = V16(a + 0x0A);
        int w = ((size >> 8) & 0x3F) * 8, h = size & 0xFF;
        if (w == 0 || h == 0) return;
        Quad(a, ctrl, x, y, x + w - 1, y, x + w - 1, y + h - 1, x, y + h - 1, true);
    }

    void ScaledSprite(int a, ushort ctrl)
    {
        int zp = (ctrl >> 8) & 15;
        ushort size = V16(a + 0x0A);
        if (((size >> 8) & 0x3F) == 0 || (size & 0xFF) == 0) return;
        int x0, y0, x1, y1;
        if (zp == 0)
        {
            (x0, y0) = Vertex(a, 0);
            (x1, y1) = Vertex(a, 2);
        }
        else
        {
            var (zx, zy) = Vertex(a, 0);
            int dw = Coord(V16(a + 0x10)), dh = Coord(V16(a + 0x12));
            int hx = zp & 3, vy = (zp >> 2) & 3;
            x0 = hx switch { 2 => zx - dw / 2, 3 => zx - dw, _ => zx };
            y0 = vy switch { 2 => zy - dh / 2, 3 => zy - dh, _ => zy };
            x1 = x0 + dw;
            y1 = y0 + dh;
        }
        Quad(a, ctrl, x0, y0, x1, y0, x1, y1, x0, y1, true);
    }

    void DistortedSprite(int a, ushort ctrl)
    {
        var (ax, ay) = Vertex(a, 0); var (bx, by) = Vertex(a, 1); var (cx, cy) = Vertex(a, 2); var (dx, dy) = Vertex(a, 3);
        Quad(a, ctrl, ax, ay, bx, by, cx, cy, dx, dy, true);
    }

    void Polygon(int a)
    {
        var (ax, ay) = Vertex(a, 0); var (bx, by) = Vertex(a, 1); var (cx, cy) = Vertex(a, 2); var (dx, dy) = Vertex(a, 3);
        Quad(a, 0, ax, ay, bx, by, cx, cy, dx, dy, false);
    }

    void Polyline(int a)
    {
        var p = new (int X, int Y)[4];
        for (int i = 0; i < 4; i++) p[i] = Vertex(a, i);
        var g = Gouraud(a);
        for (int i = 0; i < 4; i++)
        {
            int j = (i + 1) & 3;
            DrawLine(a, p[i].X, p[i].Y, p[j].X, p[j].Y, false, 0, 0, 0, g?[i] ?? 0, g?[j] ?? 0, g != null);
        }
    }

    void Line(int a)
    {
        var (ax, ay) = Vertex(a, 0); var (bx, by) = Vertex(a, 1);
        var g = Gouraud(a);
        DrawLine(a, ax, ay, bx, by, false, 0, 0, 0, g?[0] ?? 0, g?[1] ?? 0, g != null);
    }

    /// <summary>The four Gouraud colours (RGB 5:5:5) of a command, when its colour calculation uses Gouraud shading.</summary>
    int[]? Gouraud(int a)
    {
        int pmod = V16(a + 4);
        if ((pmod & 4) == 0) return null;
        int g = V16(a + 0x1C) << 3;
        return [V16(g), V16(g + 2), V16(g + 4), V16(g + 6)];
    }

    /// <summary>Draws a quadrilateral A B C D as lines from the left edge A-D to the right edge B-C, the texture's rows
    /// following the left edge and its columns the lines.</summary>
    void Quad(int a, ushort ctrl, int ax, int ay, int bx, int by, int cx, int cy, int dx, int dy, bool textured)
    {
        int tw = 0, th = 0;
        if (textured)
        {
            ushort size = V16(a + 0x0A);
            tw = ((size >> 8) & 0x3F) * 8;
            th = size & 0xFF;
        }
        int len = Math.Max(Math.Max(Math.Abs(dy - ay), Math.Abs(dx - ax)), Math.Max(Math.Abs(cy - by), Math.Abs(cx - bx)));
        int steps = len + 1;
        var g = Gouraud(a);
        bool hflip = (ctrl & 0x10) != 0, vflip = (ctrl & 0x20) != 0;
        for (int i = 0; i < steps; i++)
        {
            int lx = Lerp(ax, dx, i, len), ly = Lerp(ay, dy, i, len);
            int rx = Lerp(bx, cx, i, len), ry = Lerp(by, cy, i, len);
            int v = textured ? (len == 0 ? 0 : (int)((long)i * (th - 1) * 2 + len) / (2 * len)) : 0;
            if (vflip) v = th - 1 - v;
            int gl = 0, gr = 0;
            if (g != null) { gl = LerpRgb(g[0], g[3], i, len); gr = LerpRgb(g[1], g[2], i, len); }
            DrawLine(a, lx, ly, rx, ry, textured, tw, v, hflip ? 1 : 0, gl, gr, g != null);
        }
    }

    static int Lerp(int a, int b, int i, int n) => n == 0 ? a : a + (int)(((long)(b - a) * i * 2 + (b >= a ? n : -n)) / (2 * n));

    static int LerpRgb(int a, int b, int i, int n)
    {
        int r = Lerp(a & 31, b & 31, i, n), g = Lerp((a >> 5) & 31, (b >> 5) & 31, i, n), bl = Lerp((a >> 10) & 31, (b >> 10) & 31, i, n);
        return r | g << 5 | bl << 10;
    }

    /// <summary>One line of dots from (x0, y0) to (x1, y1); for a textured line the texture row <paramref name="v"/> is read
    /// from column 0 to <paramref name="tw"/> - 1 along it (reversed when <paramref name="hflip"/> is 1).</summary>
    void DrawLine(int a, int x0, int y0, int x1, int y1, bool textured, int tw, int v, int hflip, int g0, int g1, bool gouraud)
    {
        int pmod = V16(a + 4);
        int colr = V16(a + 6);
        int src = V16(a + 8) << 3;
        int mode = (pmod >> 3) & 7;
        bool spd = (pmod & 0x40) != 0, ecd = (pmod & 0x80) != 0;
        int adx = Math.Abs(x1 - x0), ady = Math.Abs(y1 - y0);
        int n = Math.Max(adx, ady);
        int ends = 0;
        // a line wholly outside the system clip is skipped
        if (Math.Max(x0, x1) < 0 || Math.Max(y0, y1) < 0 || Math.Min(x0, x1) > SysClipX || Math.Min(y0, y1) > SysClipY) return;
        for (int i = 0; i <= n; i++)
        {
            int x = Lerp(x0, x1, i, n), y = Lerp(y0, y1, i, n);
            int colour;
            bool transparent = false;
            if (textured)
            {
                int u = n == 0 ? 0 : (int)(((long)i * (tw - 1) * 2 + n) / (2 * n));
                if (hflip != 0) u = tw - 1 - u;
                int raw = TextureDot(mode, src, tw, u, v, colr, out int code, out bool endCode);
                if (endCode && !ecd)
                {
                    if (++ends >= 2) break;
                    continue;
                }
                if (code == 0 && !spd) transparent = true;
                colour = raw;
            }
            else colour = colr;
            if (transparent) continue;
            int gc = gouraud ? LerpRgb(g0, g1, i, n) : 0;
            Plot(x, y, colour, pmod, gc, gouraud);
        }
    }

    int TextureDot(int mode, int src, int tw, int u, int v, int colr, out int code, out bool endCode)
    {
        int i = v * tw + u;
        switch (mode)
        {
            case 0:
                {
                    byte b = Vram[(src + (i >> 1)) & (VramSize - 1)];
                    code = (i & 1) == 0 ? b >> 4 : b & 15;
                    endCode = code == 15;
                    return (colr & 0xFFF0) | code;
                }
            case 1:
                {
                    byte b = Vram[(src + (i >> 1)) & (VramSize - 1)];
                    code = (i & 1) == 0 ? b >> 4 : b & 15;
                    endCode = code == 15;
                    return V16((colr << 3) + code * 2);
                }
            case 2: code = Vram[(src + i) & (VramSize - 1)]; endCode = code == 0xFF; return (colr & 0xFFC0) | (code & 0x3F);
            case 3: code = Vram[(src + i) & (VramSize - 1)]; endCode = code == 0xFF; return (colr & 0xFF80) | (code & 0x7F);
            case 4: code = Vram[(src + i) & (VramSize - 1)]; endCode = code == 0xFF; return (colr & 0xFF00) | code;
            default:
                {
                    int c = V16(src + i * 2);
                    endCode = c == 0x7FFF;
                    // an RGB dot is transparent when its MSB is clear (code 0 with the MSB clear: 0000h)
                    code = (c & 0x8000) != 0 ? 1 : c == 0 ? 0 : c;
                    return c;
                }
        }
    }

    /// <summary>Writes one dot with the command's clipping, mesh and colour calculation.</summary>
    void Plot(int x, int y, int colour, int pmod, int gouraudColour, bool gouraud)
    {
        if (x < 0 || y < 0 || x > SysClipX || y > SysClipY) return;
        if ((pmod & 0x400) != 0)
        {
            bool inside = x >= UserX1 && x <= UserX2 && y >= UserY1 && y <= UserY2;
            bool outsideMode = (pmod & 0x200) != 0;
            if (inside == outsideMode) return;
        }
        if ((pmod & 0x100) != 0 && ((x ^ y) & 1) != 0) return;
        bool eight = EightBitPixels;
        int w = eight ? 1024 : 512;
        if (x >= w || y >= 256) return;
        var fb = DrawBuffer;
        _dots++;
        if (eight)
        {
            int o = y * w + x;
            ref ushort word = ref fb[o >> 1];
            byte b = (byte)colour;
            word = (o & 1) == 0 ? (ushort)(word & 0xFF | b << 8) : (ushort)(word & 0xFF00 | b);
            return;
        }
        ref ushort d = ref fb[y * w + x];
        if ((pmod & 0x8000) != 0) { d |= 0x8000; return; } // MSB on: only the MSB is written
        int cc = pmod & 7;
        bool rgb = (colour & 0x8000) != 0;
        if (gouraud && rgb) colour = ApplyGouraud(colour, gouraudColour);
        switch (cc)
        {
            case 1: // shadow: the background's luminance halved, when it is RGB
                if ((d & 0x8000) != 0) d = (ushort)(0x8000 | Half(d));
                return;
            case 2: case 6:
                d = rgb ? (ushort)(0x8000 | Half(colour)) : (ushort)colour;
                return;
            case 3: case 7:
                d = rgb && (d & 0x8000) != 0 ? (ushort)(0x8000 | Average(colour, d)) : (ushort)colour;
                return;
            default:
                d = (ushort)colour;
                return;
        }
    }

    static int Half(int c) => ((c & 0x7BDE) >> 1);
    static int Average(int a, int b) => (((a & 0x7BDE) >> 1) + ((b & 0x7BDE) >> 1)) & 0x7FFF;

    /// <summary>Gouraud: each component plus the shading value minus 16, held in 0-31.</summary>
    static int ApplyGouraud(int c, int g)
    {
        int r = Math.Clamp((c & 31) + (g & 31) - 16, 0, 31);
        int gg = Math.Clamp(((c >> 5) & 31) + ((g >> 5) & 31) - 16, 0, 31);
        int b = Math.Clamp(((c >> 10) & 31) + ((g >> 10) & 31) - 16, 0, 31);
        return 0x8000 | b << 10 | gg << 5 | r;
    }
}
