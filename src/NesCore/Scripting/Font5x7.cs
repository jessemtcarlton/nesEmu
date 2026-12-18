namespace NesCore.Scripting;

/// <summary>Embedded 5x7 bitmap font (ASCII 32..126), one glyph = 7 rows of 5 bits (bit 4 = leftmost pixel).</summary>
public static class Font5x7
{
    public const int GlyphW = 5, GlyphH = 7, Advance = 6, LineHeight = 8;

    static readonly string[] Hex =
    {
        "00000000000000", // 0x20
        "04040404040004", // 0x21
        "0A0A0A00000000", // 0x22
        "0A0A1F0A1F0A0A", // 0x23
        "040F140E051E04", // 0x24
        "18190204081303", // 0x25
        "0C12140815120D", // 0x26
        "0C040800000000", // 0x27
        "02040808080402", // 0x28
        "08040202020408", // 0x29
        "0004150E150400", // 0x2A
        "0004041F040400", // 0x2B
        "000000000C0408", // 0x2C
        "0000001F000000", // 0x2D
        "00000000000C0C", // 0x2E
        "00010204081000", // 0x2F
        "0E11131519110E", // 0x30
        "040C040404040E", // 0x31
        "0E11010204081F", // 0x32
        "1F02040201110E", // 0x33
        "02060A121F0202", // 0x34
        "1F101E0101110E", // 0x35
        "0608101E11110E", // 0x36
        "1F010204080808", // 0x37
        "0E11110E11110E", // 0x38
        "0E11110F01020C", // 0x39
        "000C0C000C0C00", // 0x3A
        "000C0C000C0408", // 0x3B
        "02040810080402", // 0x3C
        "00001F001F0000", // 0x3D
        "08040201020408", // 0x3E
        "0E110102040004", // 0x3F
        "0E11010D15150E", // 0x40
        "0E11111F111111", // 0x41
        "1E11111E11111E", // 0x42
        "0E11101010110E", // 0x43
        "1C12111111121C", // 0x44
        "1F10101E10101F", // 0x45
        "1F10101E101010", // 0x46
        "0E11101711110F", // 0x47
        "1111111F111111", // 0x48
        "0E04040404040E", // 0x49
        "0702020202120C", // 0x4A
        "11121418141211", // 0x4B
        "1010101010101F", // 0x4C
        "111B1515111111", // 0x4D
        "11111915131111", // 0x4E
        "0E11111111110E", // 0x4F
        "1E11111E101010", // 0x50
        "0E11111115120D", // 0x51
        "1E11111E141211", // 0x52
        "0F10100E01011E", // 0x53
        "1F040404040404", // 0x54
        "1111111111110E", // 0x55
        "11111111110A04", // 0x56
        "1111111515150A", // 0x57
        "11110A040A1111", // 0x58
        "1111110A040404", // 0x59
        "1F01020408101F", // 0x5A
        "0E08080808080E", // 0x5B
        "00100804020100", // 0x5C
        "0E02020202020E", // 0x5D
        "040A1100000000", // 0x5E
        "0000000000001F", // 0x5F
        "08040200000000", // 0x60
        "00000E010F110F", // 0x61
        "1010161911111E", // 0x62
        "00000E1010110E", // 0x63
        "01010D1311110F", // 0x64
        "00000E111F100E", // 0x65
        "0609081C080808", // 0x66
        "000F11110F010E", // 0x67
        "10101619111111", // 0x68
        "04000C0404040E", // 0x69
        "0200060202120C", // 0x6A
        "10101214181412", // 0x6B
        "0C04040404040E", // 0x6C
        "00001A15151111", // 0x6D
        "00001619111111", // 0x6E
        "00000E1111110E", // 0x6F
        "00001E111E1010", // 0x70
        "00000D130F0101", // 0x71
        "00001619101010", // 0x72
        "00000F100E011E", // 0x73
        "08081C08080906", // 0x74
        "0000111111130D", // 0x75
        "00001111110A04", // 0x76
        "0000111115150A", // 0x77
        "0000110A040A11", // 0x78
        "000011110F010E", // 0x79
        "00001F0204081F", // 0x7A
        "02040408040402", // 0x7B
        "04040404040404", // 0x7C
        "08040402040408", // 0x7D
        "00000815020000", // 0x7E
    };

    static readonly byte[][] Rows = Build();

