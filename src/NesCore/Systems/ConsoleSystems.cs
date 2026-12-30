namespace NesCore.Systems;

/// <summary>Names and nominal rates of <see cref="ConsoleSystem"/> values, for menus, files and anything that needs a rate
/// before a core is running (the running core's own <see cref="IConsoleCore.FrameRate"/> wins when there is one).</summary>
public static class ConsoleSystems
{
    /// <summary>The name shown to users.</summary>
    public static string Name(ConsoleSystem s) => s switch
    {
        ConsoleSystem.Nes => "NES",
        ConsoleSystem.GameBoy => "Game Boy",
        ConsoleSystem.GameBoyColor => "Game Boy Color",
        ConsoleSystem.SuperNes => "Super NES",
        ConsoleSystem.GameBoyAdvance => "Game Boy Advance",
        ConsoleSystem.VirtualBoy => "Virtual Boy",
        ConsoleSystem.PokemonMini => "Pokémon Mini",
        ConsoleSystem.GameAndWatch => "Game & Watch",
        ConsoleSystem.Sg1000 => "SG-1000",
        ConsoleSystem.MasterSystem => "Master System",
        ConsoleSystem.GameGear => "Game Gear",
        ConsoleSystem.MegaDrive => "Mega Drive / Genesis",
        ConsoleSystem.Sega32X => "32X",
        ConsoleSystem.SegaCd => "Sega CD / Mega-CD",
        ConsoleSystem.PcEngine => "PC Engine / TurboGrafx-16",
        ConsoleSystem.SuperGrafx => "SuperGrafx",
        ConsoleSystem.PcEngineCd => "PC Engine CD",
        ConsoleSystem.Vic20 => "VIC-20",
        ConsoleSystem.Commodore64 => "Commodore 64",
        ConsoleSystem.Atari8Bit => "Atari 8-bit computer",
        ConsoleSystem.Msx => "MSX",
        ConsoleSystem.Msx2 => "MSX2",
        ConsoleSystem.FmTowns => "FM Towns",
        ConsoleSystem.PlayStation => "PlayStation",
        ConsoleSystem.Saturn => "Saturn",
        ConsoleSystem.Test => "Test core",
        ConsoleSystem.Music => "Music",
        _ => Platforms.Find(s)?.Name ?? "Unknown system",
    };

    /// <summary>The console whose controller and input settings a system uses: the 32X's and the Sega CD's are the Mega Drive's (add-ons
    /// read through the Mega Drive's pads), the SuperGrafx's and the PC Engine CD's the PC Engine's, the PlayStation's the Super NES's (same face-button places); every other system its own.</summary>
    public static ConsoleSystem InputFamily(ConsoleSystem s) => s switch
    {
        ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => ConsoleSystem.MegaDrive,
        ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => ConsoleSystem.PcEngine,
        ConsoleSystem.PlayStation => ConsoleSystem.SuperNes, // its pads read the Super NES rows (Cross on B, Circle on A, Square on Y, Triangle on X, L1 / R1 on L / R)
        _ => s,
    };

    /// <summary>Frames per second of the system's main (NTSC / only) model: NES 60.0988, Game Boy and Color 4194304 / 70224 =
    /// 59.7275, Super NES 60.0988, GBA 16777216 / 280896 = 59.7275, Virtual Boy 50.27, Pokémon Mini 4000000 / 55640 = 71.89
    /// (the PRC's refresh: PmCore.Pm.DisplayRate), Game &amp; Watch 64 (its LCD frame: GwCore.Gw.DisplayRate).</summary>
    public static double NominalFrameRate(ConsoleSystem s) => s switch
    {
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => 4194304.0 / 70224,
        ConsoleSystem.GameBoyAdvance => 16777216.0 / 280896,
        ConsoleSystem.VirtualBoy => 50.27,
        ConsoleSystem.PokemonMini => 4000000.0 / (65 * 856),
        ConsoleSystem.GameAndWatch => 64.0,
        ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear => 3579545.0 / (228 * 262),
        ConsoleSystem.MegaDrive or ConsoleSystem.Sega32X or ConsoleSystem.SegaCd => 53693175.0 / (3420 * 262),
        ConsoleSystem.PcEngine or ConsoleSystem.SuperGrafx or ConsoleSystem.PcEngineCd => 21477272.7 / (1365 * 263),
        ConsoleSystem.Vic20 => 1022727.0 / (65 * 261),
        ConsoleSystem.Commodore64 => 1022727.0 / (65 * 263),
        ConsoleSystem.Atari8Bit => 1789773.0 / (114 * 262),
        ConsoleSystem.Msx or ConsoleSystem.Msx2 => 3579545.0 / (228 * 262),
        ConsoleSystem.FmTowns => 59.94, // the 31 kHz modes: 525 lines; the CRTC can program others (the core keeps this pace)
        ConsoleSystem.PlayStation => 53693175.0 / (263 * 3413), // NTSC: 263 lines of 3413 video clocks (59.83 Hz, psx-spx "GPU Timings")
        ConsoleSystem.Saturn => 28636363.0 / (1820 * 263), // NTSC, the 352 mode's clock: 263 lines of 1820 states (unverified)
        _ when Platforms.Find(s)?.Info is { } p => p.NominalFrameRate,
        _ => Pacing.HostRate.NtscFps,
    };
}
