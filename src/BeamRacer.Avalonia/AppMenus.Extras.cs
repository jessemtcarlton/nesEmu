using System.Globalization;
using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Windows app's smaller menu items the cross-platform app had left out: File > Auto states (the list, on close, resume,
// autosave), File > Open screenshots folder, Emulation > Speed's fast-forward speed, frameskip and pitch correction,
// View > Fullscreen, Help > Licences… and Plugins….
static partial class AppMenus
{
    /// <summary>File &gt; Auto states: this game's auto states (newest first, with when each was written), then the settings.</summary>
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
            yield return MenuNode.Separator();
            yield return new MenuNode { Text = "Save a state when the game _closes", Checked = () => s.Settings.AutoStateOnClose,
                Click = () => c.Set(x => x.AutoStateOnClose = !x.AutoStateOnClose, (hh, x) => hh.AutoStateOnClose = x.AutoStateOnClose),
                Description = "Closing, opening another game or quitting saves an \"Auto (on close)\" state." };
            var resume = new MenuNode { Text = "_Resume when a game opens", Description = "Load the game's on-close state when it opens: ask first, always or never." };
            foreach (var (key, name) in new[] { ("ask", "_Ask"), ("always", "A_lways"), ("never", "_Never") })
            {
                string k = key;
                resume.Items.Add(new MenuNode { Text = name, Checked = () => s.Settings.AutoResume == k, Click = () => c.Set(x => x.AutoResume = k) });
            }
            yield return resume;
            var every = new MenuNode { Text = "Autosave _every",
                Description = $"While the game runs, a state every so often; the last {AutoStates.PeriodicCount} are kept per game." };
            foreach (int m in AutoStates.IntervalChoices)
            {
                int minutes = m;
                every.Items.Add(new MenuNode { Text = m == 0 ? "_Off" : m.ToString(CultureInfo.InvariantCulture) + (m == 1 ? " minute" : " minutes"),
                    Checked = () => h.AutoSave.IntervalMinutes == minutes,
                    Click = () => c.Set(x => x.AutoSaveMinutes = minutes, (hh, x) => hh.AutoSave.IntervalMinutes = x.AutoSaveMinutes) });
            }
            yield return every;
        }
        return new MenuNode { Text = "_Auto states", Dynamic = Items, FillOnOpen = true, Description = "Load this game's automatic states, and when they are written." };
    }

    /// <summary>Emulation &gt; Speed's second half: fast-forward speed, frameskip and pitch-corrected sound.</summary>
    static IEnumerable<MenuNode> SpeedExtras(AppCommands c)
    {
        var h = c.Session.Host;
        var ff = new MenuNode { Text = "Fast-forward speed", Description = "How fast fast forward runs." };
        foreach (var (pct, name) in new[] { (200, "2x"), (300, "3x"), (400, "4x"), (800, "8x"), (0, "Unlimited") })
        {
            int p = pct;
            ff.Items.Add(new MenuNode { Text = name, Checked = () => h.FastForwardPercent == p, Click = () => c.Set(x => x.FastForwardSpeed = p, (hh, x) => hh.FastForwardPercent = x.FastForwardSpeed) });
        }
        yield return ff;
        var skip = new MenuNode { Text = "Frameskip", Description = "Frames not drawn while running fast; Auto skips only when drawing cannot keep up." };
        foreach (int fs in new[] { -1, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9 })
        {
            int f = fs;
            skip.Items.Add(new MenuNode { Text = fs < 0 ? "Auto" : fs.ToString(CultureInfo.InvariantCulture), Checked = () => h.FrameSkip == f,
                Click = () => c.Set(x => x.FrameSkip = f, (hh, x) => hh.FrameSkip = x.FrameSkip) });
        }
        yield return skip;
        yield return new MenuNode { Text = "Pitch-corrected audio at non-1x speed", Checked = () => h.PitchCorrectAudio,
            Click = () => c.Set(x => x.PitchCorrectAudio = !x.PitchCorrectAudio, (hh, x) => hh.PitchCorrectAudio = x.PitchCorrectAudio),
            Description = "On: fast forward and slow motion keep the original pitch. Off: muted." };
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

    /// <summary>Help &gt; Licences… and Plugins….</summary>
    static IEnumerable<MenuNode> HelpExtras(AppCommands c)
    {
        yield return new MenuNode { Text = "_Licences…", Click = () => c.Ui.ShowInfo(InfoWindow.Licences), Description = "BeamRacer's licence and the notices of what it is built with." };
        yield return new MenuNode { Text = "_Plugins…", Click = () => c.Ui.ShowInfo(InfoWindow.Plugins), Description = "The plugins found, and switching them on or off." };
    }
}
