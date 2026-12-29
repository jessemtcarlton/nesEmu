namespace NesCore.Help;

/// <summary>
/// Context help for the pages of the Settings window (docs/site/ux-audit.md, "One Settings window"): each page opens its own
/// heading of manual/settings-window.md with F1 or Help. The page ids are the shared model's (src/BeamRacer.Host, SettingsModel
/// pages); a plugin platform's page ("plugin:" and the platform's id) opens the plugin platforms' heading. helptest checks that
/// every target is a heading of the help and that every page of the model has one.
/// </summary>
public static class SettingsTopics
{
    /// <summary>The page of the help that describes the Settings window.</summary>
    public const string Page = "manual/settings-window.md";

    /// <summary>The id prefix of a plugin platform's page (the Windows app adds one per plugin platform).</summary>
    public const string PluginPrefix = "plugin:";

    // the page ids and the headings of manual/settings-window.md they open (the headings are the pages' titles)
    static readonly (string Id, string Heading)[] Headings =
    [
        ("video", "Video"), ("video-output", "Video output"), ("osd", "On-screen display"), ("sound", "Sound"), ("speed", "Speed and rewind"),
        ("enhancements", "Enhancements"), ("input", "Input"), ("nes", "NES"), ("gameboy", "Game Boy"), ("snes", "Super NES"),
        ("gba", "Game Boy Advance"), ("sega8", "Master System / Game Gear"), ("virtualboy", "Virtual Boy"), ("pokemonmini", "Pokémon Mini"),
        ("gameandwatch", "Game & Watch"), ("megadrive", "Mega Drive / Genesis"), ("pcengine", "PC Engine / TurboGrafx-16"), ("32x", "32X"),
        ("segacd", "Sega CD"), ("commodore", "Commodore (VIC-20 / C64)"), ("msx", "MSX / MSX2"), ("towns", "FM Towns"), ("atari8", "Atari computers"),
        ("firmware", "Firmware"), ("saves", "Saves and states"), ("recording", "Recording"), ("library", "Library and folders"),
        ("achievements", "Achievements"), ("netplay", "Netplay"), ("vr", "VR"), ("debugging", "Debugging"), ("plugins", "Plugins"),
        ("interface", "Interface"), (PluginPrefix, "Plugin platforms"),
    ];

    /// <summary>The help target of a page (its heading), or the window's page of the help for an id it does not know.</summary>
    public static string For(string pageId)
    {
        ArgumentNullException.ThrowIfNull(pageId);
        string id = pageId.StartsWith(PluginPrefix, StringComparison.Ordinal) ? PluginPrefix : pageId;
        foreach (var (k, heading) in Headings)
            if (k == id) return Page + "#" + HelpAnchors.Slug(heading);
        return Page;
    }

    /// <summary>Whether <paramref name="pageId"/> has a heading of its own.</summary>
    public static bool Knows(string pageId) => For(pageId) != Page;

    /// <summary>Every page id with its target (helptest, the selftests).</summary>
    public static IReadOnlyList<(string Id, string Target)> All { get; } = [.. Headings.Select(h => (h.Id, For(h.Id)))];
}
