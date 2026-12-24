namespace NesCore.Display;

/// <summary>What Auto does for a game on <see cref="AnaglyphGames.List"/>.</summary>
public enum AnaglyphGameMode : byte
{
    /// <summary>The picture decides: split while it looks red / blue (<see cref="AnaglyphDetector"/>; the US Rad Racer's Select-toggled 3-D mode).</summary>
    Detect,
    /// <summary>Always split under Auto: the game's 3-D picture does not pass <see cref="Anaglyph.Looks(ReadOnlySpan{uint}, int, int)"/>
    /// (The 3-D Battles of WorldRunner).</summary>
    Split,
}

/// <summary>A game that draws its own red / blue 3-D picture, as listed in <see cref="AnaglyphGames.List"/>.</summary>
/// <param name="Title">The game's name as its No-Intro file name gives it.</param>
/// <param name="Crc">CRC32 of the ROM after its 16-byte iNES header (<see cref="Cartridge.Crc"/>): the dump the list was measured on.</param>
/// <param name="Mode">What Auto does for it.</param>
public sealed record AnaglyphGame(string Title, uint Crc, AnaglyphGameMode Mode);

/// <summary>
/// The games Auto splits. <see cref="AnaglyphMode.Auto"/> acts on a game only when it is on this list (by the CRC of its
/// dump: a patched or differently dumped copy is not on it, and Auto leaves it alone; <see cref="AnaglyphMode.On"/> splits any
/// game). Every other game's Auto does nothing, so a picture that happens to be mostly blue never splits by itself.
/// </summary>
/// <remarks>
/// Source: the dumps in the project owner's NES library, measured with <c>NesTest anaglyphprobe</c> (the CRC it prints, the
/// pictures' colours every second, Select at frame 2400 and 3000 for Rad Racer). Rad Racer (U) [!] (verified dump): red 20-26%,
/// blue 10% in its 3-D mode, under 2% red in its normal picture. The 3-D Battles of World Runner (U): red 0%, blue 42%, so it
/// is listed as Split. The "[b1]" Rad Racer dump renders a solid green screen in the probe and is not listed.
/// Rad Racer (E) [!p] (the same probe, Select at 2400 and 3000): the detector is on for 608 frames, Auto splits 608, on at the 2460
/// sample and off at 3060, as the US dump. Both dumps alternate a red frame and a blue or green one every frame; the European one is
/// a frame out of step, so its once-a-second samples are its blue frames (red under 1%, see the manual's Red / blue 3-D section).
/// To add a game: run <c>NesTest anaglyphprobe "&lt;rom&gt;" --select f,f --frames N</c> with the game's 3-D mode switched on
/// (the probe prints the CRC), check that Auto's picture is right, and add a line here (Detect when the picture follows the
/// game's 3-D mode; Split when it does not). Then <c>NesTest anaglyphsweep</c> must still pass.
/// </remarks>
public static class AnaglyphGames
{
    /// <summary>The listed games.</summary>
    public static readonly AnaglyphGame[] List =
    [
        new("Rad Racer (U) [!]", 0x8B9D3E9C, AnaglyphGameMode.Detect),
        new("Rad Racer (E) [!p]", 0x654F4E90, AnaglyphGameMode.Detect),
        new("3-D Battles of World Runner, The (U)", 0xE6A477B2, AnaglyphGameMode.Split),
    ];

    /// <summary>The listed game with this ROM CRC, or null.</summary>
    public static AnaglyphGame? Find(uint crc)
    {
        foreach (var g in List) if (g.Crc == crc) return g;
        return null;
    }

    /// <summary>Whether Auto splits the running game's picture now: a listed Split game always, a listed Detect game while
    /// the detector says so, any other game never (null = not on the list).</summary>
    public static bool AutoSplits(AnaglyphGame? game, bool detected) =>
        game is { } g && (g.Mode == AnaglyphGameMode.Split || detected);
}
