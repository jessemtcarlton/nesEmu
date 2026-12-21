namespace NesCore.Vr;

/// <summary>
/// Where the quads of the VR scene go: the game's screen in front of the head (OpenXR quad layers face +Z of their pose and are
/// centred on it, so a quad at -distance along the head's forward faces the viewer), the TV frame just behind it, a dim back wall
/// further behind for the dim room. World-locked: placed from the head's pose at the start or the last recentre, turned only
/// about the vertical axis (the screen stays upright when the head was tilted); head-locked: fixed in the view space.
/// </summary>
public static class VrLayout
{
    /// <summary>How far behind the picture the frame quad sits (it is drawn first, so the picture covers its opening).</summary>
    public const double FrameGap = 0.002;
    /// <summary>The dim room's back wall: this far behind the screen, this many times its size.</summary>
    public const double WallGap = 1.5, WallScale = 4;

    /// <summary>The screen's pose: in the reference (local) space from <paramref name="head"/> when world-locked, in the view
    /// space when head-locked.</summary>
    public static VrPose Screen(VrSettings s, VrPose head)
    {
        ArgumentNullException.ThrowIfNull(s);
        if (s.HeadLocked) return VrPose.FromYaw(0, 0, s.Height, -s.Distance);
        double yaw = head.Yaw;
        // straight ahead along the yaw, at the head's height plus the setting
        double x = head.X - Math.Sin(yaw) * s.Distance, z = head.Z - Math.Cos(yaw) * s.Distance;
        return VrPose.FromYaw(yaw, x, head.Y + s.Height, z);
    }

    /// <summary>The screen quad's size for a picture of <paramref name="aspect"/> (width / height).</summary>
    public static (double W, double H) ScreenSize(VrSettings s, double aspect)
    {
        ArgumentNullException.ThrowIfNull(s);
        aspect = double.IsFinite(aspect) && aspect > 0.1 ? Math.Min(aspect, 10) : 4.0 / 3;
        return (s.ScreenWidth, s.ScreenWidth / aspect);
    }

    /// <summary>
    /// The frame quad for a frame image <paramref name="imageW"/> x <paramref name="imageH"/> whose picture area is
    /// (<paramref name="picX"/>, <paramref name="picY"/>, <paramref name="picW"/>, <paramref name="picH"/>) pixels, around a
    /// screen quad <paramref name="screenW"/> x <paramref name="screenH"/> at <paramref name="screen"/>: its pose and size.
    /// </summary>
    public static (VrPose Pose, double W, double H) Frame(VrPose screen, double screenW, double screenH, int imageW, int imageH, int picX, int picY, int picW, int picH)
    {
        double sx = screenW / Math.Max(1, picW), sy = screenH / Math.Max(1, picH);
        double w = imageW * sx, h = imageH * sy;
        // the picture's centre relative to the image's centre, in metres (image y runs down, the quad's y up)
        double dx = (imageW / 2.0 - (picX + picW / 2.0)) * sx, dy = -(imageH / 2.0 - (picY + picH / 2.0)) * sy;
        var (x, y, z) = screen.Transform(dx, dy, -FrameGap);
        return (screen with { X = x, Y = y, Z = z }, w, h);
    }

    /// <summary>The dim room's back wall behind the screen.</summary>
    public static (VrPose Pose, double W, double H) Wall(VrPose screen, double screenW, double screenH)
    {
        var (x, y, z) = screen.Transform(0, 0, -WallGap);
        return (screen with { X = x, Y = y, Z = z }, screenW * WallScale, screenH * WallScale);
    }
}
