using NesCore;

namespace GbaCore;

/// <summary>
/// One line of picture (GBATEK "LCD VRAM ...", "LCD OBJ ...", "LCD I/O Window Feature", "Mosaic Function", "Color Special
/// Effects"): each enabled background into its own line buffer (text, rotation/scaling or bitmap by the mode), the sprites into
/// a colour / priority / semi-transparent / window buffer within the per-line OBJ cycle budget, then per pixel the window's
/// layer and effect enables, the top two opaque layers by priority, and alpha blending or brightness.
/// Approximations: vertical mosaic on rotation/scaling and bitmap backgrounds steps the reference point back to the block's
/// first line, so a reference point rewritten inside a block is not undone; tiles past the end of BG VRAM are transparent.
/// </summary>
public sealed partial class GbaPpu
{
    const ushort Clear = 0x8000;
    [NonState] readonly ushort[][] _bgLine = [new ushort[240], new ushort[240], new ushort[240], new ushort[240]];
    [NonState] readonly ushort[] _objColor = new ushort[240];
    [NonState] readonly byte[] _objPrio = new byte[240];
    [NonState] readonly bool[] _objSemi = new bool[240];
    [NonState] readonly bool[] _objWin = new bool[240];
    [NonState] readonly byte[] _winMask = new byte[240];
    [NonState] readonly int[] _order = new int[4];
    [NonState] readonly ushort[] _mixed = new ushort[240];

    /// <summary>15-bit BGR to 0xAARRGGBB: the plain widening, or the LCD's colours with <see cref="ColourCorrection"/>.</summary>
    [NonState] uint[] _rgb = NesCore.Display.LcdColours.Widened;

    /// <summary>Enhancement (a host setting, not console state): the colours as the GBA's LCD shows them
    /// (<see cref="NesCore.Display.LcdColours.Gba"/>).</summary>
    public bool ColourCorrection
    {
        get => !ReferenceEquals(_rgb, NesCore.Display.LcdColours.Widened);
        set => _rgb = value ? NesCore.Display.LcdColours.Gba : NesCore.Display.LcdColours.Widened;
    }

    ushort Pal(int index) => (ushort)((Palette[index * 2] | Palette[index * 2 + 1] << 8) & 0x7FFF);

    void RenderLine(int line)
    {
        var dst = Output.AsSpan(line * 240, 240);
        if (HdTiles != null) HdLineStart(line); // GbaPpu.Hd.cs
        if ((_dispcnt & 0x80) != 0)
        {
            dst.Fill(0xFFFFFFFF);
            if (_hiScale != 0) HiResLine(line, dst, -1, 0, false); // GbaPpu.HiRes.cs
            return;
        }
        int mode = _dispcnt & 7;
        int bgEnable = _dispcnt >> 8 & 0xF;
        int valid = mode switch { 0 => 0xF, 1 => 0x7, 2 => 0xC, 3 or 4 or 5 => 0x4, _ => 0 };
        bgEnable &= valid;
        for (int bg = 0; bg < 4; bg++)
        {
            if ((bgEnable & (1 << bg)) == 0) continue;
            var buf = _bgLine[bg];
            if (mode == 0 || (mode == 1 && bg < 2)) RenderText(bg, line, buf);
            else if (mode is 1 or 2) RenderAffine(bg, line, buf);
            else RenderBitmap(mode, line, buf);
        }
        bool objOn = (_dispcnt & 0x1000) != 0;
        Array.Fill(_objColor, Clear);
        Array.Clear(_objWin);
        if (objOn || (_dispcnt & 0x8000) != 0) RenderSprites(line);
        BuildWindows(line);
        for (int bg = 0; bg < 4; bg++) _bgP[bg] = _bgcnt[bg] & 3;
        if (_viewEdit) ViewLine(ref bgEnable, ref objOn); // the layer switches (GbaPpu.View.cs): picture only
        Compose(dst, bgEnable, objOn);
        if (_viewEdit && _view.OnTop >= 0) ViewTop(dst, bgEnable, objOn);
        if (_hiScale != 0) HiResLine(line, dst, mode, bgEnable, objOn); // GbaPpu.HiRes.cs
    }

    // ---------------------------------------------------------------- backgrounds

