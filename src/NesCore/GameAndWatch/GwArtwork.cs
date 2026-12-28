using System.Buffers.Binary;

namespace NesCore.GameAndWatch;

/// <summary>
/// A Game &amp; Watch unit's picture made of the user's .mgw pictures and a <see cref="GwArtMap"/>: the background with the
/// lit elements over it, each as dark as the share of the frame its segments were driven. Built once when the game starts:
/// every picture is decoded and resampled to the two sizes drawn (the console picture, at most 768 x 240, and the HD picture
/// the renderers show over it, 3 times as high and 768 wide, or 3 times as wide for a narrow one), so a frame is a copy of the background and a blend of the lit
/// elements, without allocation. The pictures stay in memory only; nothing is written anywhere.
/// </summary>
public sealed class GwArtwork
{
    /// <summary>Widest HD picture (the renderers' wide-picture HD buffer, FrontFrame.MaxWideWidth): a wide console picture's HD
    /// width (<see cref="HdPictureWidth"/>).</summary>
    public const int HdWidth = 768;
    /// <summary>The HD picture's lines per console picture line.</summary>
    public const int HdScale = 3;
    /// <summary>Highest console picture (the front buffer's lines).</summary>
    public const int MaxHeight = 240;

    /// <summary>The map drawn.</summary>
    public GwArtMap Map { get; }
    /// <summary>Where the pictures came from (the .mgw's path or name).</summary>
    public string Source { get; }
    /// <summary>Console picture width.</summary>
    public int Width { get; }
    /// <summary>Console picture height (at most <see cref="MaxHeight"/>).</summary>
    public int Height { get; }
    /// <summary>HD picture height (<see cref="Height"/> * <see cref="HdScale"/>).</summary>
    public int HdHeight => Height * HdScale;
    /// <summary>HD picture width: <see cref="HdWidth"/> for a console picture wider than <see cref="NarrowArtwork"/> (squeezed into
    /// the front buffer, FrontFrame.SqueezeWide), else <see cref="Width"/> * <see cref="HdScale"/> (shown at its own aspect, as
    /// the front buffer's left <see cref="Width"/> columns are).</summary>
    public int HdPictureWidth => Width > NarrowArtwork ? HdWidth : Width * HdScale;
    /// <summary>Items of the map whose pictures the package lacks (not drawn).</summary>
    public IReadOnlyList<string> Missing => _missing;

    readonly uint[] _backLow, _backHd;
    readonly Element[] _elements;
    readonly List<string> _missing = [];

    /// <summary>A picture resampled to one of the drawn sizes: its rectangle there and its pixels (0xAARRGGBB, alpha = coverage).</summary>
    sealed record Layer(int X, int Y, int W, int H, uint[] Px);

    /// <summary>A map item with its layers at both sizes (ten of each for a digit, one per glyph; null where a glyph is missing).</summary>
    sealed record Element(GwArtMap.Item Item, Layer?[] Low, Layer?[] Hd);

    /// <summary>The lit 7-segment patterns (bit 0 = a .. bit 6 = g) of the digits 0-9, with the variants games use (6 and 9 with
    /// or without their tail, 7 with or without f).</summary>
    static readonly (int Pattern, int Digit)[] DigitPatterns =
    [
        (0x3F, 0), (0x06, 1), (0x5B, 2), (0x4F, 3), (0x66, 4), (0x6D, 5), (0x7D, 6), (0x7C, 6), (0x07, 7), (0x27, 7),
        (0x7F, 8), (0x6F, 9), (0x67, 9),
    ];

    GwArtwork(GwArtMap map, string source, int w, int h, uint[] backLow, uint[] backHd, Element[] elements, List<string> missing, long layerPixels)
    {
        Map = map; Source = source; Width = w; Height = h; _backLow = backLow; _backHd = backHd; _elements = elements; _missing = missing;
        LayerPixels = layerPixels;
    }

    /// <summary>The console picture's size for a background of <paramref name="w"/> x <paramref name="h"/>: its aspect, at most
    /// <see cref="MaxHeight"/> high and <see cref="HdWidth"/> wide.</summary>
    public static (int W, int H) PictureSize(int w, int h)
    {
        int ph = Math.Min(MaxHeight, h);
        int pw = (int)Math.Round(w * (double)ph / h);
        if (pw > HdWidth) { pw = HdWidth; ph = Math.Max(1, (int)Math.Round(h * (double)HdWidth / w)); }
        return (Math.Max(1, pw), ph);
    }

