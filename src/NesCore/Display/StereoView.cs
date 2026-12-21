namespace NesCore.Display;

/// <summary>How a console's two eye pictures become one picture on a flat screen (a host setting, not emulated state).</summary>
public enum StereoView
{
    /// <summary>Red / cyan glasses: the left eye in red, the right eye in green and blue.</summary>
    Anaglyph = 0,
    /// <summary>The left eye only (no glasses, no flicker).</summary>
    LeftEye = 1,
    /// <summary>Left eye picture, then right eye picture, side by side for parallel viewing (twice as wide).</summary>
    SideBySide = 2,
    /// <summary>Right eye picture, then left eye picture, for cross-eyed viewing (twice as wide).</summary>
    CrossEye = 3,
}
