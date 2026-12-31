using NesCore;

namespace GbaCore;

/// <summary>
/// High-resolution rotation (an enhancement, NesCore.Systems.Enhancements.HiResAffine): an extra picture at <see cref="HiResScale"/>
/// (2-4) times the console's, in which the rotation/scaling backgrounds (BG2 in mode 1, BG2 and BG3 in mode 2) and the affine
/// sprites are sampled at every output pixel's own place. Screen pixel (x, y) becomes the S x S output pixels (x + i/S, y + j/S):
/// a background's texel is (X + PA x + PB y, Y + PC x + PD y) from the line's internal reference point (GBATEK "LCD I/O BG
/// Rotation/Scaling"), a sprite's is its matrix applied to the sub-pixel's distance from the sprite's centre (GBATEK "LCD OBJ -
/// OAM Rotation/Scaling Parameters"). Sub-pixel (0, 0) is the console's own pixel exactly. Games draw a perspective floor by
/// rewriting the reference point and PA / PC every line (H-blank DMA), PB and PD then say nothing about the next line: so the
/// sub-lines follow the change from the line before (the reference point's step and PA / PC's), which is PB / PD for a picture
/// that is only rotated or scaled; after a jump (a split screen) or a line without the background, PB / PD. Every layer is then mixed again at
/// each sub-pixel as the console mixes a pixel (priorities, semi-transparent sprites, blending, brightness); the text
/// backgrounds, the plain sprites and the windows (the OBJ window too) are the console's pixels repeated. A mosaic layer shows
/// the upper-left pixel of its block, so it is repeated as well. Lines in modes 0 and 3-5, with neither an affine background nor
/// an affine sprite, in forced blank or with the green swap repeat the console's pixels. While an HD pack is attached there is
/// no such picture. Never state: the console's picture and state are the same with it on or off.
/// </summary>
public sealed partial class GbaPpu
{
    /// <summary>Enhancement (a host setting, not console state): 0 = off, else 2-4. Read at each frame's start.</summary>
    [NonState] public int HiResScale;

    [NonState] int _hiScale;
    [NonState] bool _hiSpoiled;
    [NonState] int _hiLines;
    [NonState] uint[] _hiBack = [], _hiFront = [];
    [NonState] int _hiFrontScale;
    /// <summary>RenderSprites drew an affine sprite without mosaic on this line.</summary>
    [NonState] bool _objAffineSeen;
    [NonState] readonly ushort[][] _hiBg = [new ushort[960], new ushort[960], new ushort[960], new ushort[960]];
    [NonState] readonly ushort[] _hiObjColor = new ushort[960];
    [NonState] readonly byte[] _hiObjPrio = new byte[960];
    [NonState] readonly bool[] _hiObjSemi = new bool[960];
    /// <summary>Per rotation background (BG2, BG3): the last line drawn at high resolution, its reference point and PA / PC.</summary>
    [NonState] readonly int[] _hiPrevLine = [-1, -1], _hiPrevPa = new int[2], _hiPrevPc = new int[2];
    [NonState] readonly long[] _hiPrevX = new long[2], _hiPrevY = new long[2];
    /// <summary>Per rotation background: this line's step down (1/256 texel a line) and PA / PC's change a line.</summary>
    [NonState] readonly long[] _hiStepX = new long[2], _hiStepY = new long[2];
    [NonState] readonly int[] _hiDPa = new int[2], _hiDPc = new int[2];

    /// <summary>The last completed frame's high-resolution picture (240 S x 160 S), or null.</summary>
    internal uint[]? HiResFrame => _hiFrontScale > 0 ? _hiFront : null;
    internal int HiResFrameScale => _hiFrontScale;

    void HiResStartFrame()
    {
        int s = HiResScale is >= 2 and <= 4 ? HiResScale : 0;
        _hiScale = s;
        _hiSpoiled = s == 0;
        _hiLines = 0;
        _hiPrevLine[0] = _hiPrevLine[1] = -1;
        if (s == 0) { _hiFrontScale = 0; return; }
        int n = 240 * s * 160 * s;
        if (_hiBack.Length != n) _hiBack = new uint[n];
    }

    internal void HiResEndFrame()
    {
        if (_hiScale == 0 || _hiSpoiled || _hiLines != VisibleLines || _hiScale != HiResScale) { _hiFrontScale = 0; return; }
        (_hiFront, _hiBack) = (_hiBack, _hiFront);
        if (_hiBack.Length != _hiFront.Length) _hiBack = new uint[_hiFront.Length];
        _hiFrontScale = _hiScale;
    }

