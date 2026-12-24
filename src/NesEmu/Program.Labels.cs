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
        Check(Width(MainForm.TiltWaitText) <= MainForm.TiltWaitWidth, $"the Tilt wait text is {Width(MainForm.TiltWaitText)} px, a binding button {MainForm.TiltWaitWidth}");
        foreach (bool host in new[] { true, false })
        {
            int h = TextRenderer.MeasureText(MainForm.NetplayIntro(host), Theme.UiFont, new Size(410, int.MaxValue), TextFormatFlags.WordBreak).Height;
            Check(h <= MainForm.NetplayIntroHeight, $"the netplay {(host ? "host" : "join")} intro fits its box ({h} of {MainForm.NetplayIntroHeight} px)");
        }
        // the Tilt wait keys: Esc cancels and keeps the binding, Delete clears it, any other key binds itself
        Check(MainForm.TiltPick(Keys.Escape) == null, "Esc cancels a Tilt binding");
        Check(MainForm.TiltPick(Keys.Delete) is { } cleared && cleared == default(Bind), "Delete clears a Tilt binding");
        Check(MainForm.TiltPick(Keys.A) is { } keyA && keyA == Bind.Key((int)Keys.A), "a key binds a Tilt binding");
        if (fail == 0) Console.WriteLine("selftest: labels: reset, Tilt and netplay texts fit their widths in every state, Tilt keys as the tip says, 0 failures");
        return fail > 0 ? 42 : 0;
    }
}
