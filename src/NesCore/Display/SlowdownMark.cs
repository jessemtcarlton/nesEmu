namespace NesCore.Display;

/// <summary>
/// The slowdown indicator (<see cref="Pacing.SlowdownMonitor"/>): a small red square at the visible picture's top left, painted
/// into the picture itself so it follows every scale, filter and CRT curvature. Shared by the desktop and Android renderers.
/// </summary>
public static class SlowdownMark
{
    /// <summary>The switch's name in every app's menu (one name: the desktop menus, Android and the manual).</summary>
    public const string MenuText = "Slowdown indicator (a red mark when the emulation slows down)";
    /// <summary>The switch's description.</summary>
    public const string MenuTip = "A red mark at the top left whenever the emulation slowed down or dropped time.";
    /// <summary>Size of the mark in game pixels.</summary>
    public const int Size = 3;
    /// <summary>Its colour as 0xAARRGGBB.</summary>
    public const uint Argb = 0xFFFF2020;

    /// <summary>
    /// Where the mark goes in a picture buffer of <paramref name="w"/> x <paramref name="h"/> whose pixel (0, 0) is the game pixel
    /// (<paramref name="originX"/>, <paramref name="originY"/>) with <paramref name="sx"/> x <paramref name="sy"/> buffer pixels per
    /// game pixel: at the visible (uncropped) game pixel that shows at the screen's top left, clipped to the buffer. That is the
    /// picture's first pixel, or for a turned picture (<see cref="DisplayOptions.Rotation"/>) the corner the turn brings there.
    /// </summary>
    public static IntRect Rect(int w, int h, DisplayOptions o, int originX, int originY, double sx, double sy)
    {
        ArgumentNullException.ThrowIfNull(o);
        int q = o.QuarterTurns;
        // the corner of the console's picture that a turn brings to the screen's top left: right for 180 and 270 degrees, bottom for 90 and 180
        bool right = q is 2 or 3, bottom = q is 1 or 2;
        int gx = right ? o.CropLeft + o.CroppedWidth - Size : o.CropLeft, gy = bottom ? o.CropTop + o.CroppedHeight - Size : o.CropTop;
        int x0 = Math.Clamp((int)((gx - originX) * sx), 0, w), y0 = Math.Clamp((int)((gy - originY) * sy), 0, h);
        int x1 = Math.Min(w, x0 + (int)Math.Ceiling(Size * sx)), y1 = Math.Min(h, y0 + (int)Math.Ceiling(Size * sy));
        return new IntRect(x0, y0, x1 - x0, y1 - y0);
    }

    /// <summary>Paints the mark into a buffer of w x h covering the whole 256x240 frame (any scale).</summary>
    public static void Paint(uint[] buf, int w, int h, DisplayOptions o, uint color = Argb)
    {
        ArgumentNullException.ThrowIfNull(buf);
        var r = Rect(w, h, o, 0, 0, w / (double)Ppu.Width, h / (double)Ppu.Height);
        for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++) buf[y * w + x] = color;
    }
}
