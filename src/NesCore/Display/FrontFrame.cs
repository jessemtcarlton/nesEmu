namespace NesCore.Display;

/// <summary>
/// The hosts' front buffer is always 256x240 with rows of 256 pixels (what the renderers, filters and TV frames are built for). A
/// smaller console picture (the Game Boy's 160x144) goes into its top-left corner and <see cref="DisplayOptions.ForSource(int, int, NesCore.Systems.ConsoleSystem)"/>
/// tells the renderers to show only that part. One column right of it and one row below it repeat its edge, so bilinear filters
/// sampling just past the picture see the picture, not black.
/// </summary>
public static class FrontFrame
{
    /// <summary>Copies a <paramref name="width"/> x <paramref name="height"/> picture (rows of <paramref name="width"/>) into
    /// <paramref name="front"/>, a 256x240 array of 4-byte pixels (int or uint).</summary>
    public static void Copy(uint[] picture, int width, int height, Array front)
    {
        ArgumentNullException.ThrowIfNull(picture);
        ArgumentNullException.ThrowIfNull(front);
        const int Stride = Ppu.Width;
        if (width == Stride && height == Ppu.Height) { Buffer.BlockCopy(picture, 0, front, 0, Stride * Ppu.Height * 4); return; }
        width = Math.Min(width, Stride); height = Math.Min(height, Ppu.Height);
        if (width <= 0 || height <= 0 || picture.Length < width * height) return;
        for (int y = 0; y < height; y++)
        {
            Buffer.BlockCopy(picture, y * width * 4, front, y * Stride * 4, width * 4);
            if (width < Stride) Buffer.BlockCopy(picture, (y * width + width - 1) * 4, front, (y * Stride + width) * 4, 4);
        }
        if (height < Ppu.Height) Buffer.BlockCopy(front, (height - 1) * Stride * 4, front, height * Stride * 4, Math.Min(width + 1, Stride) * 4);
    }

    /// <summary>
    /// A picture up to twice the 256x240 frame (the Super NES's 512-pixel hi-res lines, its 448 / 478 interlaced lines) at the
    /// front's size: <paramref name="width"/> above 256 averages each pair of pixels, <paramref name="height"/> above 240 each pair
    /// of lines (two pixels side by side are what a TV blends them into: pseudo hi-res transparency keeps its look); a Mega Drive
    /// 320-pixel line is narrowed (<see cref="CopyNarrow"/>). Returns the
    /// height of the result (rows of 256 pixels in <paramref name="dest"/>, 256x240 long; the edge is repeated as in
    /// <see cref="Copy"/>).
    /// </summary>
    public static int CopyHalf(ReadOnlySpan<uint> picture, int width, int height, Span<uint> dest)
    {
        const int Stride = Ppu.Width;
        if (width > Stride && width < 2 * Stride) return CopyNarrow(picture, width, height, dest); // the Mega Drive's 320-pixel mode
        bool hx = width > Stride, hy = height > Ppu.Height;
        int w = hx ? width / 2 : width, h = hy ? height / 2 : height;
        w = Math.Min(w, Stride); h = Math.Min(h, Ppu.Height);
        if (w <= 0 || h <= 0 || picture.Length < width * height || dest.Length < Stride * Ppu.Height) return 0;
        for (int y = 0; y < h; y++)
        {
            var r0 = picture.Slice((hy ? 2 * y : y) * width, width);
            var r1 = hy ? picture.Slice((2 * y + 1) * width, width) : r0;
            var d = dest.Slice(y * Stride, Stride);
            for (int x = 0; x < w; x++)
            {
                uint v = hx ? Avg(r0[2 * x], r0[2 * x + 1]) : r0[x];
                if (hy) v = Avg(v, hx ? Avg(r1[2 * x], r1[2 * x + 1]) : r1[x]);
                d[x] = v;
            }
            if (w < Stride) d[w] = d[w - 1];
        }
        if (h < Ppu.Height) dest.Slice((h - 1) * Stride, Math.Min(w + 1, Stride)).CopyTo(dest.Slice(h * Stride));
        return h;
    }

