using System.Reflection;
using NesCore.Help;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// Selftest: the help window. Opens it from the menu's path at the contents (shot), every target of the desktop's context
    /// map (each must open at its heading), F1 in the Controllers dialog's Hotkeys tab through the real HelpRequested path, a
    /// search with its results (shot) and a result followed and gone back from, a page with tables and pictures (shot), and
    /// the window closed again. Never throws: problems are counted and printed.
    /// </summary>
    static int HelpSelfTest(MainForm form, Action<Form, string> shot)
    {
        _selftestErrors = new();
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: help: FAIL " + what); } }
        try
        {
            var help = form.ShowHelp(ContextHelp.TopicFor(form));
            Pump(300);
            Check(help.CurrentTarget == HelpTopics.Contents && help.View.Page?.Path == HelpLibrary.Home, "Help > BeamRacer Help opens the contents: " + help.CurrentTarget);
            shot(help, "help-contents");
            Check(!help.TreeScrollsSideways, "the contents have no sideways scroll bar");
            Console.WriteLine($"selftest: help contents: {help.TreeTitlesCut} long titles cut short with an ellipsis (whole in their tooltips)");
            foreach (var target in ContextHelp.Targets)
            {
                help.Open(target);
                string anchor = target.Contains('#', StringComparison.Ordinal) ? target[(target.IndexOf('#', StringComparison.Ordinal) + 1)..] : "";
                Check(help.CurrentTarget == target && (anchor.Length == 0 || help.View.HasAnchor(anchor)), $"context target {target} opens at its heading (got {help.CurrentTarget})");
            }
            // F1 in a dialog: the Controllers dialog's Hotkeys tab, through the HelpRequested event F1 raises
            var dlg = form.ShowControllers(false);
            Pump(200);
            dlg.TestSelectTab(2);
            Pump(100);
            Check(ContextHelp.IsAttached(dlg), "the Controllers dialog has F1 help");
            typeof(Control).GetMethod("OnHelpRequested", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(dlg, [new HelpEventArgs(Point.Empty)]);
            Pump(300);
            help = form.HelpWindow ?? help;
            Check(help.CurrentTarget == HelpTopics.ControllersHotkeys, "F1 in Controllers > Hotkeys opens " + HelpTopics.ControllersHotkeys + " (got " + help.CurrentTarget + ")");
            shot(help, "help-context-hotkeys");
            dlg.Close();
            Pump(150);
            // search, a result, back
            help.Open("search:rewind hardcore");
            Pump(200);
            Check(help.View.Page?.Path == HelpLibrary.ResultsPath && help.View.LinkTargets.Count > 0, "search \"rewind hardcore\" lists results");
            shot(help, "help-search");
            if (help.View.LinkTargets.Count > 0)
            {
                string first = help.View.LinkTargets[0];
                help.View.FollowForTest(0);
                Pump(150);
                Check(help.CurrentTarget == first, $"a search result opens its section ({first}, got {help.CurrentTarget})");
                help.Open("search:rewind hardcore"); // the same as going back, through the history
                Pump(100);
            }
            help.Open("manual/controls.md#players");
            Pump(300);
            shot(help, "help-page-pictures");
            // a block diagram drawn by NesTest diagrams (docs/site/img/diagrams, embedded with the manual's pictures)
            help.Open("manual/speed.md#run-ahead");
            Pump(300);
            Check(help.View.PictureCount > 0, "the Run-ahead section shows its diagram (time-travel.png)");
            shot(help, "help-page-diagram");
            help.Open("manual/hotkeys.md#desktop-hotkeys");
            Pump(200);
            shot(help, "help-page-table");
            help.Open("lua/examples/hud.lua");
            Pump(150);
            Check(help.View.Page?.Path == "lua/examples/hud.lua", "a Lua example opens as a page");
            help.Close();
            Pump(150);
            Check(form.HelpWindow == null, "the help window closes");
            Check(_selftestErrors.Count == 0, "no errors: " + string.Join("; ", _selftestErrors.Select(e => e.Message)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NullReferenceException or TargetInvocationException or IOException)
        {
            Check(false, "threw " + ex);
        }
        finally { _selftestErrors = null; }
        Console.WriteLine("selftest: help window " + (fail == 0 ? "ok" : fail + " failures"));
        return fail == 0 ? 0 : 98;
    }
}
