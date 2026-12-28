using System.Globalization;
using NesCore.Inspect;

namespace SnesCore;

/// <summary>
/// What the debug viewers draw from VRAM, OAM and CGRAM (<see cref="ITileInspector"/>, <see cref="ISpriteInspector"/>,
/// <see cref="ILayerInspector"/>, <see cref="IPaletteInspector"/>): the tile, map and sprite rules of SnesPpu.Render.cs without the
/// windows, colour math, mosaic, offset-per-tile or the per-line limits, and without touching the renderer's scratch or any
/// register latch. Reads only.
/// </summary>
public sealed partial class SnesPpu
{
    /// <summary>Viewer tile sheets: four 4 bpp sheets (16 KB each), eight 2 bpp (8 KB) and two 8 bpp (32 KB); 512 tiles each.</summary>
    internal const int InspectSheets = 14;

    /// <summary>Colour depth and first byte of viewer sheet <paramref name="sheet"/>.</summary>
    internal static (int Bpp, int Base) InspectSheet(int sheet) => sheet switch
    {
        < 4 => (4, sheet * 0x4000),
        < 12 => (2, (sheet - 4) * 0x2000),
        _ => (8, (sheet - 12) * 0x8000),
    };

    /// <summary>A CGRAM colour as the screen shows it at full brightness.</summary>
    internal uint InspectColor(int index) => ToArgb(Color(index & 0xFF), 15);

    internal int InspectRaw(int index) => Color(index & 0xFF);

    /// <summary>Colour indices of one 8-pixel row of a planar tile: <paramref name="word"/> is the row's first VRAM word.</summary>
    void InspectRow(int word, int bpp, Span<byte> pix)
    {
        pix.Clear();
        for (int plane = 0; plane < bpp; plane += 2)
        {
            ushort w = VramWord(word + plane * 4);
            for (int i = 0; i < 8; i++)
                pix[i] |= (byte)(((w >> (7 - i)) & 1) << plane | ((w >> (15 - i)) & 1) << (plane + 1));
        }
    }

    /// <summary>Renders viewer sheet <paramref name="sheet"/>: 16 x 32 tiles, 128 x 256 pixels. A 2 bpp tile takes colours 0-3 of
    /// palette <paramref name="palette"/>, a 4 bpp tile its 16, an 8 bpp tile all of CGRAM (the palette is not used).</summary>
    internal void InspectTiles(int sheet, int palette, Span<uint> dest)
    {
        var (bpp, start) = InspectSheet(sheet);
        Span<byte> pix = stackalloc byte[8];
        Span<uint> lut = stackalloc uint[256];
        for (int i = 0; i < 256; i++) lut[i] = InspectColor(bpp == 8 ? i : palette * 16 + (i & 15));
        int bytesPerTile = bpp * 8;
        for (int t = 0; t < 512; t++)
        {
            int word = (start + t * bytesPerTile) >> 1;
            int tx = (t & 15) * 8, ty = (t >> 4) * 8;
            for (int r = 0; r < 8; r++)
            {
                InspectRow(word + r, bpp, pix);
                int o = (ty + r) * 128 + tx;
                for (int c = 0; c < 8; c++) dest[o + c] = lut[pix[c]];
            }
        }
    }

    // ---------------------------------------------------------------- layers

    /// <summary>The colour depth of background <paramref name="bg"/> in the current mode (0: the mode has no such layer).</summary>
    internal int InspectBpp(int bg) => Bpp[Bgmode & 7][bg];

