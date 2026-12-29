namespace NesEmu;

/// <summary>
/// One name per thing (docs/STYLE.md, "One name"): the name each menu item, setting and hotkey has in the three apps since the
/// menu audit's step 1 (docs/site/ux-audit.md, finding 5), and the names it had before, which no menu may show again. The
/// desktop selftests walk their menus against <see cref="Old"/>; <c>NesTest menunames</c> checks the apps' sources, the manual and
/// docs/site/data/ux/inventory.json against the same table. Access keys ("&amp;", "_") are left out of both.
/// </summary>
public static class MenuNames
{
    /// <summary>A thing's name now and an old one. <see cref="Exact"/>: the old name is a whole label (short words such as
    /// "Aspect"), else it must not appear anywhere in a label.</summary>
    public sealed record Rename(string Thing, string Name, string Old, bool Exact = false);

    /// <summary>The renames of step 1, 2026-12-28.</summary>
    public static readonly Rename[] Old =
    [
        new("Open a game", "Open game…", "Open ROM…"),
        new("Open a game with a patch", "Open a game with a patch…", "Open ROM with patch…"),
        new("The recent list", "Recent games", "Recent ROMs"),
        new("Choose NES devices by the game", "Choose devices by the game", "Auto-select devices for known games"),
        new("Aspect", "Aspect ratio", "Aspect", Exact: true),
        new("Rewind on / off", "Rewind (hold <the rewind key>)", "Rewind enabled"),
        new("Rewind on / off", "Rewind (hold <the rewind key>)", "Rewind (hold the rewind key)"),
        new("Slowdown mark", NesCore.Display.SlowdownMark.MenuText, "Flash a red mark when the emulation slows down"),
        new("Slowdown mark", NesCore.Display.SlowdownMark.MenuText, "Slowdown indicator", Exact: true),
        new("Read-only playback", "Read-only playback", "Read-only", Exact: true),
        new("Read-only playback", "Read-only playback", "Read-only (playback never records over the movie)"),
        new("Display window", "Picture settings…", "Display settings (overscan, scanlines, Game Boy colours)…"),
        new("Display window", "Picture settings…", "Display… (aspect, filter, renderer)"),
        new("CRT on its side", "On its side (scanlines down the screen)", "Monitor on its side"),
        new("Fast-forward on / off", "Fast-forward", "Toggle fast-forward"),
        new("Fast-forward on / off", "Fast-forward", "Fast forward", Exact: true),
        new("Slow motion on / off", "Slow motion", "Toggle slow motion"),
        new("Picking a GBA BIOS", "Set gba_bios.bin…", "Import gba_bios.bin"),
        new("Picking a Pokémon Mini BIOS", "Set the BIOS file (bios.min)…", "Import bios.min"),
        new("Controllers", "Controllers, buttons & hotkeys…", "Controllers / remap…"),
        new("Blend fields", "Blend alternate fields (as seen on a CRT)", "Composite: blend alternate fields"),
        new("The NES's overclock", "Overclock CPU (reduce slowdown)", "Reduce slowdown (NES)"),
        new("The NES's overclock", "Overclock CPU (reduce slowdown)", "Reduce slowdown", Exact: true),
        new("The overclock's hardcore reason", "Overclock CPU (reduce slowdown)", "Overclock CPU (reduce slowdown; off in hardcore mode)"),
        new("Screenshot as displayed", "Screenshot (as displayed)", "Screenshot (filtered)"),
        new("CRT mask strength", "CRT mask strength", "CRT phosphor mask strength"),
    ];

    /// <summary>A desktop menu path that left the menus in the menu cleanup (docs/site/ux-audit.md, "Cleanup done", 2026-12-29), the
    /// Settings page that holds it now (a <see cref="SettingsModel"/> page id) and words
    /// the Settings search finds it by. <see cref="Windows"/> / <see cref="Avalonia"/>: the app it left (the selftests check that
    /// their menus no longer have it); <see cref="Everywhere"/>: no desktop app has it any more, so no manual page may name it
    /// (<c>NesTest menunames</c>). The path is the labels without access keys or "…"; each part matches a label's start.</summary>
    public sealed record Gone(string Path, string Page, string Find, bool Windows, bool Avalonia, bool Everywhere = true);

