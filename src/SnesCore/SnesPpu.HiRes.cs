using NesCore;

namespace SnesCore;

/// <summary>
/// High-resolution Mode 7 (an enhancement, NesCore.Systems.Enhancements.HiResAffine): an extra picture at <see cref="HiResScale"/>
/// (2-4) times the console's, in which BG1 of a Mode 7 line is sampled at every output pixel's own place on the 1024x1024
/// plane. Screen pixel (x, y) of the console's picture becomes the S x S output pixels (x + i/S, y + j/S): the matrix
/// (fullsnes "SNES PPU Rotation/Scaling") gives the plane position x' = X0 + A x + B y, y' = Y0 + C x + D y of each of them.
/// Sub-pixel (0, 0) is the console's own pixel exactly, with the hardware's truncations; the others add A i/S (C i/S) across and
/// B j/S (D j/S) down. Games change the matrix every line by HDMA (a perspective floor); with <see cref="SmoothPerspective"/>
/// a line's sub-lines instead blend its start and step into the next line's, so the floor has no line steps. A line is drawn
/// when the next one is (its matrix is known then), at the frame's end for the last.
///
/// Everything but BG1 (BG2 of EXTBG, the sprites, the windows, colour math, brightness) is the console's pixel repeated: each
/// sub-pixel is mixed again as the console mixes the pixel, with BG1's colour (or its transparency) at that sub-pixel and every
/// other layer's as drawn. Lines not in Mode 7, a mosaic BG1, forced blank and lines without BG1 repeat the console's pixels.
/// A frame with a hi-res (512-dot) or interlaced line, or while an HD pack is attached, has no such picture (the hosts show the
/// console's). Never state: the console's picture and state are the same with it on or off.
/// </summary>
public sealed partial class SnesPpu
{
    /// <summary>Enhancement (a host setting, not console state): 0 = off, else 2-4. Read at each frame's start.</summary>
    [NonState] public int HiResScale;
    /// <summary>Enhancement: blend the Mode 7 matrix of one line into the next for the sub-lines between them.</summary>
    [NonState] public bool SmoothPerspective;

    /// <summary>The scale of the frame being drawn (0: none is drawn).</summary>
    [NonState] int _hiScale;
    /// <summary>The frame being drawn cannot have a high-resolution picture (a hi-res or interlaced line, an HD pack).</summary>
    [NonState] bool _hiSpoiled;
    /// <summary>Lines drawn into the frame (a frame begun mid-way, after a state load, has fewer and is not shown).</summary>
    [NonState] int _hiLines;
    [NonState] uint[] _hiBack = [], _hiFront = [];
    [NonState] int _hiFrontW, _hiFrontH, _hiFrontScale;
    [NonState] readonly HiLine[] _hiLine = [new(), new()];
    /// <summary>The line drawn but not yet written (it waits for the next line's matrix), or -1.</summary>
    [NonState] int _hiPending = -1;

    /// <summary>The last completed frame's high-resolution picture, or null (<see cref="NesCore.Systems.IHiResPictureCore"/>).</summary>
    internal uint[]? HiResFrame => _hiFrontScale > 0 ? _hiFront : null;
    internal int HiResWidth => _hiFrontW;
    internal int HiResHeight => _hiFrontH;
    internal int HiResFrameScale => _hiFrontScale;

    /// <summary>One Mode 7 line waiting to be written: the matrix's start and steps, and per pixel what the mix needs besides BG1.</summary>
    sealed class HiLine
    {
        public int Row, Bright, AdSub, WSel, Z0, Over;
        public ushort Fixed;
        /// <summary>Plane position of the line's pixel 0 (1/256 texel), per pixel across (A, C; negated by the X flip), per line
        /// down (B, D; negated by the Y flip).</summary>
        public long P0x, P0y;
        public int DPx, DPy, DRx, DRy;
        public readonly ushort[] Pal = new ushort[256];
        public readonly ushort[] BaseC = new ushort[256], MainC = new ushort[256], SubC = new ushort[256];
        public readonly int[] MainZ = new int[256], SubZ = new int[256];
        public readonly byte[] MainL = new byte[256], SubL = new byte[256], Flags = new byte[256];
        public readonly uint[] BaseOut = new uint[256];
    }

