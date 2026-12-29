using NesCore;

namespace SmsCore;

// The line renderer: mode 4 (background with scrolling and priority, 64 sprites) and the TMS9918A modes (graphics I / II,
// multicolour, text, 32 sprites). A line is drawn whole when it starts; sprite overflow is set then, a collision at its pixel.
public sealed partial class SmsVdp
{
    [NonState] readonly byte[] _bg = new byte[256];
    [NonState] readonly bool[] _bgPriority = new bool[256];
    [NonState] readonly bool[] _spriteHere = new bool[256];
    [NonState] readonly int[] _lineSprites = new int[64];

    /// <summary>Enhancement (a host setting, not console state): draw every sprite of a line, past the chip's 8 (TMS modes: 4).
    /// The overflow / fifth-sprite and collision flags still come from the sprites the chip would draw, so games run the same;
    /// only the picture changes.</summary>
    [NonState] public bool NoSpriteLimit;
    /// <summary>How many of this line's <see cref="_lineSprites"/> the chip itself draws (the rest are the enhancement's).</summary>
    [NonState] int _hwSprites;

    void RenderLine(int line, long lineStart)
    {
        var dst = Screen.AsSpan(line * 256, 256);
        if (HdTiles != null) HdLineStart(line); // SmsVdp.Hd.cs
        if (Mode4) RenderMode4(line, lineStart, dst);
        else RenderTms(line, lineStart, dst);
    }

    // ---------------------------------------------------------------- mode 4

    void RenderMode4(int line, long lineStart, Span<uint> dst)
    {
        int backdrop = 16 + (Regs[7] & 0x0F);
        int sprites = EvaluateMode4Sprites(line);
        if (!DisplayOn)
        {
            dst.Fill(Colour(backdrop));
            return;
        }
        DrawMode4Background(line);
        if (Layers != null) Array.Copy(_bg, _bgBefore, 256);
        if (_viewEdit) ViewMode4Before(backdrop); // the layer switches (SmsVdp.View.cs): picture only
        DrawMode4Sprites(line, lineStart, sprites);
        if (_viewEdit) ViewMode4After();
        if ((Regs[0] & 0x20) != 0) for (int x = 0; x < 8; x++) { _bg[x] = (byte)backdrop; _hdSrc[x] = -1; }
        if (HdTiles != null) HdLineEnd(line);
        if (Layers != null) Mode4LayerLine(sprites);
        for (int x = 0; x < 256; x++) dst[x] = Colour(_bg[x]);
    }

    void DrawMode4Background(int line)
    {
        bool tall = ActiveLines > 192;
        int nameBase = tall ? ((Regs[2] & 0x0C) << 10) | 0x0700 : (Regs[2] & 0x0E) << 10;
        // 315-5124: register 2 bit 0 clear masks name table address bit 10 (rows 16-27 read rows 0-11; Ys uses it)
        int nameMask = Kind == Chip.Sms1 && (Regs[2] & 1) == 0 ? ~0x400 : ~0;
        int hScroll = line < 16 && (Regs[0] & 0x40) != 0 ? 0 : Regs[8];
        bool lockRight = (Regs[0] & 0x80) != 0;
        int rows = tall ? 256 : 224;
        for (int x = 0; x < 256;)
        {
            int col = (x - hScroll) & 0xFF;
            int vScroll = lockRight && x >= 192 ? 0 : _vScrollLatch;
            int y = (line + vScroll) % rows;
            int entryAt = (nameBase | ((y >> 3) << 6) | ((col >> 3) << 1)) & nameMask & 0x3FFF;
            int entry = Vram[entryAt] | Vram[entryAt + 1] << 8;
            int tile = entry & 0x1FF;
            int row = (entry & 0x400) != 0 ? 7 - (y & 7) : y & 7;
            int pat = (tile * 32 + row * 4) & 0x3FFF;
            byte p0 = Vram[pat], p1 = Vram[pat + 1], p2 = Vram[pat + 2], p3 = Vram[pat + 3];
            int palette = (entry & 0x800) != 0 ? 16 : 0;
            bool priority = (entry & 0x1000) != 0;
            bool flip = (entry & 0x200) != 0;
            bool hd = HdTiles != null;
            int src = hd ? HdSource(tile * 32, palette != 0) : 0;
            int ofsFlags = hd ? row << 3 | (flip ? 0x40 : 0) | ((entry & 0x400) != 0 ? 0x80 : 0) : 0;
            // the rest of this tile's pixels on screen
            for (int fine = col & 7; fine < 8 && x < 256; fine++, x++)
            {
                int bit = flip ? fine : 7 - fine;
                int c = (p0 >> bit & 1) | (p1 >> bit & 1) << 1 | (p2 >> bit & 1) << 2 | (p3 >> bit & 1) << 3;
                _bg[x] = (byte)(palette + c);
                _bgPriority[x] = priority && c != 0;
                if (hd) { _hdSrc[x] = src; _hdOfs[x] = (byte)(ofsFlags | (7 - bit)); }
            }
        }
    }

