namespace NesCore.Display;

/// <summary>
/// Where things are in a view with a TV frame (view pixels): the picture, the screen opening around it (the glass, with a
/// narrow dark tube border) and the TV body. <see cref="Unit"/> is the opening height: every part of a frame is sized in it.
/// </summary>
public readonly record struct TvFrameLayout(bool Valid, IntRect Picture, IntRect Opening, float BodyX, float BodyY, float BodyW, float BodyH, float Unit)
{
    /// <summary>
    /// Curvature of the picture under the glass (<see cref="DisplayGeometry.CrtWarpAmount"/> for the curved CRT filter, else 0):
    /// the screen opening and the picture's rounded corners follow the same barrel curve, so the curved picture fills the
    /// opening without gaps or overflow. Part of the layout, so a change makes a new frame image.
    /// </summary>
    public float Warp { get; init; }

    /// <summary>The curved tube is on its side (<see cref="DisplayOptions.VerticalScan"/>): its curve is turned a quarter, as
    /// <see cref="DisplayGeometry.CrtWarp"/> turns it. Only set with a <see cref="Warp"/>.</summary>
    public bool VerticalTube { get; init; }

    /// <summary>The glass layer over the picture (<see cref="DisplayOptions.TvGlass"/>): off leaves the picture's pixels alone.</summary>
    public bool Glass { get; init; }

    /// <summary>
    /// The slowdown indicator's square inside the screen: inset from the picture's corner so the curved CRT picture and the
    /// rounded glass do not hide it. <paramref name="size"/> is in game pixels, <paramref name="croppedH"/> the console pixels down the picture
    /// (<see cref="DisplayGeometry.ScreenRows"/>).
    /// </summary>
    public IntRect AlertRect(int size, int croppedH)
    {
        double px = Picture.H / (double)Math.Max(1, croppedH);
        int inset = (int)Math.Round(Picture.H * 0.035), s = Math.Max(2, (int)Math.Ceiling(size * px));
        return new IntRect(Picture.X + inset, Picture.Y + inset, s, s);
    }
}
