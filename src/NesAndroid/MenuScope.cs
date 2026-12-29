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
    /// <summary>The Cardboard view and its viewer (every system).</summary>
    public static readonly Item Cardboard = S("Cardboard & 3-D");
    /// <summary>A plugin platform's own commands (the Atari consoles' switches): named after the running platform.</summary>
    public static readonly Item PlatformCommands = new() { Name = "(the running platform's name)", Dynamic = true, IsSection = true, When = r => r is { } s && Platforms.IsPlugin(s) };
    /// <summary>Game speed, the netplay session's speed and rewind on / off: the rest of the speed and sound settings, and every system's
    /// own settings, are on the Settings screen's pages (MainActivity.Settings.cs, SettingsPages).</summary>
    public static readonly Item Speed = S("Speed");
    public static readonly Item Movie = S("Movie & netplay");
    public static readonly Item Video = S("Video recording");
    public static readonly Item Tas = S("TAS tools");
    /// <summary>The debug screen: the NES's debugger and viewers, and on every other system the shared viewers its core implements
    /// (src/NesAndroid/Debug/InspectPanels.cs; a tab says so when the core has no such viewer), RAM search, chips and strict mode.</summary>
    public static readonly Item Debug = S("Debugger and viewers");
    public static readonly Item About = S("Help & about");

    // ---------------------------------------------------------------- rows of shared sections that belong to some systems
    public static readonly Item NesPorts = R("NES ports, Four Score, expansion port, Family BASIC", SystemScope.Nes);
    public static readonly Item Microphone = R("NES microphone button (Famicom pad 2)", SystemScope.Nes);
    public static readonly Item NesPicture = R("NES picture: HD pack, palette", SystemScope.Nes);
    /// <summary>HD packs and Record HD pack on the tile-based systems besides the NES (the NES has its pack rows in NesPicture).</summary>
    public static readonly Item TileHdPack = R("HD pack and Record HD pack on the other tile-based systems", [.. SystemScope.SuperNes, .. SystemScope.GameBoy, .. SystemScope.GameBoyAdvance, ConsoleSystem.MasterSystem, ConsoleSystem.GameGear,
        .. SystemScope.MegaDrive, .. SystemScope.PcEngine]);
    public static readonly Item Fm2Export = R("NES movie export as .fm2", SystemScope.Nes);
    public static readonly Item LagReset = R("NES reset lag count", SystemScope.Nes);
    /// <summary>The 3-D glasses games (the Cardboard caption names them where they run; their view is on the Settings screen's Video page).</summary>
    public static readonly Item Glasses = R("3-D glasses games (Famicom 3D System, Master System 3-D glasses)", SystemScope.Glasses);

    /// <summary>Every section, in menu order.</summary>
    public static readonly Item[] Sections =
    [
        Game, Achievements, States, Input, KeyboardMedia, Display, Layers, Cardboard, PlatformCommands, Speed, Movie, Video, Tas, Debug, About,
    ];

    /// <summary>Every scoped row of a shared section.</summary>
    public static readonly Item[] Rows = [NesPorts, Microphone, NesPicture, TileHdPack, Fm2Export, LagReset, Glasses];
}
