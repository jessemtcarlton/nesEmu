namespace NesCore.Systems;

/// <summary>
/// The consoles BeamRacer emulates or plans to. The numbers are stored in files (movies) and must not change; 0 is the NES so
/// that files written before there was a system id read as NES.
/// </summary>
public enum ConsoleSystem : byte
{
    Nes = 0,
    GameBoy = 1,
    /// <summary>A Game Boy Color running in colour mode (a monochrome game on the Color keeps <see cref="GameBoy"/> if the
    /// core runs it in DMG mode).</summary>
    GameBoyColor = 2,
    SuperNes = 3,
    GameBoyAdvance = 4,
    VirtualBoy = 5,
    PokemonMini = 6,
    GameAndWatch = 7,
    /// <summary>SG-1000 / SG-1000 II / SC-3000.</summary>
    Sg1000 = 8,
    /// <summary>Master System, including the Mark III (a Japanese Master System).</summary>
    MasterSystem = 9,
    GameGear = 10,
    /// <summary>Mega Drive / Genesis.</summary>
    MegaDrive = 11,
    /// <summary>The 32X add-on on a Mega Drive / Genesis (a 32X cartridge; the Mega Drive core with its SH-2s).</summary>
    Sega32X = 12,
    /// <summary>Commodore VIC-20 (numbered apart from the consoles other branches add after 12).</summary>
    Vic20 = 20,
    /// <summary>Commodore 64.</summary>
    Commodore64 = 21,
    /// <summary>Headless test cores (NesTest coretest). Never seen by a user.</summary>
    Test = 255,
}
