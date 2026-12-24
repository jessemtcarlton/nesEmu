using NesCore.Inspect;

namespace GbCore;

/// <summary>
/// What the debug viewers draw from video memory and the palette registers and RAM (<see cref="ITileInspector"/>,
/// <see cref="ISpriteInspector"/>, <see cref="ILayerInspector"/>, <see cref="IPaletteInspector"/>). Reads only: the colour rules of
/// <see cref="Mix"/>, without the FIFO, the timing or the register-write glitches, so a viewer never changes the picture or the state.
/// </summary>
public sealed partial class GbPpu
{
    /// <summary>Palettes the viewers number: in colour mode 0-7 background and 8-15 object palettes; otherwise 0 BGP, 1 OBP0, 2 OBP1.</summary>
    internal static int InspectPaletteCount(bool colourMode) => colourMode ? 16 : 3;

    /// <summary>Colour <paramref name="index"/> of viewer palette <paramref name="palette"/> as 0xAARRGGBB (see
    /// <see cref="InspectPaletteCount"/>). On DMG hardware the palette register's shade picks a grey from <see cref="DmgShades"/>; on
    /// a Color running a DMG game the shade picks a colour of the compatibility palettes in colour RAM, as <see cref="Mix"/> does.</summary>
    internal uint InspectColor(bool colourMode, bool colourHardware, int palette, int index)
    {
        if (colourMode) return palette < 8 ? Color(BgPalette, palette, index) : Color(ObjPalette, palette - 8, index);
        int shade = InspectRegister(palette) >> (index * 2) & 3;
        if (!colourHardware) return DmgShades[shade];
        return palette == 0 ? Color(BgPalette, 0, shade) : Color(ObjPalette, palette - 1, shade);
    }

    /// <summary>The palette register a DMG-style viewer palette stands for (0 BGP, 1 OBP0, 2 OBP1).</summary>
    int InspectRegister(int palette) => palette == 0 ? Bgp : palette == 1 ? Obp0 : Obp1;

    /// <summary>The raw value the console stores: the RGB555 word of colour RAM, or the palette register byte on DMG.</summary>
    internal int InspectRaw(bool colourMode, int palette, int index)
    {
        if (!colourMode) return InspectRegister(palette);
        byte[] ram = palette < 8 ? BgPalette : ObjPalette;
        int o = (palette & 7) * 8 + index * 2;
        return ram[o] | ram[o + 1] << 8;
    }

    /// <summary>Renders tile sheet <paramref name="bank"/> (VRAM bank 0 or 1): 16 x 24 tiles, 128 x 192 pixels.</summary>
    internal void InspectTiles(int bank, bool colourMode, bool colourHardware, int palette, Span<uint> dest)
    {
        for (int t = 0; t < 384; t++)
        {
            int tx = (t & 15) * 8, ty = (t >> 4) * 8;
            int at = bank * 0x2000 + t * 16;
            for (int r = 0; r < 8; r++)
            {
                int lo = Vram[at + r * 2], hi = Vram[at + r * 2 + 1];
                int o = (ty + r) * 128 + tx;
                for (int c = 0; c < 8; c++)
                {
                    int bit = 7 - c;
                    dest[o + c] = InspectColor(colourMode, colourHardware, palette, (hi >> bit & 1) << 1 | (lo >> bit & 1));
                }
            }
        }
    }

    /// <summary>Sprite-table entry <paramref name="i"/> as the console draws it: 8 pixels wide, 8 or 16 high.</summary>
    internal void InspectSprite(int i, bool colourMode, out SpriteInfo info)
    {
        int o = i * 4, attr = Oam[o + 3];
        info = new SpriteInfo
        {
            X = Oam[o + 1] - 8,
            Y = Oam[o] - 16,
            RawX = Oam[o + 1],
            RawY = Oam[o],
            Width = 8,
            Height = (Lcdc & 4) != 0 ? 16 : 8,
            Tile = Oam[o + 2],
            Palette = colourMode ? 8 + (attr & 7) : 1 + (attr >> 4 & 1),
            Bank = colourMode ? attr >> 3 & 1 : 0,
            BehindBackground = (attr & 0x80) != 0,
            FlipX = (attr & 0x20) != 0,
            FlipY = (attr & 0x40) != 0,
        };
    }

    /// <summary>Renders sprite <paramref name="i"/> (8 x 8 or 8 x 16 pixels; colour 0 is transparent: 0).</summary>
    internal void InspectRenderSprite(int i, bool colourMode, bool colourHardware, Span<uint> dest)
    {
        InspectSprite(i, colourMode, out var s);
        int tile = s.Tile;
        if (s.Height == 16) tile &= 0xFE; // a tall sprite's two tiles: the even one is the top
        int bankBase = s.Bank * 0x2000;
        int rows = Math.Min(s.Height, dest.Length / 8); // a span smaller than the sprite gets the rows that fit
        for (int r = 0; r < rows; r++)
        {
            int src = s.FlipY ? s.Height - 1 - r : r;
            int at = bankBase + (tile + (src >> 3)) * 16 + (src & 7) * 2;
            int lo = Vram[at], hi = Vram[at + 1];
            for (int c = 0; c < 8; c++)
            {
                int bit = s.FlipX ? c : 7 - c;
                int color = (hi >> bit & 1) << 1 | (lo >> bit & 1);
                dest[r * 8 + c] = color == 0 ? 0 : InspectColor(colourMode, colourHardware, s.Palette, color);
            }
        }
    }

    /// <summary>Renders the whole 32 x 32-tile background map at <paramref name="mapBase"/> (0x1800 or 0x1C00 in VRAM): 256 x 256 pixels,
    /// each tile with its attributes (bank, palette, flips) in colour mode; the tile data area comes from LCDC bit 4.</summary>
    internal void InspectMap(int mapBase, bool colourMode, bool colourHardware, Span<uint> dest)
    {
        bool unsignedTiles = (Lcdc & 0x10) != 0;
        for (int ty = 0; ty < 32; ty++)
            for (int tx = 0; tx < 32; tx++)
            {
                int at = mapBase + ty * 32 + tx;
                int tile = Vram[at];
                int attr = colourMode ? Vram[0x2000 + at] : 0;
                int pal = colourMode ? attr & 7 : 0;
                int bank = (attr & 0x08) != 0 ? 0x2000 : 0;
                int tileBase = unsignedTiles ? tile * 16 : 0x1000 + (sbyte)tile * 16;
                for (int r = 0; r < 8; r++)
                {
                    int row = (attr & 0x40) != 0 ? 7 - r : r;
                    int lo = Vram[bank + tileBase + row * 2], hi = Vram[bank + tileBase + row * 2 + 1];
                    int o = (ty * 8 + r) * 256 + tx * 8;
                    for (int c = 0; c < 8; c++)
                    {
                        int bit = (attr & 0x20) != 0 ? c : 7 - c;
                        int color = (hi >> bit & 1) << 1 | (lo >> bit & 1);
                        dest[o + c] = InspectColor(colourMode, colourHardware, pal, color);
                    }
                }
            }
    }
}
