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

    /// <summary>
    /// A Mega Drive or PC Engine picture at the front's size: a 320-pixel line (or the PC Engine's 342 / 512) is narrowed to 256 (each front pixel the area-weighted mean of the
    /// 1.25 source pixels it covers: the 320-pixel mode fills the same width of a TV as the 256-pixel one), a 256-pixel line is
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
                // front pixel x covers source [x * w / 256, (x + 1) * w / 256): in 256ths of a source pixel, w of them starting
                // at x * w (320: 1.25 source pixels; the PC Engine's 342 and 512 likewise)
                int q0 = width * x, end = q0 + width;
                int r = 0, g = 0, b = 0;
                for (int q = q0; q < end;)
                {
                    int sx = q >> 8, take = Math.Min(end, (sx + 1) * 256) - q;
                    uint v = hy ? Avg(r0[sx], r1[sx]) : r0[sx];
                    r += (int)(v >> 16 & 0xFF) * take; g += (int)(v >> 8 & 0xFF) * take; b += (int)(v & 0xFF) * take;
                    q += take;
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

    /// <summary>Rows of the HD picture <see cref="CopyWide"/> makes for a picture <paramref name="height"/> high: 240 or 480.</summary>
    public static int HdRows(int height) => height > Ppu.Height ? Ppu.Height * 2 : Ppu.Height;

    static uint Avg(uint a, uint b) => ((a & 0xFEFEFEFEu) >> 1) + ((b & 0xFEFEFEFEu) >> 1) + (a & b & 0x01010101u);
}
