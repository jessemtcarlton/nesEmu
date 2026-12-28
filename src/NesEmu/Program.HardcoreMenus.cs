using NesCore.Achievements;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's hardcore menu pass (before the Game Boy pass, with the NES game loaded): hardcore mode is switched on
    /// through the marks, the menu items it turns off are named, and their state is checked with a NES game, a Game Boy game
    /// and back. Ctrl+F is refused with the menu's own message, and the Movie menu's opening does not enable what hardcore
    /// turns off. Skipped when the Game Boy test ROM is missing.
    /// </summary>
    static int HardcoreMenusSelfTest(MainForm form, EmulatorHost host, string nesRom, string? gbRom)
    {
        gbRom ??= FindUp(Path.Combine("testroms", "gb", "acid2", "dmg-acid2.gb"));
        if (gbRom == null || !File.Exists(gbRom)) { Console.WriteLine("selftest: hardcore menus pass skipped (dmg-acid2.gb not found)"); return 0; }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: hardcore menus: FAIL " + what); } }
        static string Plain(string? t) => (t ?? "").Replace("&", "", StringComparison.Ordinal);
        static ToolStripMenuItem? FindMenu(ToolStripItemCollection items, string name)
        {
            foreach (ToolStripItem it in items)
            {
                if (it is ToolStripMenuItem mi && Plain(mi.Text) == name) return mi;
                if (it is ToolStripDropDownItem d && FindMenu(d.DropDownItems, name) is { } found) return found;
            }
            return null;
        }

        if (!form.OpenRom(nesRom)) { Console.Error.WriteLine("selftest: hardcore menus: could not open " + nesRom); return 40; }
        Pump(150);
        Check(host.NesActive, "the NES game runs for the pass");

        // every item the hardcore rules turn off is named here: the menus marked in MainForm*.cs, and their shortcut
        string[] named = { "Toggle slow motion", "Play from start", "Play (.nesmov", "TAS Editor", "Cheats", "RAM Search",
            "Lua Script Window", "Debugger", "Code/Data Logger", "Memory Viewer" };
        form.HardcoreForTest = true; // the host state the marks follow: the menu openings and the loads below refresh them from it
        form.ApplyHardcoreMarks(true);
        var marks = form.HardcoreMarks().ToList();
        foreach (var n in named)
            Check(marks.Any(m => Plain(m.Text).Contains(n, StringComparison.Ordinal)), $"\"{n}\" is one of the items hardcore mode turns off");
        Check(marks.Count >= named.Length, $"hardcore mode marks {marks.Count} items");

        // a shortcut of a turned-off item is refused with the menu's message, not passed on
        form.StatusTextClearForTest();
        Check(form.PressCmdKeyForTest(Keys.Control | Keys.F) && form.StatusText.Contains("disabled in RetroAchievements hardcore mode", StringComparison.Ordinal),
            "Ctrl+F with hardcore mode on is refused with the menu's message: \"" + form.StatusText + "\"");

        // the Lua and debugger shortcuts are refused by the item they belong to, named as the menu names them
        form.StatusTextClearForTest();
        Check(form.PressCmdKeyForTest(Keys.Control | Keys.L) && form.StatusText.Contains("Lua Script Window is disabled in RetroAchievements hardcore mode", StringComparison.Ordinal),
            "Ctrl+L with hardcore mode on is refused by the Lua window's name: \"" + form.StatusText + "\"");
        form.StatusTextClearForTest();
        Check(form.PressCmdKeyForTest(Keys.Control | Keys.D) && form.StatusText.Contains("Debugger is disabled in RetroAchievements hardcore mode", StringComparison.Ordinal),
            "Ctrl+D with hardcore mode on is refused by the debugger's name: \"" + form.StatusText + "\"");

        // the slow-motion toggle says why it is refused, and the speed stays
        int speed = host.SpeedPercent;
        form.ToggleSlowMoForTest();
        Check(host.SpeedPercent == speed && form.StatusText.Contains("disabled in RetroAchievements hardcore mode", StringComparison.Ordinal),
            "slow motion is refused with its reason in the status line: \"" + form.StatusText + "\"");

        // opening the Movie menu does not enable Play from start while hardcore mode is on
        var movie = FindMenu(form.MenuRootsForTest, "Movie");
        Check(movie != null, "the Movie menu exists");
        if (movie != null)
        {
            movie.ShowDropDown();
            var stop = movie.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault(m => Plain(m.Text).StartsWith("Stop", StringComparison.Ordinal));
            if (stop != null && !host.Movies.Active) Check(!stop.Enabled && Plain(stop.Text).Contains("no movie is playing or recording", StringComparison.Ordinal), "Stop says why it is off when no movie plays or records");
            movie.HideDropDown();
            var play = form.HardcoreMarks().FirstOrDefault(m => Plain(m.Text).Contains("Play from start", StringComparison.Ordinal));
            Check(play.Item != null && !play.Item.Enabled, "Play from start stays off when the Movie menu opens in hardcore mode");
        }

        // with the NES game's marks on, the Game Boy game loads: nothing hidden is enabled, and a shown item that is off says why
        Check(form.OpenRom(gbRom), "the Game Boy test ROM opens over the NES game");
        Pump(150);
        Check(host.GbActive, "the Game Boy game runs for the pass");
        Check(form.HardcoreMarksAreOn, "hardcore mode's marks stay on after the Game Boy game loads");
        // Lua runs on every system: on the Game Boy too its shortcut is refused with the reason in the status line
        form.StatusTextClearForTest();
        bool luaOnGb = form.PressCmdKeyForTest(Keys.Control | Keys.L);
        Check(luaOnGb && form.StatusText.Contains("disabled in RetroAchievements hardcore mode", StringComparison.Ordinal),
            $"Ctrl+L on a Game Boy game in hardcore mode is refused with its reason: \"{form.StatusText}\"");
        form.ApplySystemScopeForTest(); // the system rule as applied on the load, with no menu refresh after it
        Check(form.HardcoreMarks().Where(m => form.SystemRuleShows(m.Item)).All(m => !m.Enabled && m.Text.EndsWith(HardcoreRules.MenuSuffix, StringComparison.Ordinal)),
            "after the Game Boy game loads, every shown marked item is off with its reason: " + string.Join(", ", form.HardcoreMarks().Where(m => form.SystemRuleShows(m.Item) && m.Enabled).Select(m => Plain(m.Text))));
        Check(form.HiddenItemsEnabled == 0, $"no hidden item is enabled with the Game Boy game and hardcore mode on: {form.HiddenEnabledNames}");
        form.ApplyHardcoreMarks(false);
        Check(form.HiddenItemsEnabled == 0, $"no hidden item is enabled after hardcore mode is turned off: {form.HiddenEnabledNames}");
        form.ApplyHardcoreMarks(true);
        Check(form.HardcoreMarks().Where(m => m.Item.Visible && !m.Enabled).All(m => m.Text.EndsWith(HardcoreRules.MenuSuffix, StringComparison.Ordinal)),
            "with hardcore mode on, every shown item that is off has the reason in its label");
        Check(form.HiddenItemsEnabled == 0, "no hidden item is enabled with hardcore mode on on the Game Boy: " + form.HiddenEnabledNames);
        form.ApplyHardcoreMarks(false);
        Check(form.HardcoreMarks().All(m => !m.Text.EndsWith(HardcoreRules.MenuSuffix, StringComparison.Ordinal)), "the labels come back when hardcore mode is off");
        form.HardcoreForTest = null;
        // Play from start (hardcore mode off) with no movie: off, and the Movie menu says why. The video pass's movie is dropped
        // here; nothing after this pass reads it.
        if (movie != null)
        {
            host.Movies.Clear();
            Check(host.Tas == null && host.Movies.Movie == null, "no movie is recorded when the Play from start check runs");
            movie.ShowDropDown();
            var playNow = form.HardcoreMarks().FirstOrDefault(m => Plain(m.Text).Contains("Play from start", StringComparison.Ordinal));
            bool reasonShown = Plain(playNow.Text).Contains("no movie recorded yet", StringComparison.Ordinal);
            Check(playNow.Item != null && !playNow.Item.Enabled && reasonShown,
                "Play from start is off with its reason when no movie is recorded: \"" + playNow.Text + "\"");
            movie.HideDropDown();
        }

        // a rewind hold in hardcore mode is refused once: the first held frame says so, the rest of the hold does not, a new hold does
        int rewindNotices = 0;
        void CountNotice(string s) { if (s.Contains("Rewind", StringComparison.Ordinal)) System.Threading.Interlocked.Increment(ref rewindNotices); }
        host.Notice += CountNotice;
        host.HardcoreForTest = true;
        host.RewindHeldForTest = true;
        Pump(600);
        int firstHold = System.Threading.Volatile.Read(ref rewindNotices);
        host.RewindHeldForTest = false;
        Pump(200);
        host.RewindHeldForTest = true;
        Pump(600);
        host.RewindHeldForTest = false;
        host.HardcoreForTest = null;
        host.Notice -= CountNotice;
        int total = System.Threading.Volatile.Read(ref rewindNotices);
        Check(firstHold == 1, $"holding rewind in hardcore mode gives one notice: {firstHold}");
        Check(total == 2, $"releasing and holding rewind again gives one more notice: {total}");

        if (fail == 0) Console.WriteLine($"selftest: hardcore menus: {named.Length} named items, Ctrl+F and slow motion refused, nothing hidden enabled, 0 failures");
        return fail > 0 ? 41 : 0;
    }
}
