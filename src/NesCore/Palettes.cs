namespace NesCore;

/// <summary>Parameters of the generated NTSC composite palette.</summary>
public struct NtscParams
{
    /// <summary>Hue rotation in degrees.</summary>
    public double Hue;
    public double Saturation, Brightness, Contrast, Gamma;
    public static NtscParams Default => new() { Hue = 0, Saturation = 1, Brightness = 0, Contrast = 1, Gamma = 1 };
}

/// <summary>
/// Built-in palettes and .pal loading. Every palette is a 512-entry ARGB table indexed (emphasis &lt;&lt; 6) | colorIndex
/// (emphasis bit0 = red, bit1 = green, bit2 = blue, as in PPUMASK bits 5-7). <see cref="Select"/> copies a table into the
/// PPU's shared lookup table, so the per-pixel cost is a single array read.
/// </summary>
public static class Palettes
{
    public const int Default = 0, Ntsc = 1, Rgb2C03 = 2, Rgb2C04_1 = 3, Rgb2C04_2 = 4, Rgb2C04_3 = 5, Rgb2C04_4 = 6, Grey = 7, Green = 8, Custom = 9;

    public static readonly string[] Names =
    {
        "Default (2C02)", "NTSC composite (generated)", "RGB 2C03/2C05", "RGB 2C04-0001", "RGB 2C04-0002",
        "RGB 2C04-0003", "RGB 2C04-0004", "Greyscale", "Classic green", "Custom (.pal file)",
    };

    /// <summary>Id of the active palette and its generator parameters.</summary>
    public static int ActiveId { get; private set; } = Default;
    public static NtscParams NtscSettings = NtscParams.Default;
    static uint[]? _custom;
    public static bool HasCustom => _custom != null;
    /// <summary>The live 512-entry table the PPUs read from (copy; do not modify).</summary>
    public static uint[] ActiveTable => Ppu.ColorTable;

    /// <summary>Activates a built-in palette (or the loaded custom one) for all PPUs.</summary>
    public static void Select(int id)
    {
        if (id < 0 || id > Custom || (id == Custom && _custom == null)) id = Default;
        ActiveId = id;
        Apply(Build(id, NtscSettings));
    }

    /// <summary>Re-generates the active palette after <see cref="NtscSettings"/> changed.</summary>
    public static void Refresh() => Select(ActiveId);

    static void Apply(uint[] t512)
    {
        Array.Copy(t512, Ppu.ColorTable, 512);
        for (int i = 0; i < 64; i++) Ppu.SystemPalette[i] = t512[i];
    }

    /// <summary>The 64 colours of a palette without emphasis (ARGB), as the Settings window's preview shows them: the NTSC
    /// palette with <paramref name="ntsc"/>'s knobs, without selecting it.</summary>
    public static uint[] Swatch(int id, NtscParams ntsc) => Build(id, ntsc)[..64];

    public static uint[] Build(int id, NtscParams ntsc) => id switch
    {
        Default => FromRgb64(Ppu.PaletteRgb),
        Ntsc => BuildNtsc(ntsc),
        Rgb2C03 => BuildRgb(Rgb2C03Data),
        Rgb2C04_1 => BuildRgb(Rgb2C04Data[0]),
        Rgb2C04_2 => BuildRgb(Rgb2C04Data[1]),
        Rgb2C04_3 => BuildRgb(Rgb2C04Data[2]),
        Rgb2C04_4 => BuildRgb(Rgb2C04Data[3]),
        Grey => FromRgb64(Tint(0, 0, 0, 1, 1, 1)),
        Green => FromRgb64(Tint(0.10, 0, 0.12, 0.25, 1.0, 0.30)),
        Custom => _custom ?? FromRgb64(Ppu.PaletteRgb),
        _ => FromRgb64(Ppu.PaletteRgb),
    };

    /// <summary>
    /// Loads a .pal file: 192 bytes (64 RGB triplets; emphasis is approximated) or 1536 bytes (512 triplets, emphasis exact).
    /// Throws <see cref="InvalidDataException"/> for other sizes. Does not activate it; call <c>Select(Palettes.Custom)</c>.
    /// </summary>
    public static void LoadPal(byte[] data) => _custom = ParsePal(data);

    public static uint[] ParsePal(byte[] data)
    {
        if (data.Length == 1536)
        {
            var t = new uint[512];
            for (int i = 0; i < 512; i++) t[i] = 0xFF000000u | (uint)(data[i * 3] << 16) | (uint)(data[i * 3 + 1] << 8) | data[i * 3 + 2];
            return t;
        }
        if (data.Length != 192) throw new InvalidDataException($"Unsupported .pal size {data.Length} (expected 192 or 1536 bytes)");
        var rgb = new int[64];
        for (int i = 0; i < 64; i++) rgb[i] = (data[i * 3] << 16) | (data[i * 3 + 1] << 8) | data[i * 3 + 2];
        return FromRgb64(rgb);
    }

