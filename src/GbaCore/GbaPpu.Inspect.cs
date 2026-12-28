using System.Globalization;
using NesCore.Inspect;

namespace GbaCore;

/// <summary>
/// What the debug viewers draw from VRAM, OAM and palette RAM (<see cref="ITileInspector"/>, <see cref="ISpriteInspector"/>,
/// <see cref="ILayerInspector"/>, <see cref="IPaletteInspector"/>): the tile, map, bitmap and object rules of GbaPpu.Render.cs
/// without windows, blending, mosaic or the per-line object budget. Reads only.
/// </summary>
public sealed partial class GbaPpu
{
    /// <summary>Viewer tile sheets: BG character blocks 0-3 at 4 bpp, the same at 8 bpp, OBJ VRAM at 4 bpp (two sheets) and 8 bpp.</summary>
    internal const int InspectSheets = 11;

    /// <summary>Colour depth, first VRAM byte, tile count and whether the sheet is OBJ VRAM.</summary>
    internal static (int Bpp, int Base, int Tiles, bool Obj) InspectSheet(int sheet) => sheet switch
    {
        < 4 => (4, sheet * 0x4000, 512, false),
        < 8 => (8, (sheet - 4) * 0x4000, 256, false),
        < 10 => (4, 0x10000 + (sheet - 8) * 0x4000, 512, true),
        _ => (8, 0x10000, 512, true),
    };

    /// <summary>Entry <paramref name="index"/> (0-511: BG 0-255, OBJ 256-511) of palette RAM as the screen shows it.</summary>
    internal uint InspectColor(int index) => 0xFF000000u | _rgb[Pal(index & 0x1FF)];

    internal int InspectRaw(int index) => Pal(index & 0x1FF);

    /// <summary>Renders viewer sheet <paramref name="sheet"/>, 16 tiles a row. A 4 bpp tile is drawn with palette
    /// <paramref name="palette"/> (0-15 BG, 16-31 OBJ); an 8 bpp tile with the BG or OBJ 256 colours its VRAM belongs to.</summary>
    internal void InspectTiles(int sheet, int palette, Span<uint> dest)
    {
        var (bpp, start, tiles, obj) = InspectSheet(sheet);
        Span<uint> lut = stackalloc uint[256];
        for (int i = 0; i < 256; i++) lut[i] = InspectColor(bpp == 8 ? (obj ? 256 : 0) + i : palette * 16 + (i & 15));
        int bytes = bpp * 8;
        for (int t = 0; t < tiles; t++)
        {
            int at = start + t * bytes;
            int tx = (t & 15) * 8, ty = (t >> 4) * 8;
            for (int r = 0; r < 8; r++)
                for (int c = 0; c < 8; c++)
                {
                    int idx = bpp == 8 ? Vram[at + r * 8 + c] : Vram[at + r * 4 + (c >> 1)] >> ((c & 1) * 4) & 0xF;
                    dest[(ty + r) * 128 + tx + c] = lut[idx];
                }
        }
    }

    // ---------------------------------------------------------------- layers

    /// <summary>What background <paramref name="bg"/> is in the current mode: 0 none, 1 text, 2 rotation/scaling, 3 bitmap.</summary>
    int InspectKind(int bg)
    {
        int mode = _dispcnt & 7;
        return mode switch
        {
            0 => 1,
            1 => bg < 2 ? 1 : bg == 2 ? 2 : 0,
            2 => bg >= 2 ? 2 : 0,
            3 or 4 or 5 => bg == 2 ? 3 : 0,
            _ => 0,
        };
    }

    (int W, int H) InspectMapSize(int bg)
    {
        ushort cnt = _bgcnt[bg];
        int mode = _dispcnt & 7;
        return InspectKind(bg) switch
        {
            1 => ((cnt >> 14 & 1) != 0 ? 512 : 256, (cnt >> 15 & 1) != 0 ? 512 : 256),
            2 => (128 << (cnt >> 14), 128 << (cnt >> 14)),
            3 => mode == 5 ? (160, 128) : (240, 160),
            _ => (256, 256),
        };
    }

