using System.Globalization;
using NesCore.Inspect;

namespace MsxCore;

// What the debug viewers draw from the V9938's VRAM and palette (NesCore.Inspect, through Msx.Inspect.cs). The screen layer is
// drawn with the renderer's own line functions (V9938.Render.cs) for each of the 256 lines the vertical scroll (R23) can show,
// without sprites; the sprites are read from the attribute table as the chip's mode 1 or mode 2 reads it, without the per-line
// limit, collisions or the colour-OR of CC sprites. Reads only: nothing here touches a status flag.
public sealed partial class V9938
{
    internal const int InspectSprites = 32;
    internal const int InspectSheets = 4;
    internal const int InspectPalettes = 17; // the 16-colour palette, then GRAPHIC 7's 256 fixed colours in rows of 16

    bool InspectWide => Mode is ScreenMode.Text2 or ScreenMode.Graphic5 or ScreenMode.Graphic6;
    bool InspectSpriteMode2 => Mode is ScreenMode.Graphic3 or ScreenMode.Graphic4 or ScreenMode.Graphic5 or ScreenMode.Graphic6 or ScreenMode.Graphic7;
    bool InspectBitmap => Mode is ScreenMode.Graphic4 or ScreenMode.Graphic5 or ScreenMode.Graphic6 or ScreenMode.Graphic7;
    int InspectPatternBase => Mode is ScreenMode.Graphic2 or ScreenMode.Graphic3 ? (Regs[4] & 0x3C) << 11 : (Regs[4] & 0x3F) << 11;
    int InspectSat => InspectSpriteMode2 ? (Regs[11] & 3) << 15 | (Regs[5] & 0xFC) << 7 : (Regs[11] & 3) << 15 | Regs[5] << 7;

    internal static string InspectModeName(int mode) => mode switch
    {
        0 => "TEXT 1", 1 => "TEXT 2", 2 => "MULTICOLOUR", 3 => "GRAPHIC 1", 4 => "GRAPHIC 2", 5 => "GRAPHIC 3",
        6 => "GRAPHIC 4", 7 => "GRAPHIC 5", 8 => "GRAPHIC 6", 9 => "GRAPHIC 7", _ => "no mode",
    };

    string ModeText => InspectModeName((int)Mode);

    internal string InspectPaletteName(int palette) => palette == 0
        ? "Palette (16 of 512 colours)"
        : string.Create(CultureInfo.InvariantCulture, $"GRAPHIC 7 colours ${(palette - 1) * 16:X2}-${(palette - 1) * 16 + 15:X2}");

    internal uint InspectColor(int palette, int index) => palette == 0 ? _palette[index] : Graphic7Colours[(palette - 1) * 16 + index];

    internal int InspectRaw(int palette, int index) => palette == 0 ? PaletteData[index * 2] | PaletteData[index * 2 + 1] << 8 : (palette - 1) * 16 + index;