    const byte HiBg1Main = 1, HiBg1Sub = 2, HiBlack = 4, HiMath = 8, HiObjMath = 16;

    void HiResStartFrame()
    {
        int s = HiResScale is >= 2 and <= 4 ? HiResScale : 0;
        _hiScale = s;
        _hiSpoiled = s == 0;
        _hiLines = 0;
        _hiPending = -1;
        if (s == 0) { _hiFrontScale = 0; return; }
        int n = 256 * s * 239 * s;
        if (_hiBack.Length != n) _hiBack = new uint[n];
    }

    /// <summary>At the frame's end (<paramref name="rows"/> output rows): the waiting line is written and the picture shown.</summary>
    internal void HiResEndFrame(int rows)
    {
        if (_hiScale == 0) { _hiFrontScale = 0; return; }
        if (_hiPending >= 0 && !_hiSpoiled) HiWriteM7(_hiLine[_hiPending], null);
        _hiPending = -1;
        if (_hiSpoiled || _hiLines != rows || _hiScale != HiResScale) { _hiFrontScale = 0; return; }
        (_hiFront, _hiBack) = (_hiBack, _hiFront);
        if (_hiBack.Length != _hiFront.Length) _hiBack = new uint[_hiFront.Length];
        _hiFrontW = 256 * _hiScale; _hiFrontH = rows * _hiScale; _hiFrontScale = _hiScale;
    }

    /// <summary>After line <paramref name="v"/> is drawn into <paramref name="dst"/> (row <paramref name="row"/>): its
    /// high-resolution rows (see the top of this file). The mix's registers are RenderLine's locals (the layer switches' too).</summary>
    void HiResLine(int v, int row, ReadOnlySpan<uint> dst, bool hires, int mode, int drawn, byte[] z, bool bg3Top, int tmw, int tsw, int adSub, int wSel,
        ushort backdrop, ushort fixedColor, int bright)
    {
        if (_hiSpoiled) return;
        if (hires || Interlace || HdTiles != null || row >= 239) { _hiSpoiled = true; return; }
        _hiLines++;
        bool m7 = mode == 7 && !ForcedBlank && (drawn & 1) != 0 && (Mosaic & 1) == 0;
        HiLine? cur = null;
        if (m7)
        {
            cur = _hiLine[_hiPending == 0 ? 1 : 0];
            HiPlan(cur, v, row, dst, drawn, z, bg3Top, tmw, tsw, adSub, wSel, backdrop, fixedColor, bright);
        }
        if (_hiPending >= 0) HiWriteM7(_hiLine[_hiPending], cur);
        _hiPending = -1;
        if (cur == null) HiRepeat(row, dst);
        else if (SmoothPerspective) _hiPending = cur == _hiLine[0] ? 0 : 1;
        else HiWriteM7(cur, null);
    }

    /// <summary>The console's pixels of a row, each S x S.</summary>
    void HiRepeat(int row, ReadOnlySpan<uint> dst)
    {
        int s = _hiScale, w = 256 * s;
        var first = _hiBack.AsSpan(row * s * w, w);
        for (int x = 0, o = 0; x < 256; x++)
        {
            uint c = dst[x];
            for (int i = 0; i < s; i++) first[o++] = c;
        }
        for (int j = 1; j < s; j++) first.CopyTo(_hiBack.AsSpan((row * s + j) * w, w));
    }

