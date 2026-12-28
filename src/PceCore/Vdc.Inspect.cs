using System.Globalization;
using NesCore.Inspect;

namespace PceCore;

// What the debug viewers read of a HuC6270 VDC (NesCore.Inspect, through Pce.Inspect.cs): its 64 sprites, its VRAM as background
// tiles and as sprite cells, and its background map. Colours come from the VCE's table the caller passes. Reads only: no register,
// counter or buffer of the chip changes.
public sealed partial class Vdc
{
    /// <summary>Tile sheets of one VDC: four of background tiles (512 tiles, 8 KB words each) and two of 16x16 sprite cells (256
    /// cells, 16 KB words each).</summary>
    internal const int InspectSheets = 6;

    internal static void InspectSheet(int sheet, string prefix, out TileSheetInfo info)
    {
        bool cells = sheet >= 4;
        int baseWord = cells ? (sheet - 4) * 0x4000 : sheet * 0x2000;
        info = new TileSheetInfo
        {
            Name = cells ? $"{prefix}sprite cells ${baseWord:X4}-${baseWord + 0x3FFF:X4}" : $"{prefix}BG tiles ${baseWord:X4}-${baseWord + 0x1FFF:X4}",
            Columns = 32,
            Rows = cells ? 32 : 16,
            BitsPerPixel = 4,
            BaseAddress = baseWord,
            BytesPerTile = cells ? 128 : 32,
        };
    }

    /// <summary>Pixel <paramref name="x"/>, <paramref name="y"/> (0-7) of the 8x8 background tile at word address
    /// <paramref name="tileWord"/>: planes 0 and 1 in the low and high byte of words 0-7, planes 2 and 3 in words 8-15.</summary>
    int TilePixel(int tileWord, int x, int y)
    {
        int p01 = ReadVram(tileWord + y), p23 = ReadVram(tileWord + 8 + y), b = 7 - x;
        return (p01 >> b & 1) | (p01 >> (b + 8) & 1) << 1 | (p23 >> b & 1) << 2 | (p23 >> (b + 8) & 1) << 3;
    }

    /// <summary>Pixel <paramref name="x"/>, <paramref name="y"/> (0-15) of the 16x16 sprite cell at word address
    /// <paramref name="cellWord"/>: four planes of 16 words each.</summary>
    int CellPixel(int cellWord, int x, int y)
    {
        int b = 15 - x;
        return (ReadVram(cellWord + y) >> b & 1) | (ReadVram(cellWord + 16 + y) >> b & 1) << 1
             | (ReadVram(cellWord + 32 + y) >> b & 1) << 2 | (ReadVram(cellWord + 48 + y) >> b & 1) << 3;
    }

