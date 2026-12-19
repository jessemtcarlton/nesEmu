namespace GbCore;

/// <summary>
/// The CGB palettes a DMG-only cartridge runs with in compatibility mode (Pan Docs "Compatibility palettes": BGP indexes BG
/// palette 0, OBP0/OBP1 index OBJ palettes 0 and 1). The boot ROM picks them from a table keyed by the title checksum of
/// Nintendo-licensed games; every other game gets palette ID 0. That table is not included, so every game gets palette ID 0,
/// whose colours are those of dmg-acid2's CGB reference picture (test data): BG white, green, blue, black; objects white,
/// pink, brown, black.
/// </summary>
static class GbCompatPalettes
{
    /// <summary>RGB555.</summary>
    static readonly ushort[] Bg = [0x7FFF, 0x1BEF, 0x6180, 0x0000];
    static readonly ushort[] Obj = [0x7FFF, 0x421F, 0x1CF2, 0x0000];

    internal static void Apply(GbPpu ppu)
    {
        Write(ppu.BgPalette, 0, Bg);
        Write(ppu.ObjPalette, 0, Obj);
        Write(ppu.ObjPalette, 1, Obj);
    }

    static void Write(byte[] ram, int pal, ushort[] colors)
    {
        for (int i = 0; i < 4; i++)
        {
            ram[pal * 8 + i * 2] = (byte)colors[i];
            ram[pal * 8 + i * 2 + 1] = (byte)(colors[i] >> 8);
        }
    }
}
