namespace NesCore.Systems;

/// <summary>
/// Games that use a video chip's per-line sprite limit on purpose, so "Remove sprite limit" (<see cref="Enhancements.NoSpriteLimit"/>)
/// would show sprites the game means to hide: they keep the real limit whatever the setting. A game is listed by its system and
/// the core's <see cref="IConsoleCore.ContentCrc"/>, found by comparing pictures with the option on and off in
/// <c>NesTest enhancetest sweep</c> and checking the differences by eye (the list's source; see
/// docs/site/manual/enhancements.md).
/// The first sweep (Dec 2026: 150 Mega Drive, 34 32X, 100 Master System, 80 Game Gear, 40 SG-1000, 105 PC Engine / SuperGrafx,
/// 100 Game Boy, 100 Game Boy Color, 120 Super NES, 80 GBA and 56 MSX games, 25 s each with the compat script) found no game
/// to list: the differences were sprites that vanish on a full line (enemies, shots, rings, menu text) and the two deliberate
/// uses it found are handled without a list. Sonic the Hedgehog's title screen (off-screen sprites fill the lines below the
/// emblem) is covered by the Mega Drive's rule for lines spent on off-screen sprites (MdVdp.LimitMeant); Electronic Arts'
/// logo animation (stacked one-line-apart sprites cut by the dot limit) is drawn fuller with the option, which does not hide
/// or show anything wrongly, and is left as it is (which look is intended: unverified).
/// </summary>
public static class SpriteLimitExceptions
{
    /// <summary>(system, CRC32, title, why). Titles are the set's file names.</summary>
    static readonly (ConsoleSystem System, uint Crc, string Title, string Why)[] List =
    [
    ];

    /// <summary>The games on the list (for the documentation and the tests).</summary>
    public static IReadOnlyList<(ConsoleSystem System, uint Crc, string Title, string Why)> All => List;

    /// <summary>True when the game keeps the real sprite limit (matched within the system's family: a Game Boy Color game listed
    /// as such also matches when it runs in DMG mode).</summary>
    public static bool Keeps(ConsoleSystem system, uint crc)
    {
        var family = EnhancementSet.FamilyOf(system);
        foreach (var e in List) if (e.Crc == crc && EnhancementSet.FamilyOf(e.System) == family) return true;
        return false;
    }
}
