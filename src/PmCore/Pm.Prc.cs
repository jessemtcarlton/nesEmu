namespace PmCore;

// The PRC (Program Rendering Chip; PRC, RAM, Registers $80-$8A). Its counter PRC_CNT runs 01h-41h once a frame. Every Nth frame
// (the PRC_RATE divider: 3 6 9 12 2 4 6 8) it works, holding the CPU off the bus while it does: with frame copy (PRC_MODE bit 3)
// and the map (bit 1) or sprites (bit 2) on it renders from count 18h, the map of 8x8 tiles (map in RAM at 1360h, tiles at
// PRC_MAP) then the 24 16x16 sprites (attributes at 1300h, tiles at PRC_SPR), into the frame buffer at 1000h-12FFh; from 38h it
// copies that buffer to the LCD, done at count 03h of the next frame. "Render done" (IRQ 04h) latches at 38h on every working
// frame, "copy done" (IRQ 03h) when a copy ends. Without frame copy the PRC does nothing (the documentation notes that clearing
// the copy bit also stops rendering).
public sealed partial class Pm
{
    static readonly int[] RateDivider = [3, 6, 9, 12, 2, 4, 6, 8];
    static readonly byte[] MapWidth = [12, 16, 24, 24], MapHeight = [16, 12, 8, 16];

    byte _prcCount;
    int _prcAcc;
    /// <summary>The divider's frame counter (PRC_RATE bits 7-4).</summary>
    byte _prcFrame;
    /// <summary>This frame is the divider's working frame.</summary>
    bool _prcActive;
    /// <summary>The PRC holds the bus (the CPU waits).</summary>
    bool _prcBusy;
    bool _copyPending;
    /// <summary>The map scroll in effect (a write out of the map's range keeps the previous one).</summary>
    byte _scrollX, _scrollY;

    void ResetPrc()
    {
        _prcCount = 1;
        _prcAcc = 0;
        _prcFrame = 0;
        _prcActive = false;
        _prcBusy = false;
        _copyPending = false;
        _scrollX = _scrollY = 0;
    }

    void WritePrc(int r, byte v)
    {
        switch (r)
        {
            case 0x81:
                if (((v ^ _io[r]) & 0x0E) != 0) _prcFrame = 0;
                _io[r] = (byte)(v & 0x0F);
                return;
            case 0x82: v &= 0xF8; break;
            case 0x84: case 0x89: v &= 0x1F; break;
            case 0x85: case 0x86:
            {
                v &= 0x7F;
                int mode = (_io[0x80] >> 4) & 3;
                if (r == 0x85) { if (v <= MapHeight[mode] * 8 - Height) _scrollY = v; }
                else if (v <= MapWidth[mode] * 8 - Width) _scrollX = v;
                break;
            }
            case 0x87: v &= 0xC0; break;
        }
        _io[r] = v;
    }

    void PrcStep()
    {
        if (++_prcCount > 0x41)
        {
            _prcCount = 1;
            int divider = RateDivider[(_io[0x81] >> 1) & 7];
            if (++_prcFrame >= divider) _prcFrame = 0;
            _prcActive = _prcFrame == 0;
        }
        byte mode = _io[0x80];
        switch (_prcCount)
        {
            case 0x03:
                if (_copyPending)
                {
                    _copyPending = false;
                    CopyToLcd();
                    RaiseIrq(IrqPrcCopy);
                }
                _prcBusy = false;
                _frameDone = true;
                break;
            case 0x18:
                if (_prcActive && (mode & 8) != 0 && (mode & 6) != 0)
                {
                    Render(mode);
                    _prcBusy = true;
                }
                break;
            case 0x38:
                if (!_prcActive) break;
                RaiseIrq(IrqPrcRender);
                _prcBusy = _copyPending = (mode & 8) != 0;
                break;
        }
    }

    // ---------------------------------------------------------------- rendering

    void SetPixel(int x, int y, bool on)
    {
        int i = (y >> 3) * Width + x;
        byte m = (byte)(1 << (y & 7));
        if (on) _ram[i] |= m; else _ram[i] = (byte)(_ram[i] & ~m);
    }

    void Render(byte mode)
    {
        if ((mode & 2) != 0) RenderMap(mode);
        if ((mode & 4) != 0) RenderSprites();
    }

    void RenderMap(byte mode)
    {
        int size = (mode >> 4) & 3;
        int w = MapWidth[size], h = MapHeight[size];
        uint tiles = (uint)(_io[0x82] | _io[0x83] << 8 | _io[0x84] << 16);
        bool invert = (mode & 1) != 0;
        for (int page = 0; page < Height / 8; page++)
        {
            for (int x = 0; x < Width; x++)
            {
                int mx = x + _scrollX;
                int bits = 0;
                for (int b = 0; b < 8; b++)
                {
                    int my = page * 8 + b + _scrollY;
                    int tx = mx >> 3, ty = my >> 3;
                    if (tx >= w || ty >= h) continue;
                    byte tile = _ram[0x360 + ty * w + tx];
                    byte column = Peek(tiles + tile * 8u + (uint)(mx & 7));
                    bits |= ((column >> (my & 7)) & 1) << b;
                }
                if (invert) bits ^= 0xFF;
                _ram[page * Width + x] = (byte)bits;
            }
        }
    }

    /// <summary>The sprites, 23 first so that 0 ends on top. A sprite is 8 tiles: mask and picture of its left column (top,
    /// bottom), then of its right column; a mask bit of 0 lets the picture bit (1 = dark, flipped by the invert bit) through.</summary>
    void RenderSprites()
    {
        uint tiles = (uint)(_io[0x87] | _io[0x88] << 8 | _io[0x89] << 16);
        for (int s = 23; s >= 0; s--)
        {
            int a = 0x300 + s * 4;
            byte attr = _ram[a + 3];
            if ((attr & 8) == 0) continue;
            int sx = (_ram[a] & 0x7F) - 16, sy = (_ram[a + 1] & 0x7F) - 16;
            uint baseAddr = tiles + _ram[a + 2] * 64u;
            bool hflip = (attr & 1) != 0, vflip = (attr & 2) != 0, invert = (attr & 4) != 0;
            for (int px = 0; px < 16; px++)
            {
                int x = sx + px;
                if ((uint)x >= Width) continue;
                int tx = hflip ? 15 - px : px;
                int half = tx >> 3;
                for (int py = 0; py < 16; py++)
                {
                    int y = sy + py;
                    if ((uint)y >= Height) continue;
                    int ty = vflip ? 15 - py : py;
                    int lower = ty >> 3;
                    byte mask = Peek(baseAddr + (uint)((half * 4 + lower) * 8 + (tx & 7)));
                    if (((mask >> (ty & 7)) & 1) != 0) continue;
                    byte pic = Peek(baseAddr + (uint)((half * 4 + 2 + lower) * 8 + (tx & 7)));
                    SetPixel(x, y, (((pic >> (ty & 7)) & 1) != 0) != invert);
                }
            }
        }
    }

    /// <summary>The frame copy: the 8 pages of 96 columns of the frame buffer into the LCD's display RAM.</summary>
    void CopyToLcd()
    {
        for (int page = 0; page < 8; page++)
        {
            _lcdPage = (byte)page;
            _lcdColumn = 0;
            for (int x = 0; x < Width; x++) LcdWriteData(_ram[page * Width + x]);
        }
    }
}
