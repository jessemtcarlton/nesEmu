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
            TasCheck(form, host, shot, Check);
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: Mega Drive pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 63;
    }
    /// <summary>The TAS editor on the Mega Drive: Tools offers it, the piano roll has the 6-button pad's twelve columns, the
    /// shared demo (input, a marker, a branch, seeks) runs, playback and a seek back work, and closing ends the project.</summary>
    static void TasCheck(MainForm form, EmulatorHost host, Action<Form, string> shot, Action<bool, string> check)
    {
        var ed = form.ShowTasEditor();
        Pump(200);
        check(host.Tas != null, "the TAS editor opens a Mega Drive project");
        if (host.Tas == null) return;
        string cols;
        lock (host.EmuLock) cols = string.Join(" ", host.Tas.Layout.Groups[0].Columns.Select(c => c.Label));
        check(cols == "U D L R A B C S X Y Z M", "TAS columns are the Mega Drive pad's (" + cols + ")");
        string said = ed.Demo();
        check(host.Tas.Frame == 180 && host.Tas.Movie.Branches.Count == 1 && host.Tas.Movie.Markers.Count == 1, "TAS demo: " + said);
        Console.WriteLine("selftest: Mega Drive TAS editor: " + said);
        host.TasSeek(60);
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        while ((host.Tas.Seeking || host.Tas.Frame != 60) && t0.Elapsed.TotalSeconds < 10) Pump(20);
        check(host.Tas.Frame == 60, $"TAS seek back to 60 (frame {host.Tas.Frame})");
        host.Paused = false;
        t0.Restart();
        while (host.Tas.Frame < 120 && t0.Elapsed.TotalSeconds < 10) Pump(20);
        host.Paused = true;
        Pump(50);
        check(host.Tas.Frame >= 120, $"TAS playback from 60 reached frame {host.Tas.Frame}");
        ed.SafeRefresh();
        Pump(100);
        shot(ed, "md-tas-editor");
        lock (host.EmuLock) host.Tas.Dirty = false; // no save prompt
        ed.Close();
        Pump(100);
        check(host.Tas == null, "closing the TAS editor ends the project");
    }
}
