namespace NesCore.Display;

/// <summary>
/// "Colour correction" (<see cref="Systems.Enhancements.ColourCorrection"/>): the 15-bit colours of the Game Boy Color and Game
/// Boy Advance as their LCDs show them, instead of each 5-bit channel widened to 8 bits. Games were drawn for those screens, so
/// raw colours look too saturated and too bright on a PC monitor. Each table maps a 15-bit value (red in bits 0-4, green 5-9, blue
/// 10-14, as both consoles store them) to 0xFFRRGGBB; built once, on first use.
/// </summary>
public static class LcdColours
{
    static uint[]? _gbc, _gba, _widened;

    /// <summary>No correction: each channel widened from 5 bits to 8 by repeating its top bits (<see cref="Raw"/>), as a table.</summary>
    public static uint[] Widened => _widened ??= Build(static (r, g, b) => (r << 3 | r >> 2, g << 3 | g >> 2, b << 3 | b >> 2));

    /// <summary>
    /// The Game Boy Color: the channel mixing published in the Pan Docs ("LCD Color Palettes", RGB translation by CGBs):
    /// R = 26r + 4g + 2b, G = 24g + 8b, B = 6r + 4g + 22b over 5-bit channels, at most 960, scaled to 8 bits. Its whites stay
    /// slightly below full white, as on the screen. The exact match to a given console's LCD is unverified.
    /// </summary>
    public static uint[] Gbc => _gbc ??= Build(static (r, g, b) =>
    {
        int rr = Math.Min(960, r * 26 + g * 4 + b * 2), gg = Math.Min(960, g * 24 + b * 8), bb = Math.Min(960, r * 6 + g * 4 + b * 22);
        return (rr >> 2, gg >> 2, bb >> 2);
    });

    /// <summary>
    /// The Game Boy Advance (the original, unlit screen): its reflective LCD shows mid tones darker than a monitor does, which
    /// BeamRacer models as a display gamma of 3.0 against the monitor's 2.2, and its channels bleed into each other a little
    /// (a tenth of each into the others). BeamRacer's own model from the published gamma behaviour of such screens; the numbers
    /// are approximate (unverified against a console).
    /// </summary>
    public static uint[] Gba => _gba ??= Build(static (r, g, b) =>
    {
        double lr = Math.Pow(r / 31.0, 3.0), lg = Math.Pow(g / 31.0, 3.0), lb = Math.Pow(b / 31.0, 3.0);
        double mr = 0.84 * lr + 0.10 * lg + 0.06 * lb, mg = 0.08 * lr + 0.84 * lg + 0.08 * lb, mb = 0.06 * lr + 0.10 * lg + 0.84 * lb;
        return (Encode(mr), Encode(mg), Encode(mb));
    });

    /// <summary>The plain widening (5 bits to 8 by repeating the top bits), as the cores draw without correction.</summary>
    public static uint Raw(int c)
    {
        int r = c & 31, g = c >> 5 & 31, b = c >> 10 & 31;
        return 0xFF000000u | (uint)((r << 3 | r >> 2) << 16 | (g << 3 | g >> 2) << 8 | (b << 3 | b >> 2));
    }

    static int Encode(double linear) => (int)Math.Round(255 * Math.Pow(Math.Clamp(linear, 0, 1), 1 / 2.2));

    static uint[] Build(Func<int, int, int, (int R, int G, int B)> f)
    {
        var t = new uint[0x8000];
        for (int c = 0; c < t.Length; c++)
        {
            var (r, g, b) = f(c & 31, c >> 5 & 31, c >> 10 & 31);
            t[c] = 0xFF000000u | (uint)(Math.Clamp(r, 0, 255) << 16 | Math.Clamp(g, 0, 255) << 8 | Math.Clamp(b, 0, 255));
        }
        return t;
    }
}
