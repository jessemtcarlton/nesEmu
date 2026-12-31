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
    /// <summary>Commodore VIC-20.</summary>
    Vic20 = 13,
    /// <summary>Commodore 64.</summary>
    Commodore64 = 14,
    /// <summary>Atari 400 / 800 / XL / XE computers (the 5200's chips with a keyboard, disks and tapes).</summary>
    Atari8Bit = 15,
    // 16-19 are left to the branches adding other consoles
    /// <summary>PC Engine / TurboGrafx-16 (HuCards).</summary>
    PcEngine = 20,
    /// <summary>SuperGrafx (its own HuCards; the PC Engine core with the second VDC).</summary>
    SuperGrafx = 21,
    /// <summary>PC Engine CD-ROM² / TurboGrafx-CD (the PC Engine core with the CD unit and a System Card).</summary>
    PcEngineCd = 22,
    /// <summary>The Sega CD / Mega-CD on a Mega Drive / Genesis (a disc; the Mega Drive core with the sub CPU and the CD hardware).</summary>
    SegaCd = 23,
    /// <summary>Fujitsu FM Towns (25: 24 was taken by work on another branch).</summary>
    FmTowns = 25,
    /// <summary>Sony PlayStation (a disc and the user's BIOS; the R3000A, GTE, GPU, SPU, CD-ROM and MDEC of Ps1Core).</summary>
    PlayStation = 26,
    /// <summary>Sega Saturn (a disc and the user's BIOS; the two SH-2s, the SCU and its DSP, the SMPC, VDP1, VDP2, the CD block
    /// and the SCSP with its 68EC000 of SaturnCore). In progress.</summary>
    Saturn = 27,
    /// <summary>Nintendo 64 (a cartridge; the VR4300, the RSP running the game's microcode, the RDP and the PIF of N64Core,
    /// booted through the cartridge's own IPL3). In progress. (31: 28-30 are left to other branches.)</summary>
    Nintendo64 = 31,
    // 28-30 and 32-39 are left to the branches adding other systems
    /// <summary>MSX (MSX1) home computers.</summary>
    Msx = 40,
    /// <summary>MSX2 home computers (the MSX core with the V9938, the SUB-ROM, the memory mapper and the clock).</summary>
    Msx2 = 41,
    /// <summary>The music player for game music rips other than NSF (GBS, VGM, SPC, SID, HES, KSS, SAP, GSF) and music playlists
    /// (<c>MusicCore.MusicConsole</c>); NSF files keep running on the NES core.</summary>
    Music = 250,
    /// <summary>Headless test cores (NesTest coretest). Never seen by a user.</summary>
    Test = 255,
}
