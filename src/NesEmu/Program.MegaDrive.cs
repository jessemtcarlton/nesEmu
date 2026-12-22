using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Mega Drive pass (the 240p test suite from testroms/md; skipped when missing), opened through the main
    /// window: the game on the Mega Drive core with the NES-only menus hidden, its 320x224 picture (the sharp copy on the HD
    /// path, the 256-wide front picture for filters and thumbnails), in the TV frame; Start opens the menu; a save state, frame
    /// rewind and the input display.
    /// </summary>
    static int MegaDriveSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        var rom = FindUp(Path.Combine("testroms", "md", "240p", "240pSuite-1.21.bin"));
        if (rom == null) { Console.WriteLine("selftest: Mega Drive pass skipped (testroms/md not found)"); return 0; }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Mega Drive: FAIL " + what); } }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            if (!OpenAndRun(form, host, rom, 420)) { Check(false, "open " + rom); return 61; }
            Check(host.MdActive && host.RunningSystem == ConsoleSystem.MegaDrive, "the game runs on the Mega Drive (" + host.RunningSystem + ")");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(Math.Abs(host.Md.FrameRate - 59.9227) < 0.001, $"frame rate {host.Md.FrameRate:0.0000}");
            Check(host.Core.AudioChannels == 2, "the Mega Drive is stereo");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "md-raw.png"), px, w, h);
            Check(w is 320 or 256 && h == 224, $"picture is 320 or 256 x 224 ({w}x{h})");
            Check(Colours(px) >= 2, $"the suite's screen shows ({Colours(px)} colours)");
            var o = form.GameView.Options.Clone(); o.TvFrame = TvFrameStyle.BlackTv;
            var d = o.ForSystem(ConsoleSystem.MegaDrive, 256, 224);
            Check(d.ActiveTvFrame == TvFrameStyle.BlackTv && d.SourceWidth == 256 && d.SourceHeight == 224, "Mega Drive drawn in the TV frame, 256 front pixels by 224 lines");
            shot(form, "md-main");
            InputDisplayShots(form, host, outDir, "md", Check);

            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, $"load state restores the frame ({host.FrameCounter} vs {saved})");
            RunFrames(host, 30);
            long now = host.FrameCounter;
            string r = host.FrameRewind();
            Check(r.Length == 0 && host.FrameCounter < now, $"frame rewind steps back ({now} -> {host.FrameCounter}: {r})");
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: Mega Drive pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 63;
    }
}
