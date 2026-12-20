namespace NesCore.Sensors;

/// <summary>
/// Turns a camera frame or an image into the console's luminance picture: the largest centred crop with the target's aspect
/// ratio, averaged down (box filter) to the target size, optionally mirrored (front cameras, so the picture moves like a
/// mirror) and rotated (a phone sensor's orientation). Shared by the desktop webcam, the Android camera and image files.
/// Colour to grey uses V = (2R + 5G + B) / 8, the weighting the Game Boy Camera write-up suggests for its sensor.
/// </summary>
public static class CameraPicture
{
    /// <summary>Grey value of an RGB colour.</summary>
    public static byte Luma(int r, int g, int b) => (byte)((2 * r + 5 * g + b) / 8);

    /// <summary>From 32-bit pixels in memory order B, G, R, A (Windows RGB32 / BGRA), <paramref name="stride"/> bytes per row.</summary>
    public static void FromBgra32(ReadOnlySpan<byte> src, int width, int height, int stride, bool mirror, Span<byte> dest, int destWidth, int destHeight)
    {
        Check(src.Length, width, height, stride, 4, dest, destWidth, destHeight);
        var grey = new byte[width * height];
        for (int y = 0; y < height; y++)
        {
            var row = src.Slice(y * stride, width * 4);
            for (int x = 0; x < width; x++) grey[y * width + x] = Luma(row[x * 4 + 2], row[x * 4 + 1], row[x * 4]);
        }
        FromLuma(grey, width, height, width, 1, mirror, 0, dest, destWidth, destHeight);
    }

    /// <summary>From 0xAARRGGBB pixels (decoded images), row-major without padding.</summary>
    public static void FromArgb(ReadOnlySpan<int> src, int width, int height, bool mirror, Span<byte> dest, int destWidth, int destHeight)
    {
        Check(src.Length, width, height, width, 1, dest, destWidth, destHeight);
        var grey = new byte[width * height];
        for (int i = 0; i < grey.Length; i++)
        {
            int p = src[i];
            grey[i] = Luma(p >> 16 & 0xFF, p >> 8 & 0xFF, p & 0xFF);
        }
        FromLuma(grey, width, height, width, 1, mirror, 0, dest, destWidth, destHeight);
    }

    /// <summary>
    /// From an 8-bit luminance plane (the Y plane of YUV / NV12 frames): <paramref name="rowStride"/> bytes between rows and
    /// <paramref name="pixelStride"/> between pixels. <paramref name="rotation"/> (0, 90, 180, 270 degrees clockwise) turns the
    /// source upright first; <paramref name="mirror"/> then flips it left to right.
    /// </summary>
    public static void FromLuma(ReadOnlySpan<byte> src, int width, int height, int rowStride, int pixelStride, bool mirror, int rotation,
        Span<byte> dest, int destWidth, int destHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelStride, 1);
        Check(src.Length, width, height, rowStride, pixelStride, dest, destWidth, destHeight);
        rotation = ((rotation % 360) + 360) % 360;
        if (rotation % 90 != 0) throw new ArgumentOutOfRangeException(nameof(rotation));
        bool swap = rotation is 90 or 270;
        int uw = swap ? height : width, uh = swap ? width : height; // upright size
        // largest centred crop of the upright picture with the destination's aspect ratio
        int cw = uw, ch = (int)((long)uw * destHeight / destWidth);
        if (ch > uh) { ch = uh; cw = (int)((long)uh * destWidth / destHeight); }
        int ox = (uw - cw) / 2, oy = (uh - ch) / 2;
        for (int dy = 0; dy < destHeight; dy++)
        {
            int y0 = oy + (int)((long)dy * ch / destHeight), y1 = Math.Max(y0 + 1, oy + (int)((long)(dy + 1) * ch / destHeight));
            for (int dx = 0; dx < destWidth; dx++)
            {
                int tx = mirror ? destWidth - 1 - dx : dx;
                int x0 = ox + (int)((long)tx * cw / destWidth), x1 = Math.Max(x0 + 1, ox + (int)((long)(tx + 1) * cw / destWidth));
                long sum = 0;
                for (int uy = y0; uy < y1; uy++)
                    for (int ux = x0; ux < x1; ux++)
                    {
                        // upright (ux, uy) -> source (sx, sy)
                        int sx, sy;
                        switch (rotation)
                        {
                            case 90: sx = uy; sy = height - 1 - ux; break;
                            case 180: sx = width - 1 - ux; sy = height - 1 - uy; break;
                            case 270: sx = width - 1 - uy; sy = ux; break;
                            default: sx = ux; sy = uy; break;
                        }
                        sum += src[sy * rowStride + sx * pixelStride];
                    }
                dest[dy * destWidth + dx] = (byte)(sum / ((long)(x1 - x0) * (y1 - y0)));
            }
        }
    }

    static void Check(int srcLength, int width, int height, int rowStride, int pixelStride, Span<byte> dest, int destWidth, int destHeight)
    {
        if (width <= 0 || height <= 0 || destWidth <= 0 || destHeight <= 0) throw new ArgumentException("Empty picture");
        if ((long)(height - 1) * rowStride + (long)(width - 1) * pixelStride >= srcLength) throw new ArgumentException("Source frame smaller than its size says");
        if (dest.Length < destWidth * destHeight) throw new ArgumentException("Destination too small", nameof(dest));
    }
}
