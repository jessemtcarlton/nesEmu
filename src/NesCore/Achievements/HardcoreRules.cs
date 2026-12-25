namespace NesCore.Achievements;

/// <summary>
/// What RetroAchievements hardcore mode turns off, in one place: the desktop and Android menus, the confirmation and the manual
/// read these words, so the apps say the same thing. A feature listed here is blocked by the host (or refused by the front end
/// before it reaches the host), so the list must match the code.
/// </summary>
public static class HardcoreRules
{
    /// <summary>The features hardcore mode turns off, as a list that follows "no" or "off in hardcore mode".</summary>
    public const string Off = "save-state loading, rewind, slow motion, frame advance, cheats, movie playback, Lua, RAM search, " +
        "the TAS editor, the debugger, the memory viewer, the code/data logger, overclock, reduce slowdown and plugin commands that change the game";

    /// <summary>The caption under the hardcore switch and the start of its confirmation.</summary>
    public const string Caption = "Hardcore: no " + Off + ". Turning it on restarts the game.";

    /// <summary>The label suffix of a menu item that hardcore mode turns off (desktop menus, refreshed as each menu opens).</summary>
    public const string MenuSuffix = " - off in hardcore mode";
}
