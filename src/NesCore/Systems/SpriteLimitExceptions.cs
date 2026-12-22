namespace NesCore.Systems;

/// <summary>
/// Games that use a video chip's per-line sprite limit on purpose, so "Remove sprite limit" (<see cref="Enhancements.NoSpriteLimit"/>)
/// would show sprites the game means to hide: they keep the real limit whatever the setting. A game is listed by its system and
/// the core's <see cref="IConsoleCore.ContentCrc"/>, found by comparing pictures with the option on and off in
/// <c>NesTest enhancetest sweep</c> and checking the differences by eye (the list's source; see
/// docs/site/manual/enhancements.md).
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
