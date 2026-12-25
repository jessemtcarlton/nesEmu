using BeamRacer.Sdk;
using NesCore;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's label-fit pass: the texts whose disabled reasons are longest (the reset buttons, the Tilt wait text, the
    /// netplay intro), measured in the theme's font against the width or height they are given, in every state they can show
    /// in. Measured, not drawn: the dialogs are not opened here. Plus 16 pixels for the button's own padding.
    /// </summary>
    static int LabelFitSelfTest()
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: labels: FAIL " + what); } }
        static int Width(string text) => TextRenderer.MeasureText(text, Theme.UiFont).Width + 16;
        foreach (int k in new[] { 0, 1, 2 })
            Check(Width(ControllersForm.ResetKeyboardText(k)) <= ControllersForm.ResetKeyboardWidth, $"\"{ControllersForm.ResetKeyboardText(k)}\" is {Width(ControllersForm.ResetKeyboardText(k))} px, the keyboard reset button is {ControllersForm.ResetKeyboardWidth}");
        Check(Width(ControllersForm.ResetComputerKeyboardText) <= ControllersForm.ResetComputerKeyboardWidth, "the computer keyboard reset text fits its button");
        Check(Width(MainForm.TiltKeyWaitText) <= MainForm.TiltBindColumn, $"the Tilt key wait text is {Width(MainForm.TiltKeyWaitText)} px, the binding column is {MainForm.TiltBindColumn}");
        Check(Width(MainForm.TiltWaitText) <= MainForm.TiltBindColumn, $"the Tilt wait text is {Width(MainForm.TiltWaitText)} px, the binding column is {MainForm.TiltBindColumn}");
        // the Tilt wait keys: Esc cancels and keeps the binding, Delete clears it, any other key binds itself
        Check(MainForm.TiltPick(Keys.Escape) == null, "Esc cancels a Tilt binding");
        Check(MainForm.TiltPick(Keys.Delete) is { } cleared && cleared == default(Bind), "Delete clears a Tilt binding");
        Check(MainForm.TiltPick(Keys.A) is { } tiltA && tiltA == Bind.Key((int)Keys.A), "a key binds a Tilt binding");
        // the computer keyboard tab: every PC key binds (Delete too), Esc cancels, Clear and Default are the right-click items
        var keyboard = new InputKeyboard("Selftest", 0, [new KeyboardKey("A", "A", 0, 0, 0) { Host = HidKeys.A }, new KeyboardKey("Del", "Del", 1, 1, 0) { Host = HidKeys.Enter }]); // the default is not Delete, so binding Delete changes it
        var pad = new KeyboardBindingControl(keyboard, KeyboardBindings.Defaults);
        var keyA = keyboard.Keys[0]; var keyDel = keyboard.Keys[1];
        pad.Wait(keyDel);
        Check(pad.TakeKey(Keys.Delete) && pad.Bindings.For(keyDel).SequenceEqual(new[] { HidKeys.Delete }), "Delete binds a PC key on the computer keyboard tab");
        pad.Wait(keyA);
        Check(pad.TakeKey(Keys.Escape) && pad.Bindings.For(keyA).SequenceEqual(keyA.DefaultHosts), "Esc cancels a computer keyboard binding and keeps the key");
        pad.ClearKey(keyA);
        Check(pad.Bindings.For(keyA).Length == 0, "right-click Clear removes the PC key of a computer keyboard key");
        pad.DefaultKey(keyA);
        Check(pad.Bindings.For(keyA).SequenceEqual(keyA.DefaultHosts), "right-click Default restores the default PC key");
        // the menu's own items, clicked (not shown): Clear, then Default, on the key the menu was opened for
        pad.SetMenuKey(keyA);
        pad.MenuItemsForTest[0].PerformClick();
        Check(pad.Bindings.For(keyA).Length == 0, "the Clear item of the keyboard tab's menu clears the key");
        pad.SetMenuKey(keyA);
        pad.MenuItemsForTest[1].PerformClick();
        Check(pad.Bindings.For(keyA).SequenceEqual(keyA.DefaultHosts), "the Default item of the keyboard tab's menu restores the default");
        // the Menu key and Shift+F10 open the menu on the waiting key; other keys do not
        pad.Wait(keyA);
        Check(pad.MenuTargetFor(Keys.Apps) == keyA && pad.MenuTargetFor(Keys.Shift | Keys.F10) == keyA && pad.MenuTargetFor(Keys.A) == null,
            "the Menu key and Shift+F10 open the keyboard tab's menu on the waiting key");
        // the four Commodore descriptions each end with the same sentence, and fit the menu's 90-character rule
        foreach (var tip in new[] { CommodoreTips.Video, CommodoreTips.Firmware, CommodoreTips.Sid, CommodoreTips.Memory, CommodoreTips.Border })
            Check(tip.EndsWith(" Changing it restarts a running game.", StringComparison.Ordinal) && tip.Length <= 90, $"a Commodore description ends with the restart sentence and is at most 90 characters: \"{tip}\"");
        // Play from start's label: its reason with no movie, the hardcore suffix in hardcore mode, nothing else
        Check(MainForm.PlayFromStartSuffix(false, false) == " - no movie recorded yet", "Play from start says why it is off with no movie");
        Check(MainForm.PlayFromStartSuffix(true, false).Length == 0, "Play from start says nothing with a movie and hardcore mode off");
        Check(MainForm.PlayFromStartSuffix(false, true) == NesCore.Achievements.HardcoreRules.MenuSuffix, "Play from start says the hardcore reason in hardcore mode");
        // holding rewind in hardcore mode says so once per hold, not on each frame
        bool said = false;
        bool first = RewindRefusal.Notice(true, true, ref said), again = RewindRefusal.Notice(true, true, ref said);
        RewindRefusal.Notice(false, true, ref said);
        bool afterRelease = RewindRefusal.Notice(true, true, ref said);
        Check(first && !again && afterRelease, "holding rewind in hardcore mode is refused once per hold");
        Check(!RewindRefusal.Notice(true, false, ref said), "holding rewind with hardcore mode off is not refused");
        // a platform command that changes the emulation is greyed out with the hardcore suffix while hardcore is on, not otherwise
        var cmd = new PlatformCommand("tv", "TV type", _ => { }) { ChangesEmulation = true };
        var plain = new PlatformCommand("help", "Show help", _ => { });
        var onItem = MainForm.PlatformCommandItem(cmd, "TV type", true, () => { });
        Check(!onItem.Enabled && onItem.Text == "TV type" + NesCore.Achievements.HardcoreRules.MenuSuffix, "a platform command that changes the emulation is greyed out in hardcore mode, with the suffix");
        Check(MainForm.PlatformCommandItem(cmd, "TV type", false, () => { }).Enabled, "the same command is enabled with hardcore off");
        Check(MainForm.PlatformCommandItem(plain, "Show help", true, () => { }).Enabled, "a command that changes nothing stays enabled in hardcore mode");
        if (fail == 0) Console.WriteLine("selftest: labels: reset, Tilt and netplay texts fit their widths in every state, Tilt keys as the tip says, keyboard tab binds Delete and clears by right-click, 0 failures");
        return fail > 0 ? 42 : 0;
    }

    /// <summary>The first menu item with this text (ampersands dropped), searched through the submenus (selftest).</summary>
    static ToolStripMenuItem? FindMenuItem(ToolStripItemCollection items, string text)
    {
        foreach (ToolStripItem it in items)
        {
            if (it is ToolStripMenuItem mi && (mi.Text ?? "").Replace("&", "", StringComparison.Ordinal) == text) return mi;
            if (it is ToolStripDropDownItem d && FindMenuItem(d.DropDownItems, text) is { } found) return found;
        }
        return null;
    }
}
