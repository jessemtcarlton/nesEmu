namespace NesCore.Display;

/// <summary>
/// The 3-D state of the running game, for the Android host (EmulatorHost.Stereo.cs): its entry on the Auto list
/// (<see cref="AnaglyphGames"/>), the red / blue detector, and the start over that a newly loaded game brings. A game that is not
/// on the list has no entry, so its Auto never splits it and its 3-D button and hint stay hidden.
/// </summary>
public sealed class AnaglyphGameState
{
    readonly AnaglyphDetector _detector = new();
    volatile AnaglyphGame? _game;
    volatile bool _fresh = true;

    /// <summary>The running game's Auto list entry (null: not listed, a disc, an NSF, or no game).</summary>
    public AnaglyphGame? Game => _game;

    /// <summary>The detector's answer now (the picture looks red / blue).</summary>
    public bool Active => _detector.Active;

    /// <summary>
    /// A game was loaded (under the emulation lock): its entry is looked up by <paramref name="crc"/> (null for a game with no
    /// CRC of its own: a disc, an NSF, another system), and the detector starts over, so the last game's picture does not carry on.
    /// </summary>
    public void Loaded(uint? crc)
    {
        _game = crc is { } c ? AnaglyphGames.Find(c) : null;
        _detector.Reset();
        _fresh = true;
    }

    /// <summary>The detector runs for this game now: On, or Auto on a listed game that is detected (a Split listing needs none).</summary>
    public bool Detecting(AnaglyphMode setting) =>
        setting == AnaglyphMode.On || setting == AnaglyphMode.Auto && _game is { Mode: AnaglyphGameMode.Detect };

    /// <summary>The picture looks red / blue now, for a game the setting may detect (false until a picture of the game is fed: the
    /// detector is reset by <see cref="Loaded"/> and only <see cref="Feed"/> turns it on).</summary>
    public bool Seen(AnaglyphMode setting) => Detecting(setting) && _detector.Active;

    /// <summary>The Cardboard view splits the picture between the eyes now: On for any game, Auto for a listed game only.</summary>
    public bool Shown(AnaglyphMode setting) =>
        !_fresh && (setting == AnaglyphMode.On || setting == AnaglyphMode.Auto && AnaglyphGames.AutoSplits(_game, _detector.Active));

    /// <summary>
    /// One picture of the running game (emulation thread): the detector takes <paramref name="looks"/> (the picture's answer) while
    /// <paramref name="detecting"/> (the host's check: <see cref="Detecting"/> and the core is not stereo); otherwise it is reset.
    /// Returns true when the detector switches on with this picture.
    /// </summary>
    public bool Feed(bool detecting, bool looks)
    {
        if (_fresh) { _fresh = false; _detector.Reset(); }
        if (!detecting) { if (_detector.Active) _detector.Reset(); return false; }
        bool was = _detector.Active;
        return _detector.Feed(looks) && !was;
    }
}