    /// <summary>The sprites on <paramref name="line"/>, in table order, at most 8 (more set the overflow flag). The table ends at
    /// a Y of D0h in the 192-line mode.</summary>
    int EvaluateMode4Sprites(int line, bool border = false)
    {
        int sat = (Regs[5] & 0x7E) << 7;
        int height = (Regs[1] & 0x02) != 0 ? 16 : 8;
        if ((Regs[1] & 0x01) != 0) height *= 2;
        bool tall = ActiveLines > 192;
        int n = 0, hw = -1;
        for (int i = 0; i < 64; i++)
        {
            int y = Vram[sat + i];
            if (y == 0xD0 && !tall) break;
            int dy = (line - y - 1) & 0xFF;
            if (dy >= height) continue;
            if (n == 8 && hw < 0)
            {
                if (!border) _overflowFlag = true;
                hw = 8; // the chip stops here; with the enhancement the rest are drawn too
                if (!NoSpriteLimit || border) break;
            }
            _lineSprites[n++] = i;
        }
        _hwSprites = hw < 0 ? n : hw;
        return n;
    }

    void DrawMode4Sprites(int line, long lineStart, int count)
    {
        if (count == 0) return;
        int sat = (Regs[5] & 0x7E) << 7;
        bool zoom = (Regs[1] & 0x01) != 0, tallSprites = (Regs[1] & 0x02) != 0;
        int patternBase = (Regs[6] & 0x04) != 0 ? 0x100 : 0;
        int shift = (Regs[0] & 0x08) != 0 ? 8 : 0;
        Array.Clear(_spriteHere);
        int firstCollision = -1;
        for (int k = 0; k < count; k++)
        {
            int i = _lineSprites[k];
            int y = Vram[sat + i];
            int x = Vram[sat + 0x80 + i * 2] - shift;
            int tile = Vram[sat + 0x81 + i * 2] | patternBase;
            if (tallSprites) tile &= ~1;
            int dy = (line - y - 1) & 0xFF;
            if (zoom) dy >>= 1;
            // 315-5124: only the first four sprites of a line are stretched horizontally
            bool wide = zoom && (Kind != Chip.Sms1 || k < 4);
            int pat = (tile * 32 + dy * 4) & 0x3FFF;
            byte p0 = Vram[pat], p1 = Vram[pat + 1], p2 = Vram[pat + 2], p3 = Vram[pat + 3];
            int w = wide ? 16 : 8;
            for (int px = 0; px < w; px++)
            {
                int sx = x + px;
                if ((uint)sx > 255) continue;
                int bit = 7 - (wide ? px >> 1 : px);
                int c = (p0 >> bit & 1) | (p1 >> bit & 1) << 1 | (p2 >> bit & 1) << 2 | (p3 >> bit & 1) << 3;
                if (c == 0) continue;
                if (_spriteHere[sx])
                {
                    // sprites past the chip's limit (NoSpriteLimit) never collide: the flag stays the chip's
                    if (k < _hwSprites && (firstCollision < 0 || sx < firstCollision)) firstCollision = sx;
                    continue;
                }
                _spriteHere[sx] = true;
                if (!_bgPriority[sx])
                {
                    _bg[sx] = (byte)(16 + c);
                    if (HdTiles != null) { _hdSrc[sx] = HdSource(pat & ~31, true) | HdSpriteFlag; _hdOfs[sx] = (byte)((7 - bit) | (dy & 7) << 3); }
                }
            }
        }
        if (firstCollision >= 0) SetCollisionAt(lineStart, firstCollision);
    }

