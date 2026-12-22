using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's PC Engine pass, opened through the main window with BeamRacer's own test card (PceCore.PceTestCard, written to
    /// the output folder): the game on the PC Engine core with the NES-only menus hidden, its 256 x 240 picture of colour bars, in
    /// the TV frame, stereo sound; button I turns the border white; a save state, frame rewind and the input display.
    /// </summary>
    static int PcEngineSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        var rom = Path.Combine(outDir, "BeamRacer PC Engine test card (Japan).pce");
        File.WriteAllBytes(rom, PceCore.PceTestCard.Build());
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: PC Engine: FAIL " + what); } }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            if (!OpenAndRun(form, host, rom, 120)) { Check(false, "open " + rom); return 71; }
            Check(host.PceActive && host.RunningSystem == ConsoleSystem.PcEngine, "the game runs on the PC Engine (" + host.RunningSystem + ")");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(host.Pce.FrameRate is > 59.7 and < 60.2, $"frame rate {host.Pce.FrameRate:0.0000}");
            Check(host.Core.AudioChannels == 2, "the PC Engine is stereo");
            Check(!host.Pce.TurboGrafx, "a (Japan) card runs on a PC Engine");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "pce-raw.png"), px, w, h);
            Check(w == 256 && h == 240, $"picture is 256 x 240 ({w}x{h})");
            Check(Colours(px) >= 10, $"the colour bars show ({Colours(px)} colours)");
            var o = form.GameView.Options.Clone(); o.TvFrame = TvFrameStyle.BlackTv;
            var d = o.ForSystem(ConsoleSystem.PcEngine, 256, 240);
            Check(d.ActiveTvFrame == TvFrameStyle.BlackTv && d.SourceWidth == 256 && d.SourceHeight == 240, "PC Engine drawn in the TV frame, 256 front pixels by 240 lines");
            shot(form, "pce-main");
            InputDisplayShots(form, host, outDir, "pce", Check);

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
        Console.WriteLine($"selftest: PC Engine pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 73;
    }
}
