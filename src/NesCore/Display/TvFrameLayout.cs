namespace NesCore.Display;

/// <summary>
/// Where things are in a view with a TV frame (view pixels): the picture, the screen opening around it (the glass, with a
/// narrow dark tube border) and the TV body. <see cref="Unit"/> is the opening height: every part of a frame is sized in it.
/// </summary>
public readonly record struct TvFrameLayout(bool Valid, IntRect Picture, IntRect Opening, float BodyX, float BodyY, float BodyW, float BodyH, float Unit)
{
    /// <summary>
    /// The slowdown indicator's square inside the screen: inset from the picture's corner so the curved CRT picture and the
    /// rounded glass do not hide it. <paramref name="size"/> is in game pixels, <paramref name="croppedH"/> the picture's source height.
    /// </summary>
    public IntRect AlertRect(int size, int croppedH)
    {
        double px = Picture.H / (double)Math.Max(1, croppedH);
        int inset = (int)Math.Round(Picture.H * 0.035), s = Math.Max(2, (int)Math.Ceiling(size * px));
        return new IntRect(Picture.X + inset, Picture.Y + inset, s, s);
    }
}
