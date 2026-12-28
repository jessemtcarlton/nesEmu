using NesCore;

namespace VbCore;

// The drawing procedure: for each group of 8 rows and each eye, the background colour, then worlds 31 down to 0 (stopping at a
// control world, skipping dummy worlds): normal, H-bias and affine backgrounds, and object worlds that draw object groups 3, 2,
// 1, 0 in turn. The result is packed into the back frame buffer (column-major, 2 bits a pixel).
public sealed partial class Vip
{
    /// <summary>Size of one eye's display.</summary>
    public const int Width = 384, Height = 224;

    [NonState] readonly byte[] _strip = new byte[Width * 8];

    // the world being drawn
    [NonState] int _bgW, _bgH, _effW, _baseMap, _over;
    [NonState] bool _overOn;

    int R16(int a) => Vram[a & 0x3FFFE] | Vram[(a & 0x3FFFE) + 1] << 8;

    /// <summary>A character's row (8 pixels, 2 bits each, leftmost in the low bits).</summary>
    int CharRow(int ch, int row) => R16(((ch >> 9) & 3) * 0x8000 + 0x6000 + (ch & 511) * 16 + row * 2);

    static int Sext(int v, int bits) => (v << (32 - bits)) >> (32 - bits);

    void DrawGroup(int group, int buf)
    {
        int y0 = group * 8;
        for (int eye = 0; eye < 2; eye++)
        {
            Array.Fill(_strip, (byte)_bkcolLatched);
            if (Layers != null) LayerGroupStart();
            int objGroup = 3;
            for (int w = 31; w >= 0; w--)
            {
                int attr = 0x3D800 + w * 32;
                int h0 = R16(attr);
                if ((h0 & 0x40) != 0) break;
                if ((h0 & 0xC000) == 0) continue;
                int bgm = (h0 >> 12) & 3;
                if (bgm == 3)
                {
                    SetLayer(3);
                    DrawObjects(eye, y0, objGroup);
                    objGroup = (objGroup - 1) & 3;
                    continue;
                }
                if ((h0 & (eye == 0 ? 0x8000 : 0x4000)) != 0) { SetLayer(bgm); DrawWorld(eye, y0, attr, h0, bgm); }
            }
            if (Layers != null) LayerGroupEnd(y0);
            // pack: one halfword per column holds rows y0..y0+7
            int fb = (eye == 0 ? 0 : 0x10000) + (buf == 0 ? 0 : 0x8000) + group * 2;
            Pack(Vram, fb);
            if (_viewEdit) ViewGroup(eye, y0, fb); // the layer switches (Vip.View.cs): a second picture, the frame buffer stays
        }
    }

    void Pack(byte[] dst, int fb)
    {
        for (int x = 0; x < Width; x++)
        {
            int hw = 0;
            for (int r = 0; r < 8; r++) hw |= _strip[r * Width + x] << (r * 2);
            int a = fb + x * 64;
            dst[a] = (byte)hw;
            dst[a + 1] = (byte)(hw >> 8);
        }
    }

    void DrawWorld(int eye, int y0, int attr, int h0, int bgm)
    {
        int gx = Sext(R16(attr + 2), 10), gp = Sext(R16(attr + 4), 10), gy = (short)R16(attr + 6);
        int mx = Sext(R16(attr + 8), 13), mp = Sext(R16(attr + 10), 15), my = Sext(R16(attr + 12), 13);
        int wRaw = R16(attr + 14), h = (short)R16(attr + 16), paramBase = R16(attr + 18);
        int width, height;
        if (bgm == 2)
        {
            width = (wRaw & 0x3FF) + 1;
            height = h + 1;
        }
        else
        {
            width = Sext(wRaw, 13) + 1;
            // normal and H-bias worlds are at least 8 rows high
            height = Math.Max(h + 1, 8);
        }
        if (width <= 0 || height <= 0) return;
        int destX = eye == 0 ? gx - gp : gx + gp;
        int yStart = Math.Max(Math.Max(y0, gy), 0), yEnd = Math.Min(Math.Min(y0 + 8, gy + height), Height);
        int xStart = Math.Max(destX, 0), xEnd = Math.Min(destX + width, Width);
        if (yStart >= yEnd || xStart >= xEnd) return;

        int scx = (h0 >> 10) & 3, scy = (h0 >> 8) & 3;
        _bgW = 512 << scx;
        _bgH = 512 << scy;
        int maps = Math.Min(1 << (scx + scy), 8);
        // more than 8 maps: the largest 8-map arrangement of that height, repeated across
        _effW = Math.Min(1 << scx, Math.Max(1, 8 >> scy));
        _baseMap = (h0 & 15) & ~(maps - 1);
        _overOn = (h0 & 0x80) != 0;
        _over = R16(attr + 20);

        for (int y = yStart; y < yEnd; y++)
        {
            int wy = y - gy;
            int row = (y - y0) * Width;
            if (bgm == 2)
            {
                int e = 0x20000 + ((paramBase * 2 + wy * 16) & 0x1FFFF);
                int amx = (short)R16(e), amp = (short)R16(e + 2), amy = (short)R16(e + 4), dx = (short)R16(e + 6), dy = (short)R16(e + 8);
                // the parallax applies to one eye only: the left eye when negative, the right when positive
                int shift = eye == 0 ? (amp < 0 ? -amp : 0) : (amp >= 0 ? amp : 0);
                for (int x = xStart; x < xEnd; x++)
                {
                    int i = x - destX + shift;
                    int sx = (amx << 6) + dx * i, sy = (amy << 6) + dy * i;
                    int p = BgPixel(sx >> 9, sy >> 9);
                    if (p >= 0) { _strip[row + x] = (byte)p; if (_owner != null) Own(row + x); }
                }
            }
            else
            {
                int srcX = eye == 0 ? mx - mp : mx + mp;
                if (bgm == 1)
                {
                    int e = 0x20000 + ((paramBase * 2 + wy * 4) & 0x1FFFF);
                    srcX += Sext(R16(eye == 0 ? e : e | 2), 13);
                }
                int srcY = my + wy;
                for (int x = xStart; x < xEnd; x++)
                {
                    int p = BgPixel(srcX + x - destX, srcY);
                    if (p >= 0) { _strip[row + x] = (byte)p; if (_owner != null) Own(row + x); }
                }
            }
        }
    }

