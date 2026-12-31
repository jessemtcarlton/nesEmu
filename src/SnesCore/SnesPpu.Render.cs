using NesCore;

namespace SnesCore;

/// <summary>
/// The scanline renderer: background layers (2/4/8 bpp tiles, 8x8 or 16x16, offset-per-tile, mosaic, mode 7 with EXTBG), sprites
/// (range and time limits), windows, main and sub screens, colour math, hi-res and brightness. Each visible line is drawn whole
/// at one point of the scanline (see <see cref="Snes"/>), from the register values at that time; the layer order follows the
/// fullsnes "BG Priority" chart.
/// </summary>
public sealed partial class SnesPpu
{
    /// <summary>Output picture: 512 x 478 pixels (0xAARRGGBB), one row per output line; normal-width lines use the first 256.</summary>
    [NonState] internal readonly uint[] Output = new uint[512 * 478];
    /// <summary>Per output row: drawn at 512 pixels.</summary>
    [NonState] internal readonly bool[] RowHires = new bool[478];

    // per-line scratch
    [NonState] readonly ushort[][] _bgColor = [new ushort[512], new ushort[512], new ushort[512], new ushort[512]];
    [NonState] readonly byte[][] _bgPrio = [new byte[512], new byte[512], new byte[512], new byte[512]];
    [NonState] readonly ushort[] _objColor = new ushort[256];
    [NonState] readonly byte[] _objPrio = new byte[256];
    [NonState] readonly bool[] _objMath = new bool[256];
    [NonState] readonly byte[] _window = new byte[256];
    [NonState] readonly int[] _range = new int[128];

    /// <summary>Enhancement (a host setting, not console state): draw every sprite of a line, past the chip's 32 in range and
    /// 34 tiles. Range over and time over (STAT77) still come from what the chip would fetch; only the picture changes.</summary>
    [NonState] public bool NoSpriteLimit;
    [NonState] readonly byte[] _rowPix = new byte[8];
    [NonState] readonly byte[] _chan = new byte[16 * 32];

    internal static readonly byte[] ObjW = [8, 8, 8, 16, 16, 32, 16, 16, 16, 32, 64, 32, 64, 64, 32, 32];
    internal static readonly byte[] ObjH = [8, 8, 8, 16, 16, 32, 32, 32, 16, 32, 64, 32, 64, 64, 64, 32];

    // z order per mode (higher is in front): [mode][layer*2 + priority bit]; OBJ priorities are 3, 6, 9, 12 in every mode
    static readonly byte[][] BgZ =
    [
        [8, 11, 7, 10, 2, 5, 1, 4],
        [8, 11, 7, 10, 2, 5, 0, 0],
        [5, 11, 2, 8, 0, 0, 0, 0],
        [5, 11, 2, 8, 0, 0, 0, 0],
        [5, 11, 2, 8, 0, 0, 0, 0],
        [5, 11, 2, 8, 0, 0, 0, 0],
        [5, 11, 0, 0, 0, 0, 0, 0],
        [5, 5, 2, 8, 0, 0, 0, 0],
    ];
    static readonly byte[][] Bpp = [[2, 2, 2, 2], [4, 4, 2, 0], [4, 4, 0, 0], [8, 4, 0, 0], [8, 2, 0, 0], [4, 2, 0, 0], [4, 0, 0, 0], [8, 0, 0, 0]];

    void InitLuts()
    {
        for (int b = 0; b < 16; b++)
            for (int c = 0; c < 32; c++)
            {
                int v = c * (b + 1) / 16; // 0-31
                _chan[b * 32 + c] = (byte)(v << 3 | v >> 2);
            }
    }

    ushort Color(int index) => (ushort)(Cgram[index * 2] | Cgram[index * 2 + 1] << 8);

    ushort VramWord(int word)
    {
        word &= 0x7FFF;
        return (ushort)(Vram[word * 2] | Vram[word * 2 + 1] << 8);
    }

    static ushort DirectColor(int index, int pal) =>
        (ushort)(((index & 7) << 2 | (pal & 1) << 1) | ((index >> 3 & 7) << 2 | (pal & 2)) << 5 | ((index >> 6 & 3) << 3 | (pal & 4)) << 10);

