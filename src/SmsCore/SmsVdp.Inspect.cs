using System.Globalization;
using NesCore.Inspect;

namespace SmsCore;

/// <summary>
/// What the debug viewers draw from VRAM and CRAM (<see cref="NesCore.Inspect"/>), by the rules of SmsVdp.Render.cs without the
/// per-line sprite limits, collisions or the left-column blank. The Master System and Game Gear chips show mode 4 (two 16-colour
/// palettes, 512 four-bit tiles, the 32-column background, 64 sprites); the SG-1000's TMS9918A shows its 16 colours, VRAM as
/// one-bit patterns, the name table as its mode draws it and 32 sprites. A Sega chip running a TMS mode draws its background and
/// sprites by the TMS rules with the Sega chip's counts. Reads only.
/// </summary>
public sealed partial class SmsVdp
{
    /// <summary>The TMS9918A's own layout (the SG-1000); the Sega chips use mode 4's.</summary>
    internal bool InspectTms => Kind == Chip.Tms9918;

    internal int InspectPaletteCount => InspectTms ? 1 : 2;
    internal int InspectSheetCount => InspectTms ? 8 : 1;
    internal int InspectSpriteCount => InspectTms ? 32 : 64;

    internal uint InspectColor(int palette, int index) => InspectTms ? TmsColour(index) : Colour(palette * 16 + index);

    internal int InspectRaw(int palette, int index) =>
        InspectTms ? index : Kind == Chip.GameGear ? Cram[(palette * 16 + index) * 2] | Cram[(palette * 16 + index) * 2 + 1] << 8 : Cram[palette * 16 + index];

    internal void InspectSheet(int sheet, out TileSheetInfo info) =>
        info = InspectTms
            ? new TileSheetInfo { Name = string.Create(CultureInfo.InvariantCulture, $"VRAM ${sheet * 0x800:X4}-${sheet * 0x800 + 0x7FF:X4} (patterns, white on black)"), Columns = 16, Rows = 16, BitsPerPixel = 1, BaseAddress = sheet * 0x800, BytesPerTile = 8 }
            : new TileSheetInfo { Name = "VRAM $0000-$3FFF (tiles $000-$1FF)", Columns = 16, Rows = 32, BitsPerPixel = 4, BaseAddress = 0, BytesPerTile = 32 };

    internal void InspectTiles(int sheet, int palette, Span<uint> dest)
    {
        if (InspectTms)
        {
            uint on = TmsColour(15), off = TmsColour(1);
            for (int t = 0; t < 256; t++)
                for (int r = 0; r < 8; r++)
                {
                    byte p = Vram[sheet * 0x800 + t * 8 + r];
                    for (int c = 0; c < 8; c++) dest[((t >> 4) * 8 + r) * 128 + (t & 15) * 8 + c] = (p & (0x80 >> c)) != 0 ? on : off;
                }
            return;
        }
        for (int t = 0; t < 512; t++)
            for (int r = 0; r < 8; r++)
            {
                int pat = t * 32 + r * 4;
                byte p0 = Vram[pat], p1 = Vram[pat + 1], p2 = Vram[pat + 2], p3 = Vram[pat + 3];
                for (int c = 0; c < 8; c++)
                {
                    int bit = 7 - c;
                    int n = (p0 >> bit & 1) | (p1 >> bit & 1) << 1 | (p2 >> bit & 1) << 2 | (p3 >> bit & 1) << 3;
                    dest[((t >> 4) * 8 + r) * 128 + (t & 15) * 8 + c] = Colour(palette * 16 + n);
                }
            }
    }

    // ---------------------------------------------------------------- the background

    string InspectModeName => Mode4 ? "mode 4" : M1 && !M2 && !M3 ? "text" : M3 && !M2 && !M1 ? "multicolour" : M2 ? "graphics II" : "graphics I";

