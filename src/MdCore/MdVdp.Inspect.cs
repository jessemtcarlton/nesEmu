using System.Globalization;
using NesCore.Inspect;

namespace MdCore;

/// <summary>
/// What the debug viewers draw from VRAM, CRAM and VSRAM (<see cref="ITileInspector"/>, <see cref="ISpriteInspector"/>,
/// <see cref="ILayerInspector"/>, <see cref="IPaletteInspector"/>): planes A and B, the window, the sprites with their link list,
/// and the four CRAM palettes, by the rules of MdVdp.Render.cs without shadow / highlight or the per-line limits. Tiles are 8 x 8
/// (double-resolution interlace's 8 x 16 tiles show as their two halves). Reads only.
/// </summary>
public sealed partial class MdVdp
{
    internal const int InspectSprites = 80;

    /// <summary>CRAM entry <paramref name="i"/> at normal intensity.</summary>
    internal uint InspectColor(int i) => _rgb[i & 63];

    /// <summary>Renders VRAM $<paramref name="sheet"/>*$4000: 512 tiles, 16 a row, with palette <paramref name="palette"/>.</summary>
    internal void InspectTiles(int sheet, int palette, Span<uint> dest)
    {
        int start = sheet * 0x4000;
        for (int t = 0; t < 512; t++)
        {
            int at = start + t * 32;
            int tx = (t & 15) * 8, ty = (t >> 4) * 8;
            for (int r = 0; r < 8; r++)
                for (int c = 0; c < 8; c++)
                {
                    int n = Vram[at + r * 4 + (c >> 1)] >> ((c & 1) == 0 ? 4 : 0) & 0xF;
                    dest[(ty + r) * 128 + tx + c] = _rgb[palette * 16 + n];
                }
        }
    }

    // ---------------------------------------------------------------- layers: 0 plane A, 1 plane B, 2 window

    (int Cols, int Rows) InspectPlaneCells()
    {
        int pw = PlaneCells(Regs[16] & 3), ph = PlaneCells((Regs[16] >> 4) & 3);
        if (pw == 128) ph = 32;
        else if (pw == 64 && ph == 128) ph = 64;
        return (pw, ph);
    }

    (int Base, int Cols, int Rows) InspectLayerShape(int layer)
    {
        if (layer == 2) return (H40 ? (Regs[3] & 0x3C) << 10 : (Regs[3] & 0x3E) << 10, H40 ? 64 : 32, 32);
        var (cols, rows) = InspectPlaneCells();
        return (layer == 0 ? (Regs[2] & 0x38) << 10 : (Regs[4] & 7) << 13, cols, rows);
    }

    internal void InspectLayer(int layer, out LayerInfo info)
    {
        var (nt, cols, rows) = InspectLayerShape(layer);
        int width = H40 ? 320 : 256;
        info = new LayerInfo
        {
            Name = layer switch { 0 => "Plane A", 1 => "Plane B", _ => "Window" },
            MapWidth = cols * 8, MapHeight = rows * 8,
            ViewWidth = width, ViewHeight = PictureLines,
            Enabled = DisplayOn,
        };
        // the window: a band of lines by register 18, else a range of columns by register 17
        int wvp = (Regs[18] & 0x1F) * 8, whp = Math.Min((Regs[17] & 0x1F) * 16, width);
        bool down = (Regs[18] & 0x80) != 0, right = (Regs[17] & 0x80) != 0;
        bool windowShown = (down ? wvp < PictureLines : wvp > 0) || (right ? whp < width : whp > 0);
        info.WindowEnabled = windowShown;
        info.WindowX = (down ? wvp < PictureLines : wvp > 0) ? 0 : right ? whp : 0;
        info.WindowY = down ? wvp : 0;
        string window = !windowShown ? "window: off" : string.Create(CultureInfo.InvariantCulture,
            $"window: lines {(down ? $"{wvp}-" : $"0-{wvp - 1}")}, else columns {(right ? $"{whp}-" : $"0-{whp - 1}")}");
        if (layer == 2)
        {
            info.Enabled = DisplayOn && windowShown;
            info.Note = string.Create(CultureInfo.InvariantCulture, $"name table ${nt:X4}  {cols}x{rows} cells (not scrolled)  {window}");
            return;
        }
        int hs = InspectHScroll(layer), vs = Vsram[layer] & 0x3FF;
        info.ScrollX = -hs & (cols * 8 - 1);
        info.ScrollY = vs & (rows * 8 - 1);
        string hmode = (Regs[11] & 3) switch { 0 => "whole screen", 2 => "per 8 lines", 3 => "per line", _ => "invalid (per line of the first 8)" };
        info.Note = string.Create(CultureInfo.InvariantCulture,
            $"name table ${nt:X4}  {cols}x{rows} cells  H scroll {hmode} (first line: {hs})  V scroll {((Regs[11] & 4) != 0 ? "per 2 cells (first column shown)" : "whole screen")}{(layer == 0 ? "  " + window : "")}");
    }

