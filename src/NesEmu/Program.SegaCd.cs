using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Sega CD pass, on NesTest's test disc (<see cref="SegaCdTestDisc"/>: a cue sheet with BeamRacer's own 68000
    /// programs and an audio track, written to the output folder and opened through the main window like a game): the disc on
    /// the Mega Drive core with the Sega CD on the built-in BIOS, the sub CPU's tests done, the graphics ASIC's picture shown by
    /// the main CPU, stereo, the media bay with the disc, the input display, a save state and frame rewind.
    /// </summary>
    static int SegaCdSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Sega CD: FAIL " + what); } }
        string dir = Path.Combine(outDir, "segacd-disc");
        Directory.CreateDirectory(dir);
        SegaCdTestDisc.WriteDisc(dir);
        string cue = Path.Combine(dir, "BRTEST.cue");
        var mode = MdCore.McdBiosFile.Mode;
        MdCore.McdBiosFile.Mode = MdCore.McdBiosMode.BuiltIn;
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            if (!OpenAndRun(form, host, cue, 360)) { Check(false, "open " + cue); return 66; }
            Check(host.MdActive && host.RunningSystem == ConsoleSystem.SegaCd, "the disc runs on the Sega CD (" + host.RunningSystem + ")");
            var cd = host.Md.Mcd;
            Check(cd is { } c && c.Bios.Id == BiosIds.BuiltIn, "the built-in BIOS");
            Check(cd?.Read16(0xFF8020) == 0x600D, $"the sub CPU's test program finished ({cd?.Read16(0xFF8020):X4})");
            Check(host.MediaBay is { } bay && bay.Set.Count == 1 && bay.Mounted(MdCore.MegaCd.DriveSlot) == 0, "the media bay holds the disc");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(host.Core.AudioChannels == 2, "the Sega CD is stereo");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "segacd-raw.png"), px, w, h);
            Check(Colours(px) > 4, $"the boot screen or the ASIC picture shows ({Colours(px)} colours)");
            shot(form, "segacd-main");
            InputDisplayShots(form, host, outDir, "segacd", Check);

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
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; MdCore.McdBiosFile.Mode = mode; }
        Console.WriteLine($"selftest: Sega CD pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 67;
    }
}