    internal void InspectLayer(out LayerInfo info)
    {
        bool gg = Kind == Chip.GameGear;
        info = new LayerInfo { Name = "Background", MapWidth = 256, Enabled = DisplayOn, ViewWidth = gg ? 160 : 256, ViewHeight = gg ? 144 : ActiveLines };
        if (Mode4)
        {
            bool tall = ActiveLines > 192;
            int rows = tall ? 256 : 224;
            int nameBase = tall ? ((Regs[2] & 0x0C) << 10) | 0x0700 : (Regs[2] & 0x0E) << 10;
            info.MapHeight = rows;
            info.ScrollX = (-Regs[8] + (gg ? 48 : 0)) & 0xFF;
            info.ScrollY = (_vScrollLatch + (gg ? (ActiveLines - 144) / 2 : 0)) % rows;
            info.Note = string.Create(CultureInfo.InvariantCulture,
                $"mode 4  name table ${nameBase:X4}  scroll {Regs[8]},{_vScrollLatch}{((Regs[0] & 0x40) != 0 ? "  top 2 rows fixed" : "")}{((Regs[0] & 0x80) != 0 ? "  right 8 columns fixed" : "")}{((Regs[0] & 0x20) != 0 ? "  left column blank" : "")}");
            return;
        }
        info.MapHeight = 192;
        info.Note = $"{InspectModeName}  name table ${(Regs[2] & 0x0F) << 10:X4}  patterns ${(Regs[4] & 0x07) << 11:X4}  colours ${Regs[3] << 6:X4}";
    }

    internal void InspectRenderLayer(Span<uint> dest)
    {
        if (Mode4)
        {
            bool tall = ActiveLines > 192;
            int rows = tall ? 32 : 28;
            int nameBase = tall ? ((Regs[2] & 0x0C) << 10) | 0x0700 : (Regs[2] & 0x0E) << 10;
            int nameMask = Kind == Chip.Sms1 && (Regs[2] & 1) == 0 ? ~0x400 : ~0;
            for (int ty = 0; ty < rows; ty++)
                for (int tx = 0; tx < 32; tx++)
                {
                    int at = (nameBase | ty << 6 | tx << 1) & nameMask & 0x3FFF;
                    int entry = Vram[at] | Vram[at + 1] << 8;
                    int palette = (entry & 0x800) != 0 ? 16 : 0;
                    bool flip = (entry & 0x200) != 0;
                    for (int r = 0; r < 8; r++)
                    {
                        int row = (entry & 0x400) != 0 ? 7 - r : r;
                        int pat = ((entry & 0x1FF) * 32 + row * 4) & 0x3FFF;
                        byte p0 = Vram[pat], p1 = Vram[pat + 1], p2 = Vram[pat + 2], p3 = Vram[pat + 3];
                        for (int c = 0; c < 8; c++)
                        {
                            int bit = flip ? c : 7 - c;
                            int n = (p0 >> bit & 1) | (p1 >> bit & 1) << 1 | (p2 >> bit & 1) << 2 | (p3 >> bit & 1) << 3;
                            dest[(ty * 8 + r) * 256 + tx * 8 + c] = Colour(palette + n);
                        }
                    }
                }
            return;
        }
        uint backdrop = TmsColour(Regs[7] & 0x0F);
        int fg = Regs[7] >> 4;
        int nb = (Regs[2] & 0x0F) << 10, pb = (Regs[4] & 0x07) << 11;
        for (int line = 0; line < 192; line++)
        {
            var dst = dest.Slice(line * 256, 256);
            if (M1 && !M2 && !M3)
            {
                dst.Fill(backdrop);
                for (int col = 0; col < 40; col++)
                {
                    int name = Vram[(nb + (line >> 3) * 40 + col) & 0x3FFF];
                    byte pat = Vram[(pb + name * 8 + (line & 7)) & 0x3FFF];
                    for (int b = 0; b < 6; b++) dst[8 + col * 6 + b] = (pat & (0x80 >> b)) != 0 && fg != 0 ? TmsColour(fg) : backdrop;
                }
                continue;
            }
            for (int col = 0; col < 32; col++)
            {
                int name = Vram[(nb + (line >> 3) * 32 + col) & 0x3FFF];
                if (M3 && !M2 && !M1)
                {
                    byte mc = Vram[(pb + name * 8 + ((line >> 3) & 3) * 2 + ((line >> 2) & 1)) & 0x3FFF];
                    for (int b = 0; b < 8; b++) { int ci = b < 4 ? mc >> 4 : mc & 0x0F; dst[col * 8 + b] = ci == 0 ? backdrop : TmsColour(ci); }
                    continue;
                }
                byte pattern, colours;
                if (M2)
                {
                    int offset = (name + ((line >> 6) << 8)) * 8 + (line & 7);
                    pattern = Vram[(((Regs[4] & 0x04) << 11) | (offset & (((Regs[4] & 0x03) << 11) | 0x7FF))) & 0x3FFF];
                    colours = Vram[(((Regs[3] & 0x80) << 6) | (offset & (((Regs[3] & 0x7F) << 6) | 0x3F))) & 0x3FFF];
                }
                else
                {
                    pattern = Vram[(pb + name * 8 + (line & 7)) & 0x3FFF];
                    colours = Vram[((Regs[3] << 6) + (name >> 3)) & 0x3FFF];
                }
                int fore = colours >> 4, back = colours & 0x0F;
                uint f = fore == 0 ? backdrop : TmsColour(fore), bk = back == 0 ? backdrop : TmsColour(back);
                for (int b = 0; b < 8; b++) dst[col * 8 + b] = (pattern & (0x80 >> b)) != 0 ? f : bk;
            }
        }
    }