    /// <summary>A Mode 7 line's matrix (as <see cref="RenderMode7"/> computes it for BG1, no mosaic) and its mix without BG1.</summary>
    void HiPlan(HiLine p, int v, int row, ReadOnlySpan<uint> dst, int drawn, byte[] z, bool bg3Top, int tmw, int tsw, int adSub, int wSel,
        ushort backdrop, ushort fixedColor, int bright)
    {
        int a = M7A, b = M7B, c = M7C, d = M7D;
        int cx = Sign13(M7X), cy = Sign13(M7Y), h = Sign13(M7Hofs), vo = Sign13(M7Vofs);
        bool flipY = (M7Sel & 2) != 0, flipX = (M7Sel & 1) != 0;
        int sy = flipY ? 255 - v : v;
        int hh = Clip10(h - cx), vv = Clip10(vo - cy);
        int bx = ((a * hh) & ~63) + ((b * vv) & ~63) + ((b * sy) & ~63) + (cx << 8);
        int by = ((c * hh) & ~63) + ((d * vv) & ~63) + ((d * sy) & ~63) + (cy << 8);
        p.P0x = flipX ? bx + (long)a * 255 : bx;
        p.P0y = flipX ? by + (long)c * 255 : by;
        p.DPx = flipX ? -a : a; p.DPy = flipX ? -c : c;
        p.DRx = flipY ? -b : b; p.DRy = flipY ? -d : d;
        p.Over = M7Sel >> 6;
        p.Row = row; p.Bright = bright; p.AdSub = adSub; p.WSel = wSel; p.Z0 = z[0]; p.Fixed = fixedColor;
        bool direct = (CgWSel & 1) != 0;
        for (int i = 0; i < 256; i++) p.Pal[i] = (ushort)((direct ? DirectColor(i, 0) : Color(i)) | 0x8000);
        bool useSub = (wSel & 0x02) != 0; // a hi-res line never comes here
        var bg1 = _bgColor[0];
        for (int x = 0; x < 256; x++)
        {
            byte win = _window[x];
            int mainMask = Tm & drawn & ~(tmw & win);
            int ml = 5, mz = -1;
            ushort mc = backdrop;
            Pick(mainMask & ~1, x, x, z, bg3Top, ref ml, ref mz, ref mc);
            int sl = 5, sz = -1;
            ushort sc = fixedColor;
            int subMask = useSub ? Ts & drawn & ~(tsw & win) : 0;
            if (useSub) Pick(subMask & ~1, x, x, z, bg3Top, ref sl, ref sz, ref sc);
            bool colorWin = (win & 0x20) != 0;
            int black = wSel >> 6, region = wSel >> 4 & 3;
            bool forceBlack = black == 3 || (black == 1 && !colorWin) || (black == 2 && colorWin);
            bool mathAllowed = region == 0 || (region == 1 && colorWin) || (region == 2 && !colorWin);
            p.MainL[x] = (byte)ml; p.MainZ[x] = mz; p.MainC[x] = mc;
            p.SubL[x] = (byte)sl; p.SubZ[x] = sz; p.SubC[x] = sc;
            p.Flags[x] = (byte)(((mainMask & 1) != 0 ? HiBg1Main : 0) | ((subMask & 1) != 0 ? HiBg1Sub : 0) | (forceBlack ? HiBlack : 0)
                | (mathAllowed ? HiMath : 0) | (_objMath[x] ? HiObjMath : 0));
            p.BaseC[x] = bg1[x];
            p.BaseOut[x] = dst[x];
        }
    }

    /// <summary>Writes a planned Mode 7 line's S rows; <paramref name="next"/>: the next line's plan to blend into (smooth
    /// perspective), or null for the line's own matrix all the way down.</summary>
    void HiWriteM7(HiLine p, HiLine? next)
    {
        int s = _hiScale, w = 256 * s;
        long s2 = s * s, den = 256 * s2;
        if (next != null && !Continues(p, next)) next = null;
        for (int j = 0; j < s; j++)
        {
            // positions in 1/(256 S^2) texel: sub-pixel (i, j) of pixel x is P0 S^2 + j S dR + (x S + i) dP S (plain), or with the
            // next line's start and step blended in by j / S
            long startX, startY, stepX, stepY;
            if (next != null)
            {
                startX = p.P0x * s2 + j * s * (next.P0x - p.P0x);
                startY = p.P0y * s2 + j * s * (next.P0y - p.P0y);
                stepX = (long)p.DPx * s + (long)j * (next.DPx - p.DPx);
                stepY = (long)p.DPy * s + (long)j * (next.DPy - p.DPy);
            }
            else
            {
                startX = p.P0x * s2 + (long)j * s * p.DRx;
                startY = p.P0y * s2 + (long)j * s * p.DRy;
                stepX = (long)p.DPx * s;
                stepY = (long)p.DPy * s;
            }
            int qx = (int)FloorDiv(startX, den), rx = (int)(startX - qx * den);
            int qy = (int)FloorDiv(startY, den), ry = (int)(startY - qy * den);
            int dqx = (int)FloorDiv(stepX, den), drx = (int)(stepX - dqx * den);
            int dqy = (int)FloorDiv(stepY, den), dry = (int)(stepY - dqy * den);
            int d = (int)den;
            var outRow = _hiBack.AsSpan((p.Row * s + j) * w, w);
            int o = 0;
            for (int x = 0; x < 256; x++)
            {
                ushort baseC = p.BaseC[x];
                uint baseOut = p.BaseOut[x];
                for (int i = 0; i < s; i++)
                {
                    ushort c = M7Texel(p, qx, qy);
                    outRow[o++] = c == baseC ? baseOut : HiMix(p, x, c);
                    qx += dqx; rx += drx;
                    if (rx >= d) { rx -= d; qx++; }
                    qy += dqy; ry += dry;
                    if (ry >= d) { ry -= d; qy++; }
                }
            }
        }
    }

