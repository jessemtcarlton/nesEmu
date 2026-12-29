using System.Globalization;
using NesCore;
using NesCore.Inspect;

namespace CommodoreCore;

// What the debug viewers draw from the VIC-II's registers and memory (NesCore.Inspect, through C64.Inspect.cs), read through the
// chip's own bus (IVicIIBus, side-effect free): the screen as the graphics mode draws it from the video matrix, the character
// set or bitmap and the colour RAM, without sprites, border or the raster effects of a line-by-line program (the registers as
// they are now are used for the whole screen); the eight sprites as their registers and pointers say. Reads only.
public sealed partial class VicII
{
    /// <summary>The Bauer X coordinate of the frame buffer's first column (the border setting's window).</summary>
    [NonState] int _windowX;

    int ScreenBase => (_memPtr >> 4) << 10;
    int CharBase => ((_memPtr >> 1) & 7) << 11;
    int BitmapBase => (_memPtr & 8) << 10;
    int GraphicsMode => ((_ctrl1 & 0x60) | (_ctrl2 & 0x10)) >> 4;

    /// <summary>The frame buffer column that shows Bauer X coordinate <paramref name="x"/> (can be outside the buffer).</summary>
    int FrameColumn(int x)
    {
        int col = ((x - _windowX) % _xWrap + _xWrap) % _xWrap;
        return col >= _xWrap - 64 ? col - _xWrap : col;
    }

    /// <summary>The frame buffer row that shows raster line <paramref name="line"/> (can be outside the buffer).</summary>
    int FrameRow(int line) => line - _windowTop;

    internal static string ModeName(int mode) => mode switch
    {
        0 => "standard text", 1 => "multicolour text", 2 => "standard bitmap", 3 => "multicolour bitmap",
        4 => "extended background text", _ => "invalid mode (black)",
    };