    internal string InspectDescribe(int x, int y)
    {
        if ((uint)x >= 256 || (uint)y >= 256) return "";
        if (Mode4)
        {
            bool tall = ActiveLines > 192;
            if (y >= (tall ? 256 : 224)) return "";
            int nameBase = tall ? ((Regs[2] & 0x0C) << 10) | 0x0700 : (Regs[2] & 0x0E) << 10;
            int at = (nameBase | (y >> 3) << 6 | (x >> 3) << 1) & 0x3FFF;
            int e = Vram[at] | Vram[at + 1] << 8;
            return string.Create(CultureInfo.InvariantCulture,
                $"name table ${at:X4}  cell ({x >> 3},{y >> 3})  entry ${e:X4}: tile ${e & 0x1FF:X3}{((e & 0x800) != 0 ? " sprite palette" : "")}{((e & 0x1000) != 0 ? " priority" : "")}{((e & 0x200) != 0 ? " H" : "")}{((e & 0x400) != 0 ? " V" : "")}");
        }
        if (y >= 192) return "";
        bool text = M1 && !M2 && !M3;
        int cols = text ? 40 : 32, cx = text ? (x - 8) / 6 : x >> 3;
        if (cx < 0 || cx >= cols) return "";
        int a = (((Regs[2] & 0x0F) << 10) + (y >> 3) * cols + cx) & 0x3FFF;
        return string.Create(CultureInfo.InvariantCulture, $"{InspectModeName}  name table ${a:X4}  cell ({cx},{y >> 3})  name ${Vram[a]:X2}");
    }

    // ---------------------------------------------------------------- sprites

    internal void InspectSprite(int i, out SpriteInfo info)
    {
        bool gg = Kind == Chip.GameGear;
        int ox = gg ? 48 : 0, oy = gg ? (ActiveLines - 144) / 2 : 0;
        bool big = (Regs[1] & 0x02) != 0, zoom = (Regs[1] & 0x01) != 0;
        if (Mode4)
        {
            int sat = (Regs[5] & 0x7E) << 7;
            int y = Vram[sat + i], x = Vram[sat + 0x80 + i * 2];
            int shift = (Regs[0] & 0x08) != 0 ? 8 : 0;
            bool ended = !(ActiveLines > 192) && TableEnd(sat) <= i;
            int h = (big ? 16 : 8) * (zoom ? 2 : 1);
            info = new SpriteInfo
            {
                RawX = x, RawY = y, X = x - shift - ox, Y = (y >= 0xF0 ? y - 256 : y) + 1 - oy,
                Width = zoom ? 16 : 8, Height = h,
                Tile = Vram[sat + 0x81 + i * 2] | ((Regs[6] & 0x04) != 0 ? 0x100 : 0),
                Palette = 1,
                Note = ended ? "after the table's end (Y = $D0)" : zoom ? "zoomed" : null,
            };
            return;
        }
        if (i >= 32) { info = new SpriteInfo { Width = 8, Height = 8, Palette = -1, Note = "the TMS modes have 32 sprites" }; return; }
        int tsat = (Regs[5] & 0x7F) << 7;
        int ty = Vram[tsat + i * 4], tx = Vram[tsat + i * 4 + 1], attr = Vram[tsat + i * 4 + 3];
        int size = (big ? 16 : 8) * (zoom ? 2 : 1);
        info = new SpriteInfo
        {
            RawX = tx, RawY = ty, X = tx - ((attr & 0x80) != 0 ? 32 : 0) - ox, Y = (ty > 0xE0 ? ty - 256 : ty) + 1 - oy,
            Width = size, Height = size, Tile = Vram[tsat + i * 4 + 2], Palette = InspectTms ? 0 : -1,
            Note = $"colour {attr & 15}{((attr & 0x80) != 0 ? ", early clock" : "")}{(TmsTableEnd(tsat) <= i ? ", after the table's end (Y = $D0)" : "")}",
        };
    }

