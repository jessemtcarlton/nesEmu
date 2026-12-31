namespace Ps1Core;

/// <summary>
/// The character sets of BeamRacer's built-in BIOS and the Shift-JIS lookup of Krom2RawAdd (psx-spx "BIOS Character Sets").
/// Set 2 holds the 524 defined cells of JIS X 0208 rows 1-8 in row order, set 3 the 2965 level 1 kanji of rows 16-47 (row 47
/// ends at cell 51): those counts fill the ROM's set 2 exactly up to set 3's address, and set 3 up to set 4's, which is how
/// the layout was worked out (psx-spx gives the addresses and the Shift-JIS ranges, not the order; docs/site/errata.md).
/// The glyphs are the Shinonome 16-dot font (public domain, THIRD-PARTY-NOTICES), the PC Engine core's kanji.bin, its top 15
/// rows, two bytes a row with the leftmost pixel in bit 7 of the first (the bit order of the original sets is not documented:
/// unverified).
/// </summary>
public static class Ps1Kanji
{
    /// <summary>The glyph counts of sets 2 and 3.</summary>
    public const int Charset2Count = 524, Charset3Count = 2965;

    // the defined cells of rows 1-8 (first, last) (JIS X 0208)
    static readonly (int Row, int First, int Last)[] Defined =
    [
        (1, 1, 94),
        (2, 1, 14), (2, 26, 33), (2, 42, 48), (2, 60, 74), (2, 82, 89), (2, 94, 94),
        (3, 16, 25), (3, 33, 58), (3, 65, 90),
        (4, 1, 83),
        (5, 1, 86),
        (6, 1, 24), (6, 33, 56),
        (7, 1, 33), (7, 49, 81),
        (8, 1, 32),
    ];

    static readonly int[] Set2Cells = BuildSet2();
    static byte[]? _font;

    static int[] BuildSet2()
    {
        var cells = new int[Charset2Count];
        int n = 0;
        foreach (var (row, first, last) in Defined)
            for (int c = first; c <= last; c++) cells[n++] = row * 100 + c;
        if (n != Charset2Count) throw new InvalidOperationException("the set 2 table is wrong");
        return cells;
    }

    /// <summary>The 16x16 glyphs of kanji.bin (rows 1-8, then 16-47, 94 cells each, 32 bytes a glyph).</summary>
    public static byte[] Font
    {
        get
        {
            if (_font != null) return _font;
            using var s = typeof(Ps1Kanji).Assembly.GetManifestResourceStream("Ps1Core.kanji.bin")
                ?? throw new InvalidOperationException("the kanji font is missing");
            var f = new byte[(8 + 32) * 94 * 32];
            s.ReadExactly(f);
            return _font = f;
        }
    }

    /// <summary>The kanji.bin glyph of a JIS row and cell (1-based), or -1.</summary>
    static int FontIndex(int row, int cell)
    {
        if (cell < 1 || cell > 94) return -1;
        if (row >= 1 && row <= 8) return (row - 1) * 94 + cell - 1;
        if (row >= 16 && row <= 47) return (8 + row - 16) * 94 + cell - 1;
        return -1;
    }

    /// <summary>Set 2's glyph <paramref name="g"/> as a kanji.bin index.</summary>
    public static int Charset2Glyph(int g) => FontIndex(Set2Cells[g] / 100, Set2Cells[g] % 100);

    /// <summary>Set 3's glyph <paramref name="g"/> as a kanji.bin index (rows 16-47 in order).</summary>
    public static int Charset3Glyph(int g) => 8 * 94 + g;

    /// <summary>A 16x15 glyph (30 bytes) from kanji.bin.</summary>
    public static void Wide(byte[] font, int index, Span<byte> dest)
    {
        if (index < 0) { dest.Clear(); return; }
        font.AsSpan(index * 32, WideBytes).CopyTo(dest);
    }

    const int WideBytes = 30;

    /// <summary>An 8x15 glyph (15 bytes): NesCore's 5x7 font at double height, one column in.</summary>
    public static void Narrow(char c, Span<byte> dest)
    {
        var rows = NesCore.Scripting.Font5x7.Glyph(c);
        dest.Clear();
        for (int y = 0; y < 7; y++)
        {
            byte b = (byte)(rows[y] << 2);
            dest[y * 2] = b;
            dest[y * 2 + 1] = b;
        }
    }

    /// <summary>The JIS row and cell (1-based) of a two-byte Shift-JIS code, or (0, 0).</summary>
    public static (int Row, int Cell) FromShiftJis(int sjis)
    {
        int s1 = (sjis >> 8) & 0xFF, s2 = sjis & 0xFF;
        int row;
        if (s1 >= 0x81 && s1 <= 0x9F) row = (s1 - 0x81) * 2 + 1;
        else if (s1 >= 0xE0 && s1 <= 0xEF) row = (s1 - 0xC1) * 2 + 1;
        else return (0, 0);
        int cell;
        if (s2 >= 0x40 && s2 <= 0x7E) cell = s2 - 0x3F;
        else if (s2 >= 0x80 && s2 <= 0x9E) cell = s2 - 0x40;
        else if (s2 >= 0x9F && s2 <= 0xFC) { cell = s2 - 0x9E; row++; }
        else return (0, 0);
        return (row, cell);
    }

    /// <summary>Krom2Offset: the glyph's offset in its set (30 bytes a glyph), or -1 for a code outside sets 2 and 3.</summary>
    public static int Offset(int sjis, out int set)
    {
        set = 0;
        var (row, cell) = FromShiftJis(sjis);
        if (row >= 1 && row <= 8)
        {
            int i = Array.IndexOf(Set2Cells, row * 100 + cell);
            if (i < 0) return -1;
            set = 2;
            return i * WideBytes;
        }
        if (row >= 16 && row <= 47)
        {
            int g = (row - 16) * 94 + cell - 1;
            if (g >= Charset3Count) return -1;
            set = 3;
            return g * WideBytes;
        }
        return -1;
    }

    /// <summary>Krom2RawAdd: the glyph's address in the ROM, or -1 (FFFFFFFFh).</summary>
    public static uint RawAddress(int sjis)
    {
        int o = Offset(sjis, out int set);
        if (o < 0) return 0xFFFFFFFF;
        return 0xBFC00000u + (uint)((set == 2 ? Ps1BuiltInBios.Charset2 : Ps1BuiltInBios.Charset3) + o);
    }
}