    internal void InspectSheet(int sheet, out TileSheetInfo info)
    {
        int at = CharBase;
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"Characters at ${at:X4} of the bank{(sheet == 1 ? ", as multicolour" : "")}"),
            Columns = 16, Rows = 16, BitsPerPixel = sheet == 1 ? 2 : 1, BaseAddress = at, BytesPerTile = 8,
        };
    }

    /// <summary>The character set as hi-res (sheet 0: set dots white on black) or multicolour characters (sheet 1: 00 background 0,
    /// 01 background 1, 10 background 2, 11 white, as a character with colour 9 draws).</summary>
    internal void InspectTiles(int sheet, Span<uint> dest)
    {
        int at = CharBase;
        for (int t = 0; t < 256; t++)
            for (int r = 0; r < 8; r++)
            {
                byte p = _bus.VicRead((at + t * 8 + r) & 0x3FFF);
                int o = ((t >> 4) * 8 + r) * 128 + (t & 15) * 8;
                for (int c = 0; c < 8; c++)
                    dest[o + c] = sheet == 0
                        ? (p & (0x80 >> c)) != 0 ? 0xFFFFFFFFu : 0xFF000000u
                        : ((p >> (6 - (c & 6))) & 3) switch { 0 => Palette[_colors[1]], 1 => Palette[_colors[2]], 2 => Palette[_colors[3]], _ => Palette[1] };
            }
    }

    internal void InspectLayer(out LayerInfo info)
    {
        int mode = GraphicsMode;
        bool bitmap = (mode & 2) != 0 && mode < 4;
        string where = bitmap
            ? string.Create(CultureInfo.InvariantCulture, $"bitmap ${BitmapBase:X4}  colours ${ScreenBase:X4}")
            : string.Create(CultureInfo.InvariantCulture, $"screen ${ScreenBase:X4}  characters ${CharBase:X4}");
        int bank = (_bus as C64)?.VicBankBase ?? 0;
        info = new LayerInfo
        {
            Name = "Screen", MapWidth = 320, MapHeight = 200,
            ScrollX = (320 - (_ctrl2 & 7)) % 320, ScrollY = (203 - (_ctrl1 & 7)) % 200,
            ViewWidth = 320, ViewHeight = 200, Enabled = (_ctrl1 & 0x10) != 0,
            FrameX = FrameColumn(0x18), FrameY = FrameRow(0x33),
            Note = string.Create(CultureInfo.InvariantCulture,
                $"{ModeName(mode)}  bank ${bank:X4}  {where}  fine scroll {_ctrl2 & 7},{_ctrl1 & 7}{((_ctrl2 & 8) == 0 ? "  38 columns" : "")}{((_ctrl1 & 8) == 0 ? "  24 rows" : "")}"),
        };
    }

    /// <summary>The 40 x 25 cells as the current mode draws them, without the fine scroll (the layer's scroll says where it puts them).</summary>
    internal void InspectRenderLayer(Span<uint> dest)
    {
        int mode = GraphicsMode, screen = ScreenBase, chars = CharBase, bitmap = BitmapBase;
        for (int cy = 0; cy < 25; cy++)
            for (int cx = 0; cx < 40; cx++)
            {
                int cell = cy * 40 + cx;
                int code = _bus.VicRead((screen + cell) & 0x3FFF);
                int colour = _bus.ColorRead(cell) & 15;
                for (int r = 0; r < 8; r++)
                {
                    byte g = mode switch
                    {
                        2 or 3 or 6 or 7 => _bus.VicRead((bitmap + cell * 8 + r) & 0x3FFF),
                        4 => _bus.VicRead((chars + (code & 0x3F) * 8 + r) & 0x3FFF),
                        _ => _bus.VicRead((chars + code * 8 + r) & 0x3FFF),
                    };
                    int o = (cy * 8 + r) * 320 + cx * 8;
                    for (int px = 0; px < 8; px++)
                    {
                        int bit = (g >> (7 - px)) & 1, pair = (g >> (6 - (px & 6))) & 3;
                        int c = mode switch
                        {
                            0 => bit != 0 ? colour : _colors[1],
                            1 => (colour & 8) != 0
                                ? pair switch { 0 => _colors[1], 1 => _colors[2], 2 => _colors[3], _ => colour & 7 }
                                : bit != 0 ? colour & 7 : _colors[1],
                            2 => bit != 0 ? code >> 4 : code & 15,
                            3 => pair switch { 0 => _colors[1], 1 => code >> 4, 2 => code & 15, _ => colour },
                            4 => bit != 0 ? colour : _colors[1 + (code >> 6)],
                            _ => 0,
                        };
                        dest[o + px] = Palette[c];
                    }
                }
            }
    }

    internal string InspectDescribe(int x, int y)
    {
        if ((uint)x >= 320 || (uint)y >= 200) return "";
        int cell = (y >> 3) * 40 + (x >> 3);
        int code = _bus.VicRead((ScreenBase + cell) & 0x3FFF), colour = _bus.ColorRead(cell) & 15;
        int mode = GraphicsMode;
        string what = (mode & 2) != 0 && mode < 4
            ? string.Create(CultureInfo.InvariantCulture, $"bitmap byte ${(BitmapBase + cell * 8 + (y & 7)) & 0x3FFF:X4}  colours ${code:X2}")
            : string.Create(CultureInfo.InvariantCulture, $"character ${(mode == 4 ? code & 0x3F : code):X2}");
        return string.Create(CultureInfo.InvariantCulture, $"cell ({x >> 3},{y >> 3})  screen ${(ScreenBase + cell) & 0x3FFF:X4}  {what}  colour RAM {colour}");
    }

    internal void InspectSprite(int n, out SpriteInfo info)
    {
        int bit = 1 << n;
        bool wide = (_spriteXExpand & bit) != 0, tall = (_spriteYExpand & bit) != 0, multi = (_spriteMulticolor & bit) != 0;
        int pointer = _bus.VicRead((ScreenBase + 0x3F8 + n) & 0x3FFF);
        info = new SpriteInfo
        {
            RawX = _spriteX[n], RawY = _spriteY[n],
            X = FrameColumn(_spriteX[n]), Y = FrameRow(_spriteY[n] + 1),
            Width = wide ? 48 : 24, Height = tall ? 42 : 21, Tile = pointer, Palette = -1,
            BehindBackground = (_spritePriority & bit) != 0,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"{((_spriteEnable & bit) != 0 ? "on" : "off")}, colour {_colors[7 + n]}{(multi ? $", multicolour ({_colors[5]}, {_colors[6]})" : "")}, data ${pointer * 64:X4}"),
        };
    }

    internal bool InspectSpriteOn(int n) => (_spriteEnable & (1 << n)) != 0;

    internal void InspectRenderSprite(int n, Span<uint> dest)
    {
        InspectSprite(n, out var s);
        int bit = 1 << n;
        bool wide = (_spriteXExpand & bit) != 0, tall = (_spriteYExpand & bit) != 0, multi = (_spriteMulticolor & bit) != 0;
        int data = s.Tile * 64;
        for (int r = 0; r < s.Height; r++)
        {
            int row = tall ? r >> 1 : r;
            int bits = _bus.VicRead((data + row * 3) & 0x3FFF) << 16 | _bus.VicRead((data + row * 3 + 1) & 0x3FFF) << 8 | _bus.VicRead((data + row * 3 + 2) & 0x3FFF);
            for (int px = 0; px < s.Width; px++)
            {
                int idx = wide ? px >> 1 : px;
                int c;
                if (multi)
                {
                    int v = (bits >> (22 - (idx & ~1))) & 3;
                    c = v == 0 ? -1 : v == 1 ? _colors[5] : v == 2 ? _colors[7 + n] : _colors[6];
                }
                else c = ((bits >> (23 - idx)) & 1) != 0 ? _colors[7 + n] : -1;
                dest[r * s.Width + px] = c < 0 ? 0 : Palette[c];
            }
        }
    }

    /// <summary>Register $D020-$D02E's colour <paramref name="i"/> (0 border, 1-4 backgrounds, 5-6 sprite multicolours, 7-14 sprites).</summary>
    internal int InspectColourRegister(int i) => _colors[i];
}