    /// <summary>The horizontal scroll of the picture's first line for plane <paramref name="layer"/> (0 A, 1 B).</summary>
    int InspectHScroll(int layer)
    {
        int a = (((Regs[13] & 0x3F) << 10) + layer * 2) & 0xFFFF;
        return (Vram[a] << 8 | Vram[(a + 1) & 0xFFFF]) & 0x3FF;
    }

    internal void InspectRenderLayer(int layer, Span<uint> dest)
    {
        var (nt, cols, rows) = InspectLayerShape(layer);
        uint backdrop = _rgb[Regs[7] & 0x3F];
        int width = cols * 8;
        for (int cy = 0; cy < rows; cy++)
            for (int cx = 0; cx < cols; cx++)
            {
                int e = (nt + (cy * cols + cx) * 2) & 0xFFFF;
                int entry = Vram[e] << 8 | Vram[e | 1];
                int pal = (entry >> 13 & 3) * 16;
                bool hf = (entry & 0x800) != 0, vf = (entry & 0x1000) != 0;
                for (int r = 0; r < 8; r++)
                {
                    int addr = ((entry & 0x7FF) * 32 + (vf ? 7 - r : r) * 4) & 0xFFFF;
                    uint bits = (uint)(Vram[addr] << 24 | Vram[addr + 1] << 16 | Vram[addr + 2] << 8 | Vram[addr + 3]);
                    int o = (cy * 8 + r) * width + cx * 8;
                    for (int i = 0; i < 8; i++)
                    {
                        int n = (int)(bits >> (hf ? i * 4 : 28 - i * 4)) & 0xF;
                        dest[o + i] = n == 0 ? backdrop : _rgb[pal + n];
                    }
                }
            }
    }

    internal string InspectDescribe(int layer, int x, int y)
    {
        var (nt, cols, rows) = InspectLayerShape(layer);
        if ((uint)x >= (uint)(cols * 8) || (uint)y >= (uint)(rows * 8)) return "";
        int cx = x >> 3, cy = y >> 3;
        int e = (nt + (cy * cols + cx) * 2) & 0xFFFF;
        int entry = Vram[e] << 8 | Vram[e | 1];
        return string.Create(CultureInfo.InvariantCulture,
            $"name table ${e:X4}  cell ({cx},{cy})  entry ${entry:X4}: tile ${entry & 0x7FF:X3} palette {entry >> 13 & 3}{((entry & 0x8000) != 0 ? " high priority" : "")}{((entry & 0x800) != 0 ? " H" : "")}{((entry & 0x1000) != 0 ? " V" : "")}");
    }

    // ---------------------------------------------------------------- sprites

    /// <summary>Where sprite <paramref name="n"/> comes in the link list from sprite 0 (0 first), or -1 when the list does not reach it.</summary>
    /// <summary>True when sprite <paramref name="n"/> is in the link list, so the VDP looks at it (strict mode's sprite limit).</summary>
    internal bool InspectListed(int n) => InspectLinkPosition(n) >= 0;

