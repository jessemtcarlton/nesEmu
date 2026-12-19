namespace GbCore;

/// <summary>
/// The CGB palettes a DMG-only cartridge runs with in compatibility mode (Pan Docs "Compatibility palettes": BGP indexes BG
/// palette 0, OBP0/OBP1 index OBJ palettes 0 and 1). The boot ROM picks them from a table keyed by the title checksum; that
/// table is not included, so every game gets the same neutral four greys (what a DMG shows with the default palette).
/// </summary>
static class GbCompatPalettes
{
    /// <summary>White, light grey, dark grey, black in RGB555.</summary>
    static readonly ushort[] Greys = [0x7FFF, 0x56B5, 0x294A, 0x0000];

    internal static void Apply(GbPpu ppu)
    {
        Write(ppu.BgPalette, 0);
        Write(ppu.ObjPalette, 0);
        Write(ppu.ObjPalette, 1);
    }

    static void Write(byte[] ram, int pal)
    {
        for (int i = 0; i < 4; i++)
        {
            ram[pal * 8 + i * 2] = (byte)Greys[i];
            ram[pal * 8 + i * 2 + 1] = (byte)(Greys[i] >> 8);
        }
    }
}
