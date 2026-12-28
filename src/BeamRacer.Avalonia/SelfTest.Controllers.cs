using Avalonia.Controls;
using Avalonia.Interactivity;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// Input > Controllers (headless, the shared ControllersEditor under it): the three tabs shot in the theme with every tooltip
// audited; a key captured into a binding, Esc cancelling and Delete clearing; a capture from the controller diagram; a
// conflict reported; a hotkey captured with its modifier; swapping players; OK applying the bindings to the session and the
// settings (put back after).
static partial class SelfTest
{
    static void ControllersChecks(AppSession session, AppCommands commands)
    {
        var keep = session.Map.Clone();
        var host = session.Host;
        var w = new ControllersWindow(session.Platform.Pads, session.Map, host.Nes.InputConfig, session.Settings.AutoDevices, ConsoleSystem.Nes) { TestKeysLive = true };
        w.Show();
        Pump();
        w.Tick();
        using (var shot = Shot(w, "avalonia-controllers-players")) Check(shot != null && DarkCorner(shot), "controllers: the Players tab is drawn in the dark theme");
        var rows = w.TestDeviceRows.ToList();
        Check(rows.Contains("Keyboard") && rows.Contains("Mouse buttons") && w.TestNowDriven(0).Contains("Keyboard", StringComparison.Ordinal),
            $"controllers: the devices list and who drives player 1 ({string.Join(", ", rows)}; {w.TestNowDriven(0)})");
        TipsAudit(w, "controllers");

        w.TestSelectTab(1);
        w.TestShowConsole(ConsoleSystem.Nes);
        w.TestSelectPlayer(0);
        Pump();
        var keys = w.TestKeys;
        void Press(int vk) { keys.Set(vk, 0, true); w.Tick(); keys.Set(vk, 0, false); w.Tick(); }
        static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        int action0 = ControllersEditor.RowAction(ConsoleSystem.Nes, 0);
        Click(w.TestBindButton(0, 0));
        bool waiting = w.TestCapturing && w.TestBindText(0, 0).StartsWith("Press", StringComparison.Ordinal);
        Press('K');
        var kb = InputConflicts.Table(w.Map, Math.Max(0, w.Map.Player[0].Keyboard - 1));
        Check(waiting && !w.TestCapturing && kb[action0, 0] == Bind.Key('K') && w.TestBindText(0, 0) == Bind.Key('K').Display,
            $"controllers: a binding waits for a key and takes K ({w.TestBindText(0, 0)}; {w.TestStatus})");
        string before = w.TestBindText(1, 0);
        Click(w.TestBindButton(1, 0));
        Press(Vk.Escape);
        string cancelled = w.TestStatus;
        Click(w.TestBindButton(1, 1));
        Press(Vk.Delete);
        Check(cancelled == "Cancelled." && w.TestBindText(1, 0) == before && w.TestBindText(1, 1) == "(none)",
            $"controllers: Esc cancels and Delete clears ({cancelled}; {w.TestBindText(1, 1)})");
        w.TestDiagramClick(2);
        bool diagramWaits = w.TestCapturing && w.TestDiagram.Capturing == 2;
        Press('J');
        int action2 = ControllersEditor.RowAction(ConsoleSystem.Nes, 2);
        Check(diagramWaits && kb[action2, 0] == Bind.Key('J') && w.TestDiagram.Diagram?.Callouts.Count == InputMap.RowsFor(ConsoleSystem.Nes).Count,
            $"controllers: a button on the diagram takes the next key ({w.TestStatus})");
        w.TestSetBind(new BindTarget(BindTarget.HotkeyTable, (int)Hotkey.Pause, 1), Bind.Key('K'));
        Check(w.TestConflictText.Contains("Hotkey: Pause", StringComparison.Ordinal), $"controllers: a key on a button and a hotkey is a conflict ({w.TestConflictText})");
        w.TestSetBind(new BindTarget(BindTarget.HotkeyTable, (int)Hotkey.Pause, 1), default);
        w.TestHeld = 0b1011;
        w.Tick();
        using (Shot(w, "avalonia-controllers-buttons")) { }
        w.TestHeld = null;

        w.TestSelectTab(2);
        Pump();
        Click(w.TestHotkeyButton((int)Hotkey.Pause, 1));
        keys.Set(Vk.LControl, 0, true);
        keys.Set('P', 0, true);
        w.Tick();
        keys.Set('P', 0, false); keys.Set(Vk.LControl, 0, false);
        w.Tick();
        var hot = w.Map.Hotkeys[(int)Hotkey.Pause, 1];
        Check(hot.IsKey && hot.Code == 'P' && (hot.Mod & Bind.ModCtrl) != 0, $"controllers: a hotkey takes Ctrl+P ({w.TestHotkeyText((int)Hotkey.Pause, 1)})");
        using (Shot(w, "avalonia-controllers-hotkeys")) { }

        w.Map.Player[1].Keyboard = 2;
        int k0 = w.Map.Player[0].Keyboard;
        w.TestSwap(0, 1);
        Check(w.Map.Player[0].Keyboard == 2 && w.Map.Player[1].Keyboard == k0 && w.TestStatus == "Players 1 and 2 swapped.", $"controllers: swapping players ({w.TestStatus})");
        w.TestSwap(0, 1);

        w.TestOk();
        Pump();
        Check(w.Accepted, "controllers: OK closes the window and keeps the changes");
        commands.ApplyControllers(w.Map, w.Config, w.AutoDevices);
        var applied = InputConflicts.Table(session.Map, Math.Max(0, session.Map.Player[0].Keyboard - 1))[action0, 0];
        var saved = InputMap.FromSettings(session.Settings.InputMap);
        Check(applied == Bind.Key('K') && InputConflicts.Table(saved, Math.Max(0, saved.Player[0].Keyboard - 1))[action0, 0] == Bind.Key('K')
              && session.Host.Input.Resolver.MatchKey('P', Bind.ModCtrl, false) == (int)Hotkey.Pause,
            "controllers: OK puts the bindings in effect and in the settings (Ctrl+P pauses)");
        session.SetMap(keep);
        session.Settings.Save();
    }

    /// <summary>The window's top-left corner is the theme's dark background, not a light default.</summary>
    static bool DarkCorner(Avalonia.Media.Imaging.WriteableBitmap shot)
    {
        using var fb = shot.Lock();
        int v = System.Runtime.InteropServices.Marshal.ReadInt32(fb.Address + 4 * fb.RowBytes + 4 * 4);
        int r = v & 0xFF, g = (v >> 8) & 0xFF, b = (v >> 16) & 0xFF;
        return r + g + b < 3 * 80;
    }
}
