using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The HUD and the input display on the main window with the first game running (headless): View > Show FPS and the on-screen
// display's counters give their lines (the shared HudText), the input display gives its overlay in both looks, the hotkeys turn
// them on and off, and the window is shot with them (avalonia-main-hud.png).
static partial class SelfTest
{
    static void HudChecks(AppSession session, AppCommands commands, string tag)
    {
        _hudChecked = true;
        var host = session.Host;
        var menus = AppMenus.Build(commands);
        var osd0 = session.Osd;
        var mode0 = session.Settings.InputDisplay.Mode;
        var fps = menus.SelectMany(m => m.All()).FirstOrDefault(n => n.Text == "Show _FPS");
        fps?.Click?.Invoke();
        if ((osd0 & OsdItems.FrameCounter) == 0) commands.RunHotkey(Hotkey.ToggleFrameCounter);
        if ((osd0 & OsdItems.InputDisplay) == 0) commands.RunHotkey(Hotkey.ToggleInputDisplay);
        var lines = HudText.Lines(host, session.Osd, session.Settings.ShowFps, false);
        Check(session.Settings.ShowFps && lines.Any(l => l.Text.Contains("fps", StringComparison.Ordinal)) && lines.Any(l => l.Mono),
            $"{tag}: Show FPS and the frame counter hotkey give HUD lines ({string.Join(" | ", lines.Select(l => l.Text))})");
        var text = host.InputDisplay.Frame(host.Core, session.View);
        commands.RunHotkey(Hotkey.ToggleInputDisplayMode);
        var diagram = host.InputDisplay.Frame(host.Core, session.View);
        Check(!text.IsEmpty && !diagram.IsEmpty && session.Settings.InputDisplay.Mode != mode0 && !ReferenceEquals(text, diagram),
            $"{tag}: the input display draws as text and, after its hotkey, as a diagram (text {(text.IsEmpty ? "empty" : "drawn")}, diagram {(diagram.IsEmpty ? "empty" : "drawn")}, {session.Settings.InputDisplay.Mode}, on {host.InputDisplay.UserEnabled})");
        var main = new MainWindow(session, null);
        main.Show();
        Pump();
        using (Shot(main, "avalonia-main-hud")) { }
        main.Close();
        Pump();
        commands.RunHotkey(Hotkey.ToggleInputDisplayMode);
        if ((osd0 & OsdItems.InputDisplay) == 0) commands.RunHotkey(Hotkey.ToggleInputDisplay);
        if ((osd0 & OsdItems.FrameCounter) == 0) commands.RunHotkey(Hotkey.ToggleFrameCounter);
        bool off = host.InputDisplay.Frame(host.Core, session.View).IsEmpty == ((osd0 & OsdItems.InputDisplay) == 0);
        fps?.Click?.Invoke();
        Check(session.Osd == osd0 && !session.Settings.ShowFps && off && session.Settings.InputDisplay.Mode == mode0,
            $"{tag}: the same hotkeys and menu item put the HUD back as it was, the input display hidden by its hotkey ({session.Osd}, FPS {session.Settings.ShowFps})");
    }
}