    internal void InspectSheet(int sheet, out TileSheetInfo info)
    {
        int at = sheet < 3 ? InspectPatternBase + sheet * 0x800 : SpritePatterns;
        string what = sheet < 3
            ? InspectBitmap ? $"pattern table +{sheet * 0x800:X4} (the bitmap modes draw no patterns)" : $"pattern table, {(sheet == 0 ? "first" : sheet == 1 ? "second" : "third")} third"
            : "sprite patterns";
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"VRAM ${at:X5}: {what}"),
            Columns = 16, Rows = 16, BitsPerPixel = 1, BaseAddress = at, BytesPerTile = 8,
        };
    }

    /// <summary>A sheet as one-bit patterns, set dots white on black (the colours come from the name and colour tables, not the pattern).</summary>
    internal void InspectTiles(int sheet, Span<uint> dest)
    {
        int at = sheet < 3 ? InspectPatternBase + sheet * 0x800 : SpritePatterns;
        for (int t = 0; t < 256; t++)
            for (int r = 0; r < 8; r++)
            {
                byte p = VramData[(at + t * 8 + r) & 0x1FFFF];
                for (int c = 0; c < 8; c++) dest[((t >> 4) * 8 + r) * 128 + (t & 15) * 8 + c] = (p & (0x80 >> c)) != 0 ? 0xFFFFFFFFu : 0xFF000000u;
            }
    }

    internal void InspectLayer(out LayerInfo info)
    {
        bool wide = InspectWide;
        string where = InspectBitmap
            ? string.Create(CultureInfo.InvariantCulture, $"page at ${BitmapBase(Mode):X5}")
            : string.Create(CultureInfo.InvariantCulture, $"name table ${(Regs[2] & 0x7F) << 10:X5}  patterns ${InspectPatternBase:X5}");
        info = new LayerInfo
        {
            Name = "Screen", MapWidth = wide ? 512 : 256, MapHeight = 256, ScrollX = 0, ScrollY = Regs[23],
            ViewWidth = wide ? 512 : 256, ViewHeight = ActiveLines, Enabled = DisplayOn,
            Note = string.Create(CultureInfo.InvariantCulture, $"{ModeText}  {where}  vertical scroll {Regs[23]}  {ActiveLines} lines{(SpritesOff ? "  sprites off" : "")}"),
        };
    }

    /// <summary>The 256 lines R23 can bring on screen, as the renderer draws them without sprites (a narrow mode in 256 dots).</summary>
    internal void InspectRenderLayer(Span<uint> dest)
    {
        var mode = Mode;
        int w = InspectWide ? 512 : 256;
        Span<uint> line = stackalloc uint[512];
        for (int y = 0; y < 256; y++)
        {
            switch (mode)
            {
                case ScreenMode.Text1: Text1(line, y); break;
                case ScreenMode.Text2: Text2(line, y); break;
                case ScreenMode.Graphic1: Graphic1(line, y); break;
                case ScreenMode.Graphic2: case ScreenMode.Graphic3: Graphic2(line, y); break;
                case ScreenMode.Multicolour: Multicolour(line, y); break;
                case ScreenMode.Unknown: line.Fill(Backdrop); break;
                default: Bitmap(line, y, mode); break;
            }
            line[..w].CopyTo(dest.Slice(y * w, w));
        }
    }

    internal string InspectDescribe(int x, int y)
    {
        if ((uint)y >= 256 || x < 0) return "";
        var mode = Mode;
        if (InspectBitmap)
        {
            int dots = mode is ScreenMode.Graphic5 ? 4 : mode is ScreenMode.Graphic7 ? 1 : 2;
            int perLine = mode is ScreenMode.Graphic6 or ScreenMode.Graphic7 ? 256 : 128;
            int a = BitmapBase(mode) + y * perLine + x / dots;
            return string.Create(CultureInfo.InvariantCulture, $"{ModeText}  dot ({x},{y})  byte ${a & 0x1FFFF:X5}");
        }
        int cols = mode == ScreenMode.Text1 ? 40 : mode == ScreenMode.Text2 ? 80 : 32;
        int cx = mode == ScreenMode.Text1 ? (x - 8) / 6 : mode == ScreenMode.Text2 ? (x - 16) / 6 : x >> 3;
        if (cx < 0 || cx >= cols || x >= (InspectWide ? 512 : 256)) return "";
        int nameTable = mode == ScreenMode.Text2 ? (Regs[2] & 0x7C) << 10 : (Regs[2] & 0x7F) << 10;
        int at = (nameTable + (y >> 3) * cols + cx) & 0x1FFFF;
        return string.Create(CultureInfo.InvariantCulture, $"{ModeText}  name table ${at:X5}  cell ({cx},{y >> 3})  name ${VramData[at]:X2}");
    }

    internal void InspectSprite(int i, out SpriteInfo info)
    {
        int sat = InspectSat, a = (sat + i * 4) & 0x1FFFF;
        bool mode2 = InspectSpriteMode2;
        int sy = VramData[a], sx = VramData[(a + 1) & 0x1FFFF], pat = VramData[(a + 2) & 0x1FFFF];
        byte attr = mode2 ? VramData[((sat - 512) + i * 16) & 0x1FFFF] : VramData[(a + 3) & 0x1FFFF];
        int h = SpriteHeight, scale = InspectWide ? 2 : 1;
        int top = (sy + 1 - Regs[23]) & 0xFF;
        if (top > 0xFF - h) top -= 256;
        int end = InspectListEnd(sat, mode2);
        info = new SpriteInfo
        {
            RawX = sx, RawY = sy, X = (sx - ((attr & 0x80) != 0 ? 32 : 0)) * scale, Y = top,
            Width = h * scale, Height = h, Tile = pat, Palette = Mode == ScreenMode.Graphic7 ? -1 : 0,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"mode {(mode2 ? 2 : 1)}, colour {attr & 15}{((attr & 0x80) != 0 ? ", early clock" : "")}{(mode2 && (attr & 0x40) != 0 ? ", CC" : "")}{(i >= end ? $", after the table's end (Y = {(mode2 ? 216 : 208)})" : "")}"),
        };
    }

    int InspectListEnd(int sat, bool mode2)
    {
        int stop = mode2 ? 216 : 208;
        for (int i = 0; i < 32; i++) if (VramData[(sat + i * 4) & 0x1FFFF] == stop) return i;
        return 32;
    }

    internal void InspectRenderSprite(int i, Span<uint> dest)
    {
        InspectSprite(i, out var s);
        int sat = InspectSat, a = (sat + i * 4) & 0x1FFFF;
        bool mode2 = InspectSpriteMode2, big = (Regs[1] & 2) != 0;
        int mag = Regs[1] & 1, scale = InspectWide ? 2 : 1, w = s.Width / scale;
        int pat = VramData[(a + 2) & 0x1FFFF];
        if (big) pat &= 0xFC;
        var mode = Mode;
        for (int r = 0; r < s.Height; r++)
        {
            int row = r >> mag;
            int colour = (mode2 ? VramData[((sat - 512) + i * 16 + row) & 0x1FFFF] : VramData[(a + 3) & 0x1FFFF]) & 15;
            int pa = SpritePatterns + pat * 8 + row;
            int bits = VramData[pa & 0x1FFFF] << 8 | (big ? VramData[(pa + 16) & 0x1FFFF] : 0);
            uint c = mode == ScreenMode.Graphic7 ? Graphic7Colours[Graphic7Sprites[colour]] : _palette[colour];
            bool clear = colour == 0 && Transparent0;
            for (int px = 0; px < w; px++)
            {
                bool on = (bits & (0x8000 >> (px >> mag))) != 0 && !clear;
                for (int k = 0; k < scale; k++)
                {
                    // GRAPHIC 5 draws a sprite dot as two dots of four colours (DrawSprites)
                    uint dot = mode == ScreenMode.Graphic5 ? _palette[k == 0 ? (colour >> 2) & 3 : colour & 3] : c;
                    dest[r * s.Width + px * scale + k] = on ? dot : 0;
                }
            }
        }
    }
}
