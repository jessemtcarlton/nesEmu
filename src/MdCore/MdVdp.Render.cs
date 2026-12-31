using NesCore;

namespace MdCore;

// The picture, one line at a time: the line is drawn as the registers, VRAM, CRAM and VSRAM are at the start of its picture
// time, so changes made in the horizontal blank (H interrupt raster effects, palette changes) show on the next line; changes in
// the middle of a line's picture show from the next line (the renderer is line-accurate, not dot-accurate). Planes B and A (or
// the window), sprites with the per-line limits, masking and the overflow / collision flags, shadow / highlight, both widths
// and both interlace modes (double resolution: 8x16 tiles, 448 lines, each field drawn into its own rows).
public sealed partial class MdVdp
{
    /// <summary>The picture: 320 pixels a row (a 256-pixel H32 line uses the first 256), up to 480 rows (double resolution).</summary>
    [NonState] public readonly uint[] Screen = new uint[320 * 480];
    /// <summary>Colours as 0xAARRGGBB: normal (0-63), shadow (64-127), highlight (128-191).</summary>
    [NonState] readonly uint[] _rgb = new uint[192];
    // a line's layers: bit 6 the tile's priority (kept on transparent pixels for shadow / highlight), bits 5-0 the colour,
    // bits 3-0 zero for a transparent pixel
    [NonState] readonly byte[] _lineA = new byte[336], _lineB = new byte[336], _lineS = new byte[336];
    [NonState] readonly int[] _lineSprites = new int[80];

    /// <summary>Enhancement (a host setting, not console state): draw every sprite of a line, past the chip's 20 sprites / 320
    /// dots (H32: 16 / 256). The overflow and collision flags, the X = 0 masking and the next line's "ran out of dots" state still
    /// come from what the chip would draw; only the picture changes.</summary>
    [NonState] public bool NoSpriteLimit;
    bool _prevLineDotOverflow;

    /// <summary>Intensity steps of a colour channel (0-14): shadow = n, normal = 2n, highlight = 7 + n, on a linear scale.</summary>
    static uint Level(int v) => (uint)(v * 255 / 14);

    void UpdateColor(int i)
    {
        int c = Cram[i];
        int r = (c >> 1) & 7, g = (c >> 5) & 7, b = (c >> 9) & 7;
        _rgb[i] = 0xFF000000 | Level(r * 2) << 16 | Level(g * 2) << 8 | Level(b * 2);
        _rgb[64 + i] = 0xFF000000 | Level(r) << 16 | Level(g) << 8 | Level(b);
        _rgb[128 + i] = 0xFF000000 | Level(7 + r) << 16 | Level(7 + g) << 8 | Level(7 + b);
    }

    void RebuildPalette()
    {
        for (int i = 0; i < 64; i++) UpdateColor(i);
    }

    /// <summary>Picture rows the frame has: the picture lines, doubled in double-resolution interlace.</summary>
    public int OutputLines => Interlace == 3 ? PictureLines * 2 : PictureLines;

    static int PlaneCells(int bits) => bits switch { 1 => 64, 3 => 128, _ => 32 };

    /// <summary>When set (a 32X is attached), <see cref="RenderLine"/> marks here the dots of the line that show the backdrop,
    /// where the 32X's picture shows through.</summary>
    [NonState] public bool[]? Backdrop;

    /// <summary>Screen row of picture line <paramref name="y"/> (two fields interleave in double-resolution interlace).</summary>
    public int RowOf(int y) => Interlace == 3 ? y * 2 + (OddField ? 1 : 0) : y;

