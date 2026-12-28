using Avalonia.Headless;
using Avalonia.Input;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Controllers window's Keyboard tab (the shared KeyboardBindingEditor under it), with the Commodore 64's keyboard: the tab
// is there, a key clicked waits and the PC key pressed in the window binds by position (and leaves the key that had it), Esc
// cancels, the right-click Clear and Default, Reset all; the tab shot in the theme with its tips; a window without a keyboard
// has no tab.
static partial class SelfTest
{
    static void KeyboardTabChecks(AppSession session)
    {
        var host = session.Host;
        var plain = new ControllersWindow(session.Platform.Pads, session.Map, host.Nes.InputConfig, session.Settings.AutoDevices, ConsoleSystem.Nes);
        Check(plain.TestKeyboardView == null, "keyboard tab: a machine without a keyboard has no Keyboard tab");
        plain.Close();
        var kb = CommodoreCore.CbmKeyboard.C64;
        var w = new ControllersWindow(session.Platform.Pads, session.Map, host.Nes.InputConfig, session.Settings.AutoDevices, ConsoleSystem.Commodore64, kb, null);
        w.Show();
        try
        {
            w.TestSelectTab(3);
            Pump();
            var view = w.TestKeyboardView!;
            var ed = view.Editor;
            Check(w.SelectedTabName == KeyboardBindingEditor.TabName && ed.Keyboard.Keys.Count > 40, $"keyboard tab: the C64 keyboard shows ({ed.Keyboard.Keys.Count} keys)");
            var q = ed.Keyboard.Keys.First(k => k.DefaultHosts.Contains(HidKeys.Q));
            var w1 = ed.Keyboard.Keys.First(k => k.DefaultHosts.Contains(HidKeys.W));
            view.TestClick(q);
            Check(ed.Waiting == q && ed.BoundText(q) == KeyboardBindingEditor.WaitingText, "keyboard tab: a clicked key waits for its PC key");
            w.KeyPress(Key.W, RawInputModifiers.None, PhysicalKey.W, null);
            Pump();
            Check(ed.Waiting == null && ed.Bindings.For(q).SequenceEqual([HidKeys.W]) && !ed.Bindings.For(w1).Contains(HidKeys.W),
                $"keyboard tab: the PC key pressed binds by position and leaves the key that had it ({ed.BoundText(q)}; {w1.Label} {ed.BoundText(w1)}; {w.TestStatus})");
            view.TestClick(w1);
            w.KeyPress(Key.Escape, RawInputModifiers.None, PhysicalKey.Escape, null);
            Pump();
            Check(ed.Waiting == null && ed.Bindings.For(w1).Length == 0 && w.TestStatus == "Cancelled", $"keyboard tab: Esc cancels and keeps the key ({w.TestStatus})");
            view.TestMenu(q, clear: true);
            bool cleared = ed.Bindings.For(q).Length == 0;
            view.TestMenu(q, clear: false);
            Check(cleared && ed.Bindings.For(q).SequenceEqual(q.DefaultHosts), "keyboard tab: right-click Clear and Default");
            using (var shot = Shot(w, "avalonia-controllers-keyboard")) Check(shot != null && DarkCorner(shot), "keyboard tab: drawn in the dark theme");
            TipsAudit(w, "keyboard tab");
            ed.ResetAll();
            Check(ed.Bindings.IsDefault && w.KeyboardBindings!.IsDefault, "keyboard tab: Reset all puts every key back");
        }
        finally { w.Close(); }
    }
}
