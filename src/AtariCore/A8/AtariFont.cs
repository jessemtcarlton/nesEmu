using NesCore.Scripting;

namespace AtariCore;

/// <summary>
/// BeamRacer's own character set for the 5200 and the 8-bit computers (1 KB, 128 characters of 8 bytes in ANTIC's internal
/// code order as De Re Atari and the hardware manual describe it: 00h-3Fh the ASCII characters space to underscore, 40h-5Fh the
/// graphics characters of ATASCII 00h-1Fh, 60h-7Fh the diamond, the lower-case letters and the last symbols). The letters,
/// digits and punctuation are NesCore's 5x7 font drawn bold; the graphics characters are drawn from their documented
/// meanings. No Atari ROM was looked at. Games that point CHBASE at the firmware's font (E0h on the computers, F8h on the 5200)
/// show these shapes.
/// </summary>
public static class AtariFont
{
    static byte[]? _set;

    /// <summary>The 1 KB character set.</summary>
    public static byte[] Set => _set ??= Build();

    static byte[] Build()
    {
        var set = new byte[1024];
        for (int code = 0; code < 128; code++) Glyph(code).CopyTo(set, code * 8);
        return set;
    }

    static byte[] Text(char c)
    {
        var rows = Font5x7.Glyph(c);
        var g = new byte[8];
        for (int r = 0; r < 7; r++)
        {
            int b = rows[r] << 2;
            g[r] = (byte)(b | b >> 1);
        }
        return g;
    }

    static byte[] Glyph(int code)
    {
        if (code == 0) return new byte[8];
        if (code < 0x40) return Text((char)(code + 0x20));
        if (code is >= 0x61 and <= 0x7A) return Text((char)code);
        return code switch
        {
            0x40 => Paint(".##.##..", "#######.", "#######.", "#######.", ".#####..", "..###...", "...#....", "........"), // heart
            0x41 => Or(Rows(3, 2, 3, 8), Cols(3, 2, 0, 5)),
            0x42 => Cols(6, 2, 0, 8),
            0x43 => Or(Rows(3, 2, 0, 5), Cols(3, 2, 0, 5)),
            0x44 => Or(Rows(3, 2, 0, 5), Cols(3, 2, 0, 8)),
            0x45 => Or(Rows(3, 2, 3, 8), Cols(3, 2, 0, 5)),
            0x46 => Diagonal(false), 0x47 => Diagonal(true),
            0x48 => Paint("#.......", "##......", "###.....", "####....", "#####...", "######..", "#######.", "########"),
            0x49 => Block(4, 0, 4, 4), 0x4A => Paint(".......#", "......##", ".....###", "....####", "...#####", "..######", ".#######", "########"),
            0x4B => Block(4, 0, 4, 4), 0x4C => Block(0, 0, 4, 4),
            0x4D => Rows(0, 2, 0, 8), 0x4E => Rows(6, 2, 0, 8), 0x4F => Block(0, 4, 4, 4),
            0x50 => Paint("..###...", "..###...", "##.#.##.", "#######.", "##.#.##.", "...#....", "..###...", "........"), // club
            0x51 => Or(Rows(3, 2, 3, 8), Cols(3, 2, 3, 8)),
            0x52 => Rows(3, 2, 0, 8),
            0x53 => Or(Rows(3, 2, 0, 8), Cols(3, 2, 0, 8)),
            0x54 => Paint("........", "..####..", ".######.", ".######.", ".######.", ".######.", "..####..", "........"), // ball
            0x55 => Block(0, 4, 8, 4),
            0x56 => Cols(0, 2, 0, 8),
            0x57 => Or(Rows(3, 2, 0, 8), Cols(3, 2, 3, 8)),
            0x58 => Or(Rows(3, 2, 0, 8), Cols(3, 2, 0, 5)),
            0x59 => Block(0, 0, 4, 8), 0x5A => Or(Rows(3, 2, 0, 5), Cols(3, 2, 3, 8)),
            0x5B => Paint("########", "#.....##", "#.##.###", "#.##.###", "#.....##", "#.##.###", "#.##.###", "########"), // escape
            0x5C => Paint("...##...", "..####..", ".######.", "...##...", "...##...", "...##...", "...##...", "........"), // up
            0x5D => Paint("...##...", "...##...", "...##...", "...##...", ".######.", "..####..", "...##...", "........"), // down
            0x5E => Paint("........", "..##....", ".##.....", "#######.", ".##.....", "..##....", "........", "........"), // left
            0x5F => Paint("........", "....##..", ".....##.", "#######.", ".....##.", "....##..", "........", "........"), // right
            0x60 => Paint("...#....", "..###...", ".#####..", "#######.", ".#####..", "..###...", "...#....", "........"), // diamond
            0x7B => Paint("...#....", "..###...", ".#####..", "#######.", "#######.", "...#....", "..###...", "........"), // spade
            0x7C => Cols(3, 2, 0, 8),
            0x7D => Paint("........", "..##....", ".##.....", "#######.", "#######.", ".##.....", "..##....", "........"), // clear
            0x7E => Paint("........", "...##...", "..##....", ".######.", "..##....", "...##...", "........", "........"), // back
            _ => Paint("........", "...##...", "....##..", ".######.", "....##..", "...##...", "........", "........"), // tab
        };
    }

    static byte[] Paint(params string[] rows)
    {
        var g = new byte[8];
        for (int r = 0; r < 8; r++)
            for (int c = 0; c < 8; c++)
                if (rows[r][c] == '#') g[r] |= (byte)(0x80 >> c);
        return g;
    }

    static byte[] Rows(int row, int thick, int from, int to)
    {
        var g = new byte[8];
        byte bits = 0;
        for (int c = from; c < to; c++) bits |= (byte)(0x80 >> c);
        for (int r = row; r < Math.Min(8, row + thick); r++) g[r] = bits;
        return g;
    }

    static byte[] Cols(int col, int thick, int from, int to)
    {
        var g = new byte[8];
        byte bits = 0;
        for (int c = col; c < Math.Min(8, col + thick); c++) bits |= (byte)(0x80 >> c);
        for (int r = from; r < to; r++) g[r] = bits;
        return g;
    }

    static byte[] Block(int x, int y, int w, int h)
    {
        var a = Rows(y, h, 0, 8);
        var b = Cols(x, w, 0, 8);
        for (int i = 0; i < 8; i++) a[i] &= b[i];
        return a;
    }

    static byte[] Diagonal(bool rising)
    {
        var g = new byte[8];
        for (int r = 0; r < 8; r++)
        {
            int c = rising ? 7 - r : r;
            g[r] = (byte)(0x80 >> c | (c < 7 ? 0x40 >> c : 0));
        }
        return g;
    }

    static byte[] Or(byte[] a, byte[] b) { var g = new byte[8]; for (int i = 0; i < 8; i++) g[i] = (byte)(a[i] | b[i]); return g; }
}
