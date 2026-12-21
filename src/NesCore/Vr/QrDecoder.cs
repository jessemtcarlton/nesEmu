using System.Text;

namespace NesCore.Vr;

/// <summary>
/// A small QR code reader for the Cardboard viewer's QR code (written from the QR code standard's public descriptions; no
/// library): QR versions 1-10, every error correction level and mask, numeric, alphanumeric and byte segments (ECI skipped).
/// It finds the three finder patterns in a greyscale picture (a locally adaptive threshold, the 1:1:3:1:1 run ratio across and
/// down), maps module positions onto the picture through a projective transform (corrected with the bottom-right alignment
/// pattern from version 2 up), reads the format information, unmasks, de-interleaves the blocks and corrects them
/// (Reed-Solomon over GF(256), polynomial 0x11D). The picture may be turned any way and moderately tilted.
/// </summary>
public static class QrDecoder
{
    /// <summary>Largest picture accepted (pixels).</summary>
    public const int MaxPixels = 4096 * 4096;

    /// <summary>The text of the QR code in a greyscale picture (<paramref name="width"/> x <paramref name="height"/>, one byte a
    /// pixel, rows of <paramref name="width"/>), or null when none could be read.</summary>
    public static string? Decode(ReadOnlySpan<byte> luma, int width, int height)
    {
        if (width < 21 || height < 21 || (long)width * height > MaxPixels || luma.Length < width * height) return null;
        var dark = Binarize(luma, width, height);
        var finders = FindFinders(dark, width, height);
        foreach (var (tl, tr, bl, module) in Triples(finders))
        {
            double side = (Dist(tl, tr) + Dist(tl, bl)) / 2 / module + 7;
            int est = (int)Math.Round(side);
            foreach (int delta in (ReadOnlySpan<int>)[0, -1, 1, -2, 2, -3, 3, -4, 4])
            {
                int dim = est + delta;
                if ((dim - 17) % 4 != 0 || dim < 21 || dim > 57) continue;
                foreach (var grid in Samples(dark, width, height, tl, tr, bl, dim, module))
                    if (DecodeGrid(grid, dim) is { } text) return text;
            }
        }
        return null;
    }

    /// <summary>Reads a module grid (<paramref name="dim"/> x <paramref name="dim"/>, true = dark, [row, column]); null when the
    /// format information or the error correction fails. Public for tests.</summary>
    public static string? DecodeGrid(bool[,] grid, int dim)
    {
        ArgumentNullException.ThrowIfNull(grid);
        int version = (dim - 17) / 4;
        if (version < 1 || version > 10 || grid.GetLength(0) != dim || grid.GetLength(1) != dim) return null;
        if (ReadFormat(grid, dim) is not var (level, mask)) return null;
        var function = FunctionModules(version);
        var raw = ReadCodewords(grid, dim, function, mask, out int count);
        var data = Correct(raw, count, version, level);
        return data == null ? null : DecodeSegments(data, version);
    }

    // ------------------------------------------------------------------ the standard's tables

    /// <summary>Error correction levels in the format information's order of bits: 0 = M, 1 = L, 2 = H, 3 = Q.</summary>
    public const int LevelM = 0, LevelL = 1, LevelH = 2, LevelQ = 3;

    /// <summary>Per version (1-10) and level (L, M, Q, H): EC codewords per block, blocks and data codewords of group 1, blocks
    /// and data codewords of group 2.</summary>
    static readonly int[][] Blocks =
    [
        [7, 1, 19, 0, 0], [10, 1, 16, 0, 0], [13, 1, 13, 0, 0], [17, 1, 9, 0, 0],
        [10, 1, 34, 0, 0], [16, 1, 28, 0, 0], [22, 1, 22, 0, 0], [28, 1, 16, 0, 0],
        [15, 1, 55, 0, 0], [26, 1, 44, 0, 0], [18, 2, 17, 0, 0], [22, 2, 13, 0, 0],
        [20, 1, 80, 0, 0], [18, 2, 32, 0, 0], [26, 2, 24, 0, 0], [16, 4, 9, 0, 0],
        [26, 1, 108, 0, 0], [24, 2, 43, 0, 0], [18, 2, 15, 2, 16], [22, 2, 11, 2, 12],
        [18, 2, 68, 0, 0], [16, 4, 27, 0, 0], [24, 4, 19, 0, 0], [28, 4, 15, 0, 0],
        [20, 2, 78, 0, 0], [18, 4, 31, 0, 0], [18, 2, 14, 4, 15], [26, 4, 13, 1, 14],
        [24, 2, 97, 0, 0], [22, 2, 38, 2, 39], [22, 4, 18, 2, 19], [26, 4, 14, 2, 15],
        [30, 2, 116, 0, 0], [22, 3, 36, 2, 37], [20, 4, 16, 4, 17], [24, 4, 12, 4, 13],
        [18, 2, 68, 2, 69], [26, 4, 43, 1, 44], [24, 6, 19, 2, 20], [28, 6, 15, 2, 16],
    ];