    int InspectLinkPosition(int n)
    {
        int max = H40 ? 80 : 64, idx = 0;
        for (int k = 0; k < max; k++)
        {
            if (idx == n) return k;
            idx = SatCache[idx * 4 + 3] & 0x7F;
            if (idx == 0 || idx >= max) return -1;
        }
        return -1;
    }

    internal void InspectSprite(int n, out SpriteInfo info)
    {
        int c = n * 4;
        int e = (SpriteTable + n * 8) & 0xFFFF;
        bool im2 = Interlace == 3;
        int rawY = (SatCache[c] << 8 | SatCache[c + 1]) & (im2 ? 0x3FF : 0x1FF);
        int size = SatCache[c + 2];
        int attr = Vram[(e + 4) & 0xFFFF] << 8 | Vram[(e + 5) & 0xFFFF];
        int rawX = (Vram[(e + 6) & 0xFFFF] << 8 | Vram[(e + 7) & 0xFFFF]) & 0x1FF;
        int link = SatCache[c + 3] & 0x7F;
        int pos = InspectLinkPosition(n);
        string order = pos < 0 ? "not in the link list" : $"number {pos + 1} in the link list";
        info = new SpriteInfo
        {
            RawX = rawX, RawY = rawY,
            X = rawX - 128, Y = (rawY - (im2 ? 256 : 128)) / (im2 ? 2 : 1),
            Width = ((size >> 2 & 3) + 1) * 8, Height = ((size & 3) + 1) * 8,
            Tile = attr & 0x7FF,
            Palette = attr >> 13 & 3,
            FlipX = (attr & 0x800) != 0,
            FlipY = (attr & 0x1000) != 0,
            Note = $"link {link}, {order}, {((attr & 0x8000) != 0 ? "high" : "low")} priority{(n >= (H40 ? 80 : 64) ? ", past H32's 64" : "")}{(rawX == 0 ? ", masks the line (X = 0)" : "")}",
        };
    }

    internal void InspectRenderSprite(int n, Span<uint> dest)
    {
        InspectSprite(n, out var s);
        int e = (SpriteTable + n * 8) & 0xFFFF;
        int attr = Vram[(e + 4) & 0xFFFF] << 8 | Vram[(e + 5) & 0xFFFF];
        int wCells = s.Width / 8, hCells = s.Height / 8;
        int rows = Math.Min(s.Height, dest.Length / s.Width);
        for (int r = 0; r < rows; r++)
        {
            int sr = s.FlipY ? s.Height - 1 - r : r;
            for (int cx = 0; cx < wCells; cx++)
            {
                int col = s.FlipX ? wCells - 1 - cx : cx;
                int tile = (attr & 0x7FF) + col * hCells + (sr >> 3);
                int addr = (tile * 32 + (sr & 7) * 4) & 0xFFFF;
                uint bits = (uint)(Vram[addr] << 24 | Vram[(addr + 1) & 0xFFFF] << 16 | Vram[(addr + 2) & 0xFFFF] << 8 | Vram[(addr + 3) & 0xFFFF]);
                for (int i = 0; i < 8; i++)
                {
                    int px = (int)(bits >> (s.FlipX ? i * 4 : 28 - i * 4)) & 0xF;
                    dest[r * s.Width + cx * 8 + i] = px == 0 ? 0 : _rgb[s.Palette * 16 + px];
                }
            }
        }
    }

    /// <summary>A memory viewer's write to byte <paramref name="a"/> of CRAM as the "cram" space lays it out (high byte first);
    /// the picture's colour table follows.</summary>
    internal void PokeCram(int a, byte v)
    {
        int i = a / 2 % 64;
        Cram[i] = (ushort)(a % 2 == 0 ? (Cram[i] & 0x00FF) | v << 8 : (Cram[i] & 0xFF00) | v);
        UpdateColor(i);
    }

    /// <summary>A memory viewer's write to byte <paramref name="a"/> of VSRAM (high byte first).</summary>
    internal void PokeVsram(int a, byte v)
    {
        int i = a / 2 % 40;
        Vsram[i] = (ushort)(a % 2 == 0 ? (Vsram[i] & 0x00FF) | v << 8 : (Vsram[i] & 0xFF00) | v);
    }
}
