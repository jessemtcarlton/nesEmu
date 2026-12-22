namespace AtariCore;

/// <summary>
/// The colour palettes of the TIA and of the 7800 / 8-bit computers' GTIA and MARIA (the same 16 hues x 8 or 16 luminances), made
/// here from the hue angles and luminance steps the hardware documents give (the NTSC colour carrier's phase steps by about
/// 25.7 degrees a hue, hue 1 a gold, hue 0 grey); not copied from any emulator's table. PAL consoles have greys at hues 0, 1, 14
/// and 15 and the colours between; the SECAM 2600 has eight fixed colours chosen by luminance alone.
/// </summary>
public static class AtariPalettes
{
    /// <summary>NTSC: 256 entries indexed by the colour byte (hue in the high nibble, luminance in the low).</summary>
    public static readonly uint[] Ntsc = Make(pal: false, levels16: false);
    public static readonly uint[] Pal = Make(pal: true, levels16: false);
    /// <summary>The GTIA / MARIA tables: 16 luminances (the TIA's 8 use bits 1-3 only).</summary>
    public static readonly uint[] Ntsc16 = Make(pal: false, levels16: true);
    public static readonly uint[] Pal16 = Make(pal: true, levels16: true);
    public static readonly uint[] Secam = MakeSecam();
    /// <summary>The PAL GTIA: 16 luminances, hue 0 grey and fifteen colours.</summary>
    public static readonly uint[] GtiaPal = Make(pal: true, levels16: true, gtia: true);

    static uint[] Make(bool pal, bool levels16, bool gtia = false)
    {
        var p = new uint[256];
        for (int c = 0; c < 256; c++)
        {
            int hue = c >> 4, lum = c & 0x0F;
            double y = levels16 ? lum / 15.0 : (lum & 0x0E) / 14.0;
            double angle;
            bool grey;
            if (gtia)
            {
                grey = hue == 0;
                angle = -60 + (hue - 1) * 24.0;
            }
            else if (pal)
            {
                grey = hue is 0 or 1 or 14 or 15;
                angle = -44 + (hue - 2) * 30.0;
            }
            else
            {
                grey = hue == 0;
                angle = -50 + (hue - 1) * 25.7;
            }
            double s = grey ? 0 : 0.21;
            double rad = angle * Math.PI / 180;
            double i = s * Math.Cos(rad), q = s * Math.Sin(rad);
            double r = y + 0.956 * i + 0.621 * q;
            double g = y - 0.272 * i - 0.647 * q;
            double b = y - 1.106 * i + 1.703 * q;
            p[c] = 0xFF000000u | (uint)To8(r) << 16 | (uint)To8(g) << 8 | (uint)To8(b);
        }
        return p;
    }

    static int To8(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);

    static uint[] MakeSecam()
    {
        uint[] eight = [0xFF000000, 0xFF2121FF, 0xFFF03C79, 0xFFFF50FF, 0xFF7FFF00, 0xFF7FFFFF, 0xFFFFFF3F, 0xFFFFFFFF];
        var p = new uint[256];
        for (int c = 0; c < 256; c++) p[c] = eight[c >> 1 & 7];
        return p;
    }
}
