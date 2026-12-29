using System.Globalization;
using NesCore.Inspect;

namespace VbCore;

// What the debug viewers draw from the VIP's memory (NesCore.Inspect, through Vb.Inspect.cs): the 2048 characters, the
// frame buffer each eye shows, the 14 background maps, the 1024 objects and the eight palettes (GPLT0-3, JPLT0-3) with the
// brightness registers, by the rules of Vip.Draw.cs. The shades are the display's for the first column (its column table
// entry), so a pixel's red is the brightness the LEDs give it there. Reads only.
public sealed partial class Vip
{
    internal const int InspectMaps = 14;
    internal const int InspectObjects = 1024;

    /// <summary>Red 0xAARRGGBB of brightness level <paramref name="v"/> (0-3) as the display shows the first column.</summary>
    internal uint InspectShade(int v)
    {
        int repeat = (R16(0x3DC00 + CtaStart * 2) >> 8) + 1;
        int level = v switch { 0 => 0, 1 => BrtA, 2 => BrtB, _ => BrtA + BrtB + BrtC };
        return 0xFF000000u | (uint)Math.Min(255, level * repeat * 255 / 128) << 16;
    }

    /// <summary>Palette <paramref name="p"/>: 0-3 GPLT0-3, 4-7 JPLT0-3, 8 the four brightness levels the frame buffers hold.</summary>
    internal int InspectPaletteRaw(int p) => p < 4 ? Gplt[p] : p < 8 ? Jplt[p - 4] : 0xE4;

    internal uint InspectPaletteColor(int p, int index) => InspectShade((InspectPaletteRaw(p) >> (index * 2)) & 3);