    /// <summary>Draws screen line <paramref name="v"/> (1 to 239) into <see cref="Output"/> at <paramref name="row"/>.</summary>
    internal void RenderLine(int v, int row)
    {
        int bright = Inidisp & 0x0F;
        int mode = Bgmode & 7;
        bool hires = mode is 5 or 6 || (Setini & 0x08) != 0;
        RowHires[row] = hires;
        var dst = Output.AsSpan(row * 512, 512);
        var hd = HdTiles; // SnesPpu.Hd.cs: null unless an HD pack or a recording is attached
        if (hd != null) HdLineStart(hd, row, hires, bright);
        if (ForcedBlank)
        {
            dst[..(hires ? 512 : 256)].Fill(0xFF000000);
            if (_hiScale != 0) HiResLine(v, row, dst, hires, -1, 0, BgZ[0], false, 0, 0, 0, 0, 0, 0, bright); // SnesPpu.HiRes.cs
            return;
        }
        int bgWidth = mode is 5 or 6 ? 512 : 256;
        int layers = Tm | Ts;
        // the layers drawn on this line (OBJ always): a layer the mode does not have (BG4 outside mode 0, BG3 outside modes 0
        // and 1, BG2 in mode 6 and in mode 7 without EXTBG) is transparent even when TM or TS enables it, and its row buffer
        // still holds an earlier line's pixels, which a save state does not carry
        int drawn = 0x10;
        for (int bg = 0; bg < 4; bg++)
        {
            if ((layers >> bg & 1) == 0) continue;
            if (mode == 7)
            {
                if (bg == 0) RenderMode7(v, false);
                else if (bg == 1 && (Setini & 0x40) != 0) RenderMode7(v, true);
                else continue;
                drawn |= 1 << bg;
                continue;
            }
            int bpp = Bpp[mode][bg];
            if (bpp == 0) continue;
            RenderBg(bg, bpp, v, mode, bgWidth);
            drawn |= 1 << bg;
        }
        RenderObj(v);
        ComputeWindows();

        var z = BgZ[mode];
        bool bg3Top = mode == 1 && (Bgmode & 0x08) != 0;
        // the registers the mix reads, as locals so that the layer switches (SnesPpu.View.cs) can change them for this line only
        int tmw = Tmw, tsw = Tsw, adSub = CgAdSub, wSel = CgWSel;
        if (_viewEdit) ViewLine(bgWidth, ref drawn, ref z, ref bg3Top, ref tmw, ref tsw, ref adSub, ref wSel);
        bool useSub = hires || (wSel & 0x02) != 0;
        ushort backdrop = Color(0);
        ushort fixedColor = (ushort)(FixedR | FixedG << 5 | FixedB << 10);
        bool track = Layers != null;
        for (int x = 0; x < 256; x++)
        {
            byte win = _window[x];
            // main screen
            int mainLayer = 5, mainZ = -1;
            ushort mainColor = backdrop;
            int bgx = bgWidth == 512 ? x * 2 + 1 : x;
            int mainMask = Tm & drawn & ~(tmw & win);
            Pick(mainMask, bgx, x, z, bg3Top, ref mainLayer, ref mainZ, ref mainColor);
            ushort subColor = fixedColor;
            int subLayer = 5;
            bool subBackdrop = true;
            if (useSub)
            {
                int subZ = -1;
                ushort sc = hires ? backdrop : fixedColor;
                int subMask = Ts & drawn & ~(tsw & win);
                Pick(subMask, bgWidth == 512 ? x * 2 : x, x, z, bg3Top, ref subLayer, ref subZ, ref sc);
                subColor = sc;
                subBackdrop = subLayer == 5;
            }
            // colour math
            bool colorWin = (win & 0x20) != 0;
            int black = wSel >> 6;
            bool forceBlack = black == 3 || (black == 1 && !colorWin) || (black == 2 && colorWin);
            int region = wSel >> 4 & 3;
            bool mathAllowed = region == 0 || (region == 1 && colorWin) || (region == 2 && !colorWin);
            bool layerMath = mainLayer == 4 ? (adSub & 0x10) != 0 && _objMath[x] : (adSub >> mainLayer & 1) != 0;
            ushort outMain = forceBlack ? (ushort)0 : mainColor;
            if (mathAllowed && layerMath)
            {
                ushort operand = (wSel & 0x02) != 0 && !hires ? (subBackdrop ? fixedColor : subColor) : fixedColor;
                bool half = (adSub & 0x40) != 0 && !forceBlack && !((wSel & 0x02) != 0 && subBackdrop && !hires);
                outMain = Blend(outMain, operand, (adSub & 0x80) != 0, half);
            }
            if (hd != null) HdPixel(hd, x, row, mainLayer, bgx, forceBlack || (mathAllowed && layerMath));
            if (track)
            {
                _mainWin[x] = (byte)(forceBlack ? 6 : mainLayer);
                // the sub screen reaches the picture through colour math (when it is the operand) or as the hi-res even pixel
                _subWin[x] = (byte)(hires || (mathAllowed && layerMath && (wSel & 0x02) != 0 && !subBackdrop) ? subLayer : 5);
            }
            if (hires)
            {
                dst[x * 2] = ToArgb(subColor, bright);
                dst[x * 2 + 1] = ToArgb(outMain, bright);
            }
            else dst[x] = ToArgb(outMain, bright);
        }
        if (track) LayerLine(bgWidth, mode, hires);
        if (_hiScale != 0) HiResLine(v, row, dst, hires, mode, drawn, z, bg3Top, tmw, tsw, adSub, wSel, backdrop, fixedColor, bright); // SnesPpu.HiRes.cs
    }