    /// <summary>After line <paramref name="line"/> is drawn into <paramref name="dst"/>: its high-resolution rows (see the top of
    /// this file). <paramref name="mode"/> -1: forced blank; <paramref name="bgEnable"/> and <paramref name="objOn"/> as the
    /// line's mix used them (after the layer switches).</summary>
    void HiResLine(int line, ReadOnlySpan<uint> dst, int mode, int bgEnable, bool objOn)
    {
        if (_hiSpoiled) return;
        if (HdTiles != null) { _hiSpoiled = true; return; }
        _hiLines++;
        int affine = mode switch { 1 => bgEnable & 0x4, 2 => bgEnable & 0xC, _ => 0 };
        for (int bg = 2; bg < 4; bg++)
            if ((_bgcnt[bg] & 0x40) != 0) affine &= ~(1 << bg);
        bool objHi = objOn && _objAffineSeen;
        if ((affine == 0 && !objHi) || _greenSwap != 0 || mode < 0) { HiRepeat(line, dst); return; }
        int s = _hiScale, w = 240 * s;
        for (int bg = 0; bg < 4; bg++)
            if ((bgEnable >> bg & 1) != 0 && (affine >> bg & 1) == 0) Widen(_bgLine[bg], _hiBg[bg], s);
        if (!objHi && objOn)
        {
            Widen(_objColor, _hiObjColor, s);
            for (int x = 0, k = 0; x < 240; x++)
                for (int i = 0; i < s; i++, k++) { _hiObjPrio[k] = _objPrio[x]; _hiObjSemi[k] = _objSemi[x]; }
        }
        for (int bg = 2; bg < 4; bg++)
            if ((affine >> bg & 1) != 0) HiLineStep(bg - 2, line);
        for (int j = 0; j < s; j++)
        {
            for (int bg = 2; bg < 4; bg++)
                if ((affine >> bg & 1) != 0) HiAffineRow(bg, j);
            if (objHi) HiSprites(line, j);
            var outRow = _hiBack.AsSpan((line * s + j) * w, w);
            HiCompose(outRow, bgEnable, objOn);
            if (_viewEdit && _view.OnTop >= 0) HiViewTop(outRow, bgEnable, objOn);
        }
    }

    static void Widen(ushort[] src, ushort[] dst, int s)
    {
        for (int x = 0, k = 0; x < 240; x++)
        {
            ushort c = src[x];
            for (int i = 0; i < s; i++) dst[k++] = c;
        }
    }

    void HiRepeat(int line, ReadOnlySpan<uint> dst)
    {
        int s = _hiScale, w = 240 * s;
        var first = _hiBack.AsSpan(line * s * w, w);
        for (int x = 0, o = 0; x < 240; x++)
        {
            uint c = dst[x];
            for (int i = 0; i < s; i++) first[o++] = c;
        }
        for (int j = 1; j < s; j++) first.CopyTo(_hiBack.AsSpan((line * s + j) * w, w));
    }

    static long FloorDiv(long a, long b) => a >= 0 ? a / b : ~(~a / b);

    /// <summary>The way rotation background <paramref name="r"/> goes on below line <paramref name="line"/> (see the top of
    /// this file): from the line before when it was drawn here too and the change is no jump (the reference point moved less
    /// than a few line widths, PA / PC's length at most doubled or halved), else PB / PD.</summary>
    void HiLineStep(int r, int line)
    {
        int pa = _pa[r], pc = _pc[r];
        long stepX = _pb[r], stepY = _pd[r];
        int dpa = 0, dpc = 0;
        if (_hiPrevLine[r] == line - 1)
        {
            long ex = _curX[r] - _hiPrevX[r], ey = _curY[r] - _hiPrevY[r];
            long len = Math.Abs((long)pa) + Math.Abs((long)pc), plen = Math.Abs((long)_hiPrevPa[r]) + Math.Abs((long)_hiPrevPc[r]);
            long span = (len + plen) * 256 + 16 * 256;
            if (Math.Abs(ex) <= span && Math.Abs(ey) <= span && len <= plen * 2 + 64 && plen <= len * 2 + 64)
            {
                stepX = ex; stepY = ey;
                dpa = pa - _hiPrevPa[r]; dpc = pc - _hiPrevPc[r];
            }
        }
        _hiStepX[r] = stepX; _hiStepY[r] = stepY; _hiDPa[r] = dpa; _hiDPc[r] = dpc;
        _hiPrevLine[r] = line; _hiPrevX[r] = _curX[r]; _hiPrevY[r] = _curY[r]; _hiPrevPa[r] = pa; _hiPrevPc[r] = pc;
    }