    /// <summary>The sprites of a border line still collide (the 315-5124 goes on fetching them; FluBBa's VDP test, "Offscreen Y,
    /// col"), though they neither show nor set the overflow flag. <paramref name="vCounter"/> is the line's V counter value, which
    /// is the line number the sprite unit compares Y with.</summary>
    void BorderSprites(int vCounter, long lineStart)
    {
        int count = EvaluateMode4Sprites(vCounter, true);
        if (count > 0) DrawMode4Sprites(vCounter, lineStart, count);
    }

    /// <summary>The collision flag rises when the beam reaches the pixel: pixel x is shown at H clock x + 12, and a line starts
    /// (CPU cycle 0) at H clock -24 (<see cref="Sms.LineStartHClock"/>); 3 H clocks take 2 CPU cycles (FluBBa's VDP test, "Spr col
    /// correct HC").</summary>
    void SetCollisionAt(long lineStart, int x)
    {
        long at = lineStart + (x + 36) * 2 / 3;
        if (at < _collisionAt) _collisionAt = at;
    }

    // ---------------------------------------------------------------- TMS9918A modes

    void RenderTms(int line, long lineStart, Span<uint> dst)
    {
        uint backdrop = TmsColour(Regs[7] & 0x0F);
        bool text = M1 && !M2 && !M3;
        int sprites = text ? 0 : EvaluateTmsSprites(line);
        if (!DisplayOn) { dst.Fill(backdrop); return; }
        if (Layers != null) TmsLayerLine(text);
        int fg = Regs[7] >> 4;
        if (text)
        {
            // 40 columns of 6 pixels between 8-pixel borders; colours from register 7
            int nameBase = (Regs[2] & 0x0F) << 10, patBase = (Regs[4] & 0x07) << 11;
            dst[..8].Fill(backdrop);
            dst[248..].Fill(backdrop);
            for (int col = 0; col < 40; col++)
            {
                int name = Vram[(nameBase + (line >> 3) * 40 + col) & 0x3FFF];
                byte pat = Vram[(patBase + name * 8 + (line & 7)) & 0x3FFF];
                for (int b = 0; b < 6; b++) dst[8 + col * 6 + b] = (pat & (0x80 >> b)) != 0 && fg != 0 ? TmsColour(fg) : backdrop;
            }
            if (_viewEdit && _view.Hides(0)) dst.Fill(backdrop);
            return;
        }
        int nb = (Regs[2] & 0x0F) << 10;
        for (int col = 0; col < 32; col++)
        {
            int name = Vram[(nb + (line >> 3) * 32 + col) & 0x3FFF];
            int fore, back;
            byte pattern;
            // mode bits by MacDonald's names: M2 (register 0 bit 1) is the data sheet's M3, graphics II; M3 (register 1 bit 3)
            // is the data sheet's M2, multicolour
            if (M3 && !M2 && !M1)
            {
                // multicolour: each name gives a 4x4-pixel block pair from its pattern bytes
                int pb = (Regs[4] & 0x07) << 11;
                byte c = Vram[(pb + name * 8 + ((line >> 3) & 3) * 2 + ((line >> 2) & 1)) & 0x3FFF];
                for (int b = 0; b < 8; b++)
                {
                    int ci = b < 4 ? c >> 4 : c & 0x0F;
                    dst[col * 8 + b] = ci == 0 ? backdrop : TmsColour(ci);
                }
                continue;
            }
            if (M2)
            {
                // graphics II: each third of the screen has its own 256 patterns and colours; registers 3 and 4 also mask them
                int index = name + ((line >> 6) << 8);
                int offset = index * 8 + (line & 7);
                int patAddr = ((Regs[4] & 0x04) << 11) | (offset & (((Regs[4] & 0x03) << 11) | 0x7FF));
                int colAddr = ((Regs[3] & 0x80) << 6) | (offset & (((Regs[3] & 0x7F) << 6) | 0x3F));
                pattern = Vram[patAddr & 0x3FFF];
                byte colours = Vram[colAddr & 0x3FFF];
                fore = colours >> 4; back = colours & 0x0F;
            }
            else
            {
                // graphics I: one colour byte per 8 patterns
                pattern = Vram[(((Regs[4] & 0x07) << 11) + name * 8 + (line & 7)) & 0x3FFF];
                byte colours = Vram[((Regs[3] << 6) + (name >> 3)) & 0x3FFF];
                fore = colours >> 4; back = colours & 0x0F;
            }
            uint f = fore == 0 ? backdrop : TmsColour(fore), bk = back == 0 ? backdrop : TmsColour(back);
            for (int b = 0; b < 8; b++) dst[col * 8 + b] = (pattern & (0x80 >> b)) != 0 ? f : bk;
        }
        if (_viewEdit) ViewTmsBefore(dst, backdrop);
        DrawTmsSprites(line, lineStart, sprites, dst);
        if (_viewEdit) ViewTmsAfter(dst, backdrop);
    }

