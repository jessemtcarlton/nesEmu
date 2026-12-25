namespace NesCore;

/// <summary>
/// Hardcore mode refuses the rewind hold, on every host (desktop, Android). The first held frame says so once, not on each
/// frame the button stays down: a host calls <see cref="Notice"/> each frame and reports the refusal when it returns true.
/// </summary>
public static class RewindRefusal
{
    /// <summary>True on the first frame of a hold in hardcore mode; <paramref name="said"/> remembers the hold until it is released.</summary>
    public static bool Notice(bool held, bool hardcore, ref bool said)
    {
        if (!(held && hardcore)) { said = false; return false; }
        if (said) return false;
        said = true;
        return true;
    }
}
