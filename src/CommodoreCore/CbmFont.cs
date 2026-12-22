using NesCore.Scripting;

namespace CommodoreCore;

/// <summary>
/// BeamRacer's own character ROM for the VIC-20 and the C64 (4 KB, the layout the Programmer's Reference Guides describe: the
/// upper-case / graphics set at 000h, its reverse at 400h, the lower / upper-case set at 800h, its reverse at C00h; 8 bytes per
/// character in screen-code order). The letters, digits and punctuation are BeamRacer's 5x7 font (NesCore's Font5x7) drawn bold
/// (each stroke two pixels wide, so it stays readable on a TV); the graphics characters are drawn from their documented
/// meanings (lines at eighths, blocks, corners, card suits) by the small painter below. No Commodore character ROM was looked at.
/// </summary>
public static class CbmFont
{
    static byte[]? _rom;

    /// <summary>The 4 KB character ROM.</summary>
    public static byte[] Rom => _rom ??= Build();

    static byte[] Build()
    {
        var rom = new byte[4096];
        for (int set = 0; set < 2; set++)
            for (int code = 0; code < 128; code++)
            {
                var g = Glyph(set, code);
                for (int r = 0; r < 8; r++)
                {
                    rom[set * 0x800 + code * 8 + r] = g[r];
                    rom[set * 0x800 + 0x400 + code * 8 + r] = (byte)~g[r];
                }
            }
        return rom;
    }

    static byte[] Text(char c)
    {
        var rows = Font5x7.Glyph(c);
        var g = new byte[8];
        for (int r = 0; r < 7; r++)
        {
            int b = rows[r] << 2; // 5 bits into columns 1-5
            g[r] = (byte)(b | b >> 1); // bold: every stroke two pixels wide (columns 1-6)
        }
        return g;
    }

    static byte[] Glyph(int set, int code)
    {
        if (code < 32)
        {
            if (code == 0) return Text('@');
            if (code <= 26) return Text((char)((set == 0 ? 'A' : 'a') + code - 1));
            return code switch
            {
                27 => Text('['),
                28 => Pound(),
                29 => Text(']'),
                30 => Paint("...##...", "..####..", ".##..##.", "...##...", "...##...", "...##...", "...##...", "........"), // up arrow
                _ => Paint("........", "..##....", ".##.....", "########", ".##.....", "..##....", "........", "........"), // left arrow
            };
        }
        if (code < 64) return code == 32 ? new byte[8] : Text((char)code);
        if (set == 1 && code is >= 65 and <= 90) return Text((char)('A' + code - 65));
        return Graphic(set, code);
    }

    static byte[] Pound() => Paint("..###...", ".##.##..", ".##.....", "#####...", ".##.....", ".##...#.", "#######.", "........");