    void Pick(int mask, int bgx, int x, byte[] z, bool bg3Top, ref int layer, ref int bestZ, ref ushort color)
    {
        for (int bg = 0; bg < 4; bg++)
        {
            if ((mask >> bg & 1) == 0) continue;
            ushort c = _bgColor[bg][bgx];
            if (c == 0) continue;
            int p = _bgPrio[bg][bgx];
            int zz = bg == 2 && bg3Top && p != 0 ? 13 : z[bg * 2 + p];
            if (zz > bestZ) { bestZ = zz; layer = bg; color = (ushort)(c & 0x7FFF); }
        }
        if ((mask & 0x10) != 0 && _objColor[x] != 0)
        {
            int zz = _objPrio[x] * 3 + 3;
            if (zz > bestZ) { bestZ = zz; layer = 4; color = (ushort)(_objColor[x] & 0x7FFF); }
        }
    }

    static ushort Blend(ushort a, ushort b, bool subtract, bool half)
    {
        int r = a & 0x1F, g = a >> 5 & 0x1F, bl = a >> 10 & 0x1F;
        int r2 = b & 0x1F, g2 = b >> 5 & 0x1F, b2 = b >> 10 & 0x1F;
        if (subtract) { r -= r2; g -= g2; bl -= b2; } else { r += r2; g += g2; bl += b2; }
        if (half) { r >>= 1; g >>= 1; bl >>= 1; }
        r = Math.Clamp(r, 0, 31); g = Math.Clamp(g, 0, 31); bl = Math.Clamp(bl, 0, 31);
        return (ushort)(r | g << 5 | bl << 10);
    }

    uint ToArgb(ushort c, int bright)
    {
        int o = bright * 32;
        return 0xFF000000u | (uint)_chan[o + (c & 0x1F)] << 16 | (uint)_chan[o + (c >> 5 & 0x1F)] << 8 | _chan[o + (c >> 10 & 0x1F)];
    }

    // ---------------------------------------------------------------- windows

    void ComputeWindows()
    {
        if ((W12Sel | W34Sel | WObjSel) == 0)
        {
            Array.Clear(_window);
            return;
        }
        int s0 = W12Sel & 0xF, s1 = W12Sel >> 4, s2 = W34Sel & 0xF, s3 = W34Sel >> 4, s4 = WObjSel & 0xF, s5 = WObjSel >> 4;
        for (int x = 0; x < 256; x++)
        {
            bool in1 = x >= Wh0 && x <= Wh1, in2 = x >= Wh2 && x <= Wh3;
            int m = 0;
            if (InWindow(s0, WbgLog & 3, in1, in2)) m |= 1;
            if (InWindow(s1, WbgLog >> 2 & 3, in1, in2)) m |= 2;
            if (InWindow(s2, WbgLog >> 4 & 3, in1, in2)) m |= 4;
            if (InWindow(s3, WbgLog >> 6 & 3, in1, in2)) m |= 8;
            if (InWindow(s4, WobjLog & 3, in1, in2)) m |= 0x10;
            if (InWindow(s5, WobjLog >> 2 & 3, in1, in2)) m |= 0x20;
            _window[x] = (byte)m;
        }
    }

    static bool InWindow(int sel, int logic, bool in1, bool in2)
    {
        bool e1 = (sel & 2) != 0, e2 = (sel & 8) != 0;
        if (!e1 && !e2) return false;
        bool w1 = in1 ^ ((sel & 1) != 0), w2 = in2 ^ ((sel & 4) != 0);
        if (!e2) return w1;
        if (!e1) return w2;
        return logic switch { 0 => w1 | w2, 1 => w1 & w2, 2 => w1 ^ w2, _ => !(w1 ^ w2) };
    }

