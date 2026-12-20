namespace VbCore;

/// <summary>How the two eyes' pictures of the Virtual Boy become one picture on a flat screen (a host option, not emulated
/// state).</summary>
public enum VbDisplayMode
{
    /// <summary>Red / cyan glasses: the left eye in red, the right eye in green and blue, added (384x224).</summary>
    Anaglyph = 0,
    /// <summary>The left eye only, in shades of red on black (384x224).</summary>
    LeftEye = 1,
    /// <summary>Left eye picture, then right eye picture, side by side for parallel viewing (768x224).</summary>
    SideBySide = 2,
    /// <summary>Right eye picture, then left eye picture, for cross-eyed viewing (768x224).</summary>
    CrossEye = 3,
}