    /// <summary>Sub-row <paramref name="j"/> of a rotation/scaling background without mosaic, as <see cref="RenderAffine"/>
    /// draws it: sub-pixel k = x S + i at X + step j/S + (PA + dPA j/S) k/S from the line's reference point, in 1/(256 S²) texel
    /// (<see cref="HiLineStep"/>).</summary>
    void HiAffineRow(int bg, int j)
    {
        int s = _hiScale, n = 240 * s;
        int r = bg - 2;
        ushort cnt = _bgcnt[bg];
        int charBase = (cnt >> 2 & 3) * 0x4000, screenBase = (cnt >> 8 & 0x1F) * 0x800;
        int size = 128 << (cnt >> 14);
        int tiles = size >> 3;
        bool wrap = (cnt & 0x2000) != 0;
        long s2 = s * s, den = 256 * s2;
        long sx = _curX[r] * s2 + _hiStepX[r] * j * s, sy = _curY[r] * s2 + _hiStepY[r] * j * s;
        int qx = (int)FloorDiv(sx, den), rx = (int)(sx - qx * den);
        int qy = (int)FloorDiv(sy, den), ry = (int)(sy - qy * den);
        long pa = (long)_pa[r] * s + (long)_hiDPa[r] * j, pc = (long)_pc[r] * s + (long)_hiDPc[r] * j;
        int dqx = (int)FloorDiv(pa, den), drx = (int)(pa - dqx * den);
        int dqy = (int)FloorDiv(pc, den), dry = (int)(pc - dqy * den);
        int d = (int)den;
        var buf = _hiBg[bg];
        for (int k = 0; k < n; k++)
        {
            int tx = qx, ty = qy;
            qx += dqx; rx += drx;
            if (rx >= d) { rx -= d; qx++; }
            qy += dqy; ry += dry;
            if (ry >= d) { ry -= d; qy++; }
            if (wrap) { tx &= size - 1; ty &= size - 1; }
            else if ((uint)tx >= (uint)size || (uint)ty >= (uint)size) { buf[k] = Clear; continue; }
            int tile = Vram[(screenBase + (ty >> 3) * tiles + (tx >> 3)) & 0xFFFF];
            int a = charBase + tile * 64 + (ty & 7) * 8 + (tx & 7);
            int idx = a < 0x10000 ? Vram[a] : 0;
            buf[k] = idx == 0 ? Clear : Pal(idx);
        }
    }

    /// <summary>Sub-row <paramref name="j"/> of the sprites, as <see cref="RenderSprites"/> draws them (the same OAM order,
    /// time limit and priorities): an affine sprite without mosaic at each sub-pixel's own place, the others repeated.</summary>
    void HiSprites(int line, int j)
    {
        int s = _hiScale, n = 240 * s;
        Array.Fill(_hiObjColor, Clear, 0, n);
        int budget = (_dispcnt & 0x20) != 0 ? 954 : 1210;
        bool oneD = (_dispcnt & 0x40) != 0;
        bool bitmap = BitmapMode;
        int mh = (_mosaic >> 8 & 0xF) + 1, mv = (_mosaic >> 12 & 0xF) + 1;
        for (int nObj = 0; nObj < 128; nObj++)
        {
            int o = nObj * 8;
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
            if (objMode == 2) continue; // the OBJ window: the console's, repeated (BuildWindows)
            bool mosaic = (a0 & 0x1000) != 0;
            if (mosaic)
            {
                int my = (line - line % mv - y) & 0xFF;
                dy = my < bh ? my : 0;
            }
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
            bool fine = affine && !mosaic; // sampled per sub-pixel
            long den = 256 * s;
            for (int px = 0; px < bw; px++)
            {
                int sx = x + px;
                if ((uint)sx >= 240) continue;
                int qx = px;
                if (mosaic) { qx = sx - sx % mh - x; if (qx < 0) qx = 0; }
                for (int i = 0; i < s; i++)
                {
                    int k = sx * s + i;
                    int tx, ty;
                    if (fine)
                    {
                        long ix = (long)(qx - bw / 2) * s + i, iy = (long)(dy - bh / 2) * s + j;
                        tx = (int)FloorDiv(pa * ix + pb * iy, den) + w / 2;
                        ty = (int)FloorDiv(pc * ix + pd * iy, den) + h / 2;
                        if ((uint)tx >= (uint)w || (uint)ty >= (uint)h) continue;
                    }
                    else if (affine)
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
                    if (_hiObjColor[k] != Clear && prio >= _hiObjPrio[k]) continue;
                    _hiObjColor[k] = Pal(palBase + idx);
                    _hiObjPrio[k] = (byte)prio;
                    _hiObjSemi[k] = objMode == 1;
                }
            }
        }
        if (_viewEdit)
        {
            // the layer switches' hidden sprite priorities (ViewLine)
            uint objHidden = _view.Hides(4) ? 0x0F : _view.Hidden >> 5 & 0x0F;
            if (objHidden != 0)
                for (int k = 0; k < n; k++)
                    if (_hiObjColor[k] != Clear && (objHidden >> _hiObjPrio[k] & 1) != 0) _hiObjColor[k] = Clear;
        }
    }