    void RenderText(int bg, int line, ushort[] buf)
    {
        ushort cnt = _bgcnt[bg];
        int charBase = (cnt >> 2 & 3) * 0x4000, screenBase = (cnt >> 8 & 0x1F) * 0x800;
        bool c256 = (cnt & 0x80) != 0;
        int size = cnt >> 14;
        int wMask = (size & 1) != 0 ? 511 : 255, hMask = (size & 2) != 0 ? 511 : 255;
        bool mosaic = (cnt & 0x40) != 0;
        int mh = (_mosaic & 0xF) + 1, mv = (_mosaic >> 4 & 0xF) + 1;
        int ly = mosaic ? line - line % mv : line;
        int y = (ly + _vofs[bg]) & hMask;
        int ty = y >> 3;
        int sbRow = ty >= 32 ? ((size & 1) != 0 ? 2 : 1) : 0;
        int hofs = _hofs[bg];
        var hdSrc = HdTiles != null ? _hdBgSrc[bg] : null;
        for (int x = 0; x < 240; x++)
        {
            int sx = mosaic ? x - x % mh : x;
            int xx = (sx + hofs) & wMask;
            int tx = xx >> 3;
            int sb = sbRow + (tx >= 32 ? 1 : 0);
            int ea = screenBase + sb * 0x800 + ((ty & 31) * 32 + (tx & 31)) * 2;
            int entry = Vram[ea & 0xFFFF] | Vram[(ea + 1) & 0xFFFF] << 8;
            int px = (entry & 0x400) != 0 ? 7 - (xx & 7) : xx & 7;
            int py = (entry & 0x800) != 0 ? 7 - (y & 7) : y & 7;
            int tile = entry & 0x3FF;
            if (c256)
            {
                int a = charBase + tile * 64 + py * 8 + px;
                int idx = a < 0x10000 ? Vram[a] : 0;
                buf[x] = idx == 0 ? Clear : Pal(idx);
                if (hdSrc != null) HdNote(bg, x, HdSource(charBase + tile * 64, true, 0), px, py, entry);
            }
            else
            {
                int a = charBase + tile * 32 + py * 4 + (px >> 1);
                int idx = a < 0x10000 ? (Vram[a] >> ((px & 1) * 4)) & 0xF : 0;
                buf[x] = idx == 0 ? Clear : Pal((entry >> 12) * 16 + idx);
                if (hdSrc != null) HdNote(bg, x, HdSource(charBase + tile * 32, false, entry >> 12), px, py, entry);
            }
        }
    }

    /// <summary>The reference point of a rotation/scaling or bitmap line. With mosaic on, a line shows the colours of the first
    /// line of its mosaic block (GBATEK "Mosaic Function": a mosaic pixel takes the colour of the upper-left pixel it covers):
    /// the reference point moved back by PB / PD for each line since then (a reference point rewritten inside the block is not
    /// undone).</summary>
    (int X, int Y) AffineRef(int i, int line, bool mosaic)
    {
        int back = mosaic ? line % ((_mosaic >> 4 & 0xF) + 1) : 0;
        return (_curX[i] - _pb[i] * back, _curY[i] - _pd[i] * back);
    }

    void RenderAffine(int bg, int line, ushort[] buf)
    {
        int i = bg - 2;
        ushort cnt = _bgcnt[bg];
        int charBase = (cnt >> 2 & 3) * 0x4000, screenBase = (cnt >> 8 & 0x1F) * 0x800;
        int size = 128 << (cnt >> 14);
        int tiles = size >> 3;
        bool wrap = (cnt & 0x2000) != 0;
        bool mosaic = (cnt & 0x40) != 0;
        int mh = (_mosaic & 0xF) + 1;
        int pa = _pa[i], pc = _pc[i];
        var (rx, ry) = AffineRef(i, line, mosaic);
        for (int x = 0; x < 240; x++)
        {
            int sx = mosaic ? x - x % mh : x;
            int tx = (rx + pa * sx) >> 8, ty = (ry + pc * sx) >> 8;
            if (wrap) { tx &= size - 1; ty &= size - 1; }
            else if ((uint)tx >= (uint)size || (uint)ty >= (uint)size) { buf[x] = Clear; continue; }
            int tile = Vram[(screenBase + (ty >> 3) * tiles + (tx >> 3)) & 0xFFFF];
            int a = charBase + tile * 64 + (ty & 7) * 8 + (tx & 7);
            int idx = a < 0x10000 ? Vram[a] : 0;
            buf[x] = idx == 0 ? Clear : Pal(idx);
            if (HdTiles != null) HdNote(bg, x, HdSource(charBase + tile * 64, true, 0), tx & 7, ty & 7, 0);
        }
    }

