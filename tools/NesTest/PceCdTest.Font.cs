using System.Globalization;

// The System Card's kanji font (EX_GETFNT): built from the Shinonome fonts (public domain, the Electronic Font Open Laboratory;
// docs/cleanroom/PCECD.md, THIRD-PARTY-NOTICES.txt), not from a System Card. `pcecdtest font <dir>` reads shnmk16.bdf and
// shnmk12.bdf from <dir> and writes src/PceCore/Resources/kanji.bin: JIS X 0208 rows 1-8 (the symbols and kana) and 16-47
// (level 1 kanji), 94 cells each, first as 16 x 16 (32 bytes a character), then as 12 x 12 (24 bytes: 12 rows of 2 bytes, the
// dots from bit 7 of the first). The layout is BeamRacer's (SystemCard.Kanji*).
static partial class PceCdTest
{
    static int FontCmd(string[] a)
    {
        string dir = a[2];
        var f16 = ReadBdf(Path.Combine(dir, "shnmk16.bdf"), 16);
        var f12 = ReadBdf(Path.Combine(dir, "shnmk12.bdf"), 12);
        var image = new byte[PceCore.SystemCard.KanjiCount * (32 + 24)];
        int missing = 0;
        for (int i = 0; i < PceCore.SystemCard.KanjiCount; i++)
        {
            int code = PceCore.SystemCard.KanjiJis(i);
            if (f16.TryGetValue(code, out var g16)) g16.CopyTo(image, i * 32); else missing++;
            if (f12.TryGetValue(code, out var g12)) g12.CopyTo(image, PceCore.SystemCard.KanjiCount * 32 + i * 24); else missing++;
        }
        string path = Path.Combine(RepoRoot(), "src", "PceCore", "Resources", "kanji.bin");
        File.WriteAllBytes(path, image);
        Console.WriteLine($"wrote {path}: {PceCore.SystemCard.KanjiCount} characters, 16 and 12 dots ({missing} cells empty in the fonts)");
        return 0;
    }

    /// <summary>A BDF font's glyphs by encoding (the JIS code), each <paramref name="size"/> rows of 2 bytes.</summary>
    static Dictionary<int, byte[]> ReadBdf(string path, int size)
    {
        var glyphs = new Dictionary<int, byte[]>();
        int code = -1, row = -1;
        byte[]? g = null;
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith("ENCODING ", StringComparison.Ordinal)) code = int.Parse(line[9..], CultureInfo.InvariantCulture);
            else if (line.StartsWith("BBX ", StringComparison.Ordinal))
            {
                var p = line.Split(' ');
                if (p[1] != size.ToString(CultureInfo.InvariantCulture) || p[2] != size.ToString(CultureInfo.InvariantCulture))
                    throw new InvalidDataException($"{path}: {line} (each character is expected to be {size} x {size})");
            }
            else if (line == "BITMAP") { g = new byte[size * 2]; row = 0; }
            else if (line == "ENDCHAR") { if (g != null && code >= 0) glyphs[code] = g; g = null; code = -1; }
            else if (g != null && row < size)
            {
                int v = int.Parse(line, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                g[row * 2] = (byte)(v >> 8);
                g[row * 2 + 1] = (byte)v;
                row++;
            }
        }
        return glyphs;
    }
}
