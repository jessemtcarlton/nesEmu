namespace NesCore.Systems;

/// <summary>
/// Which systems a menu item, a settings row or a tool belongs to, so both apps show only the running system's ones while a game
/// is loaded and every system's with no game loaded (to set them up in advance). A front end tags each system-specific item with
/// one of the families below (or its own list) and asks <see cref="Shows"/>. A system added later needs only its family here
/// (or its own value) and a tag on its menu: <c>ForSystems(item, SystemScope.Atari8)</c> on the desktop, <c>SectionFor(name,
/// ...)</c> on Android. Plugin platforms are tagged by their registry id (<see cref="OfPlatform"/>).
/// </summary>
public static class SystemScope
{
    /// <summary>The NES / Famicom (FDS, Vs. System, NSF included: they run on the NES core).</summary>
    public static readonly ConsoleSystem[] Nes = [ConsoleSystem.Nes];
    /// <summary>Game Boy and Game Boy Color (one core, one menu).</summary>
    public static readonly ConsoleSystem[] GameBoy = [ConsoleSystem.GameBoy, ConsoleSystem.GameBoyColor];
    /// <summary>The handhelds with a shell frame: Game Boy, Color and Advance.</summary>
    public static readonly ConsoleSystem[] GameBoyHandhelds = [ConsoleSystem.GameBoy, ConsoleSystem.GameBoyColor, ConsoleSystem.GameBoyAdvance];
    /// <summary>The Super NES (the Sufami Turbo and Satellaview run on it: same system value).</summary>
    public static readonly ConsoleSystem[] SuperNes = [ConsoleSystem.SuperNes];
    /// <summary>The Game Boy Advance.</summary>
    public static readonly ConsoleSystem[] GameBoyAdvance = [ConsoleSystem.GameBoyAdvance];
    /// <summary>The Sega 8-bit consoles: SG-1000, Master System, Game Gear.</summary>
    public static readonly ConsoleSystem[] Sega8 = [ConsoleSystem.Sg1000, ConsoleSystem.MasterSystem, ConsoleSystem.GameGear];
    /// <summary>The 3-D glasses games: the Famicom 3D System and the Master System's glasses.</summary>
    public static readonly ConsoleSystem[] Glasses = [ConsoleSystem.Nes, ConsoleSystem.MasterSystem];
    /// <summary>The Virtual Boy.</summary>
    public static readonly ConsoleSystem[] VirtualBoy = [ConsoleSystem.VirtualBoy];
    /// <summary>The Pokémon Mini.</summary>
    public static readonly ConsoleSystem[] PokemonMini = [ConsoleSystem.PokemonMini];
    /// <summary>Game &amp; Watch.</summary>
    public static readonly ConsoleSystem[] GameAndWatch = [ConsoleSystem.GameAndWatch];
    /// <summary>The Mega Drive / Genesis and its add-ons (the 32X and the Sega CD use its settings).</summary>
    public static readonly ConsoleSystem[] MegaDrive = [ConsoleSystem.MegaDrive, ConsoleSystem.Sega32X, ConsoleSystem.SegaCd];
    /// <summary>The 32X alone (its BIOS).</summary>
    public static readonly ConsoleSystem[] Sega32X = [ConsoleSystem.Sega32X];
    /// <summary>The Sega CD alone (its BIOS).</summary>
    public static readonly ConsoleSystem[] SegaCd = [ConsoleSystem.SegaCd];
    /// <summary>The PC Engine family: PC Engine / TurboGrafx-16, SuperGrafx, CD-ROM².</summary>
    public static readonly ConsoleSystem[] PcEngine = [ConsoleSystem.PcEngine, ConsoleSystem.SuperGrafx, ConsoleSystem.PcEngineCd];
    /// <summary>The Commodore computers: VIC-20 and C64.</summary>
    public static readonly ConsoleSystem[] Commodore = [ConsoleSystem.Vic20, ConsoleSystem.Commodore64];
    /// <summary>The MSX and MSX2.</summary>
    public static readonly ConsoleSystem[] Msx = [ConsoleSystem.Msx, ConsoleSystem.Msx2];
    /// <summary>The Atari 400/800/XL/XE computers (one system value; the model is a setting).</summary>
    public static readonly ConsoleSystem[] Atari8 = [ConsoleSystem.Atari8Bit];

    /// <summary>A plugin platform's value by its registry id (an empty list when no such platform is installed, so its items stay
    /// hidden while any game runs).</summary>
    public static ConsoleSystem[] OfPlatform(string id) => Platforms.Find(id) is { } e ? [e.System] : [];

    /// <summary>Whether an item tagged with <paramref name="systems"/> is shown: always with no game loaded
    /// (<paramref name="running"/> null), else only when the running system is one of them.</summary>
    public static bool Shows(ReadOnlySpan<ConsoleSystem> systems, ConsoleSystem? running)
    {
        if (running is not { } r) return true;
        foreach (var s in systems) if (s == r) return true;
        return false;
    }
}