    internal void InspectLayer(int bg, out LayerInfo info)
    {
        int mode = Bgmode & 7;
        bool hires = mode is 5 or 6;
        info = new LayerInfo
        {
            Name = $"BG{bg + 1}",
            ViewWidth = hires ? 512 : 256,
            ViewHeight = Overscan ? 239 : 224,
            Enabled = ((Tm | Ts) >> bg & 1) != 0,
        };
        if (mode == 7)
        {
            bool ext = bg == 1 && (Setini & 0x40) != 0;
            info.Name = bg == 0 ? "BG1 (mode 7)" : ext ? "BG2 (mode 7 EXTBG)" : $"BG{bg + 1} (not in mode 7)";
            info.Enabled &= bg == 0 || ext;
            info.MapWidth = info.MapHeight = bg == 0 || ext ? 1024 : 256;
            info.ScrollX = Sign13(M7Hofs) & 1023;
            info.ScrollY = Sign13(M7Vofs) & 1023;
            info.Note = bg != 0 && !ext ? $"mode 7 has no BG{bg + 1}" : string.Create(CultureInfo.InvariantCulture,
                $"mode 7  matrix A {M7A / 256.0:0.###} B {M7B / 256.0:0.###} C {M7C / 256.0:0.###} D {M7D / 256.0:0.###}  centre ({Sign13(M7X)}, {Sign13(M7Y)})  M7SEL ${M7Sel:X2}  (the box ignores the rotation)");
            return;
        }
        int bpp = Bpp[mode][bg];
        if (bpp == 0)
        {
            info.Name = $"BG{bg + 1} (not in mode {mode})";
            info.Enabled = false;
            info.MapWidth = info.MapHeight = 256;
            info.Note = $"mode {mode} has no BG{bg + 1}";
            return;
        }
        var (mapBase, cols, rows, tileW, tileH, charBase) = InspectMapShape(bg);
        info.MapWidth = cols * tileW;
        info.MapHeight = rows * tileH;
        info.ScrollX = (Hofs[bg] & 0x3FF) * (hires ? 2 : 1) % info.MapWidth;
        info.ScrollY = Vofs[bg] % info.MapHeight;
        info.Name = $"BG{bg + 1} ({bpp} bpp)";
        string windows = ((bg < 2 ? W12Sel : W34Sel) >> ((bg & 1) * 4) & 0xA) != 0 ? "  window on" : "";
        info.Note = string.Create(CultureInfo.InvariantCulture,
            $"mode {mode}{(mode == 1 && (Bgmode & 8) != 0 ? " (BG3 high priority)" : "")}  map ${mapBase:X4} ({cols}x{rows})  tiles ${charBase:X4} (word addresses)  {tileW}x{tileH}{((Tm >> bg & 1) != 0 ? "  main" : "")}{((Ts >> bg & 1) != 0 ? "  sub" : "")}{windows}");
    }

    (int MapBase, int Cols, int Rows, int TileW, int TileH, int CharBase) InspectMapShape(int bg)
    {
        int sc = BgSc[bg];
        int mode = Bgmode & 7;
        bool big = (Bgmode >> (4 + bg) & 1) != 0, hires = mode is 5 or 6;
        int charBase = ((bg < 2 ? Bg12Nba >> (bg * 4) : Bg34Nba >> ((bg - 2) * 4)) & 0xF) << 12;
        return ((sc & 0xFC) << 8, (sc & 1) != 0 ? 64 : 32, (sc & 2) != 0 ? 64 : 32, big || hires ? 16 : 8, big ? 16 : 8, charBase);
    }

    static int InspectMapWord(int mapBase, bool w64, int mx, int my)
    {
        int addr = mapBase + ((my & 31) << 5) + (mx & 31);
        if (mx >= 32) addr += 0x400;
        if (my >= 32) addr += w64 ? 0x800 : 0x400;
        return addr;
    }

    /// <summary>Renders the whole map of background <paramref name="bg"/> as <see cref="InspectLayer"/> sizes it; a transparent
    /// pixel shows the backdrop (CGRAM colour 0).</summary>
    internal void InspectRenderLayer(int bg, Span<uint> dest)
    {
        int mode = Bgmode & 7;
        uint backdrop = InspectColor(0);
        if (mode == 7)
        {
            bool ext = bg == 1 && (Setini & 0x40) != 0;
            if (bg != 0 && !ext) { dest[..(256 * 256)].Fill(backdrop); return; }
            bool direct = (CgWSel & 1) != 0 && !ext;
            for (int y = 0; y < 1024; y++)
                for (int x = 0; x < 1024; x++)
                {
                    int tile = Vram[((y >> 3) * 128 + (x >> 3)) * 2];
                    int p = Vram[(tile * 64 + (y & 7) * 8 + (x & 7)) * 2 + 1];
                    if (ext) p &= 0x7F;
                    dest[y * 1024 + x] = p == 0 ? backdrop : direct ? ToArgb(DirectColor(p, 0), 15) : InspectColor(p);
                }
            return;
        }
        int bpp = Bpp[mode][bg];
        if (bpp == 0) { dest[..(256 * 256)].Fill(backdrop); return; }
        var (mapBase, cols, rows, tileW, tileH, charBase) = InspectMapShape(bg);
        int width = cols * tileW;
        int palBase = mode == 0 ? bg * 32 : 0;
        bool directColour = bpp == 8 && (CgWSel & 1) != 0;
        Span<byte> pix = stackalloc byte[8];
        for (int my = 0; my < rows; my++)
            for (int mx = 0; mx < cols; mx++)
            {
                ushort entry = VramWord(InspectMapWord(mapBase, cols == 64, mx, my));
                int tile = entry & 0x3FF, pal = entry >> 10 & 7;
                bool hf = (entry & 0x4000) != 0, vf = (entry & 0x8000) != 0;
                for (int py = 0; py < tileH; py++)
                {
                    int fy = vf ? tileH - 1 - py : py;
                    for (int half = 0; half < tileW; half += 8)
                    {
                        int fx = hf ? tileW - 8 - half : half; // the 8-pixel column of the tile this part of the cell shows
                        int sub = tile + (fx >> 3) + ((fy >> 3) << 4);
                        InspectRow(charBase + (sub & 0x3FF) * bpp * 4 + (fy & 7), bpp, pix);
                        int o = (my * tileH + py) * width + mx * tileW + half;
                        for (int i = 0; i < 8; i++)
                        {
                            int idx = pix[hf ? 7 - i : i];
                            dest[o + i] = idx == 0 ? backdrop : bpp switch
                            {
                                2 => InspectColor(palBase + pal * 4 + idx),
                                4 => InspectColor(pal * 16 + idx),
                                _ => directColour ? ToArgb(DirectColor(idx, pal), 15) : InspectColor(idx),
                            };
                        }
                    }
                }
            }
    }