    // ---------------------------------------------------------------- backgrounds

    void RenderBg(int bg, int bpp, int v, int mode, int width)
    {
        var col = _bgColor[bg];
        var pri = _bgPrio[bg];
        Array.Clear(col, 0, width);
        bool hires = width == 512;
        int sc = BgSc[bg];
        int mapBase = (sc & 0xFC) << 8;
        bool w64 = (sc & 1) != 0, h64 = (sc & 2) != 0;
        bool big = (Bgmode >> (4 + bg) & 1) != 0;
        int tileW = big || hires ? 16 : 8, tileH = big ? 16 : 8;
        int charBase = ((bg < 2 ? Bg12Nba >> (bg * 4) : Bg34Nba >> ((bg - 2) * 4)) & 0xF) << 12;
        int palBase = mode == 0 ? bg * 32 : 0;
        bool direct = bpp == 8 && (CgWSel & 1) != 0;
        int mosaicSize = (Mosaic >> bg & 1) != 0 ? (Mosaic >> 4) + 1 : 1;
        int y = v;
        if (mosaicSize > 1) y = v - (v - 1) % mosaicSize;
        bool opt = mode is 2 or 4 or 6 && bg < 2;
        int baseH = (Hofs[bg] & 0x3FF) * (hires ? 2 : 1);
        int fine = baseH & 7;
        int wordsPerTile = bpp * 4;
        var hdSrc = HdTiles != null ? _hdBgSrc[bg] : null;
        var hdOfs = _hdBgOfs[bg];
        for (int c = 0; ; c++)
        {
            int x0 = c * 8 - fine;
            if (x0 >= width) break;
            int hs = Hofs[bg] & 0x3FF, vs = Vofs[bg];
            if (opt && c > 0) ApplyOffsetPerTile(bg, c, mode, ref hs, ref vs);
            int xs = hires ? hs * 2 : hs;
            int xx = (xs & ~7) + c * 8; // BG-space x of the column's first pixel (OPT keeps the fine scroll)
            int yy = y + vs;
            int tx = xx / tileW, ty = (yy & 0x3FF) / tileH;
            int mx = tx & (w64 ? 63 : 31), my = ty & (h64 ? 63 : 31);
            int addr = mapBase + ((my & 31) << 5) + (mx & 31);
            if (mx >= 32) addr += 0x400;
            if (my >= 32) addr += w64 ? 0x800 : 0x400;
            ushort entry = VramWord(addr);
            int tile = entry & 0x3FF, pal = entry >> 10 & 7;
            bool hf = (entry & 0x4000) != 0, vf = (entry & 0x8000) != 0;
            int py = (yy & 0x3FF) % tileH;
            if (vf) py = tileH - 1 - py;
            int px = xx % tileW;
            if (hf) px = tileW - 8 - px;
            int sub = tile + (px >> 3) + ((py >> 3) << 4);
            int w = charBase + (sub & 0x3FF) * wordsPerTile + (py & 7);
            DecodeRow(w, bpp);
            byte p = (byte)(entry >> 13 & 1);
            int src = hdSrc == null ? 0 : HdBgSource(w - (py & 7), bpp, bpp == 2 ? palBase + pal * 4 : bpp == 4 ? pal * 16 : direct ? pal : 0, direct);
            for (int i = 0; i < 8; i++)
            {
                int x = x0 + i;
                if ((uint)x >= (uint)width) continue;
                int idx = _rowPix[hf ? 7 - i : i];
                if (idx == 0) continue;
                ushort color = bpp switch
                {
                    2 => Color(palBase + pal * 4 + idx),
                    4 => Color(pal * 16 + idx),
                    _ => direct ? DirectColor(idx, pal) : Color(idx),
                };
                col[x] = (ushort)(color | 0x8000);
                pri[x] = p;
                if (hdSrc != null) { hdSrc[x] = src; hdOfs[x] = (byte)((hf ? 7 - i : i) | (py & 7) << 3 | (hf ? 0x40 : 0) | (vf ? 0x80 : 0)); }
            }
        }
        if (mosaicSize > 1)
        {
            int ms = hires ? mosaicSize * 2 : mosaicSize;
            for (int x = 0; x < width; x++)
            {
                int s = x - x % ms;
                col[x] = col[s]; pri[x] = pri[s];
                if (hdSrc != null) { hdSrc[x] = hdSrc[s]; hdOfs[x] = hdOfs[s]; }
            }
        }
    }

