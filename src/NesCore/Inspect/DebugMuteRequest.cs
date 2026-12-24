namespace NesCore.Inspect;

/// <summary>
/// The sound-channel boxes a debug panel's user has set, and what the core is given for them. A request made while the mutes are
/// refused (hardcore or netplay) is cleared at once, whatever the boxes were before, so the boxes never carry a request across the
/// restriction; <see cref="Applied"/> says when the user should be told, once per restricted period. Kept apart from the views so the
/// rule is tested without one.
/// </summary>
public sealed class DebugMuteRequest
{
    /// <summary>Channels the user has muted (bit per channel).</summary>
    public int Mute;
    /// <summary>The soloed channel (bit per channel); a solo mutes every other channel.</summary>
    public int Solo;

    bool _noticed;

    /// <summary>
    /// The mask to give the core for the current boxes under the given restriction. <paramref name="notify"/> is set on the first
    /// refused request of a restricted period (the caller shows the notice on its own thread).
    /// </summary>
    // Called on the emulation thread under EmuLock (Capture) while the UI thread writes Mute and Solo without a lock. A tap that
    // lands between the two is seen on the next call; a tap refused now is cleared before the core gets it, so no outcome is wrong.
    public int Applied(bool restricted, out bool notify)
    {
        bool allowed = DebugMutes.MayMute(restricted, false);
        notify = false;
        if (allowed) { _noticed = false; return Solo != 0 ? ~Solo & 0x3F : Mute & 0x3F; }
        if (Mute != 0 || Solo != 0)
        {
            Mute = 0; Solo = 0;
            if (!_noticed) { _noticed = true; notify = true; }
        }
        return 0;
    }
}
