using System.Runtime.CompilerServices;

namespace SaturnCore;

/// <summary>
/// VDP2, the Saturn's background and compositing chip (VDP2 User's Manual ST-058): 512 KB of VRAM, 4 KB of colour RAM, the
/// registers at 25F80000h, and a picture made a line at a time from the four normal scroll screens NBG0-NBG3, the rotation
/// screen RBG0 and VDP1's sprite frame buffer.
/// <list type="bullet">
/// <item>Scroll screens in the cell format (1- and 2-word pattern names, 1x1 and 2x2 characters, the character-number
/// supplement, flips, plane sizes and the nine-bit map selection of Table 4.8) and the bitmap format (the four sizes, the map
/// offset as boundary, the bitmap palette number); 16, 256 and 2048 colours, RGB 5:5:5 and RGB 8:8:8.</item>
/// <item>NBG0 / NBG1 scroll with fractions and horizontal and vertical coordinate increments (reduction), line scroll (the
/// table's horizontal and vertical values added to the registers', its increment replacing theirs; 1, 2, 4 or 8 lines an entry)
/// and vertical cell scroll; NBG2 / NBG3 integer scroll.</item>
/// <item>RBG0 with rotation parameter A or B (RPMD 0 / 1; 2 and 3 take A), the parameter table read each line, the
/// coefficient table (kx / ky, kx, ky or Px by KTCTL's mode, 1- or 2-word data, the transparency bit) and the screen-over
/// modes.</item>
/// <item>Colour RAM modes 0 (1024 colours of 5:5:5), 1 (2048 of 5:5:5) and 2 (1024 of 8:8:8), the colour RAM address offset
/// of each screen; transparent dots and the transparent-display bits.</item>
/// <item>Priority numbers (per screen, special priority per character), colour calculation between the top and second
/// screen (by ratio, chosen by the top screen, or by addition; per screen, per character or by the colour's MSB), the back
/// screen (one colour or one per line), the colour offsets A and B.</item>
/// <item>The windows W0 and W1 (rectangles, or with a line window table) with inside / outside and AND / OR, as transparency
/// windows on each screen and as the colour-calculation window.</item>
/// <item>The sprite screen with its 16 sprite types, the mixed palette / RGB colour mode, priorities and colour-calculation
/// ratios from the sprite registers.</item>
/// <item>TV modes: 320, 352, 640 and 704 dots; 224, 240 and 256 lines; non-interlace and double-density interlace (fields
/// drawn on alternate lines).</item>
/// </list>
/// <para>Not yet: mosaic, the sprite window and shadows, line colour screen insertion, gradation, the per-dot special
/// priority and colour-calculation modes, RBG1, the rotation parameter window, and the VRAM cycle pattern registers' limits
/// (every screen reads what it needs). See docs/site/cores/saturn.md.</para>
/// </summary>
public sealed partial class Vdp2
{
    public const int VramSize = 512 * 1024, CramWords = 2048, MaxWidth = 704, MaxHeight = 512;

    [NonState] readonly SaturnBus _m;
    public readonly byte[] Vram = new byte[VramSize];
    public readonly ushort[] Cram = new ushort[CramWords];
    /// <summary>The registers, by word (25F80000h-25F8011Fh).</summary>
    public readonly ushort[] Regs = new ushort[0x90];
    public bool VBlank, HBlank, OddField;

    /// <summary>The finished picture, 0x00RRGGBB, <see cref="Width"/> by <see cref="Height"/> (stride <see cref="MaxWidth"/>).</summary>
    [NonState] public readonly int[] Frame = new int[MaxWidth * MaxHeight];
    /// <summary>The picture being drawn (swapped into <see cref="Frame"/> at V-blank).</summary>
    [NonState] int[] _draw = new int[MaxWidth * MaxHeight];
    [NonState] public int Width = 320, Height = 224;

    internal Vdp2(SaturnBus m) => _m = m;

    public void Reset()
    {
        Array.Clear(Regs);
        VBlank = HBlank = OddField = false;
    }

    public bool IsConsistent() => Vram.Length == VramSize && Cram.Length == CramWords && Regs.Length == 0x90;

    public void AfterStateLoad() { }

    // ------------------------------------------------------------------ registers and memories

    ushort R(int byteOffset) => Regs[byteOffset >> 1];

    public int DotsWide => (R(0) & 7) switch { 0 => 320, 1 => 352, 2 => 640, 3 => 704, 4 => 320, 5 => 352, 6 => 640, _ => 704 };
    /// <summary>Lines in a field: 224, 240 or 256 (256 on PAL only).</summary>
    public int VisibleLines => ((R(0) >> 4) & 3) switch { 0 => 224, 1 => 240, _ => _m.Pal ? 256 : 240 };
    public bool DoubleInterlace => ((R(0) >> 6) & 3) == 3;
    public bool HiRes => (R(0) & 2) != 0;

    public ushort ReadReg16(uint a)
    {
        int r = (int)(a & 0x1FE);
        switch (r)
        {
            case 0x04: // TVSTAT
                // ODD is the field in the interlace modes and "always 1" in the non-interlace mode (VDP2 manual, TVSTAT)
                return (ushort)((VBlank ? 8 : 0) | (HBlank ? 4 : 0) | (OddField || ((R(0) >> 6) & 3) < 2 ? 2 : 0) | (_m.Pal ? 1 : 0));
            case 0x06: return (ushort)(Regs[3] & 0x8000); // VRSIZE: version 0
            case 0x08: return (ushort)(Math.Clamp((_m.Now - _m.FrameStart) % _m.LineStates / 4, 0, 1023) << (HiRes ? 0 : 1));
            case 0x0A: return (ushort)_m.Line;
            default: return r < 0x120 ? Regs[r >> 1] : (ushort)0;
        }
    }