    /// <summary>Draws picture line <paramref name="y"/> into <see cref="Screen"/>.</summary>
    public void RenderLine(int y)
    {
        var mask = Backdrop;
        if (mask != null) Array.Fill(mask, true);
        int width = H40 ? 320 : 256;
        bool im2 = Interlace == 3;
        int row = im2 ? y * 2 + (OddField ? 1 : 0) : y;
        if (row >= 480) return;
        bool hd = HdTiles != null;
        if (hd) HdLineStart(y, width); // MdVdp.Hd.cs
        var dst = Screen.AsSpan(row * 320, width);
        bool sh = ShadowHighlight;
        int bd = Regs[7] & 0x3F;
        if (!DisplayOn)
        {
            dst.Fill(_rgb[bd]);
            return;
        }
        int lineY = im2 ? y * 2 + (OddField ? 1 : 0) : y;

        // plane sizes (128 wide limits the height to 32, 64 wide to 64)
        int pw = PlaneCells(Regs[16] & 3), ph = PlaneCells((Regs[16] >> 4) & 3);
        if (pw == 128) ph = 32;
        else if (pw == 64 && ph == 128) ph = 64;

        // horizontal scroll of this line
        int hsBase = (Regs[13] & 0x3F) << 10;
        int hsOff = (Regs[11] & 3) switch { 1 => (y & 7) * 4, 2 => (y & ~7) * 4, 3 => y * 4, _ => 0 };
        int ha = (hsBase + hsOff) & 0xFFFF;
        int hsA = (Vram[ha] << 8 | Vram[ha + 1]) & 0x3FF;
        int hsB = (Vram[(ha + 2) & 0xFFFF] << 8 | Vram[(ha + 3) & 0xFFFF]) & 0x3FF;

        // window: whole line by the vertical position, else a range of columns by the horizontal one
        int wx0 = 0, wx1;
        int wvp = (Regs[18] & 0x1F) * 8;
        bool vWin = (Regs[18] & 0x80) != 0 ? y >= wvp : y < wvp;
        if (vWin) wx1 = width;
        else
        {
            int whp = Math.Min((Regs[17] & 0x1F) * 16, width);
            if ((Regs[17] & 0x80) != 0) { wx0 = whp; wx1 = width; }
            else wx1 = whp;
        }

        int ntA = (Regs[2] & 0x38) << 10, ntB = (Regs[4] & 7) << 13;
        DrawPlane(_lineB, ntB, hsB, 1, lineY, pw, ph, im2, 0, width);
        if (wx1 > wx0)
        {
            if (wx0 > 0) DrawPlane(_lineA, ntA, hsA, 0, lineY, pw, ph, im2, 0, wx0);
            if (wx1 < width) DrawPlane(_lineA, ntA, hsA, 0, lineY, pw, ph, im2, wx1, width);
            DrawWindow(lineY, im2, wx0, wx1);
        }
        else DrawPlane(_lineA, ntA, hsA, 0, lineY, pw, ph, im2, 0, width);
        DrawSprites(lineY, im2, width);
        if (_viewEdit) ViewLine(width, wx0, wx1, ref sh); // the layer switches (MdVdp.View.cs): picture only
        bool track = Layers != null;

        for (int x = 0; x < width; x++)
        {
            int s = _lineS[x], a = _lineA[x], b = _lineB[x];
            bool so = (s & 0x0F) != 0, ao = (a & 0x0F) != 0, bo = (b & 0x0F) != 0;
            // the planes' winner: A high, B high, A low, B low, backdrop
            int plane;
            bool planeHigh;
            if (ao && (a & 0x40) != 0) { plane = a; planeHigh = true; }
            else if (bo && (b & 0x40) != 0) { plane = b; planeHigh = true; }
            else if (ao) { plane = a; planeHigh = false; }
            else if (bo) { plane = b; planeHigh = false; }
            else { plane = bd; planeHigh = false; }
            bool spriteWins = so && ((s & 0x40) != 0 || !planeHigh);
            if (track) _mdWin[x] = (byte)(spriteWins ? 0 : ao && ((a & 0x40) != 0 || !(bo && (b & 0x40) != 0)) ? 1 : bo ? 2 : 3);
            if (mask != null) mask[x] = !spriteWins && !ao && !bo;
            if (hd)
            {
                int planeFrom = ao && ((a & 0x40) != 0 || !(bo && (b & 0x40) != 0)) ? 1 : bo ? 2 : 3;
                HdWinner(x, spriteWins ? 0 : planeFrom, planeFrom, sh, s, a, b); // MdVdp.Hd.cs
            }
            if (!sh)
            {
                dst[x] = _rgb[(spriteWins ? s : plane) & 0x3F];
                continue;
            }
            // shadow / highlight: the planes are shadowed unless one of them has its priority bit here
            int bank = ((a | b) & 0x40) != 0 ? 0 : 64;
            if (spriteWins)
            {
                int sc = s & 0x3F;
                if (sc == 0x3E) { dst[x] = _rgb[(bank == 64 ? 0 : 128) + (plane & 0x3F)]; continue; } // highlight operator
                if (sc == 0x3F) { dst[x] = _rgb[64 + (plane & 0x3F)]; continue; }                    // shadow operator
                // a high-priority sprite, and colour 14 of any palette, is drawn at normal intensity
                dst[x] = _rgb[((s & 0x40) != 0 || (sc & 0x0F) == 0x0E ? 0 : bank) + sc];
            }
            else dst[x] = _rgb[bank + (plane & 0x3F)];
        }
        if ((Regs[0] & 0x20) != 0)
        {
            dst[..8].Fill(_rgb[bd]);
            if (mask != null) Array.Fill(mask, true, 0, 8);
            if (hd) Array.Fill(_hdSrc, -1, 0, 8);
        }
        if (hd) HdLineEnd(y, width, dst);
        if (track) LayerLine(width, wx0, wx1);
    }