    void ApplyOffsetPerTile(int bg, int c, int mode, ref int hs, ref int vs)
    {
        int sc = BgSc[2];
        int mapBase = (sc & 0xFC) << 8;
        bool w64 = (sc & 1) != 0;
        int tx = (((Hofs[2] & 0x3FF) >> 3) + c - 1) & (w64 ? 63 : 31);
        int ty = (Vofs[2] >> 3) & 31;
        int addr = mapBase + (ty << 5) + (tx & 31) + (tx >= 32 ? 0x400 : 0);
        ushort bit = (ushort)(bg == 0 ? 0x2000 : 0x4000);
        if (mode == 4)
        {
            ushort e = VramWord(addr);
            if ((e & bit) == 0) return;
            if ((e & 0x8000) != 0) vs = e & 0x3FF;
            else hs = (e & 0x3F8) | (hs & 7);
            return;
        }
        ushort h = VramWord(addr), vv = VramWord(addr + 32);
        if ((h & bit) != 0) hs = (h & 0x3F8) | (hs & 7);
        if ((vv & bit) != 0) vs = vv & 0x3FF;
    }

    void DecodeRow(int w, int bpp)
    {
        Array.Clear(_rowPix);
        for (int plane = 0; plane < bpp; plane += 2)
        {
            ushort word = VramWord(w + plane * 4);
            for (int i = 0; i < 8; i++)
                _rowPix[i] |= (byte)(((word >> (7 - i)) & 1) << plane | ((word >> (15 - i)) & 1) << (plane + 1));
        }
    }

    static int Sign13(short v) => (v << 19) >> 19;

    static int Clip10(int v) => (v & 0x2000) != 0 ? (v | ~0x3FF) : (v & 0x3FF);

    void RenderMode7(int v, bool extBg)
    {
        int bg = extBg ? 1 : 0;
        var col = _bgColor[bg];
        var pri = _bgPrio[bg];
        Array.Clear(col, 0, 256);
        int a = M7A, b = M7B, c = M7C, d = M7D;
        int cx = Sign13(M7X), cy = Sign13(M7Y), h = Sign13(M7Hofs), vo = Sign13(M7Vofs);
        int mosaicSize = (Mosaic >> bg & 1) != 0 ? (Mosaic >> 4) + 1 : 1;
        int y = v;
        if (mosaicSize > 1) y = v - (v - 1) % mosaicSize;
        int sy = (M7Sel & 2) != 0 ? 255 - y : y;
        int hh = Clip10(h - cx), vv = Clip10(vo - cy);
        int bx = ((a * hh) & ~63) + ((b * vv) & ~63) + ((b * sy) & ~63) + (cx << 8);
        int by = ((c * hh) & ~63) + ((d * vv) & ~63) + ((d * sy) & ~63) + (cy << 8);
        int over = M7Sel >> 6;
        bool flipX = (M7Sel & 1) != 0;
        bool direct = (CgWSel & 1) != 0;
        var hdSrc = HdTiles != null ? _hdBgSrc[bg] : null;
        var hdOfs = _hdBgOfs[bg];
        for (int x = 0; x < 256; x++)
        {
            int sx = flipX ? 255 - x : x;
            int px = (bx + a * sx) >> 8, py = (by + c * sx) >> 8;
            bool outside = ((px | py) & ~0x3FF) != 0;
            int pix;
            if (outside && over == 2) continue;
            int tile = outside && over == 3 ? 0 : Vram[(((py & 0x3FF) >> 3) * 128 + ((px & 0x3FF) >> 3)) * 2];
            pix = Vram[(tile * 64 + (py & 7) * 8 + (px & 7)) * 2 + 1];
            if (extBg)
            {
                int p7 = pix & 0x7F;
                if (p7 == 0) continue;
                col[x] = (ushort)(Color(p7) | 0x8000);
                pri[x] = (byte)(pix >> 7);
            }
            else
            {
                if (pix == 0) continue;
                col[x] = (ushort)((direct ? DirectColor(pix, 0) : Color(pix)) | 0x8000);
                pri[x] = 0;
            }
            if (hdSrc != null) { hdSrc[x] = HdMode7Source(tile, extBg, direct && !extBg); hdOfs[x] = (byte)((px & 7) | (py & 7) << 3); }
        }
        if (mosaicSize > 1)
            for (int x = 0; x < 256; x++)
            {
                int s = x - x % mosaicSize;
                col[x] = col[s]; pri[x] = pri[s];
                if (hdSrc != null) { hdSrc[x] = hdSrc[s]; hdOfs[x] = hdOfs[s]; }
            }
    }