    /// <summary>Palette table (512 entries) as 1536 bytes of RGB.</summary>
    public static byte[] ToPal(uint[] t512)
    {
        var b = new byte[1536];
        for (int i = 0; i < 512; i++) { b[i * 3] = (byte)(t512[i] >> 16); b[i * 3 + 1] = (byte)(t512[i] >> 8); b[i * 3 + 2] = (byte)t512[i]; }
        return b;
    }

    /// <summary>512-entry table from 64 colours with the classic approximate emphasis (non-emphasised channels x0.816).</summary>
    public static uint[] FromRgb64(int[] rgb64)
    {
        var t = new uint[512];
        for (int e = 0; e < 8; e++)
            for (int i = 0; i < 64; i++)
            {
                int rgb = rgb64[i];
                double r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF;
                if ((e & 1) != 0) { g *= 0.816; b *= 0.816; }
                if ((e & 2) != 0) { r *= 0.816; b *= 0.816; }
                if ((e & 4) != 0) { r *= 0.816; g *= 0.816; }
                t[(e << 6) | i] = 0xFF000000u | ((uint)(r + 0.5) << 16) | ((uint)(g + 0.5) << 8) | (uint)(b + 0.5);
            }
        return t;
    }

    // Monochrome-style palettes derived from the luma of the default palette.
    static int[] Tint(double r0, double g0, double b0, double r1, double g1, double b1)
    {
        var o = new int[64];
        for (int i = 0; i < 64; i++)
        {
            int c = Ppu.PaletteRgb[i];
            double y = (0.299 * ((c >> 16) & 255) + 0.587 * ((c >> 8) & 255) + 0.114 * (c & 255)) / 255.0;
            if ((i & 0x0F) >= 0x0E) y = 0;
            int R = (int)Math.Round(255 * (r0 + (r1 - r0) * y)), G = (int)Math.Round(255 * (g0 + (g1 - g0) * y)), B = (int)Math.Round(255 * (b0 + (b1 - b0) * y));
            o[i] = (R << 16) | (G << 8) | B;
        }
        return o;
    }

    // ---------------- RGB PPUs (2C03 / 2C04 / 2C05): 3-bit-per-channel DAC values, octal RGB digits ----------------

    /// <summary>RGB PPU palette: emphasis forces the channel to full level instead of dimming the others.</summary>
    public static uint[] BuildRgb(ushort[] oct64)
    {
        var t = new uint[512];
        for (int e = 0; e < 8; e++)
            for (int i = 0; i < 64; i++)
            {
                int v = oct64[i];
                int r = (v >> 6) & 7, g = (v >> 3) & 7, b = v & 7;
                if ((e & 1) != 0) r = 7;
                if ((e & 2) != 0) g = 7;
                if ((e & 4) != 0) b = 7;
                t[(e << 6) | i] = 0xFF000000u | (uint)(Dac(r) << 16) | (uint)(Dac(g) << 8) | (uint)Dac(b);
            }
        return t;
    }

    static int Dac(int v) => (255 * v + 3) / 7;

    /// <summary>RGB table for a Vs. System / PlayChoice PPU type (NES 2.0 Vs. PPU byte: 2-5 = 2C04-0001..0004; others use the 2C03/2C05 table).</summary>
    public static uint[] BuildForRgbPpu(int vsPpuType) => vsPpuType switch
    {
        2 => BuildRgb(Rgb2C04Data[0]),
        3 => BuildRgb(Rgb2C04Data[1]),
        4 => BuildRgb(Rgb2C04Data[2]),
        5 => BuildRgb(Rgb2C04Data[3]),
        _ => BuildRgb(Rgb2C03Data),
    };

    static ushort[] Oct(string s)
    {
        var p = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var r = new ushort[p.Length];
        for (int i = 0; i < p.Length; i++) r[i] = Convert.ToUInt16(p[i], 8);
        return r;
    }

    // Documented hardware DAC tables (nesdev wiki "PPU palettes").
    static readonly ushort[] Rgb2C03Data = Oct(
        "333 014 006 326 403 503 510 420 320 120 031 040 022 000 000 000 " +
        "555 036 027 407 507 704 700 630 430 140 040 053 044 000 000 000 " +
        "777 357 447 637 707 737 740 750 660 360 070 276 077 000 000 000 " +
        "777 567 657 757 747 755 764 772 773 572 473 276 467 000 000 000");