    internal void InspectLayer(int bg, out LayerInfo info)
    {
        int kind = InspectKind(bg), mode = _dispcnt & 7;
        ushort cnt = _bgcnt[bg];
        var (w, h) = InspectMapSize(bg);
        info = new LayerInfo
        {
            MapWidth = w, MapHeight = h, ViewWidth = 240, ViewHeight = 160,
            Enabled = kind != 0 && (_dispcnt >> (8 + bg) & 1) != 0,
            WindowEnabled = (_dispcnt & 0x2000) != 0,
            WindowX = _win0h >> 8, WindowY = _win0v >> 8,
        };
        string win = (_dispcnt & 0xE000) != 0 ? $"  windows {((_dispcnt & 0x2000) != 0 ? "0 " : "")}{((_dispcnt & 0x4000) != 0 ? "1 " : "")}{((_dispcnt & 0x8000) != 0 ? "OBJ" : "")}" : "";
        switch (kind)
        {
            case 1:
                info.Name = $"BG{bg} (text)";
                info.ScrollX = _hofs[bg] & (w - 1);
                info.ScrollY = _vofs[bg] & (h - 1);
                info.Note = string.Create(CultureInfo.InvariantCulture,
                    $"mode {mode}  BG{bg}CNT ${cnt:X4}  priority {cnt & 3}  map ${0x06000000 + (cnt >> 8 & 0x1F) * 0x800:X8}  tiles ${0x06000000 + (cnt >> 2 & 3) * 0x4000:X8}  {((cnt & 0x80) != 0 ? 256 : 16)} colours{win}");
                break;
            case 2:
            {
                int i = bg - 2;
                info.Name = $"BG{bg} (rotation/scaling)";
                info.ScrollX = Math.Clamp(_refX[i] >> 8, 0, w - 1);
                info.ScrollY = Math.Clamp(_refY[i] >> 8, 0, h - 1);
                info.Note = string.Create(CultureInfo.InvariantCulture,
                    $"mode {mode}  BG{bg}CNT ${cnt:X4}  priority {cnt & 3}  PA {_pa[i] / 256.0:0.###} PB {_pb[i] / 256.0:0.###} PC {_pc[i] / 256.0:0.###} PD {_pd[i] / 256.0:0.###}  {((cnt & 0x2000) != 0 ? "wraps" : "no wrap")}  (the box is the reference point; it ignores the rotation){win}");
                break;
            }
            case 3:
                info.Name = $"BG2 (mode {mode} bitmap)";
                info.Note = mode == 3 ? "mode 3: 240x160, 15-bit colour" : $"mode {mode}: frame {((_dispcnt & 0x10) != 0 ? 1 : 0)} shown{(mode == 4 ? ", 256 colours" : ", 160x128 15-bit colour")}";
                break;
            default:
                info.Name = $"BG{bg} (not in mode {mode})";
                info.Note = $"mode {mode} has no BG{bg}";
                break;
        }
    }

