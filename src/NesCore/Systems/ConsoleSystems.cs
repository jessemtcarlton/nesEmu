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
        ConsoleSystem.Vic20 => "VIC-20",
        ConsoleSystem.Commodore64 => "Commodore 64",
        ConsoleSystem.Test => "Test core",
        _ => Platforms.Find(s)?.Name ?? "Unknown system",
    };

    /// <summary>Frames per second of the system's main (NTSC / only) model: NES 60.0988, Game Boy and Color 4194304 / 70224 =
    /// 59.7275, Super NES 60.0988, GBA 16777216 / 280896 = 59.7275, Virtual Boy 50.27, Pokémon Mini 72 (the LCD's refresh).</summary>
    public static double NominalFrameRate(ConsoleSystem s) => s switch
    {
        ConsoleSystem.GameBoy or ConsoleSystem.GameBoyColor => 4194304.0 / 70224,
        ConsoleSystem.GameBoyAdvance => 16777216.0 / 280896,
        ConsoleSystem.VirtualBoy => 50.27,
        ConsoleSystem.PokemonMini => 72.0,
        ConsoleSystem.Sg1000 or ConsoleSystem.MasterSystem or ConsoleSystem.GameGear => 3579545.0 / (228 * 262),
        ConsoleSystem.MegaDrive => 53693175.0 / (3420 * 262),
        ConsoleSystem.Vic20 => 1022727.0 / (65 * 261),
        ConsoleSystem.Commodore64 => 1022727.0 / (65 * 263),
        _ when Platforms.Find(s)?.Info is { } p => p.NominalFrameRate,
        _ => Pacing.HostRate.NtscFps,
    };
}