    /// <summary>
    /// The same picture at twice the front's resolution for the renderers' HD path (scale 2): <paramref name="dest"/> is 512x480
    /// with rows of 512; a 256-pixel line is doubled across, a non-interlaced frame's lines are doubled down. The picture fills
    /// its top-left 512 x 2h; returns 2h.
    /// </summary>
    public static int CopyDouble(ReadOnlySpan<uint> picture, int width, int height, Span<uint> dest)
    {
        const int Stride = Ppu.Width * 2, Rows = Ppu.Height * 2;
        bool dx = width <= Ppu.Width, dy = height <= Ppu.Height;
        int h2 = Math.Min(dy ? height * 2 : height, Rows);
        if (width <= 0 || height <= 0 || width > Stride || picture.Length < width * height || dest.Length < Stride * Rows) return 0;
        for (int y = 0; y < h2; y++)
        {
            var s = picture.Slice((dy ? y / 2 : y) * width, width);
            var d = dest.Slice(y * Stride, Stride);
            if (dx) for (int x = 0; x < width; x++) d[2 * x] = d[2 * x + 1] = s[x];
            else s.CopyTo(d);
        }
        return h2;
    }

    /// <summary>Widest picture <see cref="SqueezeWide"/> takes (the Virtual Boy's two eyes side by side).</summary>
    public const int MaxWideWidth = Ppu.Width * 3;
    /// <summary>Scale of <see cref="SqueezeWide"/>'s HD picture: <see cref="MaxWideWidth"/> x 720, rows of <see cref="MaxWideWidth"/>.</summary>
    public const int WideScale = 3;

    /// <summary>
    /// A picture wider than the front (257 to <see cref="MaxWideWidth"/> pixels, at most 240 lines: the Virtual Boy's 384 or 768 x
    /// 224) squeezed into <paramref name="front"/> (256x240, rows of 256): each front pixel averages the console pixels it covers,
    /// the edge repeated as in <see cref="Copy"/>; the renderers draw it <see cref="DisplayOptions.SourceStretch"/> times wider.
    /// <paramref name="hd"/> (empty: skipped) gets the exact picture at <see cref="WideScale"/>x the front's size (768 x 720, rows
    /// of 768): every console pixel 768 / <paramref name="width"/> columns wide and 3 lines high, so a renderer drawing the HD
    /// picture over the front's 256-pixel area shows every console pixel. Returns the height (0 when the sizes do not fit).
    /// </summary>
    public static int SqueezeWide(ReadOnlySpan<uint> picture, int width, int height, Span<uint> front, Span<uint> hd)
    {
        const int Stride = Ppu.Width, HdStride = MaxWideWidth;
        if (width <= Stride || width > MaxWideWidth || height <= 0 || height > Ppu.Height || picture.Length < width * height
            || front.Length < Stride * Ppu.Height) return 0;
        for (int y = 0; y < height; y++)
        {
            var src = picture.Slice(y * width, width);
            var d = front.Slice(y * Stride, Stride);
            for (int x = 0; x < Stride; x++)
            {
                // console pixels [x * width / 256, (x + 1) * width / 256) in 1/256ths: whole ones and the two partial edges
                int a = x * width, b = a + width;
                int r = 0, g = 0, bl = 0, wsum = 0;
                for (int sx = a / Stride; sx * Stride < b && sx < width; sx++)
                {
                    int w = Math.Min(b, (sx + 1) * Stride) - Math.Max(a, sx * Stride);
                    if (w <= 0) continue;
                    uint v = src[sx];
                    r += (int)(v >> 16 & 0xFF) * w; g += (int)(v >> 8 & 0xFF) * w; bl += (int)(v & 0xFF) * w; wsum += w;
                }
                d[x] = 0xFF000000u | (uint)(r / wsum) << 16 | (uint)(g / wsum) << 8 | (uint)(bl / wsum);
            }
        }
        if (height < Ppu.Height) front.Slice((height - 1) * Stride, Stride).CopyTo(front.Slice(height * Stride));
        if (hd.Length >= HdStride * Ppu.Height * WideScale)
            for (int y = 0; y < height * WideScale; y++)
            {
                var src = picture.Slice(y / WideScale * width, width);
                var d = hd.Slice(y * HdStride, HdStride);
                for (int x = 0; x < HdStride; x++) d[x] = src[x * width / HdStride];
            }
        return height;
    }