    internal void InspectSheet(int sheet, out TileSheetInfo info) =>
        info = new TileSheetInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"Characters {sheet * 512}-{sheet * 512 + 511} (VRAM ${sheet * 0x8000 + 0x6000:X5})"),
            Columns = 16, Rows = 32, BitsPerPixel = 2, BaseAddress = sheet * 0x8000 + 0x6000, BytesPerTile = 16,
        };

    internal void InspectTiles(int sheet, int palette, Span<uint> dest)
    {
        int raw = InspectPaletteRaw(palette);
        for (int t = 0; t < 512; t++)
            for (int r = 0; r < 8; r++)
            {
                int bits = CharRow(sheet * 512 + t, r);
                int o = ((t >> 4) * 8 + r) * 128 + (t & 15) * 8;
                for (int c = 0; c < 8; c++) dest[o + c] = InspectShade((raw >> (((bits >> (c * 2)) & 3) * 2)) & 3);
            }
    }

    /// <summary>Layer 0-1: the frame buffer the left / right eye shows; 2-15: background maps 0-13.</summary>
    internal void InspectLayer(int layer, out LayerInfo info)
    {
        if (layer < 2)
        {
            info = new LayerInfo
            {
                Name = layer == 0 ? "Left eye (frame buffer shown)" : "Right eye (frame buffer shown)",
                MapWidth = Width, MapHeight = Height, ViewWidth = Width, ViewHeight = Height, Enabled = DisplayOn,
                Note = string.Create(CultureInfo.InvariantCulture, $"frame buffer {_displayBuf} at ${(layer == 0 ? 0 : 0x10000) + (_displayBuf == 0 ? 0 : 0x8000):X5}  brightness {BrtA}, {BrtB}, {BrtC}{(DisplayOn ? "" : "  display off")}"),
            };
            return;
        }
        int map = layer - 2;
        string users = "";
        int sx = 0, sy = 0;
        for (int w = 31; w >= 0; w--)
        {
            int h0 = R16(0x3D800 + w * 32);
            if ((h0 & 0x40) != 0) break;
            if ((h0 & 0xC000) == 0 || ((h0 >> 12) & 3) == 3) continue;
            int scx = (h0 >> 10) & 3, scy = (h0 >> 8) & 3, maps = Math.Min(1 << (scx + scy), 8);
            int first = (h0 & 15) & ~(maps - 1);
            if (map < first || map >= first + maps) continue;
            if (users.Length == 0) { sx = Sext(R16(0x3D800 + w * 32 + 8), 13); sy = Sext(R16(0x3D800 + w * 32 + 12), 13); }
            users += (users.Length == 0 ? "" : ", ") + w.ToString(CultureInfo.InvariantCulture);
        }
        info = new LayerInfo
        {
            Name = string.Create(CultureInfo.InvariantCulture, $"BG map {map}"), MapWidth = 512, MapHeight = 512,
            ScrollX = sx & 511, ScrollY = sy & 511, ViewWidth = Width, ViewHeight = Height, Enabled = users.Length > 0,
            Note = string.Create(CultureInfo.InvariantCulture, $"VRAM ${0x20000 + map * 0x2000:X5}  {(users.Length == 0 ? "no world shows it" : $"worlds {users}")}"),
        };
    }

    internal void InspectRenderLayer(int layer, Span<uint> dest)
    {
        if (layer < 2)
        {
            int fb = (layer == 0 ? 0 : 0x10000) + (_displayBuf == 0 ? 0 : 0x8000);
            Span<uint> shade = stackalloc uint[4];
            for (int v = 0; v < 4; v++) shade[v] = InspectShade(v);
            for (int x = 0; x < Width; x++)
                for (int y = 0; y < Height; y++)
                    dest[y * Width + x] = shade[(Vram[fb + x * 64 + (y >> 2)] >> ((y & 3) * 2)) & 3];
            return;
        }
        int map = layer - 2;
        for (int cy = 0; cy < 64; cy++)
            for (int cx = 0; cx < 64; cx++)
            {
                int cell = R16(0x20000 + map * 0x2000 + cy * 128 + cx * 2);
                int pal = Gplt[cell >> 14];
                for (int r = 0; r < 8; r++)
                {
                    int bits = CharRow(cell & 0x7FF, (cell & 0x1000) != 0 ? 7 - r : r);
                    int o = (cy * 8 + r) * 512 + cx * 8;
                    for (int c = 0; c < 8; c++)
                    {
                        int pix = (bits >> (((cell & 0x2000) != 0 ? 7 - c : c) * 2)) & 3;
                        dest[o + c] = InspectShade((pal >> (pix * 2)) & 3);
                    }
                }
            }
    }

    internal string InspectDescribe(int layer, int x, int y)
    {
        if (layer < 2)
        {
            if ((uint)x >= Width || (uint)y >= Height) return "";
            int fb = (layer == 0 ? 0 : 0x10000) + (_displayBuf == 0 ? 0 : 0x8000);
            int a = fb + x * 64 + (y >> 2);
            return string.Create(CultureInfo.InvariantCulture, $"({x},{y})  frame buffer byte ${a:X5}  level {(Vram[a] >> ((y & 3) * 2)) & 3}");
        }
        if ((uint)x >= 512 || (uint)y >= 512) return "";
        int at = 0x20000 + (layer - 2) * 0x2000 + (y >> 3) * 128 + (x >> 3) * 2;
        int e = R16(at);
        return string.Create(CultureInfo.InvariantCulture,
            $"cell ({x >> 3},{y >> 3})  ${at:X5} = ${e:X4}: character {e & 0x7FF}  GPLT{e >> 14}{((e & 0x2000) != 0 ? " H" : "")}{((e & 0x1000) != 0 ? " V" : "")}");
    }

    internal void InspectObject(int o, out SpriteInfo info)
    {
        int a = 0x3E000 + o * 8;
        int jx = Sext(R16(a), 10), h1 = R16(a + 2), jp = Sext(h1, 10), jy = R16(a + 4) & 0xFF, h3 = R16(a + 6);
        if (jy > Height) jy -= 256;
        int group = -1;
        for (int g = 3; g >= 0; g--)
        {
            int end = Spt[g] & 1023, start = g == 0 ? 0 : (Spt[g - 1] + 1) & 1023;
            if (((o - start) & 1023) <= ((end - start) & 1023)) { group = g; break; }
        }
        string eyes = (h1 & 0xC000) switch { 0xC000 => "both eyes", 0x8000 => "left eye", 0x4000 => "right eye", _ => "no eye" };
        info = new SpriteInfo
        {
            RawX = R16(a) & 0x3FF, RawY = R16(a + 4) & 0xFF, X = jx - jp, Y = jy, Width = 8, Height = 8,
            Tile = h3 & 0x7FF, Palette = 4 + (h3 >> 14), FlipX = (h3 & 0x2000) != 0, FlipY = (h3 & 0x1000) != 0,
            Note = string.Create(CultureInfo.InvariantCulture, $"{eyes}, parallax {jp}{(group >= 0 ? $", group {group} (SPT{group})" : "")}"),
        };
    }

    internal void InspectRenderObject(int o, Span<uint> dest)
    {
        InspectObject(o, out var s);
        int pal = Jplt[s.Palette - 4];
        for (int r = 0; r < 8; r++)
        {
            int bits = CharRow(s.Tile, s.FlipY ? 7 - r : r);
            for (int c = 0; c < 8; c++)
            {
                int pix = (bits >> ((s.FlipX ? 7 - c : c) * 2)) & 3;
                dest[r * 8 + c] = pix == 0 ? 0 : InspectShade((pal >> (pix * 2)) & 3);
            }
        }
    }
}