    void RenderBitmap(int mode, int line, ushort[] buf)
    {
        bool mosaic = (_bgcnt[2] & 0x40) != 0;
        int mh = (_mosaic & 0xF) + 1;
        int pa = _pa[0], pc = _pc[0];
        var (rx, ry) = AffineRef(0, line, mosaic);
        int frame = (_dispcnt & 0x10) != 0 ? 0xA000 : 0;
        int w = mode == 5 ? 160 : 240, h = mode == 5 ? 128 : 160;
        for (int x = 0; x < 240; x++)
        {
            int sx = mosaic ? x - x % mh : x;
            int tx = (rx + pa * sx) >> 8, ty = (ry + pc * sx) >> 8;
            if ((uint)tx >= (uint)w || (uint)ty >= (uint)h) { buf[x] = Clear; continue; }
            switch (mode)
            {
                case 3:
                {
                    int a = (ty * 240 + tx) * 2;
                    buf[x] = (ushort)((Vram[a] | Vram[a + 1] << 8) & 0x7FFF);
                    break;
                }
                case 4:
                {
                    int idx = Vram[frame + ty * 240 + tx];
                    buf[x] = idx == 0 ? Clear : Pal(idx);
                    break;
                }
                default:
                {
                    int a = frame + (ty * 160 + tx) * 2;
                    buf[x] = (ushort)((Vram[a] | Vram[a + 1] << 8) & 0x7FFF);
                    break;
                }
            }
        }
    }

    // ---------------------------------------------------------------- sprites

    static readonly byte[] ObjW = [8, 16, 32, 64, 16, 32, 32, 64, 8, 8, 16, 32];
    static readonly byte[] ObjH = [8, 16, 32, 64, 8, 8, 16, 32, 16, 32, 32, 64];

    /// <summary>Enhancement (a host setting, not console state): draw every sprite of a line, past the OBJ rendering time a line
    /// has (1210 cycles, 954 with H-blank interval free). The GBA has no flag for it, so nothing a game can see changes.</summary>
    [NonState] public bool NoSpriteLimit;