    /// <summary>The block layout of a version and level (<see cref="LevelL"/>...).</summary>
    public static int[] BlockLayout(int version, int level)
    {
        int column = level switch { LevelL => 0, LevelM => 1, LevelQ => 2, _ => 3 };
        return Blocks[(version - 1) * 4 + column];
    }

    /// <summary>Centres of the alignment patterns across (and down) for versions 2-10.</summary>
    internal static int[] AlignmentCentres(int version) => version switch
    {
        1 => [],
        2 => [6, 18], 3 => [6, 22], 4 => [6, 26], 5 => [6, 30], 6 => [6, 34],
        7 => [6, 22, 38], 8 => [6, 24, 42], 9 => [6, 26, 46], _ => [6, 28, 50],
    };

    /// <summary>The modules that are not data: finders with separators, format and version areas, timing, alignment
    /// patterns and the dark module ([row, column]).</summary>
    public static bool[,] FunctionModules(int version)
    {
        int dim = 17 + 4 * version;
        var f = new bool[dim, dim];
        void Box(int r0, int c0, int h, int w)
        {
            for (int r = Math.Max(0, r0); r < Math.Min(dim, r0 + h); r++)
                for (int c = Math.Max(0, c0); c < Math.Min(dim, c0 + w); c++) f[r, c] = true;
        }
        Box(0, 0, 9, 9); Box(0, dim - 8, 9, 8); Box(dim - 8, 0, 8, 9); // finders, separators, format areas
        Box(6, 0, 1, dim); Box(0, 6, dim, 1); // timing
        var a = AlignmentCentres(version);
        foreach (int r in a)
            foreach (int c in a)
            {
                bool onFinder = (r == 6 && c == 6) || (r == 6 && c == a[^1]) || (r == a[^1] && c == 6);
                if (!onFinder) Box(r - 2, c - 2, 5, 5);
            }
        if (version >= 7) { Box(0, dim - 11, 6, 3); Box(dim - 11, 0, 3, 6); }
        return f;
    }

    /// <summary>Mask pattern <paramref name="mask"/> at row <paramref name="i"/>, column <paramref name="j"/>.</summary>
    internal static bool MaskBit(int mask, int i, int j) => mask switch
    {
        0 => (i + j) % 2 == 0,
        1 => i % 2 == 0,
        2 => j % 3 == 0,
        3 => (i + j) % 3 == 0,
        4 => (i / 2 + j / 3) % 2 == 0,
        5 => i * j % 2 + i * j % 3 == 0,
        6 => (i * j % 2 + i * j % 3) % 2 == 0,
        _ => ((i + j) % 2 + i * j % 3) % 2 == 0,
    };

    /// <summary>The 15-bit format information (BCH(15,5), generator 0x537, XOR 0x5412) for a level's bits and a mask.</summary>
    internal static int FormatBits(int level, int mask)
    {
        int data = level << 3 | mask, rem = data << 10;
        for (int bit = 14; bit >= 10; bit--)
            if ((rem >> bit & 1) != 0) rem ^= 0x537 << (bit - 10);
        return (data << 10 | rem) ^ 0x5412;
    }

