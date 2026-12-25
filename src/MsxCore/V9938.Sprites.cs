using NesCore;

namespace MsxCore;

// Sprites. Mode 1 (GRAPHIC 1, 2, MULTICOLOUR) as the TMS9918A: 32 sprites, 4 a line, Y = 208 ends the list, one colour each.
// Mode 2 (GRAPHIC 3-7): 8 a line, Y = 216 ends the list, a colour and EC / CC / IC bits per line from the colour table 512 bytes
// before the attribute table; CC sprites take the priority of the nearest CC = 0 sprite above them and OR their colours with it
// where they overlap, without a collision; IC lines never collide. Collision coordinates: S3-S6 = X + 12, Y + 8 (MSX2
// Technical Handbook). Sprites follow the vertical scroll (R23; unverified).
public sealed partial class V9938
{
    int SpriteHeight => ((Regs[1] & 2) != 0 ? 16 : 8) << (Regs[1] & 1);
    int SpritePatterns => (Regs[6] & 0x3F) << 11;
    bool _collisionLatched;

    /// <summary>Mode 1: fills <see cref="_sprite"/> (colour code, -1 none) for scrolled line <paramref name="y"/>.</summary>
    bool Sprites1(int y)
    {
        int sat = (Regs[11] & 3) << 15 | Regs[5] << 7;
        int h = SpriteHeight, mag = Regs[1] & 1, big = (Regs[1] & 2) != 0 ? 1 : 0;
        Array.Fill(_sprite, (short)-1);
        bool any = false;
        int count = 0;
        for (int i = 0; i < 32; i++)
        {
            int a = (sat + i * 4) & 0x1FFFF;
            int sy = VramData[a];
            if (sy == 208) break;
            int dy = (y - sy - 1) & 0xFF;
            if (dy >= h) continue;
            bool extra = ++count > 4; // past the chip's four: drawn only with NoSpriteLimit, and never collides
            if (count == 5 && !_fifthFlag) { _fifthFlag = true; _fifth = i; }
            if (extra && !_noSpriteLimit) break;
            int sx = VramData[(a + 1) & 0x1FFFF];
            int pat = VramData[(a + 2) & 0x1FFFF];
            byte attr = VramData[(a + 3) & 0x1FFFF];
            if ((attr & 0x80) != 0) sx -= 32;
            if (big != 0) pat &= 0xFC;
            int row = dy >> mag;
            int pa = SpritePatterns + pat * 8 + row;
            int bits = VramData[pa & 0x1FFFF] << 8 | (big != 0 ? VramData[(pa + 16) & 0x1FFFF] : 0);
            int width = (big != 0 ? 16 : 8) << mag;
            int colour = attr & 15;
            for (int px = 0; px < width; px++)
            {
                int x = sx + px;
                if ((uint)x >= 256) continue;
                if ((bits & (0x8000 >> (px >> mag))) == 0) continue;
                if (_sprite[x] >= 0 || _sprite[x] == -2) { if (!extra) Collide(x, y); continue; }
                _sprite[x] = colour == 0 ? (short)-2 : (short)colour; // -2: a transparent pixel (it still collides)
                any |= colour != 0;
            }
        }
        if (!_fifthFlag) _fifth = 31;
        for (int x = 0; x < 256; x++)
            if (_sprite[x] == -2) _sprite[x] = -1;
        return any;
    }

    void Collide(int x, int y)
    {
        _collision = true;
        if (_collisionLatched) return;
        _collisionLatched = true;
        _colX = x + 12;
        _colY = y + 8;
    }

    [NonState] readonly short[] _owner = new short[256];
    [NonState] readonly int[] _visible = new int[32];

    /// <summary>Enhancement (a host setting, not console state): draw every sprite of a line, past the chip's 4 (mode 1) or 8
    /// (mode 2). The fifth / ninth sprite flag and number and the collision flag still come from the sprites the chip draws.</summary>
    [NonState] bool _noSpriteLimit;
    public bool NoSpriteLimit { get => _noSpriteLimit; set => _noSpriteLimit = value; }

