namespace NesCore.Sensors;

/// <summary>
/// The picture a camera game sees when there is no camera, during netplay, and in headless tests: a fixed, recognisable chart
/// (a grey ramp, four grey bars, a ring and a frame) that survives the camera's 4-shade dithering and shows whether the picture
/// is the right way round (the ramp gets lighter to the right, the bars are darkest on the left, the corner square is top left).
/// </summary>
public static class CameraTestPattern
{
    /// <summary>Fills <paramref name="luminance"/> (<paramref name="width"/> x <paramref name="height"/>, row-major) with the chart.</summary>
    public static void Fill(Span<byte> luminance, int width, int height)
    {
        if (width <= 0 || height <= 0 || luminance.Length < width * height) throw new ArgumentException("Picture buffer too small", nameof(luminance));
        int cx = width / 2, cy = height / 2;
        int r = Math.Min(width, height) * 3 / 10, r2o = r * r, r2i = (r - 4) * (r - 4);
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int v;
                if (y < height / 2) v = x * 255 / Math.Max(1, width - 1);         // ramp, dark to light left to right
                else v = 40 + x * 4 / width * 60;                                  // four bars: 40, 100, 160, 220
                int dx = x - cx, dy = y - cy, d2 = dx * dx + dy * dy;
                if (d2 <= r2o && d2 >= r2i) v = (x + y & 4) == 0 ? 0 : 255;       // checkered ring
                if (x < 3 || y < 3 || x >= width - 3 || y >= height - 3) v = 0;   // frame
                if (x >= 6 && x < 18 && y >= 6 && y < 18) v = 255;                // top-left marker square
                luminance[y * width + x] = (byte)v;
            }
    }
}
