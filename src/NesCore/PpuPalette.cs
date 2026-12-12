namespace NesCore;

public sealed partial class Ppu
{
    // Widely used 2C02 NTSC palette (RGB triplets).
    static readonly int[] PaletteRgb =
    {
        0x666666, 0x002A88, 0x1412A7, 0x3B00A4, 0x5C007E, 0x6E0040, 0x6C0600, 0x561D00,
        0x333500, 0x0B4800, 0x005200, 0x004F08, 0x00404D, 0x000000, 0x000000, 0x000000,
        0xADADAD, 0x155FD9, 0x4240FF, 0x7527FE, 0xA01ACC, 0xB71E7B, 0xB53120, 0x994E00,
        0x6B6D00, 0x388700, 0x0D9300, 0x008F32, 0x007C8D, 0x000000, 0x000000, 0x000000,
        0xFFFEFF, 0x64B0FF, 0x9290FF, 0xC676FF, 0xF36AFF, 0xFE6ECC, 0xFE8170, 0xEA9E22,
        0xBCBE00, 0x88D800, 0x5CE430, 0x45E082, 0x48CDDE, 0x4F4F4F, 0x000000, 0x000000,
        0xFFFEFF, 0xC0DFFF, 0xD3D2FF, 0xE8C8FF, 0xFBC2FF, 0xFEC4EA, 0xFECCC5, 0xF7D8A5,
        0xE4E594, 0xCFEF96, 0xBDF4AB, 0xB3F3CC, 0xB5EBF2, 0xB8B8B8, 0x000000, 0x000000,
    };

    /// <summary>64 colors x 8 emphasis combinations, indexed (emphasis &lt;&lt; 6) | colorIndex.</summary>
    static readonly uint[] ColorTable = new uint[512];

    static readonly byte[] ReverseBits = new byte[256];

    static Ppu()
    {
        for (int i = 0; i < 64; i++) SystemPalette[i] = 0xFF000000u | (uint)PaletteRgb[i];
        for (int e = 0; e < 8; e++)
            for (int i = 0; i < 64; i++)
            {
                int rgb = PaletteRgb[i];
                double r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF;
                // bit0 = red emphasis, bit1 = green, bit2 = blue: emphasized channels kept, the others attenuated
                if ((e & 1) != 0) { g *= 0.816; b *= 0.816; }
                if ((e & 2) != 0) { r *= 0.816; b *= 0.816; }
                if ((e & 4) != 0) { r *= 0.816; g *= 0.816; }
                ColorTable[(e << 6) | i] = 0xFF000000u | ((uint)(r + 0.5) << 16) | ((uint)(g + 0.5) << 8) | (uint)(b + 0.5);
            }
        for (int i = 0; i < 256; i++)
        {
            int r = 0;
            for (int b = 0; b < 8; b++) if ((i & (1 << b)) != 0) r |= 0x80 >> b;
            ReverseBits[i] = (byte)r;
        }
    }
}