    // ---------------------------------------------------------------- sprites

    void RenderObj(int v)
    {
        Array.Clear(_objColor);
        int sizeSel = Obsel >> 5;
        int first = OamPriority ? (OamAddr >> 2) & 0x7F : 0;
        int count = 0, hwCount = -1;
        for (int i = 0; i < 128; i++)
        {
            int n = (first + i) & 127;
            int hi = Oam[0x200 + (n >> 2)] >> ((n & 3) * 2);
            bool large = (hi & 2) != 0;
            int w = ObjW[sizeSel + (large ? 8 : 0)], h = ObjH[sizeSel + (large ? 8 : 0)];
            int xs = Oam[n * 4] | (hi & 1) << 8;
            if (xs >= 256) xs -= 512;
            int row = (v - 1 - Oam[n * 4 + 1]) & 0xFF;
            if (row >= h) continue;
            if (xs != -256 && xs + w <= 0) continue;
            if (count == 32 && hwCount < 0)
            {
                RangeOver = true;
                hwCount = 32; // the chip stops here; with NoSpriteLimit the rest are drawn too
                if (!NoSpriteLimit) break;
            }
            _range[count++] = n;
        }
        if (hwCount < 0) hwCount = count;
        if (count == 0) return;
        int nameBase = (Obsel & 7) << 13, gap = ((Obsel >> 3 & 3) + 1) << 12;
        int tiles = 0;
        bool timeOver = false;
        for (int j = count - 1; j >= 0; j--)
        {
            // the chip fetches its range from the last sprite back and stops after 34 tiles; sprites past its range (j >= hwCount)
            // and tiles past time over are the enhancement's: drawn, not counted
            bool hw = j < hwCount;
            int n = _range[j];
            int hi = Oam[0x200 + (n >> 2)] >> ((n & 3) * 2);
            bool large = (hi & 2) != 0;
            int w = ObjW[sizeSel + (large ? 8 : 0)], h = ObjH[sizeSel + (large ? 8 : 0)];
            int xs = Oam[n * 4] | (hi & 1) << 8;
            if (xs >= 256) xs -= 512;
            int row = (v - 1 - Oam[n * 4 + 1]) & 0xFF;
            int attr = Oam[n * 4 + 3];
            bool hf = (attr & 0x40) != 0, vf = (attr & 0x80) != 0;
            if (vf) row = h - 1 - row;
            int pal = attr >> 1 & 7, prio = attr >> 4 & 3;
            int t0 = Oam[n * 4 + 2];
            for (int t = 0; t < w / 8; t++)
            {
                int tx = xs + t * 8;
                if (tx <= -8 || tx >= 256) continue;
                if (hw && !timeOver)
                {
                    if (tiles == 34)
                    {
                        TimeOver = true;
                        if (!NoSpriteLimit) return;
                        timeOver = true;
                    }
                    else tiles++;
                }
                int c = hf ? w / 8 - 1 - t : t;
                int tile = (((t0 & 0x0F) + c) & 0x0F) | (((t0 & 0xF0) + ((row >> 3) << 4)) & 0xF0);
                int word = nameBase + ((attr & 1) != 0 ? gap : 0) + tile * 16 + (row & 7);
                DecodeRow(word, 4);
                int src = HdTiles == null ? 0 : HdBgSource(word - (row & 7), 4, 128 + pal * 16, false);
                for (int i = 0; i < 8; i++)
                {
                    int x = tx + i;
                    if ((uint)x >= 256) continue;
                    int idx = _rowPix[hf ? 7 - i : i];
                    if (idx == 0) continue;
                    _objColor[x] = (ushort)(Color(128 + pal * 16 + idx) | 0x8000);
                    _objPrio[x] = (byte)prio;
                    _objMath[x] = pal >= 4;
                    if (HdTiles != null) { _hdObjSrc[x] = src; _hdObjOfs[x] = (byte)((hf ? 7 - i : i) | (row & 7) << 3 | (hf ? 0x40 : 0) | (vf ? 0x80 : 0)); }
                }
            }
        }
    }
}
