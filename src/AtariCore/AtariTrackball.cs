namespace AtariCore;

/// <summary>
/// Atari's Trak-Ball (CX-22 for the 2600, CX-80 for the computers) on a joystick port. In its joystick mode it pushes the
/// direction the ball rolls; in its trackball mode the four direction lines carry two quadrature-like signals (the pinout the
/// Atari interface pages give: Up = X direction, Down = X motion, Left = Y direction, Right = Y motion; the motion line toggles
/// once per count, the direction line holds the way the ball rolls: high = down for Y as the Atari 8-bit FAQ says, high =
/// right for X, unverified). A frame's movement is spread evenly over the frame's lines, so a game polling the lines sees the
/// toggles at their pace.
/// </summary>
public static class AtariTrackball
{
    /// <summary>The counts the ball has rolled by line <paramref name="line"/> of a frame of <paramref name="lines"/> lines that
    /// started at <paramref name="start"/> and rolls <paramref name="delta"/> in all.</summary>
    public static int Progress(int start, int delta, int line, int lines) =>
        start + (int)((long)delta * Math.Clamp(line, 0, lines) / Math.Max(1, lines));

    /// <summary>The port's pushed directions (bit 0 up, 1 down, 2 left, 3 right; 1 = the line pulled low) in trackball mode at
    /// a line: the X / Y counts so far and the directions they roll (<paramref name="right"/>, <paramref name="down"/>).</summary>
    public static int NativeBits(int countX, bool right, int countY, bool down)
    {
        int b = 0;
        if (!right) b |= 1;             // Up: X direction, high = right
        if ((countX & 1) != 0) b |= 2;  // Down: X motion
        if (!down) b |= 4;              // Left: Y direction, high = down
        if ((countY & 1) != 0) b |= 8;  // Right: Y motion
        return b;
    }

    /// <summary>The pushed directions in joystick mode: the way the ball rolled this frame (down is positive
    /// <paramref name="dy"/>).</summary>
    public static int JoystickBits(int dx, int dy)
    {
        int b = 0;
        if (dy < 0) b |= 1;
        if (dy > 0) b |= 2;
        if (dx < 0) b |= 4;
        if (dx > 0) b |= 8;
        return b;
    }
}