    /// <summary>Most pixels one <see cref="Build"/> decodes in all (32 Mpx: a real map's pictures add up to about 1 Mpx).</summary>
    public const long MaxDecodedPixels = 32L * 1024 * 1024;
    /// <summary>Most pixels the resampled layers one <see cref="Build"/> keeps may have in all (8 Mpx): each layer is sized by the
    /// background's scale, not by the picture's bytes, so a tiny package of many items could otherwise keep gigabytes.</summary>
    public const long MaxLayerPixels = 8L * 1024 * 1024;
    /// <summary>The widest console picture shown as it is (the front buffer's 256 pixels): its HD picture is 3 times its size,
    /// not <see cref="HdWidth"/> wide.</summary>
    public const int NarrowArtwork = 256;

    /// <summary>The pixels of the layers kept (the backgrounds and every element's resampled pictures).</summary>
    public long LayerPixels { get; }
    /// <summary>Whether an HD picture is drawn (<see cref="HdPictureWidth"/> x <see cref="HdHeight"/>).</summary>
    public bool HasHd => _backHd.Length > 0;

    /// <summary>Builds the artwork of <paramref name="map"/> from the package <paramref name="mgw"/>. Throws
    /// <see cref="InvalidDataException"/> when the background is missing, a picture is damaged or too big, the pictures
    /// together exceed <see cref="MaxDecodedPixels"/> or the layers kept <see cref="MaxLayerPixels"/>.</summary>
    public static GwArtwork Build(GwArtMap map, MgwArchive mgw, string source)
    {
        ArgumentNullException.ThrowIfNull(map);
        ArgumentNullException.ThrowIfNull(mgw);
        // each picture is decoded when needed and dropped once resampled, so at most one is held at a time; the total decoded is
        // capped so a package of many huge (empty) pictures cannot take the memory
        long decoded = 0;
        RlePicture? Picture(string name)
        {
            var bytes = mgw.Get(name);
            if (bytes == null) return null;
            // the size from the header, checked before the pixels are allocated (Decode checks the header itself)
            // (a size past MaxSide is left to Decode, which refuses it with a message naming the size)
            int pw = bytes.Length >= 4 ? BinaryPrimitives.ReadUInt16BigEndian(bytes) : 0, ph = bytes.Length >= 4 ? BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(2)) : 0;
            long size = pw <= RlePicture.MaxSide && ph <= RlePicture.MaxSide ? (long)pw * ph : 0;
            if (decoded + size > MaxDecodedPixels) throw new InvalidDataException($"The package's pictures are too big together (over {MaxDecodedPixels / (1024 * 1024)} Mpx).");
            decoded += size;
            return RlePicture.Decode(bytes);
        }
        var back = Picture(map.Background) ?? throw new InvalidDataException($"The package has no {map.Background}.");
        var (w, h) = PictureSize(back.Width, back.Height);
        int hdH = h * HdScale, hdW = w > NarrowArtwork ? HdWidth : w * HdScale;
        double lx = w / (double)back.Width, ly = h / (double)back.Height;
        double hx = hdW / (double)back.Width, hy = hdH / (double)back.Height;
        long kept = 0;   // the layer pixels kept, counted by Resample before it allocates
        var backLow = Flatten(Resample(back, 0, 0, lx, ly, w, h, true, ref kept), w, h);
        var backHd = Flatten(Resample(back, 0, 0, hx, hy, hdW, hdH, true, ref kept), hdW, hdH);
        var missing = new List<string>();
        var elements = new List<Element>();
        foreach (var item in map.Items)
        {
            if (item.Kind == GwArtMap.ItemKind.None) continue;   // mapped, but nothing to draw
            int glyphs = item.Kind == GwArtMap.ItemKind.Digit ? 10 : 1;
            var low = new Layer?[glyphs];
            var hd = new Layer?[glyphs];
            for (int g = 0; g < glyphs; g++)
            {
                string name = item.Kind == GwArtMap.ItemKind.Digit ? item.Picture.Replace("#", g.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal) : item.Picture;
                var p = Picture(name);
                if (p == null) { missing.Add(name); continue; }
                low[g] = Resample(p, item.X, item.Y, lx, ly, w, h, false, ref kept);
                hd[g] = Resample(p, item.X, item.Y, hx, hy, hdW, hdH, false, ref kept);
            }
            elements.Add(new Element(item, low, hd));
        }
        return new GwArtwork(map, source, w, h, backLow, backHd, [.. elements], missing, kept);
    }

    /// <summary>Finds and builds the artwork for the program ROM with CRC32 <paramref name="crc"/>: each built-in map for it in
    /// turn, its package opened by <paramref name="open"/> (the .mgw's file name; null = not there). Null when no map exists or
    /// no package was found or usable; <paramref name="status"/> says which, for the user.</summary>
    public static GwArtwork? Find(uint crc, IReadOnlyList<string> buttons, Func<string, (Stream Stream, string Where)?> open, out string status)
    {
        ArgumentNullException.ThrowIfNull(open);
        var maps = GwArtMap.For(crc, buttons).ToList();
        if (maps.Count == 0) { status = "No artwork map for this game: the segment grid is shown."; return null; }
        string? problem = null;
        foreach (var map in maps)
        {
            var found = open(map.Mgw);
            if (found is not { } f) continue;
            try
            {
                using (f.Stream)
                {
                    var art = Build(map, MgwArchive.Read(f.Stream), f.Where);
                    status = $"Artwork from {Path.GetFileName(f.Where)}.";
                    return art;
                }
            }
            catch (Exception e) when (e is InvalidDataException or IOException)
            {
                problem = $"{map.Mgw} could not be used ({e.Message}): the segment grid is shown.";
            }
        }
        status = problem ?? $"No {maps[0].Mgw} found in the artwork folders: the segment grid is shown.";
        return null;
    }

    /// <summary>Draws a frame: <paramref name="low"/> (<see cref="Width"/> x <see cref="Height"/>) and <paramref name="hd"/>
    /// (<see cref="HdPictureWidth"/> x <see cref="HdHeight"/>; empty = skipped) get the background and every lit element.
    /// <paramref name="levels"/>: each segment's share of the frame it was on, 0..<paramref name="max"/>;
    /// <paramref name="buttons"/>: the buttons held.</summary>
    public void Compose(ReadOnlySpan<byte> levels, int max, uint buttons, Span<uint> low, Span<uint> hd)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(max);
        _backLow.CopyTo(low);
        bool withHd = HasHd && hd.Length >= _backHd.Length;
        if (withHd) _backHd.CopyTo(hd);
        foreach (var e in _elements)
        {
            int level = LevelOf(e.Item, levels, max, buttons, out int glyph);
            if (level <= 0) continue;
            if (e.Low[glyph] is { } l) Blend(low, Width, Height, l, level, max);
            if (withHd && e.Hd[glyph] is { } h) Blend(hd, HdPictureWidth, HdHeight, h, level, max);
        }
    }

    /// <summary>How lit an item is (0..max) and which of its glyphs shows.</summary>
    static int LevelOf(GwArtMap.Item item, ReadOnlySpan<byte> levels, int max, uint buttons, out int glyph)
    {
        glyph = 0;
        switch (item.Kind)
        {
            case GwArtMap.ItemKind.Always: return max;
            case GwArtMap.ItemKind.Button: return (buttons & (uint)item.Button) != 0 ? max : 0;
            case GwArtMap.ItemKind.Segment:
            {
                int lv = 0;
                foreach (int s in item.Segments)
                    if (s < levels.Length) lv = Math.Max(lv, levels[s]);
                return Math.Min(lv, max);
            }
            default:
            {
                // a digit: the pattern of the segments on for at least half the frame picks the glyph
                int pattern = 0, lv = 0;
                for (int i = 0; i < 7; i++)
                {
                    int s = item.Segments[i];
                    int v = s < levels.Length ? levels[s] : 0;
                    if (v * 2 >= max && v > 0) { pattern |= 1 << i; lv = Math.Max(lv, v); }
                }
                foreach (var (p, d) in DigitPatterns)
                    if (p == pattern) { glyph = d; return Math.Min(lv, max); }
                return 0;
            }
        }
    }

    /// <summary>Lays <paramref name="layer"/> over <paramref name="dest"/> (rows of <paramref name="w"/>): each pixel mixed by its
    /// coverage times level / max.</summary>
    static void Blend(Span<uint> dest, int w, int h, Layer layer, int level, int max)
    {
        int full = 255 * max;
        for (int y = 0; y < layer.H; y++)
        {
            int dy = layer.Y + y;
            if ((uint)dy >= (uint)h) continue;
            int src = y * layer.W;
            int row = dy * w;
            for (int x = 0; x < layer.W; x++)
            {
                uint c = layer.Px[src + x];
                int k = (int)(c >> 24) * level;
                if (k == 0) continue;
                int dx = layer.X + x;
                if ((uint)dx >= (uint)w) continue;
                uint d = dest[row + dx];
                int keep = full - k;
                uint r = (uint)(((((int)(d >> 16) & 0xFF) * keep) + (((int)(c >> 16) & 0xFF) * k)) / full);
                uint g = (uint)(((((int)(d >> 8) & 0xFF) * keep) + (((int)(c >> 8) & 0xFF) * k)) / full);
                uint b = (uint)((((int)(d & 0xFF) * keep) + ((int)(c & 0xFF) * k)) / full);
                dest[row + dx] = 0xFF000000u | (r << 16) | (g << 8) | b;
            }
        }
    }

    /// <summary>A layer covering the whole picture, on black where it is transparent (the background's rounded corners).</summary>
    static uint[] Flatten(Layer l, int w, int h)
    {
        var px = new uint[w * h];
        for (int i = 0; i < px.Length && i < l.Px.Length; i++)
        {
            uint c = l.Px[i];
            int a = (int)(c >> 24);
            uint r = (uint)(((int)(c >> 16) & 0xFF) * a / 255), g = (uint)(((int)(c >> 8) & 0xFF) * a / 255), b = (uint)((int)(c & 0xFF) * a / 255);
            px[i] = 0xFF000000u | (r << 16) | (g << 8) | b;
        }
        return px;
    }

    /// <summary>
    /// Resamples picture <paramref name="p"/>, placed with its top-left at (<paramref name="ox"/>, <paramref name="oy"/>) on the
    /// background, to a picture <paramref name="sx"/> x <paramref name="sy"/> times the background's size (<paramref name="tw"/>
    /// x <paramref name="th"/>): a tent filter as wide as one source pixel or one target pixel, whichever is larger, so it
    /// interpolates when enlarging and averages when reducing. Colours are weighted by coverage; outside the picture is
    /// transparent, or the edge repeated when <paramref name="clamp"/> (the background).
    /// </summary>
    static Layer Resample(RlePicture p, double ox, double oy, double sx, double sy, int tw, int th, bool clamp, ref long kept)
    {
        double rx = Math.Max(1, 1 / sx), ry = Math.Max(1, 1 / sy);
        int x0 = clamp ? 0 : Math.Max(0, (int)Math.Floor(((ox - rx) * sx) - 1));
        int x1 = clamp ? tw : Math.Min(tw, (int)Math.Ceiling(((ox + p.Width + rx) * sx) + 1));
        int y0 = clamp ? 0 : Math.Max(0, (int)Math.Floor(((oy - ry) * sy) - 1));
        int y1 = clamp ? th : Math.Min(th, (int)Math.Ceiling(((oy + p.Height + ry) * sy) + 1));
        int w = Math.Max(0, x1 - x0), h = Math.Max(0, y1 - y0);
        if (kept + ((long)w * h) > MaxLayerPixels) throw new InvalidDataException($"The map's pictures are too big together once scaled (over {MaxLayerPixels / (1024 * 1024)} Mpx).");
        kept += (long)w * h;
        var cols = Taps(x0, w, ox, sx, rx, p.Width, clamp);
        var rows = Taps(y0, h, oy, sy, ry, p.Height, clamp);
        var px = new uint[w * h];
        for (int y = 0; y < h; y++)
        {
            var (ri, rw) = rows[y];
            for (int x = 0; x < w; x++)
            {
                var (ci, cw) = cols[x];
                double sw = 0, sa = 0, sr = 0, sg = 0, sb = 0;
                for (int j = 0; j < ri.Length; j++)
                    for (int i = 0; i < ci.Length; i++)
                    {
                        double wt = rw[j] * cw[i];
                        sw += wt;
                        if (ri[j] < 0 || ci[i] < 0) continue;
                        uint c = p.Pixels[(ri[j] * p.Width) + ci[i]];
                        double a = (c >> 24) / 255.0 * wt;
                        if (a == 0) continue;
                        sa += a; sr += ((c >> 16) & 0xFF) * a; sg += ((c >> 8) & 0xFF) * a; sb += (c & 0xFF) * a;
                    }
                if (sa <= 0 || sw <= 0) continue;
                uint alpha = (uint)Math.Clamp(Math.Round(sa / sw * 255), 0, 255);
                if (alpha == 0) continue;
                px[(y * w) + x] = (alpha << 24) | ((uint)Math.Round(sr / sa) << 16) | ((uint)Math.Round(sg / sa) << 8) | (uint)Math.Round(sb / sa);
            }
        }
        return new Layer(x0, y0, w, h, px);
    }

    /// <summary>For each of <paramref name="n"/> target positions from <paramref name="t0"/>: the source pixels it reads (-1 =
    /// outside the picture) and their tent weights.</summary>
    static (int[] Index, double[] Weight)[] Taps(int t0, int n, double origin, double scale, double radius, int length, bool clamp)
    {
        var taps = new (int[], double[])[n];
        var idx = new List<int>();
        var wts = new List<double>();
        for (int t = 0; t < n; t++)
        {
            double u = ((t0 + t + 0.5) / scale) - 0.5 - origin;   // the target pixel's centre in the picture's pixels
            idx.Clear(); wts.Clear();
            for (int s = (int)Math.Ceiling(u - radius); s <= (int)Math.Floor(u + radius); s++)
            {
                double wt = 1 - (Math.Abs(s - u) / radius);
                if (wt <= 0) continue;
                int i = s;
                if (i < 0 || i >= length) i = clamp ? Math.Clamp(i, 0, length - 1) : -1;
                idx.Add(i); wts.Add(wt);
            }
            if (idx.Count == 0) { idx.Add(clamp ? Math.Clamp((int)Math.Round(u), 0, length - 1) : -1); wts.Add(1); }
            taps[t] = ([.. idx], [.. wts]);
        }
        return taps;
    }
}