    /// <summary>The TMS sprites on a line: at most 4 (the fifth sets bit 6 and its number goes to bits 4-0); a Y of D0h ends the
    /// table. Without a fifth sprite, bits 4-0 hold the last sprite looked at.</summary>
    int EvaluateTmsSprites(int line)
    {
        int sat = (Regs[5] & 0x7F) << 7;
        int size = (Regs[1] & 0x02) != 0 ? 16 : 8;
        if ((Regs[1] & 0x01) != 0) size *= 2;
        int n = 0, i = 0, hw = -1;
        for (; i < 32; i++)
        {
            int y = Vram[sat + i * 4];
            if (y == 0xD0) break;
            int top = y > 0xE0 ? y - 256 : y;
            int dy = line - top - 1;
            if (dy < 0 || dy >= size) continue;
            if (n == 4 && hw < 0)
            {
                if (!_overflowFlag) _fifthSprite = i;
                _overflowFlag = true;
                hw = 4; // the chip stops here; with the enhancement the rest are drawn too (no flag changes below)
                if (!NoSpriteLimit) break;
            }
            _lineSprites[n++] = i;
        }
        if (!_overflowFlag) _fifthSprite = Math.Min(i, 31);
        _hwSprites = hw < 0 ? n : hw;
        return n;
    }

    void DrawTmsSprites(int line, long lineStart, int count, Span<uint> dst)
    {
        if (count == 0) return;
        int sat = (Regs[5] & 0x7F) << 7, pb = (Regs[6] & 0x07) << 11;
        bool big = (Regs[1] & 0x02) != 0, mag = (Regs[1] & 0x01) != 0;
        Array.Clear(_spriteHere);
        int firstCollision = -1;
        for (int k = 0; k < count; k++)
        {
            int i = _lineSprites[k];
            int y = Vram[sat + i * 4];
            int top = y > 0xE0 ? y - 256 : y;
            int x = Vram[sat + i * 4 + 1];
            int name = Vram[sat + i * 4 + 2];
            int attr = Vram[sat + i * 4 + 3];
            if ((attr & 0x80) != 0) x -= 32; // early clock
            int colour = attr & 0x0F;
            int dy = line - top - 1;
            if (mag) dy >>= 1;
            if (big) name &= 0xFC;
            int width = (big ? 16 : 8) * (mag ? 2 : 1);
            for (int px = 0; px < width; px++)
            {
                int sx = x + px;
                if ((uint)sx > 255) continue;
                int col = mag ? px >> 1 : px;
                int addr = pb + name * 8 + (col >= 8 ? 16 : 0) + dy;
                if (((Vram[addr & 0x3FFF] << (col & 7)) & 0x80) == 0) continue;
                // collisions count every set pattern bit, transparent colour or not
                if (_spriteHere[sx]) { if (k < _hwSprites && (firstCollision < 0 || sx < firstCollision)) firstCollision = sx; continue; }
                _spriteHere[sx] = true;
                if (colour != 0) dst[sx] = TmsColour(colour);
            }
        }
        if (firstCollision >= 0) SetCollisionAt(lineStart, firstCollision);
    }
}
