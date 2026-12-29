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
        new("Display window", "Display settings…", "Display settings (overscan, scanlines, Game Boy colours)…"),
        new("Display window", "Display settings…", "Display… (aspect, filter, renderer)"),
        new("CRT on its side", "CRT mounting: on its side (scanlines down the screen)", "Monitor on its side"),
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