    internal string InspectDescribe(int bg, int x, int y)
    {
        int mode = Bgmode & 7;
        if (mode == 7)
        {
            if ((uint)x >= 1024 || (uint)y >= 1024 || (bg != 0 && !(bg == 1 && (Setini & 0x40) != 0))) return "";
            int cell = (y >> 3) * 128 + (x >> 3);
            return string.Create(CultureInfo.InvariantCulture, $"mode 7 map word ${cell:X4}  cell ({x >> 3},{y >> 3})  tile ${Vram[cell * 2]:X2}");
        }
        if (Bpp[mode][bg] == 0) return "";
        var (mapBase, cols, rows, tileW, tileH, _) = InspectMapShape(bg);
        if ((uint)x >= (uint)(cols * tileW) || (uint)y >= (uint)(rows * tileH)) return "";
        int mx = x / tileW, my = y / tileH;
        int addr = InspectMapWord(mapBase, cols == 64, mx, my);
        ushort e = VramWord(addr);
        return string.Create(CultureInfo.InvariantCulture,
            $"map word ${addr & 0x7FFF:X4}  cell ({mx},{my})  entry ${e:X4}: tile ${e & 0x3FF:X3} palette {e >> 10 & 7} priority {e >> 13 & 1}{((e & 0x4000) != 0 ? " H" : "")}{((e & 0x8000) != 0 ? " V" : "")}");
    }

    // ---------------------------------------------------------------- sprites

    internal void InspectSprite(int n, out SpriteInfo info)
    {
        int hi = Oam[0x200 + (n >> 2)] >> ((n & 3) * 2);
        bool large = (hi & 2) != 0;
        int sizeSel = Obsel >> 5;
        int w = ObjW[sizeSel + (large ? 8 : 0)], h = ObjH[sizeSel + (large ? 8 : 0)];
        int rawX = Oam[n * 4] | (hi & 1) << 8;
        int rawY = Oam[n * 4 + 1];
        int attr = Oam[n * 4 + 3];
        info = new SpriteInfo
        {
            RawX = rawX,
            RawY = rawY,
            X = rawX >= 256 ? rawX - 512 : rawX,
            // line Y + 1 is the sprite's first line, which is row Y of the picture; a sprite low enough wraps to the top
            Y = rawY + h > 256 ? rawY - 256 : rawY,
            Width = w,
            Height = h,
            Tile = Oam[n * 4 + 2] | (attr & 1) << 8,
            Palette = 8 + (attr >> 1 & 7),
            FlipX = (attr & 0x40) != 0,
            FlipY = (attr & 0x80) != 0,
            Note = $"priority {attr >> 4 & 3}, {(large ? "large" : "small")} {w}x{h}, name table {attr & 1}",
        };
    }

    internal void InspectRenderSprite(int n, Span<uint> dest)
    {
        InspectSprite(n, out var s);
        int attr = Oam[n * 4 + 3];
        int t0 = Oam[n * 4 + 2];
        int pal = attr >> 1 & 7;
        int nameBase = (Obsel & 7) << 13, gap = ((Obsel >> 3 & 3) + 1) << 12;
        int table = nameBase + ((attr & 1) != 0 ? gap : 0);
        int rows = Math.Min(s.Height, dest.Length / s.Width); // a span smaller than the sprite gets the rows that fit
        Span<byte> pix = stackalloc byte[8];
        for (int r = 0; r < rows; r++)
        {
            int row = s.FlipY ? s.Height - 1 - r : r;
            for (int t = 0; t < s.Width / 8; t++)
            {
                int c = s.FlipX ? s.Width / 8 - 1 - t : t;
                int tile = (((t0 & 0x0F) + c) & 0x0F) | (((t0 & 0xF0) + ((row >> 3) << 4)) & 0xF0);
                InspectRow(table + tile * 16 + (row & 7), 4, pix);
                for (int i = 0; i < 8; i++)
                {
                    int idx = pix[s.FlipX ? 7 - i : i];
                    dest[r * s.Width + t * 8 + i] = idx == 0 ? 0 : InspectColor(128 + pal * 16 + idx);
                }
            }
        }
    }
}