    /// <summary>The frame buffer value of a background pixel, or -1 where the character is transparent.</summary>
    int BgPixel(int bx, int by)
    {
        int cellAddr;
        if (_overOn && ((uint)bx >= (uint)_bgW || (uint)by >= (uint)_bgH))
            cellAddr = 0x20000 + ((_over * 2) & 0x1FFFF);
        else
        {
            bx &= _bgW - 1;
            by &= _bgH - 1;
            int map = (_baseMap + (by >> 9) * _effW + ((bx >> 9) & (_effW - 1))) & 15;
            cellAddr = 0x20000 + map * 0x2000 + ((by >> 3) & 63) * 128 + ((bx >> 3) & 63) * 2;
        }
        int cell = R16(cellAddr);
        int cx = bx & 7, cy = by & 7;
        if ((cell & 0x2000) != 0) cx = 7 - cx;
        if ((cell & 0x1000) != 0) cy = 7 - cy;
        int pix = (CharRow(cell & 0x7FF, cy) >> (cx * 2)) & 3;
        if (pix == 0) return -1;
        return (Gplt[cell >> 14] >> (pix * 2)) & 3;
    }

    void DrawObjects(int eye, int y0, int group)
    {
        int end = Spt[group] & 1023;
        int start = group == 0 ? 0 : (Spt[group - 1] + 1) & 1023;
        int o = end;
        while (true)
        {
            DrawObject(eye, y0, o);
            if (o == start) break;
            o = (o - 1) & 1023;
        }
    }

    void DrawObject(int eye, int y0, int o)
    {
        int a = 0x3E000 + o * 8;
        int h1 = R16(a + 2);
        if ((h1 & (eye == 0 ? 0x8000 : 0x4000)) == 0) return;
        int jy = R16(a + 4) & 0xFF;
        // JY is the low byte of a signed position: values past the picture's bottom are above its top
        if (jy > Height) jy -= 256;
        if (jy + 8 <= y0 || jy >= y0 + 8) return;
        int jx = Sext(R16(a), 10), jp = Sext(h1, 10);
        int x0 = eye == 0 ? jx - jp : jx + jp;
        if (x0 <= -8 || x0 >= Width) return;
        int h3 = R16(a + 6);
        int ch = h3 & 0x7FF, pal = Jplt[h3 >> 14];
        bool hflip = (h3 & 0x2000) != 0, vflip = (h3 & 0x1000) != 0;
        for (int r = 0; r < 8; r++)
        {
            int y = jy + r;
            if (y < y0 || y >= y0 + 8 || y >= Height) continue;
            int bits = CharRow(ch, vflip ? 7 - r : r);
            if (bits == 0) continue;
            int row = (y - y0) * Width;
            for (int c = 0; c < 8; c++)
            {
                int x = x0 + c;
                if ((uint)x >= Width) continue;
                int pix = (bits >> ((hflip ? 7 - c : c) * 2)) & 3;
                if (pix != 0) { _strip[row + x] = (byte)((pal >> (pix * 2)) & 3); if (_owner != null) Own(row + x); }
            }
        }
    }
}
