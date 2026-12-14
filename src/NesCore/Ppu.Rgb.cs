namespace NesCore;

public sealed partial class Ppu
{
    // Active 512-entry colour lookup: the shared (user-selectable) table, or a private RGB-PPU table.
    [NonState] uint[] _colors = ColorTable;
    [NonState] bool _swap2005;

    /// <summary>True when this PPU is an RGB PPU (2C03/2C04/2C05: PlayChoice-10, Vs. System).</summary>
    [NonState] public bool IsRgb;

    /// <summary>
    /// Switches between the regular composite PPU (null, uses the user-selected palette) and an RGB PPU with a fixed
    /// hardware palette table (emphasis forces channels to full instead of dimming).
    /// <paramref name="swapCtrlMask"/> emulates the 2C05, whose $2000 and $2001 registers are exchanged.
    /// </summary>
    public void SetRgbPpu(uint[]? table512, bool swapCtrlMask = false)
    {
        IsRgb = table512 != null;
        _colors = table512 ?? ColorTable;
        _swap2005 = table512 != null && swapCtrlMask;
    }

    /// <summary>The ARGB colour a palette-RAM value is drawn with under the given 3-bit emphasis (current palette).</summary>
    public uint Colorize(int paletteValue, int emphasis3 = 0) => _colors[((emphasis3 & 7) << 6) | (paletteValue & 0x3F)];
}
