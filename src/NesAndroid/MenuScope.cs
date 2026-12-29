using NesCore.Systems;

namespace NesAndroid;

/// <summary>
/// The in-game menu's sections, and the rows of shared sections that belong to some systems only, each with the systems it is
/// for. MainActivity builds a section only from an item here (<c>Section(MenuScope.X)</c>) and guards a system's rows inside a
/// shared section with <c>Shows(MenuScope.Y)</c>, so the list below is the whole menu's scoping. Plain C# (no Android types): it
/// is compiled into tools/NesTest as well, where androidinputtest checks that no section or row names another system than the
/// ones it is shown for and that MainActivity declares no section outside this list.
/// </summary>
public static class MenuScope
{
    /// <summary>A section or a scoped row.</summary>
    public sealed class Item
    {
        /// <summary>The section's title (rows: what they are, for the check and the audit).</summary>
        public required string Name { get; init; }
        /// <summary>The systems it is for; null = every system.</summary>
        public ConsoleSystem[]? Systems { get; init; }
        /// <summary>Another rule for the running system (applied with no game loaded too: false hides it then).</summary>
        public Func<ConsoleSystem?, bool>? When { get; init; }
        /// <summary>Shown only when the running game has the thing (a keyboard or drives, a platform's own commands): the menu
        /// decides at build time, and with no game loaded it is left out.</summary>
        public bool Dynamic { get; init; }
        public bool IsSection { get; init; }

        /// <summary>Whether it shows while <paramref name="running"/> runs (null: no game loaded, every system's settings show
        /// so they can be made in advance; <see cref="Dynamic"/> items need a game).</summary>
        public bool Shows(ConsoleSystem? running)
        {
            if (When != null) return When(running);
            if (Systems == null) return true;
            return SystemScope.Shows(Systems, running);
        }

        public override string ToString() => Name;
    }

    static Item S(string name, ConsoleSystem[]? systems = null, bool dynamic = false) => new() { Name = name, Systems = systems, Dynamic = dynamic, IsSection = true };
    static Item R(string name, ConsoleSystem[] systems) => new() { Name = name, Systems = systems };

    // ---------------------------------------------------------------- sections, in menu order
    public static readonly Item Game = S("Game");
    public static readonly Item Achievements = S("RetroAchievements");
    public static readonly Item States = S("Save / load state");
    public static readonly Item Input = S("Input");
    /// <summary>The computers' keyboard and any core's drives (disks, tapes, a Sega CD's disc): only when the running core has one.</summary>
    public static readonly Item KeyboardMedia = S("Keyboard & media", dynamic: true);
    public static readonly Item Display = S("Display");
    /// <summary>The running core's layer switches and its sprite limit (MainActivity.Layers.cs): only when the game's core has them.</summary>
    public static readonly Item Layers = S("Layers", dynamic: true);
    /// <summary>The Cardboard view (every system) and the 3-D rows (glasses games, red / blue pictures; scoped rows below).</summary>
    public static readonly Item Cardboard = S("Cardboard & 3-D");
    /// <summary>A plugin platform's own commands (the Atari consoles' switches): named after the running platform.</summary>
    public static readonly Item PlatformCommands = new() { Name = "(the running platform's name)", Dynamic = true, IsSection = true, When = r => r is { } s && Platforms.IsPlugin(s) };
    public static readonly Item GameBoy = S("Game Boy", SystemScope.GameBoy);
    public static readonly Item SuperNes = S("Super NES", SystemScope.SuperNes);
    public static readonly Item Gba = S("Game Boy Advance", SystemScope.GameBoyAdvance);
    public static readonly Item Sega8 = S("Master System / Game Gear", SystemScope.Sega8);
    public static readonly Item VirtualBoy = S("Virtual Boy", SystemScope.VirtualBoy);
    public static readonly Item PokemonMini = S("Pokémon Mini", SystemScope.PokemonMini);
    public static readonly Item MegaDrive = S("Mega Drive / Genesis", SystemScope.MegaDrive);
    public static readonly Item PcEngine = S("PC Engine / TurboGrafx-16", SystemScope.PcEngine);
    public static readonly Item Mars = S("32X", SystemScope.Sega32X);
    public static readonly Item SegaCd = S("Sega CD / Mega-CD", SystemScope.SegaCd);
    public static readonly Item Commodore = S("Commodore VIC-20 / 64", SystemScope.Commodore);
    public static readonly Item Atari8 = S("Atari 400 / 800 / XL / XE", SystemScope.Atari8);
    public static readonly Item Msx = S("MSX / MSX2", SystemScope.Msx);
    public static readonly Item FmTowns = S("FM Towns", [ConsoleSystem.FmTowns]);
    public static readonly Item ConsoleRevision = S("NES console revision", SystemScope.Nes);
    public static readonly Item Speed = S("Speed & audio");
    public static readonly Item Movie = S("Movie & netplay");
    public static readonly Item Video = S("Video recording");
    public static readonly Item Tas = S("TAS tools");
    public static readonly Item Sync = S("Sync & box art");
    /// <summary>The debug screen: the NES's debugger and viewers, and the shared viewers on the systems whose cores implement them
    /// (src/NesAndroid/Debug/InspectPanels.cs).</summary>
    public static readonly Item Debug = S("Debugger and viewers", [.. SystemScope.Nes, .. SystemScope.GameBoy, .. SystemScope.SuperNes,
        .. SystemScope.GameBoyAdvance, .. SystemScope.Sega8, .. SystemScope.MegaDrive, .. SystemScope.PcEngine]);
    public static readonly Item About = S("Help & about");