    /// <summary>Draws a scroll plane's pixels for screen columns [<paramref name="x0"/>, <paramref name="x1"/>).</summary>
    void DrawPlane(byte[] line, int nt, int hs, int plane, int lineY, int pw, int ph, bool im2, int x0, int x1)
    {
        int tileH = im2 ? 16 : 8;
        int wmask = pw * 8 - 1, hmask = ph * tileH - 1;
        bool colScroll = (Regs[11] & 4) != 0;
        int vsMask = im2 ? 0x7FF : 0x3FF;
        int vsFull = Vsram[plane] & vsMask;
        int px0 = (x0 - hs) & wmask;
        for (int sx = x0 - (px0 & 7); sx < x1; sx += 8)
        {
            int px = (sx - hs) & wmask;
            int vs = vsFull;
            if (colScroll)
            {
                int c = Math.Clamp(sx + 7, 0, 319) >> 4;
                vs = Vsram[Math.Min(c, 19) * 2 + plane] & vsMask;
            }
            int py = (lineY + vs) & hmask;
            int e = (nt + ((py / tileH) * pw + (px >> 3)) * 2) & 0xFFFF;
            DrawTileRow(line, Vram[e] << 8 | Vram[e | 1], py % tileH, tileH, sx, x0, x1);
        }
    }

    /// <summary>Draws the window plane for columns [<paramref name="x0"/>, <paramref name="x1"/>): not scrolled, 64 cells wide in
    /// H40 and 32 in H32.</summary>
    void DrawWindow(int lineY, bool im2, int x0, int x1)
    {
        int tileH = im2 ? 16 : 8;
        int nt = H40 ? (Regs[3] & 0x3C) << 10 : (Regs[3] & 0x3E) << 10;
        int cells = H40 ? 64 : 32;
        int cy = (lineY / tileH) & 31;
        for (int sx = x0 & ~7; sx < x1; sx += 8)
        {
            int e = (nt + (cy * cells + (sx >> 3)) * 2) & 0xFFFF;
            DrawTileRow(_lineA, Vram[e] << 8 | Vram[e | 1], lineY % tileH, tileH, sx, x0, x1);
        }
    }

