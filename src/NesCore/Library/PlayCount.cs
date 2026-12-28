namespace NesCore.Library;

/// <summary>
/// What a load of a game counts as a play (the Android host's LoadRomFromUri): a game the start resumed (the last game of the last
/// start, <c>resume</c>) moves to the top of the library but is no play of its own. A patched game counts under its patch's key
/// (<see cref="PlayStats.PatchKey"/>), apart from the plain ROM; a plain game under its own key.
/// </summary>
public static class PlayCount
{
    /// <summary>Which count a load makes: <c>Plain</c> for a plain ROM, <c>Patched</c> for a patched game.</summary>
    public readonly record struct Load(bool Plain, bool Patched);

    /// <summary>The count of a load: none for a resumed game, else the one its kind counts.</summary>
    public static Load ForLoad(bool patched, bool resumed) => new(Plain: !patched && !resumed, Patched: patched && !resumed);
}
