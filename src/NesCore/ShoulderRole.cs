namespace NesCore;

/// <summary>
/// What a pair of controller shoulder buttons does when the running console's pad has no button on them (the NES, Game Boy,
/// Sega 8-bit and the like): the left one of the pair first. Both apps offer it for L1 / R1 and for L2 / R2 (the triggers) in their
/// input settings; a button bound to a game button the console reads, or to a hotkey, keeps that binding instead.
/// </summary>
public enum ShoulderRole
{
    /// <summary>Nothing.</summary>
    None,
    /// <summary>Left: rewind (hold). Right: fast-forward (hold).</summary>
    RewindFastForward,
    /// <summary>Left: load state. Right: save state (the current slot).</summary>
    SaveLoadState,
}