    static byte[][] Build()
    {
        var r = new byte[Hex.Length][];
        for (int i = 0; i < Hex.Length; i++)
        {
            r[i] = new byte[7];
            for (int y = 0; y < 7; y++) r[i][y] = Convert.ToByte(Hex[i].Substring(y * 2, 2), 16);
        }
        return r;
    }

    /// <summary>The 7 row bitmasks of a character (unknown characters render as '?').</summary>
    public static byte[] Glyph(char c) => c >= 32 && c <= 126 ? Rows[c - 32] : Rows['?' - 32];
}

/// <summary>
/// Text layout with Mesen's metrics (emu.drawString / emu.measureString): Mesen draws FCEUX's proportional 8-pixel font with
/// a per-character advance (2-7 pixels, including the 1-pixel gap), 9-pixel lines and 4-cell tab stops. The glyphs here are
/// our own <see cref="Font5x7"/> shapes, drawn left-aligned in each cell, so lines, wrapping and background boxes land on the
/// same pixels as in Mesen while the letter shapes differ slightly.
/// </summary>
public static class MesenText
{
    public const int LineHeight = 9, SpaceWidth = 6;

    // advance per character 0x20-0x7E (Mesen's / FCEUX's font metrics); [95] = anything else
    static readonly byte[] Widths =
    {
        6,2,5,6,6,6,6,3,4,4,6,6,3,5,3,5,6,6,6,6,6,6,6,6,6,6,3,3,4,5,4,6,6,6,6,6,6,6,6,6,6,4,6,6,6,6,6,7,6,6,6,6,6,6,6,6,6,6,6,3,5,3,4,6,
        3,5,5,5,5,5,5,5,5,2,4,5,2,6,5,5,5,5,5,5,4,5,5,6,5,5,5,4,3,4,6,5,
    };

    public static int Advance(char c) => c < 32 ? Widths[0] : c - 32 < 95 ? Widths[c - 32] : Widths[95];

    /// <summary>Horizontal offset of a glyph's first lit column in its 5x7 cell (so narrow characters start at the pen).</summary>
    public static int GlyphLeft(char c)
    {
        var g = Font5x7.Glyph(c);
        int bits = 0;
        foreach (var r in g) bits |= r;
        if (bits == 0) return 0;
        int l = 0;
        while (l < 5 && (bits & (0x10 >> l)) == 0) l++;
        return l;
    }

    static int TabTo(int x) => x + 4 - ((x / 8) % 4) * 8; // Mesen's tab formula, kept as-is

    /// <summary>Breaks <paramref name="s"/> into lines like Mesen (maxWidth &gt; 0 wraps at the character that would overflow; spaces at the start of a
    /// wrapped line are dropped).</summary>
    public static List<string> Lines(string s, int maxWidth)
    {
        var lines = new List<string>();
        var sb = new System.Text.StringBuilder();
        int x = 0;
        void NewLine() { lines.Add(sb.ToString()); sb.Clear(); x = 0; }
        foreach (char c in s.Replace("\r", ""))
        {
            if (c == '\n') { NewLine(); continue; }
            if (c == '\t') { x = TabTo(x); sb.Append(c); continue; }
            if (c == ' ')
            {
                if (x > 0 || maxWidth <= 0)
                {
                    if (maxWidth > 0 && x + SpaceWidth > maxWidth) { NewLine(); continue; }
                    x += SpaceWidth; sb.Append(c);
                }
                continue;
            }
            int w = Advance(c);
            if (maxWidth > 0 && x + w > maxWidth && x > 0) NewLine();
            x += w; sb.Append(c);
        }
        lines.Add(sb.ToString());
        return lines;
    }

    /// <summary>Pixel width of one line (no wrapping), including the gap after the last character, as Mesen measures.</summary>
    public static int LineWidth(string line)
    {
        int x = 0;
        foreach (char c in line) x = c == '\t' ? TabTo(x) : c == ' ' ? x + SpaceWidth : x + Advance(c);
        return x;
    }

    /// <summary>Mesen's emu.measureString: widest line and 9 pixels per line.</summary>
    public static (int Width, int Height) Measure(string s, int maxWidth)
    {
        var lines = Lines(s, maxWidth);
        int w = 0;
        foreach (var l in lines) w = Math.Max(w, LineWidth(l));
        return (w, lines.Count * LineHeight);
    }
}