    /// <summary>One 8-pixel row of the tile a name table entry names (priority 15, palette 14-13, flips 12-11, tile 10-0).</summary>
    void DrawTileRow(byte[] line, int entry, int rowIn, int tileH, int sx, int x0, int x1)
    {
        int pri = (entry >> 9) & 0x40;
        int pal = (entry >> 9) & 0x30;
        bool vf = (entry & 0x1000) != 0;
        if (vf) rowIn = tileH - 1 - rowIn;
        bool hf = (entry & 0x800) != 0;
        int addr = ((entry & 0x7FF) * (tileH * 4) + rowIn * 4) & 0xFFFF;
        uint bits = (uint)(Vram[addr] << 24 | Vram[addr + 1] << 16 | Vram[addr + 2] << 8 | Vram[addr + 3]);
        bool hd = HdTiles != null;
        int src = hd ? HdSource((entry & 0x7FF) * (tileH * 4), rowIn, pal) : 0;
        int ofsFlags = hd ? (rowIn & 7) << 3 | (hf ? 0x40 : 0) | (vf ? 0x80 : 0) : 0;
        for (int i = 0; i < 8; i++)
        {
            int dx = sx + i;
            if (dx < x0 || dx >= x1) continue;
            int sh = hf ? i * 4 : 28 - i * 4;
            int n = (int)(bits >> sh) & 0xF;
            line[dx] = (byte)(pri | (n == 0 ? 0 : pal | n));
            if (hd) HdPlanePixel(line, dx, src, ofsFlags | (hf ? 7 - i : i)); // MdVdp.Hd.cs
        }
    }

    /// <summary>The sprites of a line: the link list from sprite 0 (Y, size and link from <see cref="SatCache"/>, the rest from
    /// VRAM), at most 20 sprites and 320 pixels a line in H40 (16 and 256 in H32), 80 / 64 in the list. A sprite at X = 0 hides
    /// the lower-priority sprites on its lines once another sprite has been met on the line (or the previous line ran out of
    /// pixels). Sets the overflow and collision flags.</summary>
    void DrawSprites(int lineY, bool im2, int width)
    {
        Array.Clear(_lineS, 0, width);
        int maxSprites = H40 ? 80 : 64, perLine = H40 ? 20 : 16, dotLimit = H40 ? 320 : 256;
        int tileH = im2 ? 16 : 8, origin = im2 ? 256 : 128, ymask = im2 ? 0x3FF : 0x1FF;
        int sat = SpriteTable;
        int count = 0, idx = 0, hwCount = -1;
        for (int n = 0; n < maxSprites; n++)
        {
            int c = idx * 4;
            int sy = ((SatCache[c] << 8 | SatCache[c + 1]) & ymask) - origin;
            int h = ((SatCache[c + 2] & 3) + 1) * tileH;
            if (lineY >= sy && lineY < sy + h)
            {
                if (count == perLine && hwCount < 0)
                {
                    _spriteOverflow = true;
                    hwCount = perLine; // the chip stops here; with NoSpriteLimit the rest are drawn too
                    if (!NoSpriteLimit) break;
                }
                _lineSprites[count++] = idx;
            }
            idx = SatCache[c + 3] & 0x7F;
            if (idx == 0 || idx >= maxSprites) break;
        }
        if (hwCount < 0) hwCount = count;
        bool noLimit = NoSpriteLimit && !LimitMeant(sat, hwCount, count > hwCount, perLine, dotLimit, width);
        int dots = 0;
        bool masked = false, seen = false, dotOverflow = false;
        // hw: this sprite cell is one the chip draws (within its sprite and dot limits); the rest only with NoSpriteLimit
        bool hw = true;
        for (int k = 0; k < count; k++)
        {
            if (k >= hwCount) hw = false;
            if (!hw && !noLimit) break;
            int s = _lineSprites[k];
            int c = s * 4;
            int e = (sat + s * 8) & 0xFFFF;
            int attr = Vram[(e + 4) & 0xFFFF] << 8 | Vram[(e + 5) & 0xFFFF];
            int x = (Vram[(e + 6) & 0xFFFF] << 8 | Vram[(e + 7) & 0xFFFF]) & 0x1FF;
            int size = SatCache[c + 2];
            int wCells = ((size >> 2) & 3) + 1, hCells = (size & 3) + 1;
            if (hw)
            {
                if (x == 0) { if (seen || _prevLineDotOverflow) masked = true; }
                else seen = true;
            }
            else if (x == 0 && seen) masked = true; // a masking sprite past the limit still hides the ones after it
            int sy = ((SatCache[c] << 8 | SatCache[c + 1]) & ymask) - origin;
            int r = lineY - sy;
            bool vf = (attr & 0x1000) != 0;
            if (vf) r = hCells * tileH - 1 - r;
            bool hf = (attr & 0x800) != 0;
            bool hd = HdTiles != null;
            int pri = (attr >> 9) & 0x40, pal = (attr >> 9) & 0x30;
            for (int cx = 0; cx < wCells; cx++)
            {
                if (hw)
                {
                    dots += 8;
                    if (dots > dotLimit)
                    {
                        dotOverflow = true;
                        _spriteOverflow = true;
                        hw = false;
                        if (!noLimit) break;
                    }
                }
                if (masked) continue;
                int col = hf ? wCells - 1 - cx : cx;
                int tile = (attr & 0x7FF) + col * hCells + r / tileH;
                int addr = (tile * tileH * 4 + (r % tileH) * 4) & 0xFFFF;
                uint bits = (uint)(Vram[addr] << 24 | Vram[(addr + 1) & 0xFFFF] << 16 | Vram[(addr + 2) & 0xFFFF] << 8 | Vram[(addr + 3) & 0xFFFF]);
                int sx = x - 128 + cx * 8;
                int hdSrc = hd ? HdSource(tile * tileH * 4, r % tileH, pal) : 0;
                int hdFlags = hd ? (r % tileH & 7) << 3 | (hf ? 0x40 : 0) | (vf ? 0x80 : 0) : 0;
                for (int i = 0; i < 8; i++)
                {
                    int dx = sx + i;
                    if ((uint)dx >= (uint)width) continue;
                    int n = (int)(bits >> (hf ? i * 4 : 28 - i * 4)) & 0xF;
                    if (n == 0) continue;
                    if ((_lineS[dx] & 0x0F) != 0) { if (hw) _collision = true; continue; }
                    _lineS[dx] = (byte)(pri | pal | n);
                    if (hd) { _hdSrcS[dx] = hdSrc; _hdOfsS[dx] = (byte)(hdFlags | (hf ? 7 - i : i)); } // MdVdp.Hd.cs
                }
            }
        }
        _prevLineDotOverflow = dotOverflow;
    }