    internal void InspectTiles(int sheet, ReadOnlySpan<uint> colours, Span<uint> dest)
    {
        InspectSheet(sheet, "", out var info);
        int w = info.Columns * 8, h = info.Rows * 8;
        if (dest.Length < w * h) return;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int pix;
                if (sheet < 4) pix = TilePixel(info.BaseAddress + ((y >> 3) * 32 + (x >> 3)) * 16, x & 7, y & 7);
                else pix = CellPixel(info.BaseAddress + ((y >> 4) * 16 + (x >> 4)) * 64, x & 15, y & 15);
                dest[y * w + x] = colours[pix];
            }
    }

    internal static void SpriteSize(ushort attr, out int width, out int height)
    {
        width = (attr & 0x100) != 0 ? 32 : 16;
        int cgy = attr >> 12 & 3;
        height = cgy == 0 ? 16 : cgy == 1 ? 32 : 64;
    }

    internal void InspectSprite(int n, int paletteBase, out SpriteInfo info)
    {
        int at = n * 4;
        ushort attr = Sat[at + 3];
        SpriteSize(attr, out int w, out int h);
        int rawY = Sat[at] & 0x3FF, rawX = Sat[at + 1] & 0x3FF;
        int pattern = Sat[at + 2] >> 1 & 0x3FF;
        bool front = (attr & 0x80) != 0;
        info = new SpriteInfo
        {
            X = rawX - 32,
            Y = rawY - 64,
            RawX = rawX,
            RawY = rawY,
            Width = w,
            Height = h,
            Tile = pattern,
            Palette = paletteBase + (attr & 0xF),
            BehindBackground = !front,
            FlipX = (attr & 0x800) != 0,
            FlipY = (attr & 0x8000) != 0,
            Note = string.Create(CultureInfo.InvariantCulture, $"cell ${pattern:X3} (VRAM ${pattern << 6:X4}), {w}x{h}, {(front ? "in front of" : "behind")} the background{(n == 0 ? ", sprite 0 (collision)" : "")}"),
        };
    }

    internal void InspectRenderSprite(int n, ReadOnlySpan<uint> colours, Span<uint> dest)
    {
        int at = n * 4;
        ushort attr = Sat[at + 3];
        SpriteSize(attr, out int w, out int h);
        if (dest.Length < w * h) return;
        int pattern = Sat[at + 2] >> 1 & 0x3FF;
        bool cgBit = (Sat[at + 2] & 1) != 0;
        bool wide = w == 32;
        if (wide) pattern &= ~1;
        if (h == 32) pattern &= ~2;
        else if (h == 64) pattern &= ~6;
        bool hflip = (attr & 0x800) != 0, vflip = (attr & 0x8000) != 0;
        bool cgMode = (Regs[MWR] >> 2 & 3) >= 2; // two planes, chosen by the CG bit (as the line renderer does)
        int pal = attr & 0xF;
        for (int y = 0; y < h; y++)
        {
            int dy = vflip ? h - 1 - y : y;
            for (int x = 0; x < w; x++)
            {
                int dx = hflip ? w - 1 - x : x;
                int cell = pattern + (dy >> 4) * 2 + (wide ? dx >> 4 : 0);
                int word = (cell << 6) + (dy & 15), b = 15 - (dx & 15);
                int p0 = ReadVram(word), p1 = ReadVram(word + 16), p2 = ReadVram(word + 32), p3 = ReadVram(word + 48);
                if (cgMode) { if (cgBit) { p0 = p2; p1 = p3; } p2 = p3 = 0; }
                int pix = (p0 >> b & 1) | (p1 >> b & 1) << 1 | (p2 >> b & 1) << 2 | (p3 >> b & 1) << 3;
                dest[y * w + x] = pix == 0 ? 0 : colours[256 + pal * 16 + pix];
            }
        }
    }

    int MapColumns => (Regs[MWR] >> 4 & 3) switch { 0 => 32, 1 => 64, _ => 128 };
    int MapRows => (Regs[MWR] & 0x40) != 0 ? 64 : 32;

    internal void InspectLayer(string name, out LayerInfo info)
    {
        int mwr = Regs[MWR];
        info = new LayerInfo
        {
            Name = name,
            MapWidth = MapColumns * 8,
            MapHeight = MapRows * 8,
            ScrollX = Regs[BXR] & 0x3FF,
            ScrollY = Regs[BYR] & 0x1FF,
            ViewWidth = DisplayWidth,
            ViewHeight = (Regs[VDW] & 0x1FF) + 1,
            Enabled = (Regs[CR] & 0x80) != 0,
            AttributeBlock = 8,
            Note = string.Create(CultureInfo.InvariantCulture,
                $"BAT {MapColumns}x{MapRows} cells  MWR ${mwr:X4}  CR ${Regs[CR]:X4}  BXR {Regs[BXR] & 0x3FF}  BYR {Regs[BYR] & 0x1FF}  (scroll as at the end of the frame)"),
        };
    }

    internal void InspectRenderLayer(ReadOnlySpan<uint> colours, Span<uint> dest)
    {
        int cols = MapColumns, rows = MapRows, w = cols * 8, h = rows * 8;
        if (dest.Length < w * h) return;
        int shift = cols switch { 32 => 5, 64 => 6, _ => 7 };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                ushort bat = ReadVram((y >> 3) << shift | x >> 3);
                int pix = TilePixel((bat & 0xFFF) << 4, x & 7, y & 7);
                dest[y * w + x] = colours[pix == 0 ? 0 : (bat >> 12) * 16 + pix];
            }
    }

    internal string InspectDescribe(int x, int y)
    {
        int cols = MapColumns, rows = MapRows;
        int cx = (x >> 3) % cols, cy = (y >> 3) % rows;
        if (cx < 0) cx += cols;
        if (cy < 0) cy += rows;
        int shift = cols switch { 32 => 5, 64 => 6, _ => 7 };
        int addr = cy << shift | cx;
        ushort bat = ReadVram(addr);
        return string.Create(CultureInfo.InvariantCulture,
            $"cell {cx},{cy}  BAT ${addr:X4} = ${bat:X4}  tile ${bat & 0xFFF:X3} (VRAM ${(bat & 0xFFF) << 4:X4})  palette {bat >> 12}");
    }
}