    public void WriteReg16(uint a, ushort v)
    {
        int r = (int)(a & 0x1FE);
        if (r < 0x120) Regs[r >> 1] = v;
    }

    public ushort ReadVram16(uint a) { int o = (int)(a & (VramSize - 2)); return (ushort)(Vram[o] << 8 | Vram[o + 1]); }
    public void WriteVram16(uint a, ushort v) { int o = (int)(a & (VramSize - 2)); Vram[o] = (byte)(v >> 8); Vram[o + 1] = (byte)v; }
    public void WriteVram8(uint a, byte v) => Vram[a & (VramSize - 1)] = v;
    public ushort ReadCram16(uint a) => Cram[(a >> 1) & (CramWords - 1)];
    public void WriteCram16(uint a, ushort v)
    {
        // modes 0 writes one bank of 1024 words (the second mirrors it; unverified), 1 and 2 use all 2048
        int i = (int)(a >> 1) & (CramWords - 1);
        if (CramMode == 0) i &= 0x3FF;
        Cram[i] = v;
        if (CramMode == 0) Cram[i + 0x400] = v;
    }

    int CramMode => (R(0x0E) >> 12) & 3;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    ushort V16(int a) { a &= VramSize - 2; return (ushort)(Vram[a] << 8 | Vram[a + 1]); }
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint V32(int a) => (uint)(V16(a) << 16 | V16(a + 2));

