using NesCore.Systems;

namespace NesCore.Display;

/// <summary>
/// Which frame goes around which system's picture: the one place that decides it (renderers ask
/// <see cref="DisplayOptions.ActiveTvFrame"/>, which calls <see cref="For"/>).
/// </summary>
public static class SystemFrames
{
    /// <summary>
    /// The frame drawn around <paramref name="system"/>'s picture. Home consoles (NES, Super NES, the Virtual Boy as a tabletop console, ...) get the TV frame setting
    /// (<see cref="DisplayOptions.TvFrame"/>). Handheld systems get <see cref="DisplayOptions.HandheldFrame"/>: Auto (the
    /// default) is the handheld that matches the system: the grey brick for the Game Boy, the pocket handheld for the Game Boy
    /// Color, the wide handheld for the Game Boy Advance, the tiny handheld for the Pokémon Mini, none for the Game Gear and the Game &amp; Watch (no frame drawn for them); SameAsTv uses the TV frame setting as a home console does. A handheld
    /// frame is never turned: with the picture rotated (<see cref="DisplayOptions.Rotation"/>) it is left off (no frame), whatever
    /// chose it.
    /// </summary>
    public static TvFrameStyle For(DisplayOptions o, ConsoleSystem system)
    {
        ArgumentNullException.ThrowIfNull(o);
        if (Platforms.Find(system)?.Info?.Display is { } plugin && plugin.Frame == BeamRacer.Sdk.FrameFamily.None) return TvFrameStyle.None; // a plugin platform without frames
        var s = !IsHandheldSystem(system) ? o.TvFrame : o.HandheldFrame switch
        {
            HandheldFrameChoice.Auto => Matching(system),
            HandheldFrameChoice.SameAsTv => o.TvFrame,
            HandheldFrameChoice.Brick => TvFrameStyle.HandheldBrick,
            HandheldFrameChoice.Pocket => TvFrameStyle.HandheldPocket,
            HandheldFrameChoice.Wide => TvFrameStyle.HandheldWide,
            HandheldFrameChoice.Tiny => TvFrameStyle.HandheldTiny,
            _ => TvFrameStyle.None,
        };
        return TvFrame.IsHandheld(s) && o.QuarterTurns != 0 ? TvFrameStyle.None : s;
    }

    /// <summary>The systems whose games get <see cref="DisplayOptions.HandheldFrame"/> instead of the TV frame.</summary>
    public static bool IsHandheldSystem(ConsoleSystem s) => s is ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor or ConsoleSystem.GameBoyAdvance or ConsoleSystem.GameGear
        or ConsoleSystem.PokemonMini or ConsoleSystem.GameAndWatch
        || Platforms.Find(s)?.Info?.Display.Frame == BeamRacer.Sdk.FrameFamily.Handheld;

    /// <summary>The handheld frame Auto picks for a handheld system (None for the others, and for the Game Gear and the Game &amp;
    /// Watch, which have no handheld frame of their own: the Game &amp; Watch's picture is a generic segment grid, not a unit).</summary>
    public static TvFrameStyle Matching(ConsoleSystem s) => s switch
    {
        ConsoleSystem.GameBoy => TvFrameStyle.HandheldBrick,
        ConsoleSystem.GameBoyColor => TvFrameStyle.HandheldPocket,
        ConsoleSystem.GameBoyAdvance => TvFrameStyle.HandheldWide,
        ConsoleSystem.PokemonMini => TvFrameStyle.HandheldTiny,
        _ when Platforms.Find(s)?.Frame != null => TvFrameStyle.PlatformFrame, // a plugin handheld's own case
        _ => TvFrameStyle.None,
    };

    /// <summary>The system a picture size belongs to when nobody said (160x144 Game Boy, 240x160 Game Boy Advance, 96x64 Pokémon
    /// Mini, else the NES).</summary>
    public static ConsoleSystem GuessSystem(int width, int height) => (width, height) switch
    {
        (160, 144) => ConsoleSystem.GameBoy,
        (240, 160) => ConsoleSystem.GameBoyAdvance,
        (96, 64) => ConsoleSystem.PokemonMini,
        _ => ConsoleSystem.Nes,
    };

    /// <summary>Menu names of <see cref="HandheldFrameChoice"/>, by value.</summary>
    public static readonly string[] ChoiceNames = ["Auto (the matching handheld)", "None", "Same as the TV frame", "Grey brick handheld", "Pocket colour handheld", "Wide handheld", "Tiny handheld"];

    /// <summary>Menu names of <see cref="HandheldShell"/>, by value.</summary>
    public static readonly string[] ShellNames = ["Indigo", "Red", "Sea blue", "Yellow", "Lime", "Clear purple", "Clear smoke"];
}
