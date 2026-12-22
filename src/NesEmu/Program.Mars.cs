using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's 32X pass, on BeamRacer's own 32X test program (<see cref="MarsDemoRom"/>, a moving pattern drawn by the
    /// master SH-2; written to the output folder as a .32x and opened through the main window like a game): the game on the
    /// Mega Drive core with the adapter on the built-in boot ROMs, its 320x224 picture with the 32X layer, stereo, the input
    /// display, a save state and frame rewind.
    /// </summary>
    static int MarsSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: 32X: FAIL " + what); } }
        string rom = Path.Combine(outDir, "BeamRacer 32X test.32x");
        File.WriteAllBytes(rom, MarsDemoRom.Image);
        var mode = MdCore.MarsBiosFile.Mode;
        MdCore.MarsBiosFile.Mode = MdCore.MarsBiosMode.BuiltIn;
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            if (!OpenAndRun(form, host, rom, 240)) { Check(false, "open " + rom); return 64; }
            Check(host.MdActive && host.RunningSystem == ConsoleSystem.Sega32X, "the game runs on the 32X (" + host.RunningSystem + ")");
            Check(host.Md.Mars is { } m && m.Bios.Id == NesCore.Systems.BiosIds.BuiltIn, "the built-in boot ROMs");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(host.Core.AudioChannels == 2, "the 32X is stereo");
            int drawn = host.Md.Mars?.Comm[6] ?? 0;
            Check(drawn > 100, $"the master SH-2 drew {drawn} frames");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "32x-raw.png"), px, w, h);
            Check(w == 320 && h == 224, $"picture is 320 x 224 ({w}x{h})");
            Check(Colours(px) > 100, $"the 32X pattern shows ({Colours(px)} colours)");
            shot(form, "32x-main");
            InputDisplayShots(form, host, outDir, "32x", Check);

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
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; MdCore.MarsBiosFile.Mode = mode; }
        Console.WriteLine($"selftest: 32X pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 65;
    }
}
