using NesCore.Scripting;

namespace MsxCore;

/// <summary>
/// BeamRacer's own MSX character set (2 KB, 256 characters of 8 bytes, the code layout of the MSX character set tables in the
/// MSX Technical Handbook): ASCII 20h-7Eh from NesCore's 5x7 font placed in the left five columns (the text mode shows six), the
/// graphics characters 01h-1Fh (reached with the 01h prefix) and the block and line characters of 80h-FFh drawn from what the
/// tables say each one is, accented letters as their plain letters. No MSX character ROM was looked at.
/// </summary>
public static partial class MsxFont
{
    static byte[]? _rom;

    /// <summary>The 2 KB font.</summary>
    public static byte[] Rom => _rom ??= Build();

    static byte[] Build()
    {
        var f = new byte[2048];
        for (int c = 0; c < 256; c++)
        {
            var g = Glyph(c);
            Array.Copy(g, 0, f, c * 8, 8);
        }
        return f;
    }

    static byte[] Text(char c)
    {
        var rows = Font5x7.Glyph(c);
        var g = new byte[8];
        for (int r = 0; r < 7; r++) g[r] = (byte)(rows[r] << 3);
        return g;
    }

    // accented letters of 80h-A5h by their base letter (the international set's order)
    const string Accented = "CueaaaaceeeiiiAAEaAooouuyOUc$Y$faiounN";

    static byte[] Glyph(int c)
    {
        if (c is >= 0x20 and <= 0x7E) return Text((char)c);
        if (c >= 0x80 && c - 0x80 < Accented.Length) return Text(Accented[c - 0x80]);
        return c switch
        {
            0x01 => Paint("..####..", ".#....#.", "#.#..#.#", "#......#", "#.#..#.#", "#..##..#", ".#....#.", "..####.."), // face
            0x02 => Paint("..####..", ".######.", "##.##.##", "########", "##.##.##", "###..###", ".######.", "..####.."),
            0x03 => Paint(".##.##..", "#######.", "#######.", "#######.", ".#####..", "..###...", "...#....", "........"), // heart
            0x04 => Paint("...#....", "..###...", ".#####..", "#######.", ".#####..", "..###...", "...#....", "........"), // diamond
            0x05 => Paint("..###...", "..###...", "#######.", "#######.", "#######.", "...#....", "..###...", "........"), // club
            0x06 => Paint("...#....", "..###...", ".#####..", "#######.", "#######.", "...#....", "..###...", "........"), // spade
            0x07 => Paint("........", "..##....", ".####...", ".####...", "..##....", "........", "........", "........"),
            0x08 => Paint("########", "########", "##....##", "#......#", "#......#", "##....##", "########", "########"),
            0x09 => Paint("........", "..####..", ".#....#.", ".#....#.", ".#....#.", ".#....#.", "..####..", "........"),
            0x0A => Invert(Paint("........", "..####..", ".#....#.", ".#....#.", ".#....#.", ".#....#.", "..####..", "........")),
            0x0E => Paint("...###..", "...#.#..", "...###..", "...#....", ".###....", "####....", ".##.....", "........"), // note
            0x0F => Paint("#..#..#.", ".#.#.#..", "..###...", "###.###.", "..###...", ".#.#.#..", "#..#..#.", "........"), // sun
            0x10 => Or(HLine(3, 2), VLine(3, 2)), // cross
            0x11 => Or(HLine(3, 2), VLine(3, 2, 3, 8)), 0x12 => Or(HLine(3, 2), VLine(3, 2, 0, 5)),
            0x13 => Or(VLine(3, 2), HLine(3, 2, 0, 5)), 0x14 => Or(VLine(3, 2), HLine(3, 2, 3, 8)),
            0x15 => Or(VLine(3, 2, 0, 5), HLine(3, 2, 3, 8)), 0x16 => Or(VLine(3, 2, 0, 5), HLine(3, 2, 0, 5)),
            0x17 => HLine(3, 2), 0x18 => VLine(3, 2),
            0x19 => Or(HLine(3, 2, 3, 8), VLine(3, 2, 3, 8)), 0x1A => Or(HLine(3, 2, 0, 5), VLine(3, 2, 3, 8)),
            0x1B => Or(HLine(3, 2, 3, 8), VLine(3, 2, 0, 5)), 0x1C => Or(HLine(3, 2, 0, 5), VLine(3, 2, 0, 5)),
            0x1D => Diagonal(true), 0x1E => Diagonal(false), 0x1F => Or(Diagonal(true), Diagonal(false)),
            0x7F => Paint("........", "...#....", "..#.#...", ".#...#..", ".#...#..", ".#####..", "........", "........"),
            >= 0xC0 and < 0xE0 => Shade(c - 0xC0),
            >= 0xE0 => Block((c & 3) * 2, ((c >> 2) & 3) * 2, 2 + (c & 1) * 2, 2 + ((c >> 3) & 1) * 4),
            _ => new byte[8],
        };
    }

    static byte[] Shade(int i) => (i & 7) switch
    {
        0 => Block(0, 0, 4, 8), 1 => Block(4, 0, 4, 8), 2 => Block(0, 0, 8, 4), 3 => Block(0, 4, 8, 4),
        4 => Checker(), 5 => Invert(Checker()), 6 => Block(0, 0, 8, 8), _ => Block(2, 2, 4, 4),
    };

    static byte[] Paint(params string[] rows)
    {
        var g = new byte[8];
        for (int r = 0; r < 8; r++)
            for (int c = 0; c < 8; c++)
                if (rows[r][c] == '#') g[r] |= (byte)(0x80 >> c);
        return g;
    }

    static byte[] HLine(int row, int thick, int from = 0, int to = 8)
    {
        var g = new byte[8];
        byte bits = 0;
        for (int c = from; c < to; c++) bits |= (byte)(0x80 >> c);
        for (int r = row; r < Math.Min(8, row + thick); r++) g[r] = bits;
        return g;
    }

    static byte[] VLine(int col, int thick, int from = 0, int to = 8)
    {
        var g = new byte[8];
        byte bits = 0;
        for (int c = col; c < Math.Min(8, col + thick); c++) bits |= (byte)(0x80 >> c);
        for (int r = from; r < to; r++) g[r] = bits;
        return g;
    }

    static byte[] Block(int x, int y, int w, int h)
    {
        var a = HLine(y, h);
        var b = VLine(x, w);
        for (int i = 0; i < 8; i++) a[i] &= b[i];
        return a;
    }

    static byte[] Checker()
    {
        var g = new byte[8];
        for (int r = 0; r < 8; r++) g[r] = (byte)((r & 1) == 0 ? 0xAA : 0x55);
        return g;
    }

    static byte[] Diagonal(bool rising)
    {
        var g = new byte[8];
        for (int r = 0; r < 8; r++) g[r] = (byte)(0x80 >> (rising ? 7 - r : r));
        return g;
    }

    static byte[] Or(byte[] a, byte[] b)
    {
        for (int i = 0; i < 8; i++) a[i] |= b[i];
        return a;
    }

    static byte[] Invert(byte[] a)
    {
        for (int i = 0; i < 8; i++) a[i] = (byte)~a[i];
        return a;
    }
}