    /// <summary>The positions of the 15 format bits, most significant first: the copy around the top-left finder, then the copy
    /// split between the top-right and bottom-left finders ([row, column]).</summary>
    internal static ((int R, int C)[] First, (int R, int C)[] Second) FormatPositions(int dim)
    {
        var first = new List<(int, int)>();
        for (int c = 0; c <= 5; c++) first.Add((8, c));
        first.Add((8, 7)); first.Add((8, 8)); first.Add((7, 8));
        for (int r = 5; r >= 0; r--) first.Add((r, 8));
        var second = new List<(int, int)>();
        for (int r = dim - 1; r >= dim - 7; r--) second.Add((r, 8));
        for (int c = dim - 8; c <= dim - 1; c++) second.Add((8, c));
        return (first.ToArray(), second.ToArray());
    }

    static (int Level, int Mask)? ReadFormat(bool[,] g, int dim)
    {
        var (first, second) = FormatPositions(dim);
        int a = 0, b = 0;
        foreach (var (r, c) in first) a = a << 1 | (g[r, c] ? 1 : 0);
        foreach (var (r, c) in second) b = b << 1 | (g[r, c] ? 1 : 0);
        int best = int.MaxValue;
        (int, int)? found = null;
        for (int level = 0; level < 4; level++)
            for (int mask = 0; mask < 8; mask++)
            {
                int code = FormatBits(level, mask);
                int d = Math.Min(int.PopCount(code ^ a), int.PopCount(code ^ b));
                if (d < best) { best = d; found = (level, mask); }
            }
        return best <= 3 ? found : null;
    }

    /// <summary>The codeword bits in the standard's order: two-column strips from the right, up then down, skipping the
    /// vertical timing column; each data module unmasked.</summary>
    static byte[] ReadCodewords(bool[,] g, int dim, bool[,] function, int mask, out int count)
    {
        var bytes = new byte[dim * dim / 8 + 1];
        int bits = 0;
        bool up = true;
        for (int right = dim - 1; right > 0; right -= 2)
        {
            if (right == 6) right = 5;
            for (int k = 0; k < dim; k++)
            {
                int r = up ? dim - 1 - k : k;
                for (int dc = 0; dc < 2; dc++)
                {
                    int c = right - dc;
                    if (function[r, c]) continue;
                    bool v = g[r, c] ^ MaskBit(mask, r, c);
                    if (v) bytes[bits >> 3] |= (byte)(0x80 >> (bits & 7));
                    bits++;
                }
            }
            up = !up;
        }
        count = bits / 8;
        return bytes;
    }

    /// <summary>The data codewords after de-interleaving and correcting every block; null when a block can't be corrected.</summary>
    static byte[]? Correct(byte[] raw, int count, int version, int level)
    {
        var l = BlockLayout(version, level);
        int ec = l[0], n1 = l[1], d1 = l[2], n2 = l[3], d2 = l[4], blocks = n1 + n2;
        int total = n1 * (d1 + ec) + n2 * (d2 + ec);
        if (count < total) return null;
        var block = new byte[blocks][];
        for (int i = 0; i < blocks; i++) block[i] = new byte[(i < n1 ? d1 : d2) + ec];
        int pos = 0, maxData = Math.Max(d1, d2);
        for (int k = 0; k < maxData; k++)
            for (int i = 0; i < blocks; i++)
                if (k < (i < n1 ? d1 : d2)) block[i][k] = raw[pos++];
        for (int k = 0; k < ec; k++)
            for (int i = 0; i < blocks; i++) block[i][(i < n1 ? d1 : d2) + k] = raw[pos++];
        var data = new List<byte>(n1 * d1 + n2 * d2);
        for (int i = 0; i < blocks; i++)
        {
            if (!ReedSolomon.Correct(block[i], ec)) return null;
            data.AddRange(block[i].AsSpan(0, i < n1 ? d1 : d2).ToArray());
        }
        return data.ToArray();
    }

