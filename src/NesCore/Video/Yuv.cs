namespace NesCore.Video;

/// <summary>
/// RGB to Y'CbCr 4:2:0 (what H.264 encoders take), limited range (16-235 / 16-240), with the BT.709 matrix: the colours the
/// recordings signal in their stream. Chroma is the average of each 2x2 block. Integer maths, 8-bit coefficients.
/// </summary>
public static class Yuv
{
    /// <summary>
    /// Converts a <paramref name="width"/> x <paramref name="height"/> picture (0xAARRGGBB, rows of <paramref name="width"/>; both
    /// even) into planes: luma rows of <paramref name="yStride"/> bytes, and chroma rows of <paramref name="uvStride"/> bytes with
    /// U and V <paramref name="uvPixelStride"/> bytes apart from one sample to the next. NV12 is one interleaved plane: U at
    /// offset 0 and V at offset 1 of the same span, pixel stride 2; I420 has separate planes, pixel stride 1.
    /// </summary>
    public static void ToYuv420(ReadOnlySpan<uint> argb, int width, int height, Span<byte> y, int yStride,
        Span<byte> u, Span<byte> v, int uvStride, int uvPixelStride)
    {
        if ((width | height) < 0 || (width & 1) != 0 || (height & 1) != 0) throw new ArgumentException("width and height must be even");
        if (argb.Length < width * height) throw new ArgumentException("picture too small", nameof(argb));
        int cw = width / 2, ch = height / 2;
        if (y.Length < (height - 1) * yStride + width) throw new ArgumentException("luma plane too small", nameof(y));
        long uvNeed = (long)(ch - 1) * uvStride + (long)(cw - 1) * uvPixelStride + 1;
        if (u.Length < uvNeed || v.Length < uvNeed) throw new ArgumentException("chroma plane too small");
        for (int row = 0; row < height; row++)
        {
            var src = argb.Slice(row * width, width);
            var dst = y.Slice(row * yStride, width);
            for (int x = 0; x < width; x++)
            {
                uint c = src[x];
                int r = (int)(c >> 16) & 0xFF, g = (int)(c >> 8) & 0xFF, b = (int)c & 0xFF;
                dst[x] = (byte)(((47 * r + 157 * g + 16 * b + 128) >> 8) + 16);
            }
        }
        for (int cy = 0; cy < ch; cy++)
        {
            var r0 = argb.Slice(cy * 2 * width, width);
            var r1 = argb.Slice((cy * 2 + 1) * width, width);
            int o = cy * uvStride;
            for (int cx = 0; cx < cw; cx++, o += uvPixelStride)
            {
                uint a = r0[cx * 2], b2 = r0[cx * 2 + 1], c = r1[cx * 2], d = r1[cx * 2 + 1];
                int r = (int)(((a >> 16) & 0xFF) + ((b2 >> 16) & 0xFF) + ((c >> 16) & 0xFF) + ((d >> 16) & 0xFF) + 2) >> 2;
                int g = (int)(((a >> 8) & 0xFF) + ((b2 >> 8) & 0xFF) + ((c >> 8) & 0xFF) + ((d >> 8) & 0xFF) + 2) >> 2;
                int bl = (int)((a & 0xFF) + (b2 & 0xFF) + (c & 0xFF) + (d & 0xFF) + 2) >> 2;
                u[o] = (byte)(((-26 * r - 86 * g + 112 * bl + 128) >> 8) + 128);
                v[o] = (byte)(((112 * r - 102 * g - 10 * bl + 128) >> 8) + 128);
            }
        }
    }

    /// <summary>NV12 (luma plane, then interleaved U/V) into one buffer of <c>width * height * 3 / 2</c> bytes.</summary>
    public static void ToNv12(ReadOnlySpan<uint> argb, int width, int height, Span<byte> dst)
    {
        int ySize = width * height;
        if (dst.Length < ySize * 3 / 2) throw new ArgumentException("NV12 buffer too small", nameof(dst));
        var uv = dst.Slice(ySize);
        ToYuv420(argb, width, height, dst, width, uv, uv.Slice(1), width, 2);
    }

    /// <summary>One limited-range BT.709 Y'CbCr sample back to RGB (0xFFRRGGBB): for the tests that decode a recording.</summary>
    public static uint ToRgb(int y, int u, int v)
    {
        double yy = (y - 16) * 255.0 / 219, cb = (u - 128) * 255.0 / 224, cr = (v - 128) * 255.0 / 224;
        double r = yy + 1.5748 * cr, g = yy - 0.1873 * cb - 0.4681 * cr, b = yy + 1.8556 * cb;
        static uint C(double x) => (uint)Math.Clamp((int)Math.Round(x), 0, 255);
        return 0xFF000000u | (C(r) << 16) | (C(g) << 8) | C(b);
    }
}
