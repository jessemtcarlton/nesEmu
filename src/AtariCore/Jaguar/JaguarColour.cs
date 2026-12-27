namespace AtariCore;

/// <summary>
/// The Jaguar's colour conversions (Technical Reference Manual revision 8, "Physical Implementation" and the VMODE register;
/// docs/cleanroom/JAGUAR.md). A CRY pixel's upper byte (cyan nibble, red nibble) indexes three tables of relative red, green
/// and blue, each multiplied by the lower byte (the intensity). The manual prints the tables as sixteen rows of sixteen: the
/// blue table is the red table with its rows in reverse order and the green table's rows 8-15 repeat rows 7-0, so only the
/// red table and the first half of the green are kept here.
/// </summary>
public static class JaguarColour
{
    /// <summary>The red table (row = the upper nibble of the colour byte, column = the lower).</summary>
    static readonly byte[] Red =
    [
        0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
        34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 34, 19, 0,
        68, 68, 68, 68, 68, 68, 68, 68, 68, 68, 68, 68, 64, 43, 21, 0,
        102, 102, 102, 102, 102, 102, 102, 102, 102, 102, 102, 95, 71, 47, 23, 0,
        135, 135, 135, 135, 135, 135, 135, 135, 135, 135, 130, 104, 78, 52, 26, 0,
        169, 169, 169, 169, 169, 169, 169, 169, 169, 170, 141, 113, 85, 56, 28, 0,
        203, 203, 203, 203, 203, 203, 203, 203, 203, 183, 153, 122, 91, 61, 30, 0,
        237, 237, 237, 237, 237, 237, 237, 237, 230, 197, 164, 131, 98, 65, 32, 0,
        255, 255, 255, 255, 255, 255, 255, 255, 247, 214, 181, 148, 115, 82, 49, 17,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 235, 204, 173, 143, 112, 81, 51,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 227, 198, 170, 141, 113, 85,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 249, 223, 197, 171, 145, 119,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 248, 224, 200, 177, 153,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 252, 230, 208, 187,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 240, 221,
        255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255, 255,
    ];

    /// <summary>The green table's rows 0-7.</summary>
    static readonly byte[] Green =
    [
        0, 17, 34, 51, 68, 85, 102, 119, 136, 153, 170, 187, 204, 221, 238, 255,
        0, 19, 38, 57, 77, 96, 115, 134, 154, 173, 192, 211, 231, 250, 255, 255,
        0, 21, 43, 64, 86, 107, 129, 150, 172, 193, 215, 236, 255, 255, 255, 255,
        0, 23, 47, 71, 95, 119, 142, 166, 190, 214, 238, 255, 255, 255, 255, 255,
        0, 26, 52, 78, 104, 130, 156, 182, 208, 234, 255, 255, 255, 255, 255, 255,
        0, 28, 56, 85, 113, 141, 170, 198, 226, 255, 255, 255, 255, 255, 255, 255,
        0, 30, 61, 91, 122, 153, 183, 214, 244, 255, 255, 255, 255, 255, 255, 255,
        0, 32, 65, 98, 131, 164, 197, 230, 255, 255, 255, 255, 255, 255, 255, 255,
    ];

    /// <summary>The colour byte's relative red, green and blue.</summary>
    public static (int R, int G, int B) Base(int colour)
    {
        int row = colour >> 4 & 15, col = colour & 15;
        int g = row < 8 ? Green[row * 16 + col] : Green[(15 - row) * 16 + col];
        return (Red[row * 16 + col], g, Red[(15 - row) * 16 + col]);
    }

    /// <summary>All 65536 CRY pixels as 0xAARRGGBB.</summary>
    public static readonly uint[] CryTable = MakeCry();

    static uint[] MakeCry()
    {
        var t = new uint[65536];
        for (int c = 0; c < 256; c++)
        {
            var (r, g, b) = Base(c);
            for (int y = 0; y < 256; y++)
                t[c << 8 | y] = 0xFF000000 | (uint)(r * y / 255) << 16 | (uint)(g * y / 255) << 8 | (uint)(b * y / 255);
        }
        return t;
    }

    /// <summary>A 16-bit RGB pixel: red bits 11-15, blue bits 6-10, green bits 0-5, each the top bits of its eight.</summary>
    public static uint Rgb16(ushort p)
    {
        int r = p >> 11, b = p >> 6 & 31, g = p & 63;
        return 0xFF000000 | (uint)(r << 3 | r >> 2) << 16 | (uint)(g << 2 | g >> 4) << 8 | (uint)(b << 3 | b >> 2);
    }
}
