using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Atari pass: the 2600, 7800 and Lynx test programs (tools/NesTest/fixtures/atari, written for BeamRacer) through the
    /// main window on the built-in Atari platforms: the core runs them, the picture, the TV frame, the input display drawn from
    /// the platform's joystick, a save state, a console switch command (the Lynx has none; its frame is the handheld one).
    /// </summary>
    static int AtariSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: atari: FAIL " + what); } }
        foreach (var (id, file, w, h) in new[] { ("atari.2600", "bars2600.a26", 160, 228), ("atari.7800", "box7800.a78", 320, 240), ("atari.lynx", "box_lynx.lnx", 160, 102) })
        {
            var platform = Platforms.Find(id);
            var rom = FindUp(Path.Combine("tools", "NesTest", "fixtures", "atari", file));
            if (platform == null || rom == null) { Check(false, $"{id}: platform {(platform == null ? "not registered" : "ok")}, test program {rom ?? "missing"}"); continue; }
            string name = Path.GetFileNameWithoutExtension(file);
            _selftestErrors = new();
            form.TestAnswer = _ => true;
            try
            {
                if (!OpenAndRun(form, host, rom, 240)) { Check(false, "open " + rom); continue; }
                Check(host.PluginActive && host.RunningSystem == platform.System, $"{name} runs on {platform.Name} ({ConsoleSystems.Name(host.RunningSystem)})");
                var px = form.GameView.CaptureRaw(out int pw, out int ph);
                PngWriter.Save(Path.Combine(outDir, name + "-raw.png"), px, pw, ph);
                Check(pw == w && ph == h && Colours(px) >= 3, $"{name}: picture {pw}x{ph} with {Colours(px)} colours");
                shot(form, name + "-main");
                var o = form.GameView.Options.Clone();
                var d = o.ForSystem(platform.System, pw, ph);
                FrameShot(d, px, pw, ph, Path.Combine(outDir, name + "-frame.png"), Check);
                InputDisplayShots(form, host, outDir, name, Check);
                host.SaveState(9);
                long saved = host.FrameCounter;
                RunFrames(host, 60);
                host.LoadState(9);
                Check(host.FrameCounter == saved, $"{name}: load state restores the frame");
                if (platform.Commands.Count > 0) Check(host.RunPluginCommand(platform.Commands[0]) == null, $"{name}: the console switch command runs");
                Check(_selftestErrors.Count == 0, $"{name}: no errors");
            }
            finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        }
        Console.WriteLine($"selftest: atari pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 74;
    }
}
