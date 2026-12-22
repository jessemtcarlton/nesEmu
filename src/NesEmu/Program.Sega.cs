using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Master System and Game Gear passes (FluBBa's VDP test from testroms/sms; skipped when missing), opened
    /// through the main window: the Master System picture 256x192 in the TV frame with the NES-only menus hidden, the test's
    /// results page, a save state and frame rewind, the input display; then the same ROM as a Game Gear game (a copy named .gg
    /// in the output folder): 160x144, no frame, stereo sound.
    /// </summary>
    static int SegaSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        var rom = FindUp(Path.Combine("testroms", "sms", "vdptest", "VDPTEST.sms"));
        if (rom == null) { Console.WriteLine("selftest: Master System pass skipped (testroms/sms not found)"); return 0; }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Sega: FAIL " + what); } }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            if (!OpenAndRun(form, host, rom, 240)) { Check(false, "open " + rom); return 51; }
            Check(host.SmsActive && host.RunningSystem == ConsoleSystem.MasterSystem, "the game runs on the Master System (" + host.RunningSystem + ")");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(Math.Abs(host.Sms.FrameRate - 59.9227) < 0.001, $"frame rate {host.Sms.FrameRate:0.0000}");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "sms-raw.png"), px, w, h);
            Check(w == 256 && h == 192, $"picture is 256x192 ({w}x{h})");
            Check(Colours(px) >= 2, $"the test's menu shows ({Colours(px)} colours)");
            var o = form.GameView.Options.Clone(); o.TvFrame = TvFrameStyle.BlackTv;
            var d = o.ForSystem(ConsoleSystem.MasterSystem, 256, 192);
            Check(d.ActiveTvFrame == TvFrameStyle.BlackTv && d.SourceWidth == 256 && d.SourceHeight == 192, "Master System drawn in the TV frame, 256x192");
            shot(form, "sms-main");
            InputDisplayShots(form, host, outDir, "sms", Check);

            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, $"load state restores the frame ({host.FrameCounter} vs {saved})");
            RunFrames(host, 30);
            long now = host.FrameCounter;
            string r = host.FrameRewind();
            Check(r.Length == 0 && host.FrameCounter < now, $"frame rewind steps back ({now} -> {host.FrameCounter}: {r})");

            // the Game Gear: the same program on the handheld's VDP, its LCD window and stereo sound
            string gg = Path.Combine(outDir, "vdptest-as-gamegear.gg");
            File.Copy(rom, gg, true);
            if (!OpenAndRun(form, host, gg, 240)) { Check(false, "open " + gg); return 52; }
            Check(host.SmsActive && host.RunningSystem == ConsoleSystem.GameGear, "the copy runs on the Game Gear (" + host.RunningSystem + ")");
            px = form.GameView.CaptureRaw(out w, out h);
            PngWriter.Save(Path.Combine(outDir, "gg-raw.png"), px, w, h);
            Check(w == 160 && h == 144, $"picture is 160x144 ({w}x{h})");
            Check(host.Core.AudioChannels == 2, "the Game Gear is stereo");
            var g = o.ForSystem(ConsoleSystem.GameGear, 160, 144);
            Check(g.ActiveTvFrame == TvFrameStyle.None && g.SourceWidth == 160 && g.SourceHeight == 144, "Game Gear drawn without a frame (none made for it yet), 160x144");
            shot(form, "gg-main");
            host.SaveState(9);
            RunFrames(host, 30);
            host.LoadState(9);
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: Master System / Game Gear pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 53;
    }
}