    // ---------------------------------------------------------------- rows of shared sections that belong to some systems
    public static readonly Item FdsBios = R("FDS BIOS (disksys.rom)", SystemScope.Nes);
    public static readonly Item NesPorts = R("NES ports, Four Score, expansion port, Family BASIC", SystemScope.Nes);
    public static readonly Item Microphone = R("NES microphone button (Famicom pad 2)", SystemScope.Nes);
    public static readonly Item NesPicture = R("NES picture: OAM corruption, HD pack, palette, NTSC", SystemScope.Nes);
    /// <summary>HD packs and Record HD pack on the tile-based systems besides the NES (the NES has its pack rows in NesPicture).</summary>
    public static readonly Item TileHdPack = R("HD pack and Record HD pack on the tile-based systems besides the NES", [.. SystemScope.SuperNes, .. SystemScope.GameBoy, .. SystemScope.GameBoyAdvance, ConsoleSystem.MasterSystem, ConsoleSystem.GameGear]);
    public static readonly Item ReduceSlowdown = R("NES reduce slowdown", SystemScope.Nes);
    public static readonly Item Fm2Export = R("NES movie export as .fm2", SystemScope.Nes);
    public static readonly Item LagReset = R("NES reset lag count", SystemScope.Nes);
    public static readonly Item Glasses = R("3-D glasses games (Famicom 3D System, Master System 3-D glasses)", SystemScope.Glasses);
    /// <summary>Red / blue 3-D pictures split into the two eyes: every system but the Virtual Boy (its own eyes come from the core).</summary>
    public static readonly Item Anaglyph = new() { Name = "Red / blue 3-D pictures", When = r => r != ConsoleSystem.VirtualBoy };

    /// <summary>Every section, in menu order.</summary>
    public static readonly Item[] Sections =
    [
        Game, Achievements, States, Input, KeyboardMedia, Display, Layers, Cardboard, PlatformCommands, SuperNes, Gba, Sega8, VirtualBoy,
        PokemonMini, MegaDrive, PcEngine, Mars, SegaCd, GameBoy, Commodore, Atari8, Msx, FmTowns, ConsoleRevision, Speed, Movie, Video,
        Tas, Sync, Debug, About,
    ];

    /// <summary>Every scoped row of a shared section.</summary>
    public static readonly Item[] Rows = [FdsBios, NesPorts, Microphone, NesPicture, TileHdPack, ReduceSlowdown, Fm2Export, LagReset, Glasses, Anaglyph];
}