    /// <summary>
    /// A narrow picture's own HD picture (<paramref name="hd"/>, rows of <paramref name="width"/>, as many rows as it holds: a
    /// Game &amp; Watch unit's artwork at <see cref="WideScale"/>x a console picture of at most 256 columns) into
    /// <paramref name="dest"/>, rows of <see cref="MaxWideWidth"/> as <see cref="SqueezeWide"/>'s: at the top-left, as the console
    /// picture sits in the front, so a renderer drawing <see cref="MaxWideWidth"/> / 256 HD texels per front pixel shows it at
    /// its own aspect. The last column and the last row are repeated once so filtering at the edges does not blend in what lies
    /// beside them; the rest of <paramref name="dest"/> is cleared, so no earlier picture is left in it. Returns the picture's
    /// size (0 x 0, <paramref name="dest"/> untouched, when the sizes do not fit).
    /// </summary>
    public static (int W, int H) PlaceNarrowHd(ReadOnlySpan<uint> hd, int width, Span<uint> dest)
    {
        const int HdStride = MaxWideWidth, HdRows = Ppu.Height * WideScale;
        int height = width <= 0 ? 0 : hd.Length / width;
        if (width <= 0 || width > HdStride || height <= 0 || height > HdRows || dest.Length < HdStride * HdRows) return (0, 0);
        for (int y = 0; y < height; y++)
        {
            var row = dest.Slice(y * HdStride, HdStride);
            hd.Slice(y * width, width).CopyTo(row);
            if (width < HdStride)
            {
                row[width] = hd[(y * width) + width - 1];
                row[(width + 1)..].Clear();
            }
        }
        if (height < HdRows)
        {
            dest.Slice((height - 1) * HdStride, HdStride).CopyTo(dest.Slice(height * HdStride, HdStride));
            dest[((height + 1) * HdStride)..(HdStride * HdRows)].Clear();
        }
        return (width, height);
    }

    /// <summary>
    /// A core's own high-resolution picture (<see cref="Systems.IHiResPictureCore"/>: <paramref name="width"/> x
    /// <paramref name="height"/>, <paramref name="scale"/> times a console picture of at most 256 x 240) into
    /// <paramref name="dest"/>, the renderers' HD picture at that scale (rows of 256 x <paramref name="scale"/>, 240 x
    /// <paramref name="scale"/> rows): at the top-left, as the console picture sits in the front, the last column and row repeated
    /// once as in <see cref="Copy"/> and the rest cleared. Returns false (<paramref name="dest"/> untouched) when the sizes do not fit.
    /// </summary>
    public static bool PlaceHiRes(ReadOnlySpan<uint> picture, int width, int height, int scale, Span<uint> dest)
    {
        int stride = Ppu.Width * scale, rows = Ppu.Height * scale;
        if (scale is < 2 or > 4 || width <= 0 || height <= 0 || width > stride || height > rows || picture.Length < width * height
            || dest.Length < stride * rows) return false;
        for (int y = 0; y < height; y++)
        {
            var row = dest.Slice(y * stride, stride);
            picture.Slice(y * width, width).CopyTo(row);
            if (width < stride)
            {
                row[width] = picture[y * width + width - 1];
                row[(width + 1)..].Clear();
            }
        }
        if (height < rows)
        {
            dest.Slice((height - 1) * stride, stride).CopyTo(dest.Slice(height * stride, stride));
            dest[((height + 1) * stride)..(stride * rows)].Clear();
        }
        return true;
    }