    // the graphics characters, screen codes 64-127, by what each one shows
    static byte[] Graphic(int set, int code) => code switch
    {
        64 => HLine(3, 2), 65 => Spade(), 66 => VLine(3, 2), 67 => HLine(3, 2), 68 => HLine(2, 2), 69 => HLine(1, 2),
        70 => HLine(4, 2), 71 => VLine(2, 2), 72 => VLine(4, 2),
        73 => Paint("........", "........", "........", "###.....", "...#....", "....#...", "....##..", "....##.."), // curve: left to down
        74 => Paint("...##...", "...##...", "....#...", ".....###", "........", "........", "........", "........"), // curve: up to right
        75 => Paint("...##...", "...##...", "..#.....", "##......", "........", "........", "........", "........"), // curve: up to left
        76 => Or(VLine(0, 2), HLine(6, 2)), 77 => Diagonal(false), 78 => Diagonal(true),
        79 => Or(VLine(0, 2), HLine(0, 2)), 80 => Or(VLine(6, 2), HLine(0, 2)),
        81 => Paint("........", "..####..", ".######.", ".######.", ".######.", ".######.", "..####..", "........"), // ball
        82 => HLine(5, 2), 83 => Heart(), 84 => VLine(1, 2),
        85 => Paint("........", "........", "........", ".....###", "....#...", "...#....", "..##....", "..##...."), // curve: right to down
        86 => Or(Diagonal(false), Diagonal(true)),
        87 => Paint("........", "..####..", ".##..##.", ".#....#.", ".#....#.", ".##..##.", "..####..", "........"), // circle
        88 => Club(), 89 => VLine(5, 2), 90 => Diamond(),
        91 => Or(HLine(3, 2), VLine(3, 2)),
        92 => set == 0 ? Checker(left: true) : Checker(left: true),
        93 => VLine(3, 2),
        94 => set == 0 ? Paint("........", "........", "#######.", ".##.##..", ".##.##..", ".##.##..", ".##.##..", "........") : Checker(),
        95 => set == 0 ? Paint("########", ".#######", "..######", "...#####", "....####", ".....###", "......##", ".......#") : Diagonal(true, 1),
        96 => new byte[8],
        97 => Block(0, 0, 4, 8), 98 => Block(0, 4, 8, 4), 99 => HLine(0, 1), 100 => HLine(7, 1), 101 => VLine(0, 1), 102 => Checker(),
        103 => VLine(7, 1), 104 => And(Checker(), Block(0, 4, 8, 4)),
        105 => set == 0 ? Paint("########", "#######.", "######..", "#####...", "####....", "###.....", "##......", "#.......") : Diagonal(false, 1),
        106 => VLine(6, 2), 107 => Or(VLine(3, 2), HLine(3, 2, 3, 8)), 108 => Block(4, 4, 4, 4), 109 => Or(VLine(3, 2, 0, 4), HLine(3, 2, 3, 8)),
        110 => Or(HLine(3, 2, 0, 5), VLine(3, 2, 3, 8)), 111 => Block(0, 6, 8, 2), 112 => Or(HLine(3, 2, 3, 8), VLine(3, 2, 3, 8)),
        113 => Or(HLine(3, 2), VLine(3, 2, 0, 4)), 114 => Or(HLine(3, 2), VLine(3, 2, 3, 8)), 115 => Or(VLine(3, 2), HLine(3, 2, 0, 5)),
        116 => Block(0, 0, 2, 8), 117 => Block(0, 0, 3, 8), 118 => Block(5, 0, 3, 8), 119 => Block(0, 0, 8, 2), 120 => Block(0, 0, 8, 3),
        121 => Block(0, 5, 8, 3),
        122 => set == 0 ? Or(VLine(6, 2, 0, 8), HLine(6, 2)) : Paint("........", ".......#", "......##", ".#...##.", ".##.##..", "..###...", "...#....", "........"),
        123 => Block(0, 4, 4, 4), 124 => Block(4, 0, 4, 4), 125 => Or(VLine(3, 2, 0, 4), HLine(3, 2, 0, 5)), 126 => Block(0, 0, 4, 4),
        _ => Or(Block(0, 0, 4, 4), Block(4, 4, 4, 4)),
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

    static byte[] Block(int x, int y, int w, int h) => And(HLine(y, h), VLine(x, w));

    static byte[] Diagonal(bool rising, int thick = 2)
    {
        var g = new byte[8];
        for (int r = 0; r < 8; r++)
        {
            int c = rising ? 7 - r : r;
            for (int t = 0; t < thick; t++) if (c + t < 8) g[r] |= (byte)(0x80 >> (c + t));
        }
        return g;
    }

    static byte[] Checker(bool left = false)
    {
        var g = new byte[8];
        for (int r = 0; r < 8; r++) g[r] = (byte)((r & 1) == 0 ? 0xAA : 0x55);
        return left ? And(g, VLine(0, 4)) : g;
    }

    static byte[] Spade() => Paint("...#....", "..###...", ".#####..", "#######.", "#######.", "...#....", "..###...", "........");
    static byte[] Heart() => Paint(".##.##..", "#######.", "#######.", "#######.", ".#####..", "..###...", "...#....", "........");
    static byte[] Club() => Paint("..###...", "..###...", "##.#.##.", "#######.", "##.#.##.", "...#....", "..###...", "........");
    static byte[] Diamond() => Paint("...#....", "..###...", ".#####..", "#######.", ".#####..", "..###...", "...#....", "........");

    static byte[] Or(byte[] a, byte[] b) { var g = new byte[8]; for (int i = 0; i < 8; i++) g[i] = (byte)(a[i] | b[i]); return g; }
    static byte[] And(byte[] a, byte[] b) { var g = new byte[8]; for (int i = 0; i < 8; i++) g[i] = (byte)(a[i] & b[i]); return g; }
}
