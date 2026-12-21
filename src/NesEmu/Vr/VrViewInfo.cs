using NesCore.Display;

namespace NesEmu;

/// <summary>
/// How the window shows the picture, as the headset needs it (from the drawn display options): the part of the front buffer
/// shown (front pixels: <see cref="CropX"/>, <see cref="CropY"/>, <see cref="CropW"/>, <see cref="CropH"/>), its shown width /
/// height, and the width / height of one console pixel for the eye pictures of a stereo core.
/// </summary>
public sealed record VrViewInfo(int CropX, int CropY, int CropW, int CropH, double MonoAspect, double StereoPixelAspect)
{
    /// <summary>The NES's full picture at 4:3, and square eye pixels, until the window says otherwise.</summary>
    public static readonly VrViewInfo Default = new(0, 0, 256, 240, 4.0 / 3, 1);

    /// <summary>From the drawn options of the running console (<paramref name="shownWidth"/>: console pixels across the shown
    /// picture, the host's FrameSource width).</summary>
    public static VrViewInfo From(DisplayOptions o, int shownWidth)
    {
        ArgumentNullException.ThrowIfNull(o);
        int x = o.CropLeft, y = o.CropTop, w = Math.Max(1, o.CroppedWidth), h = Math.Max(1, o.CroppedHeight);
        double pa = DisplayGeometry.PixelAspect(o);
        double mono = w * pa / h;
        double stereo = pa * o.SourceWidth / Math.Max(1, shownWidth);
        return new VrViewInfo(x, y, w, h, mono, stereo);
    }
}
