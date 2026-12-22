namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's computer keyboard pass: a C64 BASIC program written to the output folder (BeamRacer's own firmware runs it),
    /// keyboard capture on and off (MainForm.KeyboardCaptureSelfTest), and pasted text typed on the emulated keyboard until BASIC
    /// prints its answer on the screen.
    /// </summary>
    static int CommodoreSelfTest(MainForm form, EmulatorHost host, string outDir)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: computer keyboard: FAIL " + what); } }
        // 10 PRINT "OK" at 0801h: link, line number, PRINT token, the string, end of line, end of program
        string prg = Path.Combine(outDir, "keyboard-test.prg");
        File.WriteAllBytes(prg, [0x01, 0x08, 0x0C, 0x08, 0x0A, 0x00, 0x99, 0x20, 0x22, 0x4F, 0x4B, 0x22, 0x00, 0x00, 0x00]);
        if (!OpenAndRun(form, host, prg, 240)) { Check(false, "open " + prg); return 80; }
        Check(host.Cbm != null && host.HasKeyboard, "the program runs on a C64 with a keyboard");
        if (host.Cbm == null) return 80;
        foreach (var problem in form.KeyboardCaptureSelfTest()) Check(false, problem);
        int n = host.TypeText("PRINT 6*7\n");
        Check(n == 10, $"the text is queued for typing ({n} of 10 characters)");
        for (int i = 0; i < 20 && host.Keyboard.Typer.Busy; i++) RunFrames(host, 30);
        RunFrames(host, 30);
        Check(!host.Keyboard.Typer.Busy, "typing finishes");
        Check(ScreenHas(host.Cbm, "42"), "BASIC printed the answer of the typed line (42)");
        Console.WriteLine($"selftest: computer keyboard pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 81;
    }

    /// <summary>The text (digits and capitals, as screen codes) is on the C64's 40 x 25 text screen.</summary>
    static bool ScreenHas(CommodoreCore.CbmMachine m, string text)
    {
        int at = m.Memory.ScreenPage << 8;
        var screen = new char[1000];
        for (int i = 0; i < screen.Length; i++)
        {
            int c = m.RamPeek((ushort)(at + i)) & 0x7F;
            screen[i] = c is >= 1 and <= 26 ? (char)('A' + c - 1) : c is >= 0x20 and < 0x40 ? (char)c : ' ';
        }
        return new string(screen).Contains(text, StringComparison.Ordinal);
    }
}