    /// <summary>The console picture back from <see cref="SqueezeWide"/>'s HD picture (<paramref name="hd"/>, rows of
    /// <see cref="MaxWideWidth"/>): <paramref name="width"/> x <paramref name="height"/>, every console pixel exactly (raw
    /// screenshots).</summary>
    public static uint[] FromWideHd(ReadOnlySpan<uint> hd, int width, int height)
    {
        const int HdStride = MaxWideWidth;
        width = Math.Clamp(width, 1, MaxWideWidth); height = Math.Clamp(height, 1, Ppu.Height);
        var px = new uint[width * height];
        if (hd.Length < HdStride * height * WideScale) return px;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++) px[y * width + x] = hd[y * WideScale * HdStride + (x * HdStride + width - 1) / width];
        return px;
    }

    /// <summary>
    /// A Mega Drive or PC Engine picture at the front's size: a 320-pixel line is narrowed to 256 (each front pixel the area-weighted mean of the
    /// 1.25 source pixels it covers: the 320-pixel mode fills the same width of a TV as the 256-pixel one; any other width alike, such as the PC Engine's 342 and 512), a 256-pixel line is
    /// copied, and a double-resolution interlaced frame (448 / 480 lines) has each pair of lines averaged. Returns the height of the
    /// result (rows of 256 in <paramref name="dest"/>, edges repeated as in <see cref="Copy"/>).
    /// </summary>
    public static int CopyNarrow(ReadOnlySpan<uint> picture, int width, int height, Span<uint> dest)
    {
        const int Stride = Ppu.Width;
        if (width <= Stride) return CopyHalf(picture, width, height, dest);
        bool hy = height > Ppu.Height;
        int h = Math.Min(hy ? height / 2 : height, Ppu.Height);
        if (h <= 0 || picture.Length < width * height || dest.Length < Stride * Ppu.Height) return 0;
        for (int y = 0; y < h; y++)
        {
            var r0 = picture.Slice((hy ? 2 * y : y) * width, width);
            var r1 = hy ? picture.Slice((2 * y + 1) * width, width) : r0;
            var d = dest.Slice(y * Stride, Stride);
            for (int x = 0; x < Stride; x++)
            {
                // front pixel x covers source [x * width / 256, (x + 1) * width / 256): in 1/256ths of a source pixel, the
                // whole ones and the two partial edges (320 wide: 1.25 source pixels; any width, such as the PC Engine's 342 and 512, the Game &
                // Watch's 288 and the Virtual Boy's 384, the same way)
                int a = x * width, end = a + width;
                int r = 0, g = 0, b = 0;
                for (int sx = a / Stride; sx * Stride < end && sx < width; sx++)
                {
                    int take = Math.Min(end, (sx + 1) * Stride) - Math.Max(a, sx * Stride);
                    if (take <= 0) continue;
                    uint v = hy ? Avg(r0[sx], r1[sx]) : r0[sx];
                    r += (int)(v >> 16 & 0xFF) * take; g += (int)(v >> 8 & 0xFF) * take; b += (int)(v & 0xFF) * take;
                }
                d[x] = 0xFF000000u | (uint)(r / width) << 16 | (uint)(g / width) << 8 | (uint)(b / width);
            }
        }
        if (h < Ppu.Height) dest.Slice((h - 1) * Stride, Stride).CopyTo(dest.Slice(h * Stride));
        return h;
    }

    /// <summary>
    /// A Mega Drive picture for the renderers' HD path at its own resolution: <paramref name="dest"/> has rows of
    /// <paramref name="width"/> (320: 1.25 texels per front pixel across) and <see cref="HdRows"/> rows (240, or 480 for a
    /// double-resolution interlaced frame: 1 or 2 texels per front line); rows below the picture repeat its last one.
    /// </summary>
    public static void CopyWide(ReadOnlySpan<uint> picture, int width, int height, Span<uint> dest)
    {
        int rows = HdRows(height);
        if (width <= 0 || height <= 0 || picture.Length < width * height || dest.Length < width * rows) return;
        int h = Math.Min(height, rows);
        picture[..(width * h)].CopyTo(dest);
        for (int y = h; y < rows; y++) picture.Slice((h - 1) * width, width).CopyTo(dest.Slice(y * width, width));
    }

    /// <summary>
    /// A wide picture's own high-resolution picture (<see cref="Systems.IHiResPictureCore"/>: the PlayStation's, <paramref name="width"/>
    /// x <paramref name="height"/>, <paramref name="scale"/> times a picture shown through <see cref="CopyWide"/>'s HD picture) into
    /// <paramref name="dest"/> as that HD picture at the scale: rows of <paramref name="width"/>, <see cref="HdRows"/> of the
    /// console's height times <paramref name="scale"/> rows, the last row repeated to the end as <see cref="CopyWide"/> does.
    /// Returns the rows (0, <paramref name="dest"/> untouched, when the sizes do not fit).
    /// </summary>
    public static int CopyHiResWide(ReadOnlySpan<uint> picture, int width, int height, int scale, Span<uint> dest)
    {
        if (scale < 1 || width <= 0 || height <= 0 || height % scale != 0 || picture.Length < width * height) return 0;
        int rows = HdRows(height / scale) * scale;
        if (dest.Length < width * rows || height > rows) return 0;
        picture[..(width * height)].CopyTo(dest);
        for (int y = height; y < rows; y++) picture.Slice((height - 1) * width, width).CopyTo(dest.Slice(y * width, width));
        return rows;
    }

    /// <summary>Rows of the HD picture <see cref="CopyWide"/> makes for a picture <paramref name="height"/> high: 240 or 480.</summary>
    public static int HdRows(int height) => height > Ppu.Height ? Ppu.Height * 2 : Ppu.Height;

    static uint Avg(uint a, uint b) => ((a & 0xFEFEFEFEu) >> 1) + ((b & 0xFEFEFEFEu) >> 1) + (a & b & 0x01010101u);
}