    void RenderSprites(int line)
    {
        int budget = (_dispcnt & 0x20) != 0 ? 954 : 1210;
        bool oneD = (_dispcnt & 0x40) != 0;
        bool bitmap = BitmapMode;
        int mh = (_mosaic >> 8 & 0xF) + 1, mv = (_mosaic >> 12 & 0xF) + 1;
        _objAffineSeen = false;
        for (int n = 0; n < 128; n++)
        {
            int o = n * 8;
            int a0 = Oam[o] | Oam[o + 1] << 8, a1 = Oam[o + 2] | Oam[o + 3] << 8, a2 = Oam[o + 4] | Oam[o + 5] << 8;
            bool affine = (a0 & 0x100) != 0;
            if (!affine && (a0 & 0x200) != 0) continue;
            int objMode = a0 >> 10 & 3;
            if (objMode == 3) continue;
            int shape = a0 >> 14;
            if (shape == 3) continue;
            int si = shape * 4 + (a1 >> 14);
            int w = ObjW[si], h = ObjH[si];
            bool dbl = affine && (a0 & 0x200) != 0;
            int bw = dbl ? w * 2 : w, bh = dbl ? h * 2 : h;
            int y = a0 & 0xFF;
            int dy = (line - y) & 0xFF;
            if (dy >= bh) continue;
            budget -= affine ? 10 + bw * 2 : bw;
            if (budget < 0 && !NoSpriteLimit) break;
            int x = a1 & 0x1FF;
            if (x >= 240) x -= 512;
            if (x + bw <= 0) continue;
            bool mosaic = (a0 & 0x1000) != 0;
            if (mosaic)
            {
                int my = (line - line % mv - y) & 0xFF;
                dy = my < bh ? my : 0;
            }
            else if (affine && objMode != 2) _objAffineSeen = true; // high-resolution rotation samples it (GbaPpu.HiRes.cs)
            bool c256 = (a0 & 0x2000) != 0;
            int tileBase = a2 & 0x3FF;
            if (c256 && !oneD) tileBase &= ~1;
            int prio = a2 >> 10 & 3;
            int palBase = c256 ? 256 : 256 + (a2 >> 12) * 16;
            int rowTiles = oneD ? (w >> 3) * (c256 ? 2 : 1) : 32;
            int pa = 0x100, pb = 0, pc = 0, pd = 0x100;
            if (affine)
            {
                int g = (a1 >> 9 & 31) * 32;
                pa = (short)(Oam[g + 6] | Oam[g + 7] << 8);
                pb = (short)(Oam[g + 14] | Oam[g + 15] << 8);
                pc = (short)(Oam[g + 22] | Oam[g + 23] << 8);
                pd = (short)(Oam[g + 30] | Oam[g + 31] << 8);
            }
            bool hflip = !affine && (a1 & 0x1000) != 0, vflip = !affine && (a1 & 0x2000) != 0;
            for (int px = 0; px < bw; px++)
            {
                int sx = x + px;
                if ((uint)sx >= 240) continue;
                int qx = px;
                if (mosaic) { qx = sx - sx % mh - x; if (qx < 0) qx = 0; }
                int tx, ty;
                if (affine)
                {
                    int ix = qx - bw / 2, iy = dy - bh / 2;
                    tx = ((pa * ix + pb * iy) >> 8) + w / 2;
                    ty = ((pc * ix + pd * iy) >> 8) + h / 2;
                    if ((uint)tx >= (uint)w || (uint)ty >= (uint)h) continue;
                }
                else
                {
                    tx = hflip ? w - 1 - qx : qx;
                    ty = vflip ? h - 1 - dy : dy;
                }
                int tileNum = tileBase + (ty >> 3) * rowTiles + (tx >> 3) * (c256 ? 2 : 1);
                int idx;
                if (c256)
                {
                    int addr = ((tileNum & 0x3FF) * 32 + (ty & 7) * 8 + (tx & 7)) & 0x7FFF;
                    if (bitmap && addr < 0x4000) continue;
                    idx = Vram[0x10000 + addr];
                }
                else
                {
                    int addr = ((tileNum & 0x3FF) * 32 + (ty & 7) * 4 + ((tx & 7) >> 1)) & 0x7FFF;
                    if (bitmap && addr < 0x4000) continue;
                    idx = Vram[0x10000 + addr] >> ((tx & 1) * 4) & 0xF;
                }
                if (idx == 0) continue;
                if (objMode == 2) { _objWin[sx] = true; continue; }
                if (_objColor[sx] != Clear && prio >= _objPrio[sx]) continue;
                _objColor[sx] = Pal(palBase + idx);
                _objPrio[sx] = (byte)prio;
                _objSemi[sx] = objMode == 1;
                if (HdTiles != null)
                {
                    _hdObjSrc[sx] = HdSource(0x10000 + (tileNum & 0x3FF) * 32, c256, c256 ? 0 : a2 >> 12) | HdObjFlag;
                    _hdObjOfs[sx] = (byte)((tx & 7) | (ty & 7) << 3 | (hflip ? 0x40 : 0) | (vflip ? 0x80 : 0));
                }
            }
        }
    }

    // ---------------------------------------------------------------- windows and composition

    void BuildWindows(int line)
    {
        int enabled = _dispcnt >> 13 & 7;
        if (enabled == 0) { Array.Fill(_winMask, (byte)0x3F); return; }
        byte outside = (byte)(_winout & 0x3F), objIn = (byte)(_winout >> 8 & 0x3F);
        for (int x = 0; x < 240; x++) _winMask[x] = (enabled & 4) != 0 && _objWin[x] ? objIn : outside;
        if ((enabled & 2) != 0) ApplyWindow(_win1h, _win1v, line, (byte)(_winin >> 8 & 0x3F));
        if ((enabled & 1) != 0) ApplyWindow(_win0h, _win0v, line, (byte)(_winin & 0x3F));
    }

    void ApplyWindow(ushort hReg, ushort vReg, int line, byte mask)
    {
        int y1 = vReg >> 8, y2 = vReg & 0xFF;
        if (y2 > 160 || y1 > y2) y2 = 160;
        if (line < y1 || line >= y2) return;
        int x1 = hReg >> 8, x2 = hReg & 0xFF;
        if (x2 > 240 || x1 > x2) x2 = 240;
        for (int x = x1; x < x2; x++) _winMask[x] = mask;
    }