    static readonly ushort[][] Rgb2C04Data =
    {
        Oct("755 637 700 447 044 120 222 704 777 333 750 503 403 660 320 777 " +
            "357 653 310 360 467 657 764 027 760 276 000 200 666 444 707 014 " +
            "003 567 757 070 077 022 053 507 000 420 747 510 407 006 740 000 " +
            "000 140 555 031 572 326 770 630 020 036 040 111 773 737 430 473"),
        Oct("000 750 430 572 473 737 044 567 700 407 773 747 777 637 467 040 " +
            "020 357 510 666 053 360 200 447 222 707 003 276 657 320 000 326 " +
            "403 764 740 757 036 310 555 006 507 760 333 120 027 000 660 777 " +
            "653 111 070 630 022 014 704 140 000 077 420 770 755 503 031 444"),
        Oct("507 737 473 555 040 777 567 120 014 000 764 320 704 666 653 467 " +
            "447 044 503 027 140 430 630 053 333 326 000 006 700 510 747 755 " +
            "637 020 003 770 111 750 740 777 360 403 357 707 036 444 000 310 " +
            "077 200 572 757 420 070 660 222 031 000 657 773 407 276 760 022"),
        Oct("430 326 044 660 000 755 014 630 555 310 070 003 764 770 040 572 " +
            "737 200 027 747 000 222 510 740 653 053 447 140 403 000 473 357 " +
            "503 031 420 006 407 507 333 704 022 666 036 020 111 773 444 707 " +
            "757 777 320 700 760 276 777 467 000 750 637 567 360 657 077 120"),
    };

    // ---------------- generated NTSC composite palette ----------------

    // Signal levels in volts (nesdev wiki "NTSC video"): low/high level per luma row; blank (black) level; white.
    static readonly double[] Lo = { 0.350, 0.518, 0.962, 1.550 }, Hi = { 1.090, 1.500, 1.960, 1.960 };
    const double Black = 0.312, White = 1.962, Atten = 0.746;

    /// <summary>Phase (radians) of the demodulator relative to hue 0; calibrated so hues 1..12 run blue, violet, red, olive, green, cyan.</summary>
    public static double HueOffset = 2 * Math.PI / 3;
    /// <summary>Chroma gain applied after demodulation.</summary>
    public static double ChromaGain = 1.0;

    /// <summary>
    /// Decodes the NES composite signal: for each colour the 12-sample colour-subcarrier cycle is built (a square wave
    /// between the low and high levels, with emphasis bits attenuating the signal during their phase window), then
    /// Y/I/Q are demodulated from it and converted to RGB. All 512 emphasis/colour combinations are generated.
    /// </summary>
    public static uint[] BuildNtsc(NtscParams prm)
    {
        var t = new uint[512];
        double hueRad = prm.Hue * Math.PI / 180.0;
        var s = new double[12];
        for (int e = 0; e < 8; e++)
            for (int i = 0; i < 64; i++)
            {
                int hue = i & 15, luma = (i >> 4) & 3;
                double lo = Lo[luma], hi = Hi[luma];
                for (int p = 0; p < 12; p++)
                {
                    double v;
                    if (hue == 0) v = hi;
                    else if (hue == 13) v = lo;
                    else if (hue >= 14) v = Black;
                    else v = ((hue + p) % 12) < 6 ? hi : lo;
                    // emphasis windows: red attenuates in the cyan phase, green in magenta, blue in yellow
                    if (((e & 1) != 0 && (p % 12) < 6) || ((e & 2) != 0 && ((4 + p) % 12) < 6) || ((e & 4) != 0 && ((8 + p) % 12) < 6))
                        v *= Atten;
                    s[p] = v;
                }
                double y = 0, ci = 0, cq = 0;
                for (int p = 0; p < 12; p++)
                {
                    double ang = 2 * Math.PI * p / 12 + HueOffset + hueRad;
                    y += s[p]; ci += s[p] * Math.Cos(ang); cq += s[p] * Math.Sin(ang);
                }
                y /= 12; ci *= 2.0 / 12; cq *= 2.0 / 12;
                y = (y - Black) / (White - Black);
                double k = prm.Saturation * ChromaGain / (White - Black);
                ci *= k; cq *= k;
                double r = y + 0.956 * ci + 0.619 * cq, g = y - 0.272 * ci - 0.647 * cq, b = y - 1.106 * ci + 1.703 * cq;
                t[(e << 6) | i] = 0xFF000000u | (uint)(Out(r, prm) << 16) | (uint)(Out(g, prm) << 8) | (uint)Out(b, prm);
            }
        return t;
    }

    static int Out(double v, NtscParams p)
    {
        v = (v - 0.5) * p.Contrast + 0.5 + p.Brightness;
        v = Math.Clamp(v, 0, 1);
        if (Math.Abs(p.Gamma - 1.0) > 1e-9) v = Math.Pow(v, 1.0 / p.Gamma);
        return (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
    }
}
