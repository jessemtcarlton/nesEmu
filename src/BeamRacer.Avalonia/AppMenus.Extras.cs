using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Windows app's smaller menu items the cross-platform app had left out: File > Auto states (the list; its settings are on
// Settings > Saves and states), File > Open screenshots folder, View > Fullscreen, Help > Licences….
static partial class AppMenus
{
    /// <summary>File &gt; Auto states: this game's auto states (newest first, with when each was written).</summary>
    static MenuNode AutoStatesMenu(AppCommands c)
    {
        var h = c.Session.Host;
        var s = c.Session;
        IEnumerable<MenuNode> Items()
        {
            var list = h.AutoStateList();
            if (!h.IsLoaded) yield return new MenuNode { Text = "(no game loaded)", Enabled = () => false };
            else if (list.Count == 0) yield return new MenuNode { Text = "(no auto states for this game yet)", Enabled = () => false };
            foreach (var (index, _, time) in list)
            {
                int i = index;
                yield return new MenuNode { Text = "Load " + AutoStates.Label(index, time).Replace("_", "__", StringComparison.Ordinal), Click = () => c.LoadAutoState(i),
                    Shortcut = index == 0 ? () => s.Map.HotkeyText(Hotkey.LoadAutoState) is { Length: > 0 } k ? k : null : null };
            }
        }
        return new MenuNode { Text = "_Auto states", Dynamic = Items, FillOnOpen = true, Description = "Load this game's automatic states (when they are written: Settings)." };
    }

    /// <summary>File &gt; Open screenshots folder.</summary>
    static MenuNode ScreenshotsFolderItem(AppCommands c) => new()
    {
        Text = "Open screenshots folder", Description = "Show the folder screenshots are saved in.",
        Click = () =>
        {
            try { Directory.CreateDirectory(Settings.ScreenshotDir); c.Ui.OpenFolder(Settings.ScreenshotDir); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { c.Ui.Status("Screenshots folder: " + e.Message); }
        },
    };

    /// <summary>View &gt; Fullscreen.</summary>
    static MenuNode FullscreenItem(AppCommands c) => new()
    {
        Text = "_Fullscreen", Checked = () => c.Ui.IsFullscreen, Click = c.Ui.ToggleFullscreen,
        Shortcut = () => c.Session.Map.HotkeyText(Hotkey.Fullscreen) is { Length: > 0 } k ? k : null,
        Description = "The picture alone on the screen; the menu shows at the top edge.",
    };

    /// <summary>Help &gt; Licences… (the plugins' list is Settings > Plugins).</summary>
    static IEnumerable<MenuNode> HelpExtras(AppCommands c)
    {
        yield return new MenuNode { Text = "_Licences…", Click = () => c.Ui.ShowInfo(InfoWindow.Licences), Description = "BeamRacer's licence and the notices of what it is built with." };
    }
}
