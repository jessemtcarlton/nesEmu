namespace BeamRacer.Sdk;

/// <summary>
/// A procedural frame around a platform's picture (a handheld's case). The app asks for a layout when the view's size changes,
/// paints the frame once into an image of the whole view and keeps it (never per frame), and draws the picture through the
/// frame's opening. Both calls run on the app's UI or render thread; keep them pure (the same input, the same pixels) and under
/// a few tens of milliseconds at 4K.
/// </summary>
public interface IFramePainter
{
    /// <summary>Where the screen and the case go in a <paramref name="viewWidth"/> x <paramref name="viewHeight"/> view for a
    /// picture of <paramref name="pictureAspect"/> (width / height, as shown); an empty layout when the view is too small for a
    /// frame (the picture is then drawn without one).</summary>
    FrameLayout Layout(int viewWidth, int viewHeight, double pictureAspect);

    /// <summary>Paints the frame into <paramref name="pixels"/> (premultiplied 0xAARRGGBB, rows of <paramref name="width"/>,
    /// cleared to transparent): opaque around the screen, transparent (or a translucent glass) over <paramref name="picture"/>,
    /// the rectangle the app will draw the picture in.</summary>
    void Paint(Span<uint> pixels, int width, int height, FrameLayout layout, PixelRect picture);
}
