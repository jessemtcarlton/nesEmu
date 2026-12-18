namespace NesAndroid;

/// <summary>
/// An on-screen button that can be held or locked on (fast-forward, rewind). Plain C# (no Android types) so NesTest can test it.
/// Positions are relative to the button's centre in button radii, screen axes (y grows downward).
/// <list type="bullet">
/// <item>Hold (as before): a finger that goes down on the button holds it until it lifts or slides off.</item>
/// <item>Lock: the finger that pressed it slides <b>up</b>, more than <see cref="LockDistance"/> radii above the centre (within 45
/// degrees of straight up). The button stays on after the finger lifts. Up is the one way that leads away from every other
/// control in all three layouts (the D-pad, A / B and select / start are all below or beside these buttons), so a thumb that
/// rolls from the button onto the pad, or wobbles while holding it, never locks it.</item>
/// <item>Unlock: press the locked button again. It is then an ordinary hold: lifting the finger (a tap) or sliding it back down
/// off the button releases it; sliding up again keeps it locked. The finger that locked it can also slide back down off the
/// button before lifting.</item>
/// </list>
/// </summary>
public sealed class TouchLatch
{
    /// <summary>How far above the button's centre (radii) the pressing finger must slide to lock it.</summary>
    public const float LockDistance = 1.5f;
    /// <summary>Hit radius in radii (TouchControlsView.HitTest: r^2 * 1.5).</summary>
    public static readonly float HitRadius = MathF.Sqrt(1.5f);

    /// <summary>Stays on without a finger on it.</summary>
    public bool Locked { get; set; }
    /// <summary>Pointer id of the finger that pressed the button and still holds it, or -1.</summary>
    public int Owner { get; private set; } = -1;
    /// <summary>The button is on: held or locked.</summary>
    public bool Active => Owner >= 0 || Locked;

    /// <summary>What a touch event did to the lock (for haptics and the other button's lock).</summary>
    public enum Change { None, Locked, Unlocked }

    static bool OnButton(float dx, float dy) => dx * dx + dy * dy <= HitRadius * HitRadius;
    // the upward cone (within 45 degrees of straight up) where the pressing finger keeps holding on its way to the lock zone
    static bool InCone(float dx, float dy) => dy < 0 && Math.Abs(dx) <= -dy;
    static bool InLockZone(float dx, float dy) => InCone(dx, dy) && -dy >= LockDistance;

    /// <summary>A finger went down at (dx, dy): it presses the button if it landed on it (a press on a locked button turns the
    /// lock into an ordinary hold).</summary>
    public void Down(int id, float dx, float dy)
    {
        if (Owner >= 0 || !OnButton(dx, dy)) return;
        Owner = id;
        Locked = false;
    }

    /// <summary>A finger moved to (dx, dy).</summary>
    public Change Move(int id, float dx, float dy)
    {
        if (id != Owner) return Change.None;
        if (InLockZone(dx, dy))
        {
            if (Locked) return Change.None;
            Locked = true;
            return Change.Locked;
        }
        if (OnButton(dx, dy) || InCone(dx, dy)) return Change.None;
        // slid off the button (not upward): let go, as a held button always did; a lock made by this finger goes with it
        Owner = -1;
        if (!Locked) return Change.None;
        Locked = false;
        return Change.Unlocked;
    }

    /// <summary>A finger lifted: the button stays on only if it is locked.</summary>
    public void Up(int id)
    {
        if (id == Owner) Owner = -1;
    }

    /// <summary>The gesture was cancelled by the system: forget the finger, keep the lock.</summary>
    public void Cancel() => Owner = -1;

    /// <summary>Lets go completely (menu opened, button hidden).</summary>
    public void Release()
    {
        Owner = -1;
        Locked = false;
    }
}