    /// <summary>The paths the cleanup took out of the desktop menus (the "(moved to Settings > …)" entries of steps 3 and 4, and the
    /// items that only repeated a Settings row). The quick picks, the per-system Emulation submenus of the Windows app and what is
    /// used while playing stay.</summary>
    public static readonly Gone[] Removed =
    [
        new("File > Video options", "recording", "Quality", true, true),
        new("File > Battery Save > Sync folder", "saves", "Sync folder", true, true),
        new("File > Battery Save > Stop syncing", "saves", "Stop syncing", true, true),
        new("File > Auto states > Auto state settings", "saves", "Autosave every", true, false),
        new("File > Auto states > Save a state when the game closes", "saves", "Save a state when the game closes", false, true),
        new("File > Auto states > Resume when a game opens", "saves", "Resume when a game opens", false, true),
        new("File > Auto states > Autosave every", "saves", "Autosave every", false, true),
        new("Emulation > Rewind settings", "speed", "Rewind speed", true, true),
        new("Emulation > Speed > Fast-forward speed", "speed", "Fast-forward speed", true, true),
        new("Emulation > Speed > Frameskip", "speed", "Frameskip", true, true),
        new("Emulation > Speed > Pitch-corrected audio", "sound", "Pitch-corrected", true, true),
        new("Emulation > Speed > Run 50 Hz games at 60 Hz", "speed", "Run 50 Hz games at 60 Hz", true, false),
        new("Emulation > Speed > Hold ", "input", "Hold key = fast-forward", true, false),
        new("Emulation > Speed > Overclock CPU", "enhancements", "Overclock CPU (NES", true, false),
        new("Emulation > Run 50 Hz games at 60 Hz", "speed", "Run 50 Hz games at 60 Hz", false, true),
        new("Emulation > Run-ahead", "speed", "Run-ahead", false, true, Everywhere: false),
        new("Emulation > Sound", "sound", "Pitch-corrected", false, true, Everywhere: false),
        new("Emulation > NES: emulate OAM corruption", "nes", "Emulate OAM corruption", false, true),
        new("Emulation > Console revision", "nes", "CPU revision", false, true, Everywhere: false),
        new("Emulation > Game & Watch: artwork folder", "gameandwatch", "Artwork folder", false, true),
        new("Disk > FDS BIOS", "nes", "FDS BIOS", true, false),
        new("Media > FDS BIOS", "nes", "FDS BIOS", false, true),
        new("View > Integer scaling", "video", "Integer scaling", true, true),
        new("View > Rotation", "video", "Rotation", true, false),
        new("View > Display settings", "video", "crop", true, true),
        new("View > Renderer", "video-output", "Renderer", true, true),
        new("View > " + NesCore.Display.SlowdownMark.MenuText, "osd", "red mark", false, true),
        new("View > Game Boy colours", "video", "Game Boy colours", false, true),
        new("View > Emulate OAM corruption", "nes", "Emulate OAM corruption", true, false),
        new("View > VR settings", "vr", "VR settings", true, false),
        new("View > Palette > Load .pal file", "video", "Palette file", true, false),
        new("View > Palette > NTSC adjust", "video", "NTSC hue", true, false),
        new("View > On-screen display > Input display look > Display settings", "osd", "Input display corner", true, false),
        new("View > On-screen display > Input display look", "osd", "Input display corner", false, true, Everywhere: false),
        new("Input > Four Score", "input", "Four Score", true, true),
        new("Input > Choose devices by the game", "input", "Choose devices by the game", true, true),
        new("Input > Turbo rate", "input", "Turbo rate", true, true),
        new("Tools > RetroAchievements > Unlock sound", "achievements", "Unlock sound", true, false),
        new("Tools > RetroAchievements > Notifications", "achievements", "Achievement notifications", true, false),
        new("Netplay > Allow sending games to players", "netplay", "Allow sending games", true, true),
        new("Netplay > Game names from No-Intro DATs", "library", "No-Intro", true, true),
        new("Help > Plugins", "plugins", "Plugins", true, true),
    ];

    /// <summary>The menu entries of steps 3 and 4 that stood for a moved item for one release: none may come back.</summary>
    public const string MovedMark = " (moved to Settings > ";

    /// <summary>A label without its access keys (<paramref name="accessKey"/> before a letter: "&amp;" in the Windows app and the
    /// shared models, "_" in the cross-platform app; a doubled one is the character itself).</summary>
    public static string Plain(string label, char accessKey = '&')
    {
        ArgumentNullException.ThrowIfNull(label);
        string twice = new(accessKey, 2), once = accessKey.ToString();
        return label.Replace(twice, "\0", StringComparison.Ordinal).Replace(once, "", StringComparison.Ordinal).Replace("\0", once, StringComparison.Ordinal);
    }

    /// <summary>The old name a label still shows, or null. A disabled item's reason (" - ...") is not part of its label.</summary>
    public static Rename? OldNameIn(string label, char accessKey = '&')
    {
        string plain = Plain(label ?? "", accessKey);
        int reason = plain.IndexOf(" - ", StringComparison.Ordinal);
        string head = reason >= 0 ? plain[..reason] : plain;
        foreach (var r in Old)
            if (r.Exact ? head.Trim() == r.Old : plain.Contains(r.Old, StringComparison.Ordinal)) return r;
        return null;
    }
}
