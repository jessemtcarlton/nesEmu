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

    /// <summary>Handheld frames: console pixels across and down the picture, for the LCD's pixel grid (0 for a TV).</summary>
    public int CellsX { get; init; }
    /// <summary>Handheld frames: console pixels down the picture (see <see cref="CellsX"/>).</summary>
    public int CellsY { get; init; }
    /// <summary>Handheld frames: a monochrome LCD whose gaps between pixels show its lightest shade (0xRRGGBB, the Game Boy
    /// palette's: the picture is tinted by the palette already, the frame adds no tint of its own); 0 = a colour LCD, dark gaps.</summary>
    public uint LcdLight { get; init; }
    /// <summary>Handheld frames: a backlit LCD (<see cref="DisplayOptions.HandheldBacklight"/>).</summary>
    public bool Backlit { get; init; }
    /// <summary>Handheld frames: the plastic (<see cref="DisplayOptions.HandheldShell"/>).</summary>
    public HandheldShell Shell { get; init; }
    /// <summary>Handheld frames: the view shows the top (or middle) of the console, the rest runs past the view's edge (a
    /// portrait handheld in a landscape view, a wide one in a portrait view), so the picture can be larger.</summary>
    public bool CloseUp { get; init; }

    /// <summary>A plugin platform's frame: the <see cref="Systems.ConsoleSystem"/> value of the platform whose painter draws it
    /// (0 for the app's own frames), so two platforms' frames of the same size are not taken for each other.</summary>
    public int Owner { get; init; }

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
