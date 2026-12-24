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
        Check(Width(MainForm.TiltWaitText) <= MainForm.TiltBindColumn, $"the Tilt wait text is {Width(MainForm.TiltWaitText)} px, the binding column is {MainForm.TiltBindColumn}");
        foreach (bool host in new[] { true, false })
        {
            var intro = MainForm.NetplayInfoLabel(host, 0);
            int need = intro.GetPreferredSize(new Size(intro.Width, 0)).Height;
            Check(need <= intro.Height, $"the netplay {(host ? "host" : "join")} intro box holds its text ({need} of {intro.Height} px)");
        }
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
        // the four Commodore descriptions each end with the same sentence, and fit the menu's 90-character rule
        foreach (var tip in new[] { CommodoreTips.Video, CommodoreTips.Firmware, CommodoreTips.Sid, CommodoreTips.Memory, CommodoreTips.Border })
            Check(tip.EndsWith(" Changing it restarts a running game.", StringComparison.Ordinal) && tip.Length <= 90, $"a Commodore description ends with the restart sentence and is at most 90 characters: \"{tip}\"");
        // holding rewind in hardcore mode says so once per hold, not on each frame
        bool said = false;
        bool first = EmulatorHost.RewindRefusalNotice(true, true, ref said), again = EmulatorHost.RewindRefusalNotice(true, true, ref said);
        EmulatorHost.RewindRefusalNotice(false, true, ref said);
        bool afterRelease = EmulatorHost.RewindRefusalNotice(true, true, ref said);
        Check(first && !again && afterRelease, "holding rewind in hardcore mode is refused once per hold");
        Check(!EmulatorHost.RewindRefusalNotice(true, false, ref said), "holding rewind with hardcore mode off is not refused");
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
}