    /// <summary>The colour of a colour RAM index (after the screen's offset), 0x00RRGGBB, and its MSB.</summary>
    int CramColour(int index, out bool msb)
    {
        switch (CramMode)
        {
            case 2:
                {
                    int i = (index & 0x3FF) * 2;
                    ushort hi = Cram[i], lo = Cram[i + 1];
                    msb = (hi & 0x8000) != 0;
                    // bits 23-16 blue, 15-8 green, 7-0 red
                    return (lo & 0xFF) << 16 | (lo & 0xFF00) | (hi & 0xFF);
                }
            case 1:
                {
                    ushort c = Cram[index & 0x7FF];
                    msb = (c & 0x8000) != 0;
                    return Rgb555(c);
                }
            default:
                {
                    ushort c = Cram[index & 0x3FF];
                    msb = (c & 0x8000) != 0;
                    return Rgb555(c);
                }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Rgb555(int c)
    {
        int r = c & 31, g = (c >> 5) & 31, b = (c >> 10) & 31;
        return (r << 3 | r >> 2) << 16 | (g << 3 | g >> 2) << 8 | (b << 3 | b >> 2);
    }

    // ------------------------------------------------------------------ per-line layers

    /// <summary>The layers of one line: colour, priority (0: nothing), colour-calculation ratio (bit 7: enabled for this dot).</summary>
    [NonState] readonly int[][] _col = [new int[MaxWidth], new int[MaxWidth], new int[MaxWidth], new int[MaxWidth], new int[MaxWidth], new int[MaxWidth]];
    [NonState] readonly byte[][] _pri = [new byte[MaxWidth], new byte[MaxWidth], new byte[MaxWidth], new byte[MaxWidth], new byte[MaxWidth], new byte[MaxWidth]];
    [NonState] readonly byte[][] _cc = [new byte[MaxWidth], new byte[MaxWidth], new byte[MaxWidth], new byte[MaxWidth], new byte[MaxWidth], new byte[MaxWidth]];
    /// <summary>Layer numbers, in the order that wins a priority tie (unverified: sprite, RBG0, NBG0, NBG1, NBG2, NBG3).</summary>
    public const int LSprite = 0, LRbg0 = 1, LNbg0 = 2, LNbg1 = 3, LNbg2 = 4, LNbg3 = 5;

    /// <summary>Draws a visible line (the field's line number) into the picture.</summary>
    public void DrawLine(int line)
    {
        int w = DotsWide;
        bool dbl = DoubleInterlace;
        int outY = dbl ? line * 2 + (OddField ? 1 : 0) : line;
        if (outY >= MaxHeight) return;
        var dst = _draw.AsSpan(outY * MaxWidth, w);
        int back = BackColour(line);
        if ((R(0) & 0x8000) == 0)
        {
            // display off: the border colour (the back screen when BDCLMD is set, black otherwise)
            dst.Fill((R(0) & 0x100) != 0 ? back : 0);
            return;
        }
        int vline = dbl ? outY : line;
        for (int l = 0; l < 6; l++) _pri[l].AsSpan(0, w).Clear();
        ushort bgon = R(0x20);
        if ((bgon & 0x10) != 0) DrawRotation(vline, w);
        int access = CycleAccess();
        for (int n = 0; n < 4; n++)
            if ((bgon >> n & 1) != 0 && (access >> n & 0x11) != 0) DrawNormal(n, vline, w);
        DrawSprites(vline, w);
        Compose(dst, line, w, back);
    }

    /// <summary>At V-blank-in: the finished picture becomes visible, and the next field starts.</summary>
    public void FrameDone()
    {
        Width = DotsWide;
        Height = DoubleInterlace ? VisibleLines * 2 : VisibleLines;
        _draw.AsSpan(0, MaxWidth * Height).CopyTo(Frame);
        if (DoubleInterlace || ((R(0) >> 6) & 3) == 2) OddField = !OddField;
        else OddField = false;
    }

    int BackColour(int line)
    {
        int a = ((R(0xAC) & 7) << 16 | R(0xAE)) << 1;
        if ((R(0xAC) & 0x8000) != 0) a += line * 2;
        return Rgb555(V16(a));
    }

    // ------------------------------------------------------------------ normal scroll screens

    /// <summary>Which normal screens the VRAM cycle patterns (CYCA0-CYCB1) give an access: bit n for NBGn's pattern name
    /// data (codes 0-3), bit 4 + n for its character pattern data (codes 4-7). A screen with neither is not drawn: the VDP2
    /// manual has a screen read its data only in the cycles the patterns give it (Mega Man X4 turns on NBG1-3 with no access
    /// at all while NBG0 shows a 16M-colour movie). Timing within the patterns is not modelled, and patterns left all zero
    /// (as at power on) give every screen access (unverified).</summary>
    int CycleAccess()
    {
        int set = 0;
        bool any = false;
        for (int r = 0x10; r <= 0x1E; r += 2)
        {
            int v = R(r);
            any |= v != 0;
            for (int k = 0; k < 4; k++)
            {
                int code = v >> (12 - 4 * k) & 0xF;
                if (code < 8) set |= code < 4 ? 1 << code : 0x10 << (code - 4);
            }
        }
        return any ? set : 0xFF;
    }

    /// <summary>The colour count code of a screen: 0 16, 1 256, 2 2048, 3 32K RGB, 4 16M RGB.</summary>
    int ColourCount(int n) => n switch
    {
        0 => (R(0x28) >> 4) & 7,
        1 => (R(0x28) >> 12) & 3,
        2 => (R(0x2A) >> 1) & 1,
        3 => (R(0x2A) >> 5) & 1,
        _ => (R(0x2A) >> 12) & 7,
    };

    static readonly int[] CellBytes = [32, 64, 128, 128, 256, 256, 256, 256];

    void DrawNormal(int n, int vline, int w)
    {
        int layer = LNbg0 + n;
        int pri = n switch { 0 => R(0xF8) & 7, 1 => (R(0xF8) >> 8) & 7, 2 => R(0xFA) & 7, _ => (R(0xFA) >> 8) & 7 };
        if (pri == 0) return;
        var col = _col[layer];
        var pr = _pri[layer];
        var cc = _cc[layer];
        int ccEnable = (R(0xEC) >> n) & 1;
        int ratio = n switch { 0 => R(0x108) & 31, 1 => (R(0x108) >> 8) & 31, 2 => R(0x10A) & 31, _ => (R(0x10A) >> 8) & 31 };
        int ccMode = (R(0xEE) >> (n * 2)) & 3;
        int priMode = (R(0xEA) >> (n * 2)) & 3;
        int craof = ((R(0xE4) >> (n * 4)) & 7) << 8;
        bool tpon = (R(0x20) >> (8 + n) & 1) != 0;
        int count = ColourCount(n);
        bool bitmap = n < 2 && (R(0x28) >> (n * 8 + 1) & 1) != 0;

        // scroll and increments (16.16 fixed point)
        long sx, sy, zx, zy;
        if (n < 2)
        {
            int b = 0x70 + n * 0x10;
            sx = (long)(R(b) & 0x7FF) << 16 | (long)(R(b + 2) & 0xFF00);
            sy = (long)(R(b + 4) & 0x7FF) << 16 | (long)(R(b + 6) & 0xFF00);
            zx = (long)(R(b + 8) & 7) << 16 | (long)(R(b + 10) & 0xFF00);
            zy = (long)(R(b + 12) & 7) << 16 | (long)(R(b + 14) & 0xFF00);
            if (zx == 0) zx = 0x10000; // registers left at zero show the screen unscaled (unverified)
            if (zy == 0) zy = 0x10000;
        }
        else
        {
            int b = 0x90 + (n - 2) * 4;
            sx = (long)(R(b) & 0x7FF) << 16;
            sy = (long)(R(b + 2) & 0x7FF) << 16;
            zx = zy = 0x10000;
        }
        long y = sy + vline * zy;
        bool vcell = false;
        int vcellBase = 0;
        if (n < 2)
        {
            int scr = R(0x9A) >> (n * 8);
            if ((scr & 0x0E) != 0)
            {
                int interval = 1 << ((scr >> 4) & 3);
                int entry = vline / interval;
                int entrySize = ((scr & 2) != 0 ? 4 : 0) + ((scr & 4) != 0 ? 4 : 0) + ((scr & 8) != 0 ? 4 : 0);
                int a = ((R(0xA0 + n * 4) & 7) << 16 | R(0xA2 + n * 4)) << 1;
                a += entry * entrySize;
                if ((scr & 2) != 0) { sx += SignedScroll(V32(a)); a += 4; }
                if ((scr & 4) != 0) { y = sy + SignedScroll(V32(a)) + (long)(vline % interval) * zy; a += 4; }
                if ((scr & 8) != 0) { zx = (long)(V32(a) & 0x0007FF00); if (zx == 0) zx = 0x10000; }
            }
            if ((scr & 1) != 0)
            {
                vcell = true;
                vcellBase = ((R(0x9C) & 7) << 16 | R(0x9E)) << 1;
            }
        }
        bool both = (R(0x9A) & 0x101) == 0x101;
        var win = Window(n < 2 ? 0xD0 : 0xD2, n & 1, vline, w);
        for (int h = 0; h < w; h++)
        {
            if (win[h]) continue;
            long x = sx + h * zx;
            long yy = y;
            if (vcell)
            {
                int column = (int)(x >> 19);
                int a = vcellBase + (both ? column * 8 + n * 4 : column * 4);
                yy += SignedScroll(V32(a));
            }
            int px = (int)(x >> 16), py = (int)(yy >> 16);
            int dot, palette, spr = 0, scc = 0;
            bool rgb;
            if (bitmap) dot = BitmapDot(n, count, px, py, out palette, out rgb);
            else dot = CellDot(n, count, px, py, out palette, out spr, out scc, out rgb);
            if (dot < 0) continue;
            int c;
            bool msb;
            if (rgb)
            {
                if (count == 4) { c = (int)((uint)dot & 0xFFFFFF); c = (c & 0xFF) << 16 | (c & 0xFF00) | (c >> 16 & 0xFF); msb = true; }
                else { c = Rgb555(dot); msb = true; }
            }
            else
            {
                if (dot == 0 && !tpon) continue;
                c = CramColour(craof + palette + dot, out msb);
            }
            col[h] = c;
            int p = pri;
            if (priMode == 1) p = (p & 6) | spr;
            if (p == 0) continue;
            pr[h] = (byte)p;
            bool doCc = ccEnable != 0 && ccMode switch { 1 => scc != 0, 3 => msb, _ => true };
            cc[h] = (byte)(ratio | (doCc ? 0x80 : 0));
        }
    }

    /// <summary>A scroll value from a table: integer bits 26-16 (signed), fraction 15-8.</summary>
    static long SignedScroll(uint v) => ((long)(int)(v << 5) >> 5) & ~0xFFL;

    /// <summary>A dot of a cell-format screen: the dot value (or an RGB colour), the palette base, the pattern name's special
    /// priority and colour-calculation bits; -1 for nothing.</summary>
    int CellDot(int n, int count, int px, int py, out int palette, out int spr, out int scc, out bool rgb)
    {
        ushort chctl = n < 2 ? (ushort)(R(0x28) >> (n * 8)) : (ushort)(R(0x2A) >> ((n - 2) * 4));
        bool char2 = (chctl & 1) != 0;
        int pncn = R(0x30 + n * 2);
        int planeSize = (R(0x3A) >> (n * 2)) & 3;
        int mpof = (R(0x3C) >> (n * 4)) & 7;
        return PatternDot(count, char2, pncn, planeSize, mpof, px, py, 2, n, out palette, out spr, out scc, out rgb);
    }

    /// <summary>The cell format's lookup for a screen whose map is <paramref name="mapW"/> planes wide (2 for the normal
    /// screens, 4 for RBG0).</summary>
    int PatternDot(int count, bool char2, int pncn, int planeSize, int mpof, int px, int py, int mapW, int screen,
        out int palette, out int spr, out int scc, out bool rgb)
    {
        palette = 0; spr = 0; scc = 0; rgb = false;
        int planeW = (planeSize & 1) != 0 ? 1024 : 512;
        int planeH = (planeSize & 2) != 0 ? 1024 : 512;
        int mapPxW = planeW * mapW, mapPxH = planeH * mapW;
        px &= mapPxW - 1;
        py &= mapPxH - 1;
        int plane = py / planeH * mapW + px / planeW;
        int map = PlaneMap(screen, plane) | mpof << 6;
        bool oneWord = (pncn & 0x8000) != 0;
        int pageBytes;
        int mask;
        if (oneWord) { pageBytes = char2 ? 0x800 : 0x2000; mask = char2 ? 0x1FF : 0x7F; }
        else { pageBytes = char2 ? 0x1000 : 0x4000; mask = char2 ? 0xFF : 0x3F; }
        int planeMask = planeSize switch { 0 => mask, 1 => mask & ~1, _ => mask & ~3 };
        int planeAddr = (map & planeMask) * pageBytes;
        int ix = px % planeW, iy = py % planeH;
        int page = iy / 512 * (planeW / 512) + ix / 512;
        int pageAddr = planeAddr + page * pageBytes;
        ix &= 511; iy &= 511;
        int cellsW = char2 ? 32 : 64;
        int cell = char2 ? (iy / 16) * cellsW + ix / 16 : (iy / 8) * cellsW + ix / 8;
        int pnAddr = pageAddr + cell * (oneWord ? 2 : 4);
        int charNo;
        bool hf, vf;
        if (!oneWord)
        {
            ushort w0 = V16(pnAddr), w1 = V16(pnAddr + 2);
            vf = (w0 & 0x8000) != 0;
            hf = (w0 & 0x4000) != 0;
            spr = (w0 >> 13) & 1;
            scc = (w0 >> 12) & 1;
            palette = count == 0 ? (w0 & 0x7F) << 4 : (w0 & 0x70) << 4;
            charNo = w1 & 0x7FFF;
        }
        else
        {
            ushort pn = V16(pnAddr);
            spr = (pncn >> 9) & 1;
            scc = (pncn >> 8) & 1;
            int splt = (pncn >> 5) & 7, scn = pncn & 31;
            if (count == 0) palette = (splt << 4 | pn >> 12) << 4;
            else palette = ((pn >> 12) & 7) << 8;
            bool cnsm = (pncn & 0x4000) != 0;
            if (!cnsm)
            {
                vf = (pn & 0x800) != 0;
                hf = (pn & 0x400) != 0;
                charNo = char2 ? (scn & 0x1C) << 10 | (pn & 0x3FF) << 2 | (scn & 3) : scn << 10 | (pn & 0x3FF);
            }
            else
            {
                vf = hf = false;
                charNo = char2 ? (scn & 0x10) << 10 | (pn & 0xFFF) << 2 | (scn & 3) : (scn & 0x1C) << 10 | (pn & 0xFFF);
            }
        }
        int size = char2 ? 16 : 8;
        int dx = ix & (size - 1), dy = iy & (size - 1);
        if (hf) dx = size - 1 - dx;
        if (vf) dy = size - 1 - dy;
        int cellBytes = CellBytes[count];
        int a = charNo * 0x20;
        if (char2) a += ((dy >> 3) * 2 + (dx >> 3)) * cellBytes;
        dx &= 7; dy &= 7;
        return CellDotAt(count, a, dx, dy, ref palette, ref rgb);
    }

    int CellDotAt(int count, int a, int dx, int dy, ref int palette, ref bool rgb)
    {
        switch (count)
        {
            case 0: { byte b = Vram[(a + dy * 4 + (dx >> 1)) & (VramSize - 1)]; return (dx & 1) == 0 ? b >> 4 : b & 15; }
            case 1: return Vram[(a + dy * 8 + dx) & (VramSize - 1)];
            case 2: palette = 0; return V16(a + (dy * 8 + dx) * 2) & 0x7FF;
            case 3:
                {
                    ushort c = V16(a + (dy * 8 + dx) * 2);
                    rgb = true;
                    return (c & 0x8000) != 0 ? c & 0x7FFF : -1;
                }
            default:
                {
                    uint c = V32(a + (dy * 8 + dx) * 4);
                    rgb = true;
                    return (c & 0x80000000) != 0 ? (int)(c & 0xFFFFFF) : -1;
                }
        }
    }

    int PlaneMap(int screen, int plane)
    {
        if (screen < 4)
        {
            ushort r = R(0x40 + screen * 4 + (plane >> 1) * 2);
            return (plane & 1) == 0 ? r & 0x3F : (r >> 8) & 0x3F;
        }
        int b = screen == 4 ? 0x50 : 0x60;
        ushort rr = R(b + (plane >> 1) * 2);
        return (plane & 1) == 0 ? rr & 0x3F : (rr >> 8) & 0x3F;
    }

    int BitmapDot(int n, int count, int px, int py, out int palette, out bool rgb)
    {
        rgb = false;
        int size = n < 4 ? (R(0x28) >> (n * 8 + 2)) & 3 : (R(0x2A) >> 10) & 1;
        int bw = (size & 2) != 0 ? 1024 : 512, bh = (size & 1) != 0 ? 512 : 256;
        int mpof = n < 4 ? (R(0x3C) >> (n * 4)) & 7 : R(0x3E) & 7;
        int bmpn = n < 4 ? R(0x2C) >> (n * 8) : R(0x2E);
        palette = (bmpn & 7) << 8;
        int x = px & (bw - 1), y = py & (bh - 1);
        int baseAddr = mpof * 0x20000;
        int i = y * bw + x;
        switch (count)
        {
            case 0: { byte b = Vram[(baseAddr + (i >> 1)) & (VramSize - 1)]; return (i & 1) == 0 ? b >> 4 : b & 15; }
            case 1: return Vram[(baseAddr + i) & (VramSize - 1)];
            case 2: palette = 0; return V16(baseAddr + i * 2) & 0x7FF;
            case 3: { ushort c = V16(baseAddr + i * 2); rgb = true; return (c & 0x8000) != 0 ? c & 0x7FFF : -1; }
            default: { uint c = V32(baseAddr + i * 4); rgb = true; return (c & 0x80000000) != 0 ? (int)(c & 0xFFFFFF) : -1; }
        }
    }

    // ------------------------------------------------------------------ windows

    [NonState] readonly bool[] _win = new bool[MaxWidth];

    /// <summary>The transparency window of a screen on this line: true where the screen is hidden. <paramref name="reg"/> is the
    /// WCTL register, <paramref name="half"/> its low (0) or high (1) byte.</summary>
    bool[] Window(int reg, int half, int vline, int w) => WindowMask((byte)(R(reg) >> (half * 8)), vline, w, _win);

    bool[] WindowMask(byte ctl, int vline, int w, bool[] mask)
    {
        bool w0 = (ctl & 2) != 0, w1 = (ctl & 8) != 0;
        if (!w0 && !w1) { Array.Clear(mask, 0, w); return mask; }
        bool and = (ctl & 0x80) != 0;
        WindowSpan(0, vline, out int s0, out int e0, out bool v0);
        WindowSpan(1, vline, out int s1, out int e1, out bool v1);
        bool out0 = (ctl & 1) != 0, out1 = (ctl & 4) != 0;
        for (int h = 0; h < w; h++)
        {
            bool a0 = v0 && h >= s0 && h <= e0;
            if (out0) a0 = !a0;
            bool a1 = v1 && h >= s1 && h <= e1;
            if (out1) a1 = !a1;
            bool r;
            if (w0 && w1) r = and ? a0 && a1 : a0 || a1;
            else r = w0 ? a0 : a1;
            mask[h] = r;
        }
        return mask;
    }

    /// <summary>A normal window's horizontal span on a line (in dots of the current width) and whether the line is in it.
    /// The horizontal coordinates count half dots in the 320 / 352 modes (bits 9-1 used).</summary>
    void WindowSpan(int wn, int vline, out int s, out int e, out bool inside)
    {
        int b = 0xC0 + wn * 8;
        int sx = R(b) & 0x3FF, sy = R(b + 2) & 0x1FF, ex = R(b + 4) & 0x3FF, ey = R(b + 6) & 0x1FF;
        int lw = 0xD8 + wn * 4;
        if ((R(lw) & 0x8000) != 0)
        {
            int a = ((R(lw) & 7) << 16 | R(lw + 2)) << 1;
            a += vline * 4;
            sx = V16(a) & 0x3FF;
            ex = V16(a + 2) & 0x3FF;
        }
        if (!HiRes) { sx >>= 1; ex >>= 1; }
        s = sx; e = ex;
        inside = vline >= sy && vline <= ey;
    }

    // ------------------------------------------------------------------ the rotation screen

    /// <summary>One rotation parameter set as read from the table, every value 16.16 fixed point.</summary>
    struct RotParams
    {
        public long Xst, Yst, Zst, DXst, DYst, DX, DY, A, B, C, D, E, F, Px, Py, Pz, Cx, Cy, Cz, Mx, My, Kx, Ky, KAst, DKAst, DKAx;
    }

    static long Fix(uint v, int topBit, int lowMask)
    {
        int shift = 31 - topBit;
        long s = (int)(v << shift) >> shift;
        return s & ~(long)lowMask;
    }

    RotParams ReadParams(int which)
    {
        int a = (((R(0xBC) & 7) << 16 | R(0xBE)) << 1) & ~0x7F;
        a += which * 0x80;
        RotParams p;
        p.Xst = Fix(V32(a + 0x00), 28, 0x3F);
        p.Yst = Fix(V32(a + 0x04), 28, 0x3F);
        p.Zst = Fix(V32(a + 0x08), 28, 0x3F);
        p.DXst = Fix(V32(a + 0x0C), 18, 0x3F);
        p.DYst = Fix(V32(a + 0x10), 18, 0x3F);
        p.DX = Fix(V32(a + 0x14), 18, 0x3F);
        p.DY = Fix(V32(a + 0x18), 18, 0x3F);
        p.A = Fix(V32(a + 0x1C), 19, 0x3F);
        p.B = Fix(V32(a + 0x20), 19, 0x3F);
        p.C = Fix(V32(a + 0x24), 19, 0x3F);
        p.D = Fix(V32(a + 0x28), 19, 0x3F);
        p.E = Fix(V32(a + 0x2C), 19, 0x3F);
        p.F = Fix(V32(a + 0x30), 19, 0x3F);
        p.Px = (long)(short)(V16(a + 0x34) << 2) >> 2 << 16;
        p.Py = (long)(short)(V16(a + 0x36) << 2) >> 2 << 16;
        p.Pz = (long)(short)(V16(a + 0x38) << 2) >> 2 << 16;
        p.Cx = (long)(short)(V16(a + 0x3C) << 2) >> 2 << 16;
        p.Cy = (long)(short)(V16(a + 0x3E) << 2) >> 2 << 16;
        p.Cz = (long)(short)(V16(a + 0x40) << 2) >> 2 << 16;
        p.Mx = Fix(V32(a + 0x44), 29, 0x3F);
        p.My = Fix(V32(a + 0x48), 29, 0x3F);
        p.Kx = Fix(V32(a + 0x4C), 23, 0);
        p.Ky = Fix(V32(a + 0x50), 23, 0);
        p.KAst = V32(a + 0x54) & 0xFFFFFFC0;
        p.DKAst = Fix(V32(a + 0x58), 25, 0x3F);
        p.DKAx = Fix(V32(a + 0x5C), 25, 0x3F);
        return p;
    }

    static long Mul(long a, long b) => a * b >> 16;

    void DrawRotation(int vline, int w)
    {
        int pri = R(0xFC) & 7;
        if (pri == 0) return;
        int which = (R(0xB0) & 3) == 1 ? 1 : 0;
        var p = ReadParams(which);
        var col = _col[LRbg0];
        var pr = _pri[LRbg0];
        var cc = _cc[LRbg0];
        int ccEnable = (R(0xEC) >> 4) & 1;
        int ratio = R(0x10C) & 31;
        int ccMode = (R(0xEE) >> 8) & 3;
        int priMode = (R(0xEA) >> 8) & 3;
        int craof = (R(0xE6) & 7) << 8;
        bool tpon = (R(0x20) & 0x1000) != 0;
        int count = ColourCount(4);
        bool bitmap = (R(0x2A) & 0x200) != 0;
        bool char2 = (R(0x2A) & 0x100) != 0;
        int planeSize = (R(0x3A) >> (8 + which * 4)) & 3;
        int over = (R(0x3A) >> (10 + which * 4)) & 3;
        int mpof = (R(0x3E) >> (which * 4)) & 7;
        int pncn = R(0x38);

        long vl = (long)vline << 16;
        long xst = p.Xst + Mul(p.DXst, vl), yst = p.Yst + Mul(p.DYst, vl);
        long xsp = Mul(p.A, xst - p.Px) + Mul(p.B, yst - p.Py) + Mul(p.C, p.Zst - p.Pz);
        long ysp = Mul(p.D, xst - p.Px) + Mul(p.E, yst - p.Py) + Mul(p.F, p.Zst - p.Pz);
        long xp = Mul(p.A, p.Px - p.Cx) + Mul(p.B, p.Py - p.Cy) + Mul(p.C, p.Pz - p.Cz) + p.Cx + p.Mx;
        long yp = Mul(p.D, p.Px - p.Cx) + Mul(p.E, p.Py - p.Cy) + Mul(p.F, p.Pz - p.Cz) + p.Cy + p.My;
        long dx = Mul(p.A, p.DX) + Mul(p.B, p.DY);
        long dy = Mul(p.D, p.DX) + Mul(p.E, p.DY);

        // the coefficient table
        int ktctl = R(0xB4) >> (which * 8);
        bool coef = (ktctl & 1) != 0;
        bool coefOneWord = (ktctl & 2) != 0;
        int coefMode = (ktctl >> 2) & 3;
        int ktaof = ((R(0xB6) >> (which * 8)) & 7) << 16;
        long ka = p.KAst + Mul(p.DKAst, vl);
        var win = Window(0xD4, 0, vline, w);
        int mapPx = (planeSize & 1) != 0 ? 4096 : 2048, mapPy = (planeSize & 2) != 0 ? 4096 : 2048;
        for (int h = 0; h < w; h++)
        {
            if (win[h]) continue;
            long kx = p.Kx, ky = p.Ky, xpp = xp;
            if (coef)
            {
                long kaddr = (ka + Mul(p.DKAx, (long)h << 16)) >> 16;
                long k;
                bool kTransparent;
                if (coefOneWord)
                {
                    ushort kw = V16((int)((ktaof + kaddr) * 2));
                    kTransparent = (kw & 0x8000) != 0;
                    k = (long)(short)(kw << 1) >> 1 << 6;
                }
                else
                {
                    uint kd = V32((int)((ktaof + kaddr) * 4));
                    kTransparent = (kd & 0x80000000) != 0;
                    k = Fix(kd, 23, 0);
                }
                if (kTransparent) continue;
                switch (coefMode)
                {
                    case 0: kx = ky = k; break;
                    case 1: kx = k; break;
                    case 2: ky = k; break;
                    default: xpp = k << 0; break;
                }
            }
            long hx = (long)h << 16;
            long x = Mul(kx, xsp + Mul(dx, hx)) + xpp;
            long y = Mul(ky, ysp + Mul(dy, hx)) + yp;
            int px = (int)(x >> 16), py = (int)(y >> 16);
            int dot, palette, spr = 0, scc = 0;
            bool rgb;
            bool outside = bitmap
                ? px < 0 || py < 0 || px >= 512 || py >= ((R(0x2A) & 0x400) != 0 ? 512 : 256)
                : px < 0 || py < 0 || px >= mapPx || py >= mapPy;
            if (outside && over == 2) continue;
            if (over == 3 && (px < 0 || py < 0 || px >= 512 || py >= 512)) continue;
            if (outside && over == 1 && !bitmap)
            {
                // the screen-over pattern name: one pattern repeated outside the map
                dot = OverPatternDot(count, char2, pncn, (ushort)R(0xB8 + which * 2), px, py, out palette, out spr, out scc, out rgb);
            }
            else if (bitmap) dot = BitmapDot(4, count, px, py, out palette, out rgb);
            else dot = PatternDot(count, char2, pncn, planeSize, mpof, px, py, 4, 4 + which, out palette, out spr, out scc, out rgb);
            if (dot < 0) continue;
            int c;
            bool msb;
            if (rgb)
            {
                if (count == 4) { int v = dot & 0xFFFFFF; c = (v & 0xFF) << 16 | (v & 0xFF00) | (v >> 16 & 0xFF); }
                else c = Rgb555(dot);
                msb = true;
            }
            else
            {
                if (dot == 0 && !tpon) continue;
                c = CramColour(craof + palette + dot, out msb);
            }
            int pp = pri;
            if (priMode == 1) pp = (pp & 6) | spr;
            if (pp == 0) continue;
            col[h] = c;
            pr[h] = (byte)pp;
            bool doCc = ccEnable != 0 && ccMode switch { 1 => scc != 0, 3 => msb, _ => true };
            cc[h] = (byte)(ratio | (doCc ? 0x80 : 0));
        }
    }

    /// <summary>The screen-over pattern name (OVPNR) as a 1-word pattern name of character 0's page: its character drawn at
    /// every cell outside the map (unverified: taken as a 1-word name in the RBG0 name control's format).</summary>
    int OverPatternDot(int count, bool char2, int pncn, ushort pn, int px, int py, out int palette, out int spr, out int scc, out bool rgb)
    {
        palette = 0; spr = (pncn >> 9) & 1; scc = (pncn >> 8) & 1; rgb = false;
        int scn = pncn & 31;
        palette = count == 0 ? (((pncn >> 5) & 7) << 4 | pn >> 12) << 4 : ((pn >> 12) & 7) << 8;
        int charNo = char2 ? (scn & 0x1C) << 10 | (pn & 0x3FF) << 2 | (scn & 3) : scn << 10 | (pn & 0x3FF);
        int size = char2 ? 16 : 8;
        int dx = px & (size - 1), dy = py & (size - 1);
        int a = charNo * 0x20;
        if (char2) a += ((dy >> 3) * 2 + (dx >> 3)) * CellBytes[count];
        return CellDotAt(count, a, dx & 7, dy & 7, ref palette, ref rgb);
    }

    // ------------------------------------------------------------------ sprites

    void DrawSprites(int vline, int w)
    {
        var fb = _m.Vdp1.DisplayBuffer;
        bool eight = _m.Vdp1.EightBitPixels;
        int fbw = eight ? 1024 : 512;
        int y = vline;
        if (y >= 256 && !_m.Vdp1.TallFrameBuffer) return;
        int spctl = R(0xE0);
        int type = spctl & 15;
        bool mixed = (spctl & 0x20) != 0;
        int ccCond = (spctl >> 12) & 3, ccNum = (spctl >> 8) & 7;
        bool ccEnable = (R(0xEC) & 0x40) != 0;
        int craof = ((R(0xE6) >> 4) & 7) << 8;
        var col = _col[LSprite];
        var pr = _pri[LSprite];
        var cc = _cc[LSprite];
        var win = Window(0xD4, 1, vline, w);
        int hshift = HiRes && !eight ? 1 : 0;
        for (int h = 0; h < w; h++)
        {
            if (win[h]) continue;
            int x = h >> hshift;
            int pix;
            if (eight)
            {
                int o = y * fbw + x;
                pix = o < fb.Length * 2 ? (o & 1) == 0 ? fb[o >> 1] >> 8 : fb[o >> 1] & 0xFF : 0;
            }
            else
            {
                int o = y * fbw + x;
                pix = o < fb.Length ? fb[o] : 0;
            }
            if (pix == 0) continue;
            int c, p, r;
            if (!eight && mixed && (pix & 0x8000) != 0)
            {
                c = Rgb555(pix);
                p = R(0xF0) & 7;
                r = R(0x100) & 31;
            }
            else
            {
                SpriteFields(type, pix, out int dc, out int prn, out int ccn);
                if (dc == 0) continue;
                c = CramColour(craof + dc, out bool msb);
                ushort prr = R(0xF0 + (prn >> 1) * 2);
                p = (prn & 1) == 0 ? prr & 7 : (prr >> 8) & 7;
                ushort ccr = R(0x100 + (ccn >> 1) * 2);
                r = (ccn & 1) == 0 ? ccr & 31 : (ccr >> 8) & 31;
                int pv = p;
                bool cond = ccCond switch
                {
                    0 => pv <= ccNum,
                    1 => pv == ccNum,
                    2 => pv >= ccNum,
                    _ => msb,
                };
                if (!cond) r |= 0x40; // no colour calculation for this dot
            }
            if (p == 0) continue;
            col[h] = c;
            pr[h] = (byte)p;
            cc[h] = (byte)((r & 31) | (ccEnable && (r & 0x40) == 0 ? 0x80 : 0));
        }
    }

    /// <summary>The fields of a palette sprite dot by sprite type (unverified: the bit layouts as recalled from Table 9.1's
    /// neighbourhood of the VDP2 manual; the table itself is a figure the text copy lost).</summary>
    static void SpriteFields(int type, int pix, out int dc, out int pr, out int cc)
    {
        switch (type)
        {
            case 0: pr = (pix >> 14) & 3; cc = (pix >> 11) & 7; dc = pix & 0x7FF; break;
            case 1: pr = (pix >> 13) & 7; cc = (pix >> 11) & 3; dc = pix & 0x7FF; break;
            case 2: pr = (pix >> 14) & 1; cc = (pix >> 11) & 7; dc = pix & 0x7FF; break;
            case 3: pr = (pix >> 13) & 3; cc = (pix >> 11) & 3; dc = pix & 0x7FF; break;
            case 4: pr = (pix >> 13) & 3; cc = (pix >> 10) & 7; dc = pix & 0x3FF; break;
            case 5: pr = (pix >> 12) & 7; cc = (pix >> 11) & 1; dc = pix & 0x7FF; break;
            case 6: pr = (pix >> 12) & 7; cc = (pix >> 10) & 3; dc = pix & 0x3FF; break;
            case 7: pr = (pix >> 12) & 7; cc = (pix >> 9) & 7; dc = pix & 0x1FF; break;
            case 8: pr = (pix >> 7) & 1; cc = 0; dc = pix & 0x7F; break;
            case 9: pr = (pix >> 7) & 1; cc = (pix >> 6) & 1; dc = pix & 0x3F; break;
            case 10: pr = (pix >> 6) & 3; cc = 0; dc = pix & 0x3F; break;
            case 11: pr = 0; cc = (pix >> 6) & 3; dc = pix & 0x3F; break;
            case 12: pr = (pix >> 7) & 1; cc = 0; dc = pix & 0xFF; break;
            case 13: pr = (pix >> 7) & 1; cc = (pix >> 6) & 1; dc = pix & 0xFF; break;
            case 14: pr = (pix >> 6) & 3; cc = 0; dc = pix & 0xFF; break;
            default: pr = 0; cc = (pix >> 6) & 3; dc = pix & 0xFF; break;
        }
    }

    // ------------------------------------------------------------------ composing

    void Compose(Span<int> dst, int line, int w, int back)
    {
        bool add = (R(0xEC) & 0x100) != 0;
        ushort clofen = R(0x110), clofsl = R(0x112);
        var ccWin = WindowMask((byte)(R(0xD6) >> 8), line, w, _ccWin);
        for (int h = 0; h < w; h++)
        {
            int top = -1, second = -1, tp = 0, sp = 0;
            for (int l = 0; l < 6; l++)
            {
                int p = _pri[l][h];
                if (p == 0) continue;
                if (p > tp) { second = top; sp = tp; top = l; tp = p; }
                else if (p > sp) { second = l; sp = p; }
            }
            int c, layerForOffset;
            if (top < 0) { c = back; layerForOffset = -1; }
            else
            {
                c = _col[top][h];
                layerForOffset = top;
                byte ccb = _cc[top][h];
                if ((ccb & 0x80) != 0 && !ccWin[h])
                {
                    int under = second >= 0 ? _col[second][h] : back;
                    c = add ? AddColours(c, under) : Blend(c, under, ccb & 31);
                }
            }
            int bit = layerForOffset switch { LSprite => 6, LRbg0 => 4, LNbg0 => 0, LNbg1 => 1, LNbg2 => 2, LNbg3 => 3, _ => 5 };
            if ((clofen >> bit & 1) != 0) c = Offset(c, (clofsl >> bit & 1) != 0 ? 0x11A : 0x114);
            dst[h] = c;
        }
    }

    [NonState] readonly bool[] _ccWin = new bool[MaxWidth];

    /// <summary>Ratio colour calculation: top : second = (31 - ratio) : (ratio + 1) in 32nds (manual 12.1, "31 : 1 to 0 : 32").</summary>
    internal static int Blend(int top, int second, int ratio)
    {
        int a = 31 - ratio, b = ratio + 1;
        int r = (((top >> 16) & 0xFF) * a + ((second >> 16) & 0xFF) * b) >> 5;
        int g = (((top >> 8) & 0xFF) * a + ((second >> 8) & 0xFF) * b) >> 5;
        int bl = ((top & 0xFF) * a + (second & 0xFF) * b) >> 5;
        return r << 16 | g << 8 | bl;
    }

    internal static int AddColours(int a, int b)
    {
        int r = Math.Min(255, ((a >> 16) & 0xFF) + ((b >> 16) & 0xFF));
        int g = Math.Min(255, ((a >> 8) & 0xFF) + ((b >> 8) & 0xFF));
        int bl = Math.Min(255, (a & 0xFF) + (b & 0xFF));
        return r << 16 | g << 8 | bl;
    }

    int Offset(int c, int reg)
    {
        int dr = (short)(R(reg) << 7) >> 7, dg = (short)(R(reg + 2) << 7) >> 7, db = (short)(R(reg + 4) << 7) >> 7;
        int r = Math.Clamp(((c >> 16) & 0xFF) + dr, 0, 255);
        int g = Math.Clamp(((c >> 8) & 0xFF) + dg, 0, 255);
        int b = Math.Clamp((c & 0xFF) + db, 0, 255);
        return r << 16 | g << 8 | b;
    }
}