    /// <summary><see cref="Compose"/> over the sub-pixels of a row (the windows of each console pixel).</summary>
    void HiCompose(Span<uint> dst, int bgEnable, bool objOn)
    {
        int s = _hiScale;
        int count = 0;
        for (int p = 0; p < 4; p++)
            for (int bg = 0; bg < 4; bg++)
                if ((bgEnable & (1 << bg)) != 0 && _bgP[bg] == p) _order[count++] = bg;
        ushort backdrop = Pal(0);
        int effect = _bldcnt >> 6 & 3;
        int first = _bldcnt & 0x3F, second = _bldcnt >> 8 & 0x3F;
        int eva = Math.Min(16, _bldalpha & 0x1F), evb = Math.Min(16, _bldalpha >> 8 & 0x1F), evy = Math.Min(16, _bldy & 0x1F);
        var rgb = _rgb;
        for (int x = 0, kk = 0; x < 240; x++)
        {
            int mask = _winMask[x];
            for (int i = 0; i < s; i++, kk++)
            {
                ushort c1 = backdrop, c2 = backdrop;
                int l1 = 5, l2 = 5;
                int found = 0;
                bool objHere = objOn && (mask & 0x10) != 0 && _hiObjColor[kk] != Clear;
                int objPrio = objHere ? _hiObjPrio[kk] : 4;
                int k = 0;
                for (int p = 0; p < 4 && found < 2; p++)
                {
                    if (objHere && objPrio == p)
                    {
                        if (found++ == 0) { c1 = _hiObjColor[kk]; l1 = 4; }
                        else { c2 = _hiObjColor[kk]; l2 = 4; break; }
                    }
                    for (; k < count && _bgP[_order[k]] == p && found < 2; k++)
                    {
                        int bg = _order[k];
                        if ((mask & (1 << bg)) == 0) continue;
                        ushort c = _hiBg[bg][kk];
                        if (c == Clear) continue;
                        if (found++ == 0) { c1 = c; l1 = bg; } else { c2 = c; l2 = bg; }
                    }
                }
                ushort outc = c1;
                if ((mask & 0x20) != 0)
                {
                    bool secondOk = (second & (1 << l2)) != 0 && l1 != l2;
                    if (l1 == 4 && _hiObjSemi[kk] && secondOk) outc = Blend(c1, c2, eva, evb);
                    else if ((first & (1 << l1)) != 0)
                    {
                        if (effect == 1 && secondOk) outc = Blend(c1, c2, eva, evb);
                        else if (effect == 2) outc = Brighten(c1, evy);
                        else if (effect == 3) outc = Darken(c1, evy);
                    }
                }
                dst[kk] = rgb[outc];
            }
        }
    }

    /// <summary><see cref="ViewTop"/> over the sub-pixels of a row.</summary>
    void HiViewTop(Span<uint> dst, int bgEnable, bool objOn)
    {
        int top = _view.OnTop, s = _hiScale;
        var rgb = _rgb;
        if (top == 4 && !objOn) return;
        if (top < 4 && (bgEnable >> top & 1) == 0) return;
        var line = top == 4 ? _hiObjColor : _hiBg[top];
        int bit = top == 4 ? 0x10 : 1 << top;
        for (int x = 0, k = 0; x < 240; x++)
            for (int i = 0; i < s; i++, k++)
                if ((_winMask[x] & bit) != 0 && line[k] != Clear) dst[k] = rgb[line[k] & 0x7FFF];
    }
}