    /// <summary>With NoSpriteLimit: whether this line's limit is one the game reaches on purpose, so the chip's cut is kept on
    /// it. Games hide part of a sprite by filling lines with sprites placed off the screen (Sonic the Hedgehog's title screen
    /// puts ten 32-dot sprites left of the picture on the lines below the emblem, using up the 320 dots so Sonic's lower half
    /// is not drawn). The rule: the line is cut (too many sprites or dots) and at least half the sprites or dots the chip takes
    /// before the cut lie wholly off the picture. Sprites leaving the screen in play are rarely half a full line's
    /// budget.</summary>
    bool LimitMeant(int sat, int hwCount, bool countCut, int perLine, int dotLimit, int width)
    {
        int off = 0, offDots = 0, dots = 0;
        for (int k = 0; k < hwCount; k++)
        {
            int s = _lineSprites[k];
            int e = (sat + s * 8) & 0xFFFF;
            int x = ((Vram[(e + 6) & 0xFFFF] << 8 | Vram[(e + 7) & 0xFFFF]) & 0x1FF) - 128;
            int w = (((SatCache[s * 4 + 2] >> 2) & 3) + 1) * 8;
            dots += w;
            if (x + w <= 0 || x >= width) { off++; offDots += w; }
        }
        if (!countCut && dots <= dotLimit) return false;
        return 2 * off >= perLine || 2 * offDots >= dotLimit;
    }
}
