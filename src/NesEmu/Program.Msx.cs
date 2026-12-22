using NesCore.Display;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's MSX pass: the test cartridge (tools/NesTest/fixtures/msx/hello.rom, written by NesTest msxtest) on BeamRacer's
    /// own BIOS through the main window, as an MSX and as an MSX2: it prints "HELLO MSX", the picture, the TV frame, the input
    /// display's joystick, typed text reaching the program's CHGET loop, and a save state.
    /// </summary>
    static int MsxSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: msx: FAIL " + what); } }
        var fixture = FindUp(Path.Combine("tools", "NesTest", "fixtures", "msx", "hello.rom"));
        if (fixture == null) { Check(false, "the test cartridge tools/NesTest/fixtures/msx/hello.rom is missing (NesTest msxtest writes it)"); return 90; }
        var keep = host.MsxModelSetting;
        try
        {
            foreach (var (model, ext) in new[] { (MsxCore.MsxModel.Msx1, ".mx1"), (MsxCore.MsxModel.Msx2, ".mx2") })
            {
                string name = model == MsxCore.MsxModel.Msx1 ? "msx" : "msx2";
                string rom = Path.Combine(outDir, "hello" + ext);
                File.Copy(fixture, rom, true);
                _selftestErrors = new();
                if (!OpenAndRun(form, host, rom, 180)) { Check(false, "open " + rom); continue; }
                var m = host.Msx;
                Check(m != null && m.Model == model, $"{name}: the cartridge runs on the {model}");
                if (m == null) continue;
                Check(SystemMenusScoped(form, host, out var scopeWhy), name + ": " + scopeWhy); // no other system's menus (Program.CloseGame.cs)
                Check(MsxRow(m, 0).Trim() == "HELLO MSX", $"{name}: the program printed HELLO MSX (\"{MsxRow(m, 0)}\")");
                var px = form.GameView.CaptureRaw(out int pw, out int ph);
                PngWriter.Save(Path.Combine(outDir, name + "-raw.png"), px, pw, ph);
                Check(pw >= 256 && ph >= 192 && Colours(px) >= 2, $"{name}: picture {pw}x{ph} with {Colours(px)} colours");
                shot(form, name + "-main");
                var o = form.GameView.Options.Clone();
                o.TvFrame = TvFrameStyle.WoodConsole;
                FrameShot(o.ForSystem(host.RunningSystem, pw, ph), px, pw, ph, Path.Combine(outDir, name + "-frame.png"), Check, 1600, 1200, 500);
                InputDisplayShots(form, host, outDir, name, Check);
                int n = host.TypeText("ab");
                Check(n == 2, $"{name}: the text is queued for typing ({n} of 2)");
                for (int i = 0; i < 20 && host.Keyboard.Typer.Busy; i++) RunFrames(host, 30);
                RunFrames(host, 30);
                Check(MsxRow(m, 0).Contains("ab", StringComparison.Ordinal), $"{name}: typed keys reach the program (\"{MsxRow(m, 0)}\")");
                host.SaveState(9);
                long saved = host.FrameCounter;
                RunFrames(host, 60);
                host.LoadState(9);
                Check(host.FrameCounter == saved, $"{name}: load state restores the frame");
                Check(_selftestErrors.Count == 0, $"{name}: no errors");
                _selftestErrors = null;
            }
        }
        finally { host.MsxModelSetting = keep; _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: msx pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 91;
    }

    /// <summary>Row <paramref name="row"/> of the MSX's 32-column SCREEN 1 text (its name table at 1800h).</summary>
    static string MsxRow(MsxCore.Msx m, int row)
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < 32; i++) { byte b = m.Vdp.Vram[0x1800 + row * 32 + i]; sb.Append(b is >= 32 and < 127 ? (char)b : ' '); }
        return sb.ToString();
    }
}
