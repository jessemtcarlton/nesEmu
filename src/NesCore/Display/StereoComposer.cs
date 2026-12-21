using NesCore.Systems;

namespace NesCore.Display;

/// <summary>
/// Turns two eye pictures into one picture for a flat screen (<see cref="StereoView"/>). The Virtual Boy core composes its frame
/// with it; the hosts compose the shutter-glasses games' eyes with it when a 3-D view is chosen.
/// </summary>
public static class StereoComposer
{
    /// <summary>Width of the composed picture for eye pictures <paramref name="eyeWidth"/> wide.</summary>
    public static int Width(StereoView view, int eyeWidth) => view is StereoView.SideBySide or StereoView.CrossEye ? 2 * eyeWidth : eyeWidth;

    /// <summary>
    /// Composes <paramref name="left"/> and <paramref name="right"/> (<paramref name="width"/> x <paramref name="height"/> each,
    /// 0xAARRGGBB) into <paramref name="picture"/> (rows of <see cref="Width"/>). The anaglyph is a half-colour one: the left eye's
    /// brightness in red, the right eye's green and blue as they are (the red / cyan filters pass them); with
    /// <paramref name="redMonochrome"/> (the Virtual Boy) each eye's brightness is its red channel, so its right eye shows in cyan.
    /// </summary>
    public static void Compose(ReadOnlySpan<uint> left, ReadOnlySpan<uint> right, int width, int height, StereoView view,
        bool redMonochrome, Span<uint> picture)
    {
        int n = width * height;
        if (width <= 0 || height <= 0 || left.Length < n || right.Length < n || picture.Length < Width(view, width) * height)
            throw new ArgumentException("The pictures are smaller than their size says.");
        switch (view)
        {
            case StereoView.LeftEye:
                left[..n].CopyTo(picture);
                break;
            case StereoView.SideBySide:
            case StereoView.CrossEye:
            {
                var first = view == StereoView.SideBySide ? left : right;
                var second = view == StereoView.SideBySide ? right : left;
                for (int y = 0; y < height; y++)
                {
                    first.Slice(y * width, width).CopyTo(picture.Slice(2 * y * width, width));
                    second.Slice(y * width, width).CopyTo(picture.Slice((2 * y + 1) * width, width));
                }
                break;
            }
            default:
                for (int i = 0; i < n; i++)
                {
                    uint l = left[i], r = right[i];
                    uint red = redMonochrome ? l >> 16 & 0xFF : Luma(l);
                    uint cyan = redMonochrome ? (r >> 16 & 0xFF) * 0x0101u : r & 0xFFFF;
                    picture[i] = 0xFF000000u | red << 16 | cyan;
                }
                break;
        }
    }

    /// <summary>Composes a stereo core's last eye pictures in <paramref name="view"/> into <paramref name="picture"/>; returns the
    /// composed width (height: <see cref="IStereoCore.EyeHeight"/>).</summary>
    public static int Compose(IStereoCore core, StereoView view, Span<uint> picture)
    {
        ArgumentNullException.ThrowIfNull(core);
        int w = core.EyeWidth, h = core.EyeHeight;
        Compose(core.EyePicture(StereoEye.Left), core.EyePicture(StereoEye.Right), w, h, view, core.EyesAreRedMonochrome, picture);
        return Width(view, w);
    }

    /// <summary>Rec. 601 luma (0-255) of a 0xAARRGGBB pixel.</summary>
    public static uint Luma(uint argb) => ((argb >> 16 & 0xFF) * 299 + (argb >> 8 & 0xFF) * 587 + (argb & 0xFF) * 114 + 500) / 1000;
}