    /// <summary>True when the VDP looks at sprite <paramref name="i"/>: before the table's end (Y = $D0, in the 192-line modes and the
    /// TMS modes) and within the TMS modes' 32 (strict mode's sprite limit).</summary>
    internal bool InspectListed(int i) => Mode4
        ? ActiveLines > 192 || i < TableEnd((Regs[5] & 0x7E) << 7)
        : i < 32 && i < TmsTableEnd((Regs[5] & 0x7F) << 7);

    /// <summary>Sprites the VDP draws on a line: 8 in mode 4, 4 in the TMS9918A's modes.</summary>
    internal int InspectSpritesPerLine => Mode4 ? 8 : 4;

    int TableEnd(int sat)
    {
        for (int i = 0; i < 64; i++) if (Vram[sat + i] == 0xD0) return i;
        return 64;
    }

    int TmsTableEnd(int sat)
    {
        for (int i = 0; i < 32; i++) if (Vram[sat + i * 4] == 0xD0) return i;
        return 32;
    }

    internal void InspectRenderSprite(int i, Span<uint> dest)
    {
        InspectSprite(i, out var s);
        int rows = Math.Min(s.Height, dest.Length / s.Width);
        bool big = (Regs[1] & 0x02) != 0, zoom = (Regs[1] & 0x01) != 0;
        if (Mode4)
        {
            int tile = s.Tile;
            if (big) tile &= ~1;
            for (int r = 0; r < rows; r++)
            {
                int dy = zoom ? r >> 1 : r;
                int pat = (tile * 32 + dy * 4) & 0x3FFF;
                byte p0 = Vram[pat], p1 = Vram[pat + 1], p2 = Vram[pat + 2], p3 = Vram[pat + 3];
                for (int px = 0; px < s.Width; px++)
                {
                    int bit = 7 - (zoom ? px >> 1 : px);
                    int c = (p0 >> bit & 1) | (p1 >> bit & 1) << 1 | (p2 >> bit & 1) << 2 | (p3 >> bit & 1) << 3;
                    dest[r * s.Width + px] = c == 0 ? 0 : Colour(16 + c);
                }
            }
            return;
        }
        if (i >= 32) { dest[..Math.Min(dest.Length, 64)].Clear(); return; }
        int tsat = (Regs[5] & 0x7F) << 7, pb = (Regs[6] & 0x07) << 11;
        int colour = Vram[tsat + i * 4 + 3] & 15;
        int name = big ? s.Tile & 0xFC : s.Tile;
        for (int r = 0; r < rows; r++)
        {
            int dy = zoom ? r >> 1 : r;
            for (int px = 0; px < s.Width; px++)
            {
                int col = zoom ? px >> 1 : px;
                int addr = pb + name * 8 + (col >= 8 ? 16 : 0) + dy;
                bool on = ((Vram[addr & 0x3FFF] << (col & 7)) & 0x80) != 0;
                dest[r * s.Width + px] = on && colour != 0 ? TmsColour(colour) : 0;
            }
        }
    }
}