    void Compose(Span<uint> dst, int bgEnable, bool objOn)
    {
        // backgrounds in display order: priority, then number
        int count = 0;
        for (int p = 0; p < 4; p++)
            for (int bg = 0; bg < 4; bg++)
                if ((bgEnable & (1 << bg)) != 0 && _bgP[bg] == p) _order[count++] = bg;
        ushort backdrop = Pal(0);
        int effect = _bldcnt >> 6 & 3;
        int first = _bldcnt & 0x3F, second = _bldcnt >> 8 & 0x3F;
        int eva = Math.Min(16, _bldalpha & 0x1F), evb = Math.Min(16, _bldalpha >> 8 & 0x1F), evy = Math.Min(16, _bldy & 0x1F);
        bool track = Layers != null;
        var rgb = _rgb;
        for (int x = 0; x < 240; x++)
        {
            int mask = _winMask[x];
            ushort c1 = backdrop, c2 = backdrop;
            int l1 = 5, l2 = 5;
            int found = 0;
            bool objHere = objOn && (mask & 0x10) != 0 && _objColor[x] != Clear;
            int objPrio = objHere ? _objPrio[x] : 4;
            int k = 0;
            for (int p = 0; p < 4 && found < 2; p++)
            {
                if (objHere && objPrio == p)
                {
                    if (found++ == 0) { c1 = _objColor[x]; l1 = 4; }
                    else { c2 = _objColor[x]; l2 = 4; break; }
                }
                for (; k < count && _bgP[_order[k]] == p && found < 2; k++)
                {
                    int bg = _order[k];
                    if ((mask & (1 << bg)) == 0) continue;
                    ushort c = _bgLine[bg][x];
                    if (c == Clear) continue;
                    if (found++ == 0) { c1 = c; l1 = bg; } else { c2 = c; l2 = bg; }
                }
            }
            ushort outc = c1;
            bool used2 = false;
            if ((mask & 0x20) != 0)
            {
                bool secondOk = (second & (1 << l2)) != 0 && l1 != l2;
                if (l1 == 4 && _objSemi[x] && secondOk) { outc = Blend(c1, c2, eva, evb); used2 = true; }
                else if ((first & (1 << l1)) != 0)
                {
                    if (effect == 1 && secondOk) { outc = Blend(c1, c2, eva, evb); used2 = true; }
                    else if (effect == 2) outc = Brighten(c1, evy);
                    else if (effect == 3) outc = Darken(c1, evy);
                }
            }
            if (track) { _gWin1[x] = (byte)l1; _gWin2[x] = (byte)(used2 ? l2 : 5); }
            if (HdTiles != null) HdPixel(x, l1, outc != c1);
            _mixed[x] = outc;
        }
        // green swap (4000002h bit 0, GBATEK "Undocumented - Green Swap"): the mixed picture goes out with the green of each
        // pair of pixels exchanged
        if (_greenSwap != 0)
        {
            HdTiles?.Spoil();
            for (int x = 0; x < 240; x += 2)
            {
                int a = _mixed[x], b = _mixed[x + 1];
                _mixed[x] = (ushort)(a & ~0x3E0 | b & 0x3E0);
                _mixed[x + 1] = (ushort)(b & ~0x3E0 | a & 0x3E0);
            }
        }
        for (int x = 0; x < 240; x++) dst[x] = rgb[_mixed[x]];
        if (track) LayerLine(bgEnable, objOn);
    }

    static ushort Blend(ushort a, ushort b, int eva, int evb)
    {
        int r = Math.Min(31, ((a & 31) * eva + (b & 31) * evb) >> 4);
        int g = Math.Min(31, ((a >> 5 & 31) * eva + (b >> 5 & 31) * evb) >> 4);
        int bl = Math.Min(31, ((a >> 10 & 31) * eva + (b >> 10 & 31) * evb) >> 4);
        return (ushort)(r | g << 5 | bl << 10);
    }

    static ushort Brighten(ushort a, int evy)
    {
        int r = a & 31, g = a >> 5 & 31, b = a >> 10 & 31;
        r += (31 - r) * evy >> 4; g += (31 - g) * evy >> 4; b += (31 - b) * evy >> 4;
        return (ushort)(r | g << 5 | b << 10);
    }

    static ushort Darken(ushort a, int evy)
    {
        int r = a & 31, g = a >> 5 & 31, b = a >> 10 & 31;
        r -= r * evy >> 4; g -= g * evy >> 4; b -= b * evy >> 4;
        return (ushort)(r | g << 5 | b << 10);
    }
}