    static string? DecodeSegments(byte[] data, int version)
    {
        var r = new BitReader(data);
        var text = new StringBuilder();
        var bytes = new List<byte>();
        void FlushBytes()
        {
            if (bytes.Count == 0) return;
            var arr = bytes.ToArray();
            try { text.Append(new UTF8Encoding(false, true).GetString(arr)); }
            catch (DecoderFallbackException) { text.Append(Encoding.Latin1.GetString(arr)); }
            bytes.Clear();
        }
        const string Alnum = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ $%*+-./:";
        bool small = version <= 9;
        while (r.Left >= 4)
        {
            int mode = r.Read(4);
            if (mode == 0) break;
            switch (mode)
            {
                case 1: // numeric: groups of three digits in 10 bits
                {
                    FlushBytes();
                    int n = r.Read(small ? 10 : 12);
                    for (; n >= 3; n -= 3) { int v = r.Read(10); if (v > 999) return null; text.Append(v.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)); }
                    if (n == 2) { int v = r.Read(7); if (v > 99) return null; text.Append(v.ToString("D2", System.Globalization.CultureInfo.InvariantCulture)); }
                    else if (n == 1) { int v = r.Read(4); if (v > 9) return null; text.Append((char)('0' + v)); }
                    break;
                }
                case 2: // alphanumeric: pairs in 11 bits
                {
                    FlushBytes();
                    int n = r.Read(small ? 9 : 11);
                    for (; n >= 2; n -= 2) { int v = r.Read(11); if (v >= 45 * 45) return null; text.Append(Alnum[v / 45]).Append(Alnum[v % 45]); }
                    if (n == 1) { int v = r.Read(6); if (v >= 45) return null; text.Append(Alnum[v]); }
                    break;
                }
                case 4: // bytes
                {
                    int n = r.Read(small ? 8 : 16);
                    if (r.Left < n * 8) return null;
                    for (int i = 0; i < n; i++) bytes.Add((byte)r.Read(8));
                    break;
                }
                case 7: // ECI: the designator is 1-3 bytes by its leading bits; the text stays UTF-8 / Latin-1
                {
                    int first = r.Read(8);
                    if ((first & 0x80) != 0) r.Read((first & 0x40) == 0 ? 8 : 16);
                    break;
                }
                default:
                    return null; // structured append, FNC1, kanji: not in viewer codes
            }
            if (r.Overrun) return null;
        }
        FlushBytes();
        return text.ToString();
    }

    sealed class BitReader(byte[] data)
    {
        int _pos;
        public int Left => data.Length * 8 - _pos;
        public bool Overrun { get; private set; }
        public int Read(int n)
        {
            int v = 0;
            for (int i = 0; i < n; i++)
            {
                if (_pos >= data.Length * 8) { Overrun = true; return 0; }
                v = v << 1 | (data[_pos >> 3] >> (7 - (_pos & 7)) & 1);
                _pos++;
            }
            return v;
        }
    }

    // ------------------------------------------------------------------ finding the code in a picture

    /// <summary>Dark pixels: darker than 90% of the mean of a window about 1/8 of the picture across (an integral image).</summary>
    static bool[] Binarize(ReadOnlySpan<byte> luma, int w, int h)
    {
        var sum = new long[(w + 1) * (h + 1)];
        for (int y = 0; y < h; y++)
        {
            long row = 0;
            for (int x = 0; x < w; x++)
            {
                row += luma[y * w + x];
                sum[(y + 1) * (w + 1) + x + 1] = sum[y * (w + 1) + x + 1] + row;
            }
        }
        int rad = Math.Max(4, Math.Min(w, h) / 16);
        var dark = new bool[w * h];
        for (int y = 0; y < h; y++)
        {
            int y0 = Math.Max(0, y - rad), y1 = Math.Min(h, y + rad + 1);
            for (int x = 0; x < w; x++)
            {
                int x0 = Math.Max(0, x - rad), x1 = Math.Min(w, x + rad + 1);
                long s = sum[y1 * (w + 1) + x1] - sum[y0 * (w + 1) + x1] - sum[y1 * (w + 1) + x0] + sum[y0 * (w + 1) + x0];
                long area = (long)(y1 - y0) * (x1 - x0);
                dark[y * w + x] = luma[y * w + x] * area * 10 < s * 9;
            }
        }
        return dark;
    }

    readonly record struct Pt(double X, double Y);
    sealed record Finder(double X, double Y, double Module) { public int Count { get; set; } = 1; }

    static double Dist(Pt a, Pt b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    static bool Ratio(ReadOnlySpan<int> c)
    {
        int total = c[0] + c[1] + c[2] + c[3] + c[4];
        if (total < 7) return false;
        double m = total / 7.0, v = m * 0.7;
        return Math.Abs(c[0] - m) < v && Math.Abs(c[1] - m) < v && Math.Abs(c[2] - 3 * m) < 3 * v && Math.Abs(c[3] - m) < v && Math.Abs(c[4] - m) < v;
    }

    static List<Finder> FindFinders(bool[] dark, int w, int h)
    {
        var found = new List<Finder>();
        var starts = new int[w + 1];
        var lengths = new int[w + 1];
        Span<int> c = stackalloc int[5];
        for (int y = 0; y < h; y++)
        {
            // the row's runs; a window of five starting with a dark one is a candidate
            int runs = 0;
            for (int x = 0; x < w;)
            {
                int x0 = x;
                bool d = dark[y * w + x];
                while (x < w && dark[y * w + x] == d) x++;
                starts[runs] = x0; lengths[runs] = x - x0; runs++;
            }
            int first = dark[y * w] ? 0 : 1;
            for (int i = first; i + 4 < runs; i += 2)
            {
                for (int k = 0; k < 5; k++) c[k] = lengths[i + k];
                if (Ratio(c)) Candidate(dark, w, h, starts[i + 2] + c[2] / 2.0, y, c[0] + c[1] + c[2] + c[3] + c[4], found);
            }
        }
        return found;
    }

    static void Candidate(bool[] dark, int w, int h, double cx, int y, int across, List<Finder> found)
    {
        if (CrossCheck(dark, w, h, (int)cx, y, false, across * 2) is not { } vertical) return;
        double fy = vertical.Centre;
        if (CrossCheck(dark, w, h, (int)cx, (int)fy, true, across * 2) is not { } horizontal) return;
        double fx = horizontal.Centre;
        double module = (across + vertical.Total + horizontal.Total) / 21.0;
        for (int i = 0; i < found.Count; i++)
        {
            var f = found[i];
            if (Math.Abs(f.X - fx) < module * 2 && Math.Abs(f.Y - fy) < module * 2 && Math.Abs(f.Module - module) < module)
            {
                int n = f.Count;
                found[i] = new Finder((f.X * n + fx) / (n + 1), (f.Y * n + fy) / (n + 1), (f.Module * n + module) / (n + 1)) { Count = n + 1 };
                return;
            }
        }
        found.Add(new Finder(fx, fy, module));
    }

    /// <summary>Checks the 1:1:3:1:1 pattern through (<paramref name="x"/>, <paramref name="y"/>), across or down; returns the
    /// centre of its middle run along that line and the pattern's length.</summary>
    static (double Centre, double Total)? CrossCheck(bool[] dark, int w, int h, int x, int y, bool across, int max)
    {
        if (x < 0 || x >= w || y < 0 || y >= h || !dark[y * w + x]) return null;
        int dx = across ? 1 : 0, dy = across ? 0 : 1;
        bool In(int i) { int px = x + dx * i, py = y + dy * i; return px >= 0 && px < w && py >= 0 && py < h; }
        bool At(int i) => In(i) && dark[(y + dy * i) * w + x + dx * i];
        Span<int> c = stackalloc int[5];
        int k = 0;
        while (At(-k)) { c[2]++; k++; }
        while (In(-k) && !At(-k) && c[1] <= max) { c[1]++; k++; }
        while (At(-k) && c[0] <= max) { c[0]++; k++; }
        int back = c[2]; // dark pixels from the start point back to the middle run's first one, inclusive
        k = 1;
        while (At(k)) { c[2]++; k++; }
        while (In(k) && !At(k) && c[3] <= max) { c[3]++; k++; }
        while (At(k) && c[4] <= max) { c[4]++; k++; }
        if (c[0] == 0 || c[1] == 0 || c[3] == 0 || c[4] == 0 || !Ratio(c)) return null;
        // the middle run spans [start - back + 1, start - back + c[2]]: its centre
        double centre = (across ? x : y) - back + 1 + c[2] / 2.0;
        return (centre, c[0] + c[1] + c[2] + c[3] + c[4]);
    }

    /// <summary>Triples of finders that could be one code's (top-left, top-right, bottom-left, module size), best first.</summary>
    static IEnumerable<(Pt Tl, Pt Tr, Pt Bl, double Module)> Triples(List<Finder> all)
    {
        var f = all.OrderByDescending(x => x.Count).Take(10).ToArray();
        var list = new List<(double Score, Pt, Pt, Pt, double)>();
        for (int i = 0; i < f.Length; i++)
            for (int j = i + 1; j < f.Length; j++)
                for (int k = j + 1; k < f.Length; k++)
                {
                    var (a, b, c) = (f[i], f[j], f[k]);
                    double ms = (a.Module + b.Module + c.Module) / 3;
                    if (Math.Max(a.Module, Math.Max(b.Module, c.Module)) > 1.6 * Math.Min(a.Module, Math.Min(b.Module, c.Module))) continue;
                    var p = new[] { new Pt(a.X, a.Y), new Pt(b.X, b.Y), new Pt(c.X, c.Y) };
                    // the corner is opposite the longest side
                    double ab = Dist(p[0], p[1]), bc = Dist(p[1], p[2]), ca = Dist(p[2], p[0]);
                    int corner = bc >= ab && bc >= ca ? 0 : ca >= ab && ca >= bc ? 1 : 2;
                    var tl = p[corner];
                    var o1 = p[(corner + 1) % 3];
                    var o2 = p[(corner + 2) % 3];
                    double l1 = Dist(tl, o1), l2 = Dist(tl, o2), hyp = Dist(o1, o2);
                    if (l1 < 14 * ms || l2 < 14 * ms) continue;
                    double legs = Math.Abs(l1 - l2) / Math.Max(l1, l2), right = Math.Abs(hyp * hyp - l1 * l1 - l2 * l2) / (hyp * hyp);
                    if (legs > 0.3 || right > 0.3) continue;
                    // top-right is clockwise from bottom-left as seen in the picture (y down)
                    double cross = (o1.X - tl.X) * (o2.Y - tl.Y) - (o1.Y - tl.Y) * (o2.X - tl.X);
                    var (tr, bl) = cross > 0 ? (o1, o2) : (o2, o1);
                    list.Add((legs + right - (a.Count + b.Count + c.Count) * 0.01, tl, tr, bl, ms));
                }
        foreach (var t in list.OrderBy(t => t.Score)) yield return (t.Item2, t.Item3, t.Item4, t.Item5);
    }

    /// <summary>Module grids for a code of <paramref name="dim"/> modules whose finder centres are at the three points: the
    /// fourth corner from the bottom-right alignment pattern (version 2 up; the best few places that look like one, as a tilted
    /// code moves it from where the parallelogram puts it), then the parallelogram's corner itself.</summary>
    static IEnumerable<bool[,]> Samples(bool[] dark, int w, int h, Pt tl, Pt tr, Pt bl, int dim, double module)
    {
        double far = dim - 3.5;
        var br = new Pt(tr.X + bl.X - tl.X, tr.Y + bl.Y - tl.Y);
        if (dim >= 25)
        {
            double a = dim - 6.5;
            var affine = Homography.From([(3.5, 3.5), (far, 3.5), (3.5, far), (far, far)], [tl, tr, bl, br]);
            if (affine != null)
                foreach (var found in FindAlignments(dark, w, h, affine.Map(a, a), module))
                    if (Sample(dark, w, h, Homography.From([(3.5, 3.5), (far, 3.5), (3.5, far), (a, a)], [tl, tr, bl, found]), dim) is { } g)
                        yield return g;
        }
        if (Sample(dark, w, h, Homography.From([(3.5, 3.5), (far, 3.5), (3.5, far), (far, far)], [tl, tr, bl, br]), dim) is { } plain)
            yield return plain;
    }

    /// <summary>The module grid through a module-to-picture map (each module's centre pixel; null if one is off the picture).</summary>
    static bool[,]? Sample(bool[] dark, int w, int h, Homography? map, int dim)
    {
        if (map == null) return null;
        var g = new bool[dim, dim];
        for (int r = 0; r < dim; r++)
            for (int c = 0; c < dim; c++)
            {
                var p = map.Map(c + 0.5, r + 0.5);
                int px = (int)Math.Floor(p.X), py = (int)Math.Floor(p.Y);
                if (px < 0 || px >= w || py < 0 || py >= h) return null;
                g[r, c] = dark[py * w + px];
            }
        return g;
    }

    /// <summary>Up to four places near <paramref name="guess"/> (within six modules) that look most like an alignment pattern's
    /// centre (dark centre, light ring, dark ring), best first.</summary>
    static List<Pt> FindAlignments(bool[] dark, int w, int h, Pt guess, double module)
    {
        int reach = (int)Math.Ceiling(module * 6);
        var scored = new List<(double Score, Pt At)>();
        for (int dy = -reach; dy <= reach; dy++)
            for (int dx = -reach; dx <= reach; dx++)
            {
                double x = guess.X + dx, y = guess.Y + dy;
                if (!Dark(x, y)) continue;
                double score = 0;
                for (int k = 0; k < 8; k++)
                {
                    double ang = k * Math.PI / 4, cs = Math.Cos(ang), sn = Math.Sin(ang);
                    double ring = k % 2 == 0 ? 1 : Math.Sqrt(2);
                    if (!Dark(x + cs * module * ring, y + sn * module * ring)) score++;
                    if (Dark(x + cs * module * 2 * ring, y + sn * module * 2 * ring)) score++;
                }
                if (score < 13) continue;
                scored.Add((score - Math.Sqrt(dx * dx + dy * dy) / (module * 12), new Pt(x, y))); // nearer the guess wins a tie
            }
        var best = new List<Pt>();
        foreach (var (_, at) in scored.OrderByDescending(s => s.Score))
        {
            if (best.Any(b => Dist(b, at) < module * 1.5)) continue;
            best.Add(at);
            if (best.Count == 4) break;
        }
        return best;

        bool Dark(double x, double y)
        {
            int px = (int)Math.Floor(x), py = (int)Math.Floor(y);
            return px >= 0 && px < w && py >= 0 && py < h && dark[py * w + px];
        }
    }

    /// <summary>A projective map from module coordinates to picture coordinates, through four point pairs.</summary>
    sealed class Homography
    {
        readonly double[] _h;
        Homography(double[] h) { _h = h; }

        public Pt Map(double u, double v)
        {
            double d = _h[6] * u + _h[7] * v + 1;
            return new Pt((_h[0] * u + _h[1] * v + _h[2]) / d, (_h[3] * u + _h[4] * v + _h[5]) / d);
        }

        public static Homography? From((double U, double V)[] from, Pt[] to)
        {
            var m = new double[8, 9];
            for (int i = 0; i < 4; i++)
            {
                var (u, v) = from[i];
                double x = to[i].X, y = to[i].Y;
                double[] r1 = [u, v, 1, 0, 0, 0, -u * x, -v * x, x];
                double[] r2 = [0, 0, 0, u, v, 1, -u * y, -v * y, y];
                for (int k = 0; k < 9; k++) { m[2 * i, k] = r1[k]; m[2 * i + 1, k] = r2[k]; }
            }
            for (int col = 0; col < 8; col++)
            {
                int pivot = col;
                for (int r = col + 1; r < 8; r++) if (Math.Abs(m[r, col]) > Math.Abs(m[pivot, col])) pivot = r;
                if (Math.Abs(m[pivot, col]) < 1e-12) return null;
                if (pivot != col) for (int k = 0; k < 9; k++) (m[col, k], m[pivot, k]) = (m[pivot, k], m[col, k]);
                for (int r = 0; r < 8; r++)
                {
                    if (r == col) continue;
                    double f = m[r, col] / m[col, col];
                    if (f == 0) continue;
                    for (int k = col; k < 9; k++) m[r, k] -= f * m[col, k];
                }
            }
            var h = new double[8];
            for (int i = 0; i < 8; i++) h[i] = m[i, 8] / m[i, i];
            return new Homography(h);
        }
    }
}
