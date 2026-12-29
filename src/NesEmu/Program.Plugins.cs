using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's plugin pass: needs the sample plugin beside the exe (plugins\Glimmer\Glimmer.dll, from samples/SamplePlatform)
    /// and <c>--approve-plugins</c>; skipped otherwise. Settings &gt; Plugins and the platform's Settings page (made from its schema),
    /// then the sample cartridge through the main window: the plugin core runs it, its picture, stereo sound, its own frame, the
    /// input display drawn from its controller drawing, a save state and frame rewind, and a plugin command.
    /// </summary>
    static int PluginSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        var loaded = PluginLoader.Records;
        Console.WriteLine($"selftest: plugins found: {loaded.Count} ({string.Join("; ", loaded.Select(r => $"{r.Name} {r.Version}: {r.State} {r.Reason}"))})");
        var glimmer = Platforms.Find("sample.glimmer");
        var rom = FindUp(Path.Combine("samples", "SamplePlatform", "roms", "starcatch.glim"));
        if (glimmer == null || rom == null)
        {
            Console.WriteLine("selftest: plugin pass skipped (put Glimmer.dll in plugins\\Glimmer beside the exe and pass --approve-plugins)");
            return 0;
        }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: plugin: FAIL " + what); } }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            // Settings > Plugins and the platform's own page (made from its schema), then put back
            var settingsWindow = form.ShowSettings("plugins");
            Pump(200);
            shot(settingsWindow, "plugins-help");
            settingsWindow.ShowPage(NesCore.Help.SettingsTopics.PluginPrefix + glimmer.Id);
            Pump(200);
            Check(settingsWindow.CurrentPageId == NesCore.Help.SettingsTopics.PluginPrefix + glimmer.Id, "the platform has its own Settings page");
            shot(settingsWindow, "plugin-settings");
            settingsWindow.Close();
            if (!OpenAndRun(form, host, rom, 300)) { Check(false, "open " + rom); return 71; }
            Check(host.PluginActive && host.RunningSystem == glimmer.System, "the game runs on the plugin's core (" + ConsoleSystems.Name(host.RunningSystem) + ")");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(host.Core.AudioChannels == 2 && Math.Abs(host.Core.FrameRate - 60) < 1e-9, "stereo, 60 fps");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "plugin-raw.png"), px, w, h);
            Check(w == 160 && h == 144 && Colours(px) >= 3, $"picture 160x144 with the playfield ({w}x{h}, {Colours(px)} colours)");
            shot(form, "plugin-main");
            // the platform's own frame around the picture, as the window draws it with the handheld frame on Auto
            var o = form.GameView.Options.Clone(); o.HandheldFrame = HandheldFrameChoice.Auto;
            var d = o.ForSystem(glimmer.System, 160, 144);
            Check(d.ActiveTvFrame == TvFrameStyle.PlatformFrame, $"the platform's frame is chosen ({d.ActiveTvFrame})");
            FrameShot(d, px, w, h, Path.Combine(outDir, "plugin-frame.png"), Check);
            InputDisplayShots(form, host, outDir, "plugin", Check);

            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, $"load state restores the frame ({host.FrameCounter} vs {saved})");
            RunFrames(host, 30);
            long now = host.FrameCounter;
            string r = host.FrameRewind();
            Check(r.Length == 0 && host.FrameCounter < now, $"frame rewind steps back ({now} -> {host.FrameCounter}: {r})");
            var command = glimmer.Commands.Count > 0 ? glimmer.Commands[0] : null;
            Check(command != null && host.RunPluginCommand(command) == null, "the plugin's menu command runs");
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: plugin pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 73;
    }

    /// <summary>The frame as the renderer composes it: the painted case, the picture scaled into its screen (nearest pixel).</summary>
    static void FrameShot(DisplayOptions d, uint[] px, int w, int h, string path, Action<bool, string> check, int viewW = 720, int viewH = 900, int minWidth = 300)
    {
        var layout = TvFrame.Layout(d.ActiveTvFrame, d, viewW, viewH);
        var img = new uint[viewW * viewH];
        TvFrame.Render(d.ActiveTvFrame, layout, img, viewW, viewH);
        var p = layout.Picture;
        for (int y = 0; y < p.H; y++)
            for (int x = 0; x < p.W; x++)
                img[(p.Y + y) * viewW + p.X + x] = 0xFF000000 | px[(y * h / p.H) * w + x * w / p.W];
        for (int i = 0; i < img.Length; i++) if (img[i] >> 24 == 0) img[i] = 0xFF101418; // the window's background where nothing is drawn
        PngWriter.Save(path, img, viewW, viewH);
        check(layout.Valid && p.W >= minWidth, $"the plugin's frame lays out a {p.W}x{p.H} picture in {viewW}x{viewH}");
    }
}
