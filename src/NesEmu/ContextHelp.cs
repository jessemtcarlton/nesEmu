using NesCore.Help;
using NesEmu.Viewers;

namespace NesEmu;

/// <summary>
/// F1 context help on the desktop: which page of the help each window, tab and dialog opens (the targets are
/// NesCore.Help.HelpTopics, which helptest checks). Every window themed with <see cref="Theme.Apply"/> gets F1 through
/// <see cref="Attach"/>: Windows sends WM_HELP for F1 to the focused control, and WinForms raises HelpRequested up to its
/// form. A key the window takes for itself (a key being bound in the Controllers dialog, keys typed into a captured
/// computer keyboard) never becomes WM_HELP. The main window has Help > BeamRacer Help (F1) instead.
/// </summary>
static class ContextHelp
{
    /// <summary>Opens the help at a target (set by the main window).</summary>
    public static Action<string>? Open { get; set; }

    /// <summary>Gives a window F1 help. The help window and the main window (its menu has the F1 item) are left out.</summary>
    public static void Attach(Form f)
    {
        if (f is HelpForm or MainForm || IsAttached(f)) return;
        f.HelpRequested += (_, e) =>
        {
            e.Handled = true;
            Open?.Invoke(TopicFor(f));
        };
        Attached.Add(f, f);
    }

    /// <summary>The windows F1 is attached to (selftest), held weakly.</summary>
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Form, Form> Attached = new();

    /// <summary>Whether a window has F1 help (selftest).</summary>
    public static bool IsAttached(Form f) => Attached.TryGetValue(f, out _);

    /// <summary>The page and heading a window opens with F1.</summary>
    public static string TopicFor(Form f) => f switch
    {
        MainForm m => m.PlayerShowing switch { 1 => HelpTopics.NsfPlayer, 2 => HelpTopics.MusicPlayer, _ => HelpTopics.Contents },
        ControllersForm c => c.SelectedTabName switch
        {
            "Buttons" => HelpTopics.ControllersButtons,
            "Hotkeys" => HelpTopics.ControllersHotkeys,
            "Keyboard" => HelpTopics.ControllersKeyboard,
            _ => HelpTopics.ControllersPlayers,
        },
        LibraryForm l => l.SystemsShown ? HelpTopics.LibrarySystems : HelpTopics.Library,
        CheatsForm or CheatPasteForm => HelpTopics.Cheats,
        CheatDbForm => HelpTopics.CheatDatabase,
        RamSearchForm => HelpTopics.RamSearch,
        DebuggerForm => HelpTopics.Debugger,
        CpuDebuggerForm => HelpTopics.CpuDebugger,
        CdlForm => HelpTopics.CodeDataLogger,
        MemoryViewerForm => HelpTopics.MemoryViewer,
        PatternViewerForm or NametableViewerForm or AudioViewerForm => HelpTopics.Viewers,
        StatusForm => HelpTopics.PpuViewers,
        LuaForm => HelpTopics.LuaEditor,
        LuaCanvasForm => HelpTopics.LuaCanvas,
        TasEditorForm => HelpTopics.TasEditor,
        AchievementsForm => HelpTopics.Achievements,
        RaLoginForm => HelpTopics.AchievementsLogin,
        VideoRenderForm => HelpTopics.RenderVideo,
        DisplayDialog => HelpTopics.Display,
        NtscAdjustForm => HelpTopics.NtscAdjust,
        SettingsForm s => SettingsTopics.For(s.CurrentPageId), // each page its own heading (NesCore/Help/SettingsTopics.cs)
        // the dialogs built in place, by their titles
        _ => f.Text switch
        {
            "Host netplay game" => HelpTopics.NetplayHost,
            "Join netplay game" => HelpTopics.NetplayJoin,
            "Netplay statistics" => HelpTopics.NetplayStatistics,
            "Tilt controls" => HelpTopics.Tilt,
            "VR settings" => HelpTopics.Vr,
            "Edit track" => HelpTopics.MusicPlayer,
            var t when t.StartsWith("Vs. System DIP switches", StringComparison.Ordinal) => HelpTopics.VsDipSwitches,
            _ => HelpTopics.Contents,
        },
    };

    /// <summary>Every window type and dialog title the map names, with its target (selftest: each opens in the help window).</summary>
    public static IReadOnlyList<string> Targets =>
    [
        HelpTopics.Contents, HelpTopics.NsfPlayer, HelpTopics.MusicPlayer, HelpTopics.ControllersPlayers, HelpTopics.ControllersButtons,
        HelpTopics.ControllersHotkeys, HelpTopics.ControllersKeyboard, HelpTopics.Library, HelpTopics.LibrarySystems, HelpTopics.Cheats,
        HelpTopics.CheatDatabase, HelpTopics.RamSearch, HelpTopics.Debugger, HelpTopics.CpuDebugger, HelpTopics.CodeDataLogger, HelpTopics.MemoryViewer,
        HelpTopics.Viewers, HelpTopics.PpuViewers, HelpTopics.LuaEditor, HelpTopics.LuaCanvas, HelpTopics.TasEditor, HelpTopics.Achievements,
        HelpTopics.AchievementsLogin, HelpTopics.RenderVideo, HelpTopics.Display, HelpTopics.NtscAdjust,
        HelpTopics.NetplayHost, HelpTopics.NetplayJoin, HelpTopics.NetplayStatistics, HelpTopics.Tilt, HelpTopics.Vr,
        HelpTopics.VsDipSwitches, .. SettingsTopics.All.Select(t => t.Target),
    ];
}
