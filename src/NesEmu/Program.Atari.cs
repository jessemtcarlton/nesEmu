using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Atari pass: the 2600, 5200, 7800 and Lynx test programs (tools/NesTest/fixtures/atari, written for BeamRacer) through the
    /// main window on the built-in Atari platforms: the core runs them, the picture, the TV frame, the input display drawn from
    /// the platform's joystick, a save state, a console switch command (the Lynx has none; its frame is the handheld one).
    /// </summary>
    static int AtariSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: atari: FAIL " + what); } }
        // the 2600's, 5200's, 7800's and the Jaguar test program's 320-wide pictures: the window's front is 256 wide (the full width goes through the HD picture, as the Mega Drive's)
        foreach (var (id, file, w, h) in new[] { ("atari.2600", "bars2600.a26", 256, 228), ("atari.5200", "box5200.a52", 256, 240), ("atari.7800", "box7800.a78", 256, 240), ("atari.lynx", "box_lynx.lnx", 160, 102), ("atari.jaguar", "box_jaguar.abs", 256, 231) })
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
                Check(SystemMenusScoped(form, host, out var scopeWhy), name + ": " + scopeWhy); // Program.CloseGame.cs
                var px = form.GameView.CaptureRaw(out int pw, out int ph);
                PngWriter.Save(Path.Combine(outDir, name + "-raw.png"), px, pw, ph);
                Check(pw == w && ph == h && Colours(px) >= 2, $"{name}: picture {pw}x{ph} with {Colours(px)} colours");
                shot(form, name + "-main");
                var o = form.GameView.Options.Clone();
                o.TvFrame = TvFrameStyle.WoodConsole; // the consoles' TV frame (the Lynx keeps its own handheld case)
                var d = o.ForSystem(platform.System, pw, ph);
                // the consoles in the TV frame at a desktop window's size (a TV's screen is a small part of it), the Lynx in its case
                if (platform.Frame == null) FrameShot(d, px, pw, ph, Path.Combine(outDir, name + "-frame.png"), Check, 1600, 1200, 500);
                else FrameShot(d, px, pw, ph, Path.Combine(outDir, name + "-frame.png"), Check);
                InputDisplayShots(form, host, outDir, name, Check);
                host.SaveState(9);
                long saved = host.FrameCounter;
                RunFrames(host, 60);
                host.LoadState(9);
                Check(host.FrameCounter == saved, $"{name}: load state restores the frame");
                if (platform.Commands.Count > 0) Check(host.RunPluginCommand(platform.Commands[0]) == null, $"{name}: the console switch command runs");
                // the Platforms menu built with hardcore mode on: a command that changes the game is greyed out with the suffix
                if (platform.Commands.Any(c => c.ChangesEmulation))
                {
                    form.HardcoreForTest = true;
                    var platformsMenu = FindMenuItem(form.MenuRootsForTest, "Platforms");
                    platformsMenu?.ShowDropDown();
                    foreach (var cmd in platform.Commands.Where(c => c.ChangesEmulation))
                    {
                        string label = platform.Text(cmd.Label, System.Globalization.CultureInfo.CurrentUICulture.Name);
                        var item = platformsMenu?.DropDownItems.OfType<ToolStripMenuItem>().FirstOrDefault(m => (m.Text ?? "").Contains(label, StringComparison.Ordinal));
                        Check(item is { Enabled: false } && (item.Text ?? "").EndsWith(NesCore.Achievements.HardcoreRules.MenuSuffix, StringComparison.Ordinal),
                            $"{name}: \"{label}\" changes the game and is greyed out with its reason in hardcore mode, from the Platforms menu");
                    }
                    platformsMenu?.HideDropDown();
                    form.HardcoreForTest = null;
                }
                Check(_selftestErrors.Count == 0, $"{name}: no errors");
            }
            finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        }
        // the 400/800/XL/XE: the binary load file hello8 (CIO, a deferred VBI, K:) on the built-in OS, its keyboard
        var xex = FindUp(Path.Combine("tools", "NesTest", "fixtures", "atari", "hello8.xex"));
        if (xex == null) Check(false, "hello8.xex missing");
        else
        {
            _selftestErrors = new();
            form.TestAnswer = _ => true;
            try
            {
                if (!OpenAndRun(form, host, xex, 240)) Check(false, "open " + xex);
                else
                {
                    Check(host.A8 != null && host.HasKeyboard, "hello8 runs on an Atari computer with a keyboard");
                    Check(SystemMenusScoped(form, host, out var scopeWhy), "hello8: " + scopeWhy); // Program.CloseGame.cs
                    var px = form.GameView.CaptureRaw(out int pw, out int ph);
                    PngWriter.Save(Path.Combine(outDir, "hello8-raw.png"), px, pw, ph);
                    Check(ph == 240 && Colours(px) >= 2, $"hello8: picture {pw}x{ph} with {Colours(px)} colours");
                    shot(form, "hello8-main");
                    var o = form.GameView.Options.Clone();
                    o.TvFrame = TvFrameStyle.WoodConsole;
                    FrameShot(o.ForSystem(ConsoleSystem.Atari8Bit, pw, ph), px, pw, ph, Path.Combine(outDir, "hello8-frame.png"), Check, 1600, 1200, 500);
                    InputDisplayShots(form, host, outDir, "hello8", Check);
                    int keys = host.A8!.Ram[0x603];
                    host.TypeText("Q");
                    for (int i = 0; i < 10 && host.Keyboard.Typer.Busy; i++) RunFrames(host, 10);
                    RunFrames(host, 10);
                    Check(host.A8.Ram[0x603] == keys + 1 && host.A8.Ram[0x602] == 'Q', $"hello8: a typed Q reaches K: ({host.A8.Ram[0x602]:X2})");
                    host.SaveState(9);
                    long saved = host.FrameCounter;
                    RunFrames(host, 60);
                    host.LoadState(9);
                    Check(host.FrameCounter == saved, "hello8: load state restores the frame");
                    Check(_selftestErrors.Count == 0, "hello8: no errors");
                }
            }
            finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        }
        Console.WriteLine($"selftest: atari pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 74;
    }
}