    /// <summary>The next line goes on from this one (the same floor, not a split screen's other view): its start within a few
    /// line widths of where this line's matrix puts it, its step at most twice as long or half as long.</summary>
    static bool Continues(HiLine p, HiLine n)
    {
        long ex = Math.Abs(n.P0x - p.P0x - p.DRx), ey = Math.Abs(n.P0y - p.P0y - p.DRy);
        long span = (Math.Abs((long)p.DPx) + Math.Abs((long)p.DPy) + Math.Abs((long)n.DPx) + Math.Abs((long)n.DPy)) * 256 + 16 * 256;
        if (ex > span || ey > span) return false;
        long len = Math.Abs((long)p.DPx) + Math.Abs((long)p.DPy), nlen = Math.Abs((long)n.DPx) + Math.Abs((long)n.DPy);
        return nlen <= len * 2 + 64 && len <= nlen * 2 + 64;
    }

    static long FloorDiv(long a, long b) => a >= 0 ? a / b : ~(~a / b);

    /// <summary>BG1's colour at plane texel (<paramref name="px"/>, <paramref name="py"/>) as RenderMode7 finds it: 0 =
    /// transparent, else the colour with bit 15 set.</summary>
    ushort M7Texel(HiLine p, int px, int py)
    {
        bool outside = ((px | py) & ~0x3FF) != 0;
        if (outside && p.Over == 2) return 0;
        int tile = outside && p.Over == 3 ? 0 : Vram[(((py & 0x3FF) >> 3) * 128 + ((px & 0x3FF) >> 3)) * 2];
        int pix = Vram[(tile * 64 + (py & 7) * 8 + (px & 7)) * 2 + 1];
        return pix == 0 ? (ushort)0 : p.Pal[pix];
    }

    /// <summary>RenderLine's mix of pixel <paramref name="x"/> with BG1's colour <paramref name="c"/> (0: transparent) and the
    /// other layers as drawn (never a hi-res line).</summary>
    uint HiMix(HiLine p, int x, ushort c)
    {
        int f = p.Flags[x];
        int mainLayer = p.MainL[x], subLayer = p.SubL[x];
        ushort mainColor = p.MainC[x], subColor = p.SubC[x];
        if (c != 0)
        {
            // BG1 is the first layer Pick looks at: it wins unless another layer is strictly in front
            if ((f & HiBg1Main) != 0 && p.MainZ[x] <= p.Z0) { mainLayer = 0; mainColor = (ushort)(c & 0x7FFF); }
            if ((f & HiBg1Sub) != 0 && p.SubZ[x] <= p.Z0) { subLayer = 0; subColor = (ushort)(c & 0x7FFF); }
        }
        bool subBackdrop = subLayer == 5;
        bool forceBlack = (f & HiBlack) != 0;
        int adSub = p.AdSub, wSel = p.WSel;
        bool layerMath = mainLayer == 4 ? (adSub & 0x10) != 0 && (f & HiObjMath) != 0 : (adSub >> mainLayer & 1) != 0;
        ushort outMain = forceBlack ? (ushort)0 : mainColor;
        if ((f & HiMath) != 0 && layerMath)
        {
            ushort operand = (wSel & 0x02) != 0 ? (subBackdrop ? p.Fixed : subColor) : p.Fixed;
            bool half = (adSub & 0x40) != 0 && !forceBlack && !((wSel & 0x02) != 0 && subBackdrop);
            outMain = Blend(outMain, operand, (adSub & 0x80) != 0, half);
        }
        return ToArgb(outMain, p.Bright);
    }
}