    /// <summary>Mode 2.</summary>
    bool Sprites2(int y)
    {
        int sat = (Regs[11] & 3) << 15 | (Regs[5] & 0xFC) << 7;
        int ctab = (sat - 512) & 0x1FFFF;
        int h = SpriteHeight, mag = Regs[1] & 1, big = (Regs[1] & 2) != 0 ? 1 : 0;
        Array.Fill(_sprite, (short)-1);
        Array.Fill(_owner, (short)-1);
        int count = 0, hw = -1;
        for (int i = 0; i < 32; i++)
        {
            int sy = VramData[(sat + i * 4) & 0x1FFFF];
            if (sy == 216) break;
            int dy = (y - sy - 1) & 0xFF;
            if (dy >= h) continue;
            if (count == 8 && hw < 0)
            {
                if (!_fifthFlag) { _fifthFlag = true; _fifth = i; }
                hw = 8; // the chip stops here; with NoSpriteLimit the rest are drawn too, without collisions
                if (!_noSpriteLimit) break;
            }
            _visible[count++] = i;
        }
        if (hw < 0) hw = count;
        if (!_fifthFlag) _fifth = 31;
        bool any = false;
        int baseK = -1;
        for (int k = 0; k < count; k++)
        {
            int i = _visible[k];
            int a = (sat + i * 4) & 0x1FFFF;
            int dy = (y - VramData[a] - 1) & 0xFF;
            int row = dy >> mag;
            byte attr = VramData[(ctab + i * 16 + row) & 0x1FFFF];
            bool cc = (attr & 0x40) != 0, ic = (attr & 0x20) != 0;
            if (!cc) baseK = k;
            else if (baseK < 0) continue;
            int sx = VramData[(a + 1) & 0x1FFFF];
            if ((attr & 0x80) != 0) sx -= 32;
            int pat = VramData[(a + 2) & 0x1FFFF];
            if (big != 0) pat &= 0xFC;
            int pa = SpritePatterns + pat * 8 + row;
            int bits = VramData[pa & 0x1FFFF] << 8 | (big != 0 ? VramData[(pa + 16) & 0x1FFFF] : 0);
            int width = (big != 0 ? 16 : 8) << mag;
            int colour = attr & 15;
            for (int px = 0; px < width; px++)
            {
                int x = sx + px;
                if ((uint)x >= 256) continue;
                if ((bits & (0x8000 >> (px >> mag))) == 0) continue;
                int owner = _owner[x];
                if (cc)
                {
                    if (owner >= 0 && (owner & 0xFF) == baseK) _sprite[x] = (short)((_sprite[x] < 0 ? 0 : _sprite[x]) | colour);
                    else if (owner < 0) { _owner[x] = (short)baseK; _sprite[x] = (short)colour; }
                }
                else if (owner < 0) { _owner[x] = (short)(k | (ic ? 0x100 : 0)); _sprite[x] = (short)colour; }
                else if (!ic && (owner & 0x100) == 0 && k < hw) Collide(x, y);
                any = true;
            }
        }
        // colour 0 is transparent unless R8's TP bit makes it palette colour 0 (unverified for sprites)
        if (Transparent0)
            for (int x = 0; x < 256; x++)
                if (_sprite[x] == 0) _sprite[x] = -1;
        return any;
    }

    /// <summary>Puts the line's sprite pixels over the background.</summary>
    void DrawSprites(Span<uint> o, ScreenMode mode)
    {
        for (int x = 0; x < 256; x++)
        {
            int c = _sprite[x];
            if (c < 0) continue;
            switch (mode)
            {
                case ScreenMode.Graphic5:
                    // two dots of four colours: the left one bits 3-2, the right one bits 1-0 (unverified)
                    o[x * 2] = _palette[(c >> 2) & 3];
                    o[x * 2 + 1] = _palette[c & 3];
                    break;
                case ScreenMode.Graphic6:
                    o[x * 2] = o[x * 2 + 1] = _palette[c];
                    break;
                case ScreenMode.Graphic7:
                    o[x] = Graphic7Colours[Graphic7Sprites[c & 15]];
                    break;
                default:
                    o[x] = _palette[c & 15];
                    break;
            }
        }
    }
}