    internal void InspectRenderLayer(int bg, Span<uint> dest)
    {
        var (w, h) = InspectMapSize(bg);
        uint backdrop = InspectColor(0);
        ushort cnt = _bgcnt[bg];
        int charBase = (cnt >> 2 & 3) * 0x4000, screenBase = (cnt >> 8 & 0x1F) * 0x800;
        switch (InspectKind(bg))
        {
            case 1:
            {
                bool c256 = (cnt & 0x80) != 0;
                for (int y = 0; y < h; y++)
                {
                    int ty = y >> 3;
                    int sbRow = ty >= 32 ? (w == 512 ? 2 : 1) : 0;
                    for (int x = 0; x < w; x++)
                    {
                        int tx = x >> 3;
                        int ea = screenBase + (sbRow + (tx >= 32 ? 1 : 0)) * 0x800 + ((ty & 31) * 32 + (tx & 31)) * 2;
                        int entry = Vram[ea & 0xFFFF] | Vram[(ea + 1) & 0xFFFF] << 8;
                        int px = (entry & 0x400) != 0 ? 7 - (x & 7) : x & 7;
                        int py = (entry & 0x800) != 0 ? 7 - (y & 7) : y & 7;
                        int tile = entry & 0x3FF;
                        int idx, colour;
                        if (c256)
                        {
                            int a = charBase + tile * 64 + py * 8 + px;
                            idx = a < 0x10000 ? Vram[a] : 0;
                            colour = idx;
                        }
                        else
                        {
                            int a = charBase + tile * 32 + py * 4 + (px >> 1);
                            idx = a < 0x10000 ? (Vram[a] >> ((px & 1) * 4)) & 0xF : 0;
                            colour = (entry >> 12) * 16 + idx;
                        }
                        dest[y * w + x] = idx == 0 ? backdrop : InspectColor(colour);
                    }
                }
                break;
            }
            case 2:
            {
                int tiles = w >> 3;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int tile = Vram[(screenBase + (y >> 3) * tiles + (x >> 3)) & 0xFFFF];
                        int a = charBase + tile * 64 + (y & 7) * 8 + (x & 7);
                        int idx = a < 0x10000 ? Vram[a] : 0;
                        dest[y * w + x] = idx == 0 ? backdrop : InspectColor(idx);
                    }
                break;
            }
            case 3:
            {
                int mode = _dispcnt & 7;
                int frame = (_dispcnt & 0x10) != 0 ? 0xA000 : 0;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        if (mode == 4)
                        {
                            int idx = Vram[frame + y * 240 + x];
                            dest[y * w + x] = idx == 0 ? backdrop : InspectColor(idx);
                            continue;
                        }
                        int a = mode == 3 ? (y * 240 + x) * 2 : frame + (y * 160 + x) * 2;
                        dest[y * w + x] = 0xFF000000u | _rgb[(Vram[a] | Vram[a + 1] << 8) & 0x7FFF];
                    }
                break;
            }
            default:
                dest[..(w * h)].Fill(backdrop);
                break;
        }
    }

    internal string InspectDescribe(int bg, int x, int y)
    {
        var (w, h) = InspectMapSize(bg);
        if ((uint)x >= (uint)w || (uint)y >= (uint)h) return "";
        ushort cnt = _bgcnt[bg];
        int screenBase = (cnt >> 8 & 0x1F) * 0x800;
        switch (InspectKind(bg))
        {
            case 1:
            {
                int tx = x >> 3, ty = y >> 3;
                int sbRow = ty >= 32 ? (w == 512 ? 2 : 1) : 0;
                int ea = (screenBase + (sbRow + (tx >= 32 ? 1 : 0)) * 0x800 + ((ty & 31) * 32 + (tx & 31)) * 2) & 0xFFFF;
                int e = Vram[ea] | Vram[ea + 1] << 8;
                return string.Create(CultureInfo.InvariantCulture,
                    $"map ${0x06000000 + ea:X8}  cell ({tx},{ty})  entry ${e:X4}: tile ${e & 0x3FF:X3} palette {e >> 12}{((e & 0x400) != 0 ? " H" : "")}{((e & 0x800) != 0 ? " V" : "")}");
            }
            case 2:
            {
                int ea = (screenBase + (y >> 3) * (w >> 3) + (x >> 3)) & 0xFFFF;
                return string.Create(CultureInfo.InvariantCulture, $"map ${0x06000000 + ea:X8}  cell ({x >> 3},{y >> 3})  tile ${Vram[ea]:X2}");
            }
            case 3:
            {
                int mode = _dispcnt & 7;
                int frame = (_dispcnt & 0x10) != 0 ? 0xA000 : 0;
                int a = mode == 3 ? (y * 240 + x) * 2 : mode == 4 ? frame + y * 240 + x : frame + (y * 160 + x) * 2;
                int v = mode == 4 ? Vram[a] : Vram[a] | Vram[a + 1] << 8;
                return string.Create(CultureInfo.InvariantCulture, $"pixel ({x},{y})  ${0x06000000 + a:X8} = ${v:X}");
            }
            default:
                return "";
        }
    }

    // ---------------------------------------------------------------- sprites

    internal void InspectSprite(int n, out SpriteInfo info)
    {
        int o = n * 8;
        int a0 = Oam[o] | Oam[o + 1] << 8, a1 = Oam[o + 2] | Oam[o + 3] << 8, a2 = Oam[o + 4] | Oam[o + 5] << 8;
        bool affine = (a0 & 0x100) != 0;
        bool hidden = !affine && (a0 & 0x200) != 0;
        int shape = a0 >> 14;
        int si = shape == 3 ? 0 : shape * 4 + (a1 >> 14);
        int w = ObjW[si], h = ObjH[si];
        bool dbl = affine && (a0 & 0x200) != 0;
        int bw = dbl ? w * 2 : w, bh = dbl ? h * 2 : h;
        int y = a0 & 0xFF, x = a1 & 0x1FF;
        bool c256 = (a0 & 0x2000) != 0;
        int objMode = a0 >> 10 & 3;
        string mode = objMode switch { 1 => ", semi-transparent", 2 => ", window", 3 => ", invalid mode", _ => "" };
        string kind = hidden ? "hidden" : affine ? $"affine group {a1 >> 9 & 31}{(dbl ? ", double size" : "")}" : "normal";
        info = new SpriteInfo
        {
            RawX = x, RawY = y,
            X = x >= 240 ? x - 512 : x,
            Y = y + bh > 256 ? y - 256 : y,
            Width = bw, Height = bh,
            Tile = a2 & 0x3FF,
            Palette = c256 ? 16 : 16 + (a2 >> 12),
            FlipX = !affine && (a1 & 0x1000) != 0,
            FlipY = !affine && (a1 & 0x2000) != 0,
            Note = $"{kind}, priority {a2 >> 10 & 3}, {w}x{h}{(shape == 3 ? " (invalid shape)" : "")}, {(c256 ? "256 colours" : "16 colours")}{mode}{((a0 & 0x1000) != 0 ? ", mosaic" : "")}",
        };
    }

    /// <summary>Renders object <paramref name="n"/> into its box as the screen shows it: an affine object rotated and scaled by its
    /// group's parameters (in its doubled box when double size), a normal one with its flips. Transparent pixels are 0.</summary>
    internal void InspectRenderSprite(int n, Span<uint> dest)
    {
        InspectSprite(n, out var s);
        int o = n * 8;
        int a0 = Oam[o] | Oam[o + 1] << 8, a1 = Oam[o + 2] | Oam[o + 3] << 8, a2 = Oam[o + 4] | Oam[o + 5] << 8;
        bool affine = (a0 & 0x100) != 0;
        bool dbl = affine && (a0 & 0x200) != 0;
        int w = dbl ? s.Width / 2 : s.Width, h = dbl ? s.Height / 2 : s.Height;
        int bw = s.Width, bh = s.Height;
        bool oneD = (_dispcnt & 0x40) != 0, bitmap = BitmapMode, c256 = (a0 & 0x2000) != 0;
        int tileBase = a2 & 0x3FF;
        if (c256 && !oneD) tileBase &= ~1;
        int palBase = c256 ? 256 : 256 + (a2 >> 12) * 16;
        int rowTiles = oneD ? (w >> 3) * (c256 ? 2 : 1) : 32;
        int pa = 0x100, pb = 0, pc = 0, pd = 0x100;
        if (affine)
        {
            int g = (a1 >> 9 & 31) * 32;
            pa = (short)(Oam[g + 6] | Oam[g + 7] << 8);
            pb = (short)(Oam[g + 14] | Oam[g + 15] << 8);
            pc = (short)(Oam[g + 22] | Oam[g + 23] << 8);
            pd = (short)(Oam[g + 30] | Oam[g + 31] << 8);
        }
        int rows = Math.Min(bh, dest.Length / bw);
        for (int dy = 0; dy < rows; dy++)
            for (int px = 0; px < bw; px++)
            {
                dest[dy * bw + px] = 0;
                int tx, ty;
                if (affine)
                {
                    int ix = px - bw / 2, iy = dy - bh / 2;
                    tx = ((pa * ix + pb * iy) >> 8) + w / 2;
                    ty = ((pc * ix + pd * iy) >> 8) + h / 2;
                    if ((uint)tx >= (uint)w || (uint)ty >= (uint)h) continue;
                }
                else
                {
                    tx = s.FlipX ? w - 1 - px : px;
                    ty = s.FlipY ? h - 1 - dy : dy;
                }
                int tileNum = tileBase + (ty >> 3) * rowTiles + (tx >> 3) * (c256 ? 2 : 1);
                int idx;
                if (c256)
                {
                    int addr = ((tileNum & 0x3FF) * 32 + (ty & 7) * 8 + (tx & 7)) & 0x7FFF;
                    if (bitmap && addr < 0x4000) continue;
                    idx = Vram[0x10000 + addr];
                }
                else
                {
                    int addr = ((tileNum & 0x3FF) * 32 + (ty & 7) * 4 + ((tx & 7) >> 1)) & 0x7FFF;
                    if (bitmap && addr < 0x4000) continue;
                    idx = Vram[0x10000 + addr] >> ((tx & 1) * 4) & 0xF;
                }
                if (idx != 0) dest[dy * bw + px] = InspectColor(palBase + idx);
            }
    }
}
