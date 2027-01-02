using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using NesCore.Help;
using NesCore.Display;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// <c>BeamRacer.Avalonia --selftest &lt;rom&gt; --out &lt;dir&gt; [--also &lt;rom&gt;]...</c>: the app without a window, so it runs where
/// there is no display (a Linux build machine). It starts the same session as the window (settings in a throwaway folder,
/// plugins, the host, SDL sound on its silent "dummy" driver, SDL controllers read-only), checks the menus' per-system scope,
/// then for each game: opens it, runs frames, checks the sound reaches the device (and that some game is not silent), draws the picture through every CPU filter, saves
/// a state, runs 60 frames, loads it and checks the same 60 frames give the same picture, and closes the game. Before the
/// games, the windows are drawn off screen on Avalonia's headless platform (<see cref="Windows"/>): the help window (shots,
/// context targets, F1, Back and Forward, the keyboard walk through links, the search hint), the library and the main window.
/// Exit code 0 = every check passed. Never drives the screen or the GPU.
/// </summary>
static partial class SelfTest
{
    static int _fail, _heard;
    static bool _toneChecked;
    static bool _hudChecked;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "selftest: ok   " : "selftest: FAIL ") + what);
        if (!ok) _fail++;
    }

    public static int Run(string rom, List<string> also, string outDir)
    {
        Directory.CreateDirectory(outDir);
        new Thread(() => { Thread.Sleep(360_000); Console.Error.WriteLine("selftest: hard timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        Environment.SetEnvironmentVariable("SDL_AUDIO_DRIVER", "dummy"); // silent: a test never plays sound
        Console.WriteLine($"selftest: {RuntimeInformation.OSDescription}, {RuntimeInformation.RuntimeIdentifier}, .NET {Environment.Version}");
        CaptureAudio? capture = null;
        using var session = AppSession.Create(testRun: true, audio: rate => capture = new CaptureAudio(new SdlAudio(rate)));
        var host = session.Host;
        session.Settings.AutoResume = "never"; // a game opened again must not ask to resume (ExtrasChecks asks on purpose)
        session.Settings.Library.ShowOnStartup = false; // the main window's shot must not open (and scan) a real library folder
        Console.WriteLine("selftest: audio " + host.AudioInfo);
        Check(capture != null && capture.Available, "SDL audio stream open (dummy driver)");
        session.Platform.Controllers.Poll();
        Console.WriteLine($"selftest: controllers {session.Platform.Controllers.Connected.Length}{(session.Platform.Controllers.Status.Length > 0 ? " - " + session.Platform.Controllers.Status : "")}");
        Console.WriteLine($"selftest: platforms {Platforms.BuiltIn.Count} built in, {Platforms.Plugins.Count} plugin ({string.Join(", ", Platforms.Plugins.Select(p => p.Id))})");
        Check(Platforms.Plugins.Any(p => p.Id.StartsWith("atari", StringComparison.Ordinal)), "the built-in Atari platforms are registered");

        var types = GameFileTypes.All();
        var games = types[0].Patterns;
        Check(new[] { "*.nes", "*.chd", "*.cue", "*.atr", "*.xex", "*.car", "*.zip", "*.vgm", "*.spc", "*.gsf", "*.m3u" }.All(games.Contains) && types[^1].Patterns.SequenceEqual(["*.*"]),
            $"Open game file types: {types.Count} entries, {games.Length} extensions under Games (with .chd, the Atari computers and music rips)");

        var ui = new TestUi();
        var commands = new AppCommands(session, ui);
        var menus = AppMenus.Build(commands);
        MenuScope(menus, null);
        // the help: the embedded pages read, and the menu item that opens them (the window itself needs a display)
        var lib = NesEmu.HelpContent.Library;
        Check(lib.Files.Count > 20 && lib.Page(NesCore.Help.HelpLibrary.Home) != null && lib.Contents.Count == 3 && lib.Search("rewind").Count > 0,
            $"help: {lib.Files.Count} embedded files, {lib.Contents.Count} parts, the contents and search work");
        Check(menus.SelectMany(m => m.All()).Any(n => n.Text == "BeamRacer _help…" && n.Click != null), "help: Help > BeamRacer help is in the menus");
        DescriptionAudit(menus);
        HeaderRules();
        Windows(session, commands, ui, rom, outDir);
        host.SpeedPercent = 0; // as fast as it goes
        foreach (var game in new[] { rom }.Concat(also)) RunGame(session, commands, ui, menus, capture, game, outDir);
        if (commands.OpenGame(rom)) VideoChecks(session, commands, ui, menus, outDir); // SelfTest.Video.cs
        if (commands.OpenGame(rom)) SyncChecks(session, commands, menus); // SelfTest.Video.cs
        if (commands.OpenGame(rom)) MusicChecks(session, commands, rom, outDir); // SelfTest.Music.cs
        if (commands.OpenGame(rom)) NsfChecks(session, commands, rom, outDir); // SelfTest.Nsf.cs
        SettingsChecks(session, commands, ui, menus, rom); // SelfTest.Settings.cs: the Settings window
        SensorChecks(session, commands, ui, menus, outDir); // SelfTest.Sensors.cs
        CpuDebuggerChecks(session, commands, ui, menus, rom); // SelfTest.Debug.cs
        NewerViewerChecks(session, commands, rom); // SelfTest.Viewers.cs
        ChipStudioChecks(ui, outDir); // SelfTest.Chips.cs
        LuaChecks(session, commands, ui, menus, rom, outDir); // SelfTest.Lua.cs
        MediaChecks(session, commands, menus, rom, outDir); // SelfTest.Media.cs
        HdPackChecks(session, commands, ui, menus, rom, outDir); // SelfTest.HdPack.cs
        ExtrasChecks(session, commands, ui, menus, rom); // SelfTest.Extras.cs
        BatteryChecks(session, commands, ui, menus, rom); // SelfTest.Battery.cs
        Nintendo64Checks(session, commands, menus, outDir); // SelfTest.Nintendo64.cs
        SaturnChecks(session, commands, menus, outDir); // SelfTest.Saturn.cs
        MenuChecks(session, commands, menus, capture, rom); // SelfTest.Menus.cs: lists that stay open, names, volume, cycle hotkeys
        Check(_heard > 0, $"sound not silent in {_heard} of {also.Count + 1} games (a silent NES test ROM counts when its APU tone is heard)");
        Console.WriteLine(_fail == 0 ? $"selftest ok: out={Path.GetFullPath(outDir)}" : $"selftest: {_fail} failure(s)");
        return _fail == 0 ? 0 : 1;
    }

    static void RunGame(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, CaptureAudio? capture, string rom, string outDir)
    {
        var host = session.Host;
        string name = Path.GetFileName(rom);
        try { host.LoadRom(rom); }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
        {
            Check(false, $"{name}: open: {e.Message}");
            return;
        }
        var system = host.RunningSystem;
        string tag = $"{name} ({ConsoleSystems.Name(system)})";
        capture?.Reset();
        var sw = Stopwatch.StartNew();
        while (Interlocked.Read(ref host.FramesRun) < 300 && sw.Elapsed.TotalSeconds < 30) Thread.Sleep(10);
        long frames = Interlocked.Read(ref host.FramesRun);
        Check(frames >= 300, $"{tag}: {frames} frames in {sw.Elapsed.TotalSeconds:0.0} s ({frames / Math.Max(0.001, sw.Elapsed.TotalSeconds):0} fps)");
        if (capture != null)
        {
            // a test ROM may be silent: the device must get the frames; one of the games must be heard
            Check(capture.Frames > 0, $"{tag}: {capture.Frames} sound frames queued, peak {capture.Peak:0.0000}");
            if (capture.Peak > 1e-4f) _heard++;
            else if (host.NesActive && !_toneChecked)
            {
                // a silent test ROM (nestest): a pulse tone started on the APU must reach the device, so the sound path is
                // checked whatever the games given
                _toneChecked = true;
                lock (host.EmuLock)
                {
                    host.Nes.Apu.WriteRegister(0x4015, 0x01); // pulse 1 on
                    host.Nes.Apu.WriteRegister(0x4000, 0xBF); // duty 50 %, constant volume 15
                    host.Nes.Apu.WriteRegister(0x4002, 0xFD); // about 440 Hz
                    host.Nes.Apu.WriteRegister(0x4003, 0x08); // timer high, length counter loaded
                }
                capture.Reset();
                long end = Interlocked.Read(ref host.FramesRun) + 20;
                var tw = Stopwatch.StartNew();
                while (Interlocked.Read(ref host.FramesRun) < end && tw.Elapsed.TotalSeconds < 10) Thread.Sleep(5);
                bool tone = capture.Peak > 1e-4f;
                Check(tone, $"{tag}: a pulse tone started on the APU reaches the sound device (peak {capture.Peak:0.0000})");
                if (tone) _heard++;
                lock (host.EmuLock) host.Nes.Apu.WriteRegister(0x4015, 0x00);
            }
        }
        MenuScope(menus, system);
        if (!_hudChecked) HudChecks(session, commands, tag);
        if (!_gpuChecked && host.NesActive) GpuChecks(session, commands, tag);
        if (!_d3dChecked && host.NesActive) Direct3DChecks(session, commands, ui, tag); // SelfTest.Direct3D.cs
        if (!_inputChecked && host.NesActive) InputChecks(session, commands, tag);
        if (!_movieChecked && host.NesActive) MovieChecks(session, commands, ui, menus, tag, outDir);
        if (!_netplayChecked && host.NesActive) NetplayChecks(session, commands, ui, menus, rom);
        if (!_raChecked && host.NesActive) AchievementChecks(session, commands, ui, menus);

        // a disc or a computer may still be booting with a black screen: run on (up to 1800 frames) until the picture lights
        var composer = new PictureComposer();
        var display = session.Settings.Display;
        display.Filter = FilterMode.Nearest;
        var lightSw = Stopwatch.StartNew();
        while (!(composer.Compose(host, session.View, 512, 480) && Lit(composer)) && Interlocked.Read(ref host.FramesRun) < 1800 && lightSw.Elapsed.TotalSeconds < 60)
            Thread.Sleep(50);
        if (Interlocked.Read(ref host.FramesRun) > frames + 30) Console.WriteLine($"selftest: {tag}: picture lit after {Interlocked.Read(ref host.FramesRun)} frames");

        // every CPU filter at a 4x view, picture not blank
        // (Ntsc here: the composite signal under the scanline screen, every console's picture through the signal stage)
        foreach (var f in Enum.GetValues<FilterMode>())
        {
            display.Filter = f == FilterMode.Ntsc ? FilterMode.Scanlines : f;
            display.Signal = f == FilterMode.Ntsc ? SignalMode.Composite : SignalMode.Rgb;
            var o = session.View;
            bool composed = composer.Compose(host, o, 1024, 960);
            var src = composer.Source;
            bool lit = composed && Lit(composer);
            Check(composed && lit, $"{tag}: filter {f,-13} {src.W}x{src.H} -> {composer.Dest.W}x{composer.Dest.H} {(composer.Smooth ? "smooth" : "nearest")}{(lit ? "" : " (blank)")}");
            if (f == FilterMode.Nearest && composed) SavePng(composer, Path.Combine(outDir, "selftest-" + Path.GetFileNameWithoutExtension(rom) + ".png"));
        }
        display.Filter = FilterMode.Nearest;
        display.Signal = SignalMode.Rgb;

        // save state, 60 frames, load, the same 60 frames
        host.SetPausedSynced(true);
        Thread.Sleep(50);
        try
        {
            session.Slot = 1;
            commands.SaveState();
            Check(host.HasState(1), $"{tag}: state saved to slot 1");
            ulong a = StepAndHash(host, composer, 60);
            commands.LoadState();
            ulong b = StepAndHash(host, composer, 60);
            Check(a == b && a != 0, $"{tag}: 60 frames after the state load give the same picture ({a:X16} / {b:X16})");
        }
        finally { host.SetPausedSynced(false); }

        LayersMenuCheck(host, menus, tag);
        if (!_toolsChecked && host.NesActive) ToolChecks(session, ui, menus, tag); // SelfTest.Tools.cs
        if (!_tasOtherChecked && !host.NesActive && !host.MusicMode) TasOtherChecks(session, ui, menus, tag); // SelfTest.Tools.cs

        // Close game: back to no game, the menus show every system again
        commands.CloseGame();
        Check(!host.IsLoaded, $"{tag}: closed ({ui.Last})");
        MenuScope(menus, null);
    }

    /// <summary>
    /// The windows, drawn off screen on Avalonia's headless platform with Skia (no display, no GPU): the help window opened at
    /// the contents (avalonia-help-contents.png), every context target at its heading, F1 in the library window, Back and
    /// Forward with the buttons and Alt+Left / Alt+Right, Tab from one link to the next and Enter following it, the search
    /// box's hint readable on its fill, and the contents tree without a sideways scroll bar; then the library
    /// (avalonia-library.png) and the main window (avalonia-main.png) shots for the eye.
    /// </summary>
    static void Windows(AppSession session, AppCommands commands, TestUi ui, string rom, string outDir)
    {
        AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).SetupWithoutStarting();
        _outDir = outDir;
        object? Focused(Window w) => TopLevel.GetTopLevel(w)?.FocusManager?.GetFocusedElement();

        var help = new HelpWindow("");
        help.Show();
        Pump();
        Check(help.Current == HelpLibrary.Home && help.LinkCount > 0, $"help window opens at the contents ({help.Current}, {help.LinkCount} links)");
        using (var shot = Shot(help, "avalonia-help-contents"))
        {
            double hint = shot == null ? 0 : HintContrast(shot, help.SearchBox, help);
            Check(hint >= 4.5, $"help: the search box's hint \"{help.SearchBox.Watermark}\" reads at {hint:0.0}:1 on its fill");
        }
        Check(!help.TreeScrollsSideways, "help: the contents tree has no sideways scroll bar (long titles end in an ellipsis)");
        foreach (var target in ContextHelp.Targets)
        {
            help.Navigate(target);
            Pump();
            string anchor = target.Contains('#', StringComparison.Ordinal) ? target[(target.IndexOf('#', StringComparison.Ordinal) + 1)..] : "";
            Check(help.Current == target && (anchor.Length == 0 || help.HasAnchor(anchor)), $"help: context target {target} opens at its heading");
        }
        // Back and Forward, with the buttons' methods and with the keys
        help.Navigate("manual/controls.md");
        help.Navigate("manual/hotkeys.md");
        help.Go(-1);
        Pump();
        Check(help.Current == "manual/controls.md" && help.CanGo.Forward && help.CanGo.Back, $"help: Back goes to the page before ({help.Current}), Forward is offered");
        help.KeyPress(Key.Right, RawInputModifiers.Alt, PhysicalKey.ArrowRight, null);
        Pump();
        Check(help.Current == "manual/hotkeys.md" && !help.CanGo.Forward, $"help: Alt+Right goes forward again ({help.Current})");
        help.KeyPress(Key.Left, RawInputModifiers.Alt, PhysicalKey.ArrowLeft, null);
        Pump();
        Check(help.Current == "manual/controls.md", $"help: Alt+Left goes back ({help.Current})");
        // the keyboard walk: Tab from a link to the next, Enter follows it
        help.Navigate(HelpLibrary.Home);
        Pump();
        var libr = NesEmu.HelpContent.Library;
        bool IsPage(int i) => libr.Resolve(HelpLibrary.Home, help.LinkHref(i)) is { Kind: HelpTargetKind.Page } t && libr.Page(t.Path) != null;
        int from = Enumerable.Range(0, Math.Max(0, help.LinkCount - 1)).FirstOrDefault(i => IsPage(i + 1), -1);
        if (from >= 0)
        {
            help.FocusLink(from);
            Pump();
            help.KeyPress(Key.Tab, RawInputModifiers.None, PhysicalKey.Tab, null);
            Pump();
            Check(help.FocusedLink == from + 1, $"help: Tab moves from link {from} to the next one (on {help.FocusedLink}, focus on {Focused(help)?.GetType().Name})");
            string before = help.Current, href = help.LinkHref(from + 1);
            using (Shot(help, "avalonia-help-link-focus")) { }
            help.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Pump();
            Check(help.Current != before && help.Current == libr.Resolve(HelpLibrary.Home, href).PageAndAnchor, $"help: Enter follows the focused link {href} ({help.Current})");
        }
        else Check(false, "help: the contents page has two links in a row, the second to a page of the help");
        help.Navigate("manual/controls.md#players");
        Pump();
        using (Shot(help, "avalonia-help-page")) { }
        help.Navigate("search:rewind hardcore");
        Pump();
        using (Shot(help, "avalonia-help-search")) { }

        // F1 in the library window opens its own page (an empty folder: nothing is scanned)
        string empty = Path.Combine(outDir, "avalonia-empty-library");
        Directory.CreateDirectory(empty);
        string? keepFolder = session.Settings.Library.Folder;
        session.Settings.Library.Folder = empty;
        var lib = new LibraryWindow(session, commands);
        lib.Show();
        Pump();
        lib.KeyPress(Key.F1, RawInputModifiers.None, PhysicalKey.F1, null);
        Pump();
        Check(ui.HelpTarget == HelpTopics.CrossPlatform, $"F1 in the library opens {HelpTopics.CrossPlatform} (got {ui.HelpTarget})");
        using (Shot(lib, "avalonia-library")) { }
        lib.Close();
        session.Settings.Library.Folder = keepFolder;
        help.Close();
        Pump();

        LibraryChecks(session, commands, ui, rom, outDir, Pump, (w, name) => { using (Shot(w, name)) { } });
        LibraryGroupsChecks(session, commands, rom, outDir, Pump, (w, name) => { using (Shot(w, name)) { } }); // SelfTest.LibraryGroups.cs
        ControllersChecks(session, commands);
        KeyboardTabChecks(session); // SelfTest.Keyboard.cs

        var main = new MainWindow(session, null);
        main.Show();
        Pump();
        using (Shot(main, "avalonia-main")) { }
        main.Close();
        Pump();
    }

    static string _outDir = ".";

    /// <summary>Runs the UI thread's queued work and one render tick (headless).</summary>
    static void Pump() { Dispatcher.UIThread.RunJobs(); AvaloniaHeadlessPlatform.ForceRenderTimerTick(); Dispatcher.UIThread.RunJobs(); }

    /// <summary>A window's picture as drawn off screen, saved as &lt;name&gt;.png in the out folder.</summary>
    static Avalonia.Media.Imaging.WriteableBitmap? Shot(Window w, string name)
    {
        Pump();
        var frame = w.CaptureRenderedFrame();
        frame?.Save(Path.Combine(_outDir, name + ".png"));
        return frame;
    }

    /// <summary>The best contrast inside a text box's area of a shot against the box's own fill (sampled at its right end, where
    /// a hint never reaches): the hint must reach WCAG AA.</summary>
    static double HintContrast(Avalonia.Media.Imaging.WriteableBitmap shot, TextBox box, Visual root)
    {
        if (box.TranslatePoint(default, root) is not { } at) return 0;
        using var fb = shot.Lock();
        int w = fb.Size.Width, h = fb.Size.Height;
        var px = new int[w * h];
        for (int y = 0; y < h; y++) Marshal.Copy(fb.Address + y * fb.RowBytes, px, y * w, w);
        double scale = w / root.Bounds.Width;
        int x0 = (int)(at.X * scale) + 3, y0 = (int)(at.Y * scale) + 3, x1 = (int)((at.X + box.Bounds.Width) * scale) - 3, y1 = (int)((at.Y + box.Bounds.Height) * scale) - 3;
        if (x1 <= x0 || y1 <= y0 || x1 > w || y1 > h) return 0;
        uint Argb(int v) => fb.Format == Avalonia.Platform.PixelFormat.Rgba8888
            ? 0xFF000000u | (uint)((v & 0xFF) << 16) | (uint)(v & 0xFF00) | (uint)((v >> 16) & 0xFF)
            : 0xFF000000u | (uint)v;
        uint bg = Argb(px[(y0 + y1) / 2 * w + x1 - 4]);
        double best = 1;
        for (int y = y0; y < y1; y++)
            for (int x = x0; x < x1; x++) best = Math.Max(best, NesCore.Branding.Theme.Contrast(Argb(px[y * w + x]), bg));
        return best;
    }

    /// <summary>Frame advance <paramref name="n"/> times (paused), then the picture's hash.</summary>
    static ulong StepAndHash(EmulatorHost host, PictureComposer composer, int n)
    {
        for (int i = 0; i < n; i++)
        {
            long f0 = Interlocked.Read(ref host.FramesRun);
            host.StepFrame();
            var sw = Stopwatch.StartNew();
            while (Interlocked.Read(ref host.FramesRun) == f0 && sw.ElapsedMilliseconds < 2000) Thread.Sleep(1);
        }
        var o = host.OptionsForRunning(new DisplayOptions());
        return composer.Compose(host, o, 512, 480) ? composer.SourceHash() : 0;
    }

    /// <summary>MenuBuilder's one header per item: a label (or the text) with the reason after it while disabled, and the live
    /// text over both.</summary>
    static void HeaderRules()
    {
        bool on = false;
        var labelled = new MenuNode { Text = "_Plain", Label = () => "_Labelled", Enabled = () => on, DisabledReason = () => " - why" };
        var item = (MenuItem)MenuBuilder.Make(labelled, () => null);
        string off = item.Header as string ?? "";
        on = true; MenuBuilder.Refresh(item, null);
        string onText = item.Header as string ?? "";
        var plain = (MenuItem)MenuBuilder.Make(new MenuNode { Text = "_Plain", Enabled = () => false, DisabledReason = () => " - why" }, () => null);
        var live = (MenuItem)MenuBuilder.Make(new MenuNode { Text = "_Plain", LiveText = () => "Live", Label = () => "_Labelled" }, () => null);
        Check(off == "_Labelled - why" && onText == "_Labelled" && (plain.Header as string) == "_Plain - why" && (live.Header as string) == "Live",
            $"menus: a disabled item's reason follows its label ({off} / {onText} / {plain.Header} / {live.Header})");
    }

    /// <summary>View > Layers for the running game: one shown slot per layer of its core, named as the core names it; clicking the
    /// first hides it in the core, Reset all shows it again.</summary>
    static void LayersMenuCheck(EmulatorHost host, List<MenuNode> menus, string tag)
    {
        var layers = menus.SelectMany(m => m.All()).FirstOrDefault(n => n.Text == "_Layers");
        Check(layers != null, $"{tag}: View > Layers is in the menus");
        if (layers == null) return;
        ILayerControl? lc;
        lock (host.EmuLock) lc = LayerSettings.Of(host.Core);
        var slots = layers.Items.Where(n => n.Visible != null && n.Visible() && n.Label != null && n.Checked != null && n.Items.Count == 0).ToList();
        if (lc == null)
        {
            Check(slots.Count == 0, $"{tag}: no layer switches, no layer slots shown");
            return;
        }
        var names = lc.LayerSwitches;
        bool named = slots.Count >= names.Count && names.Select((n, i) => slots[i].Label!() == n).All(b => b);
        Check(named, $"{tag}: View > Layers shows {names.Count} layers: {string.Join(", ", slots.Take(names.Count).Select(s => s.Label!()))}");
        if (!named) return;
        slots[0].Click!();
        bool hidden;
        lock (host.EmuLock) hidden = lc.LayerView.Hides(0);
        Check(hidden && !slots[0].Checked!(), $"{tag}: unticking \"{names[0]}\" hides it in the core");
        layers.Items.First(n => n.Text == "_Reset all").Click!();
        lock (host.EmuLock) hidden = !lc.LayerView.IsDefault;
        Check(!hidden, $"{tag}: Reset all gives the console's picture");
    }

    /// <summary>The menus for <paramref name="running"/>: exactly the items of that system's family (and the untagged ones) show.</summary>
    static void MenuScope(List<MenuNode> menus, ConsoleSystem? running)
    {
        int tagged = 0, shown = 0, wrong = 0;
        foreach (var n in menus.SelectMany(m => m.All()))
        {
            if (n.Systems == null) continue;
            tagged++;
            bool want = running is not { } r || n.Systems.Contains(r);
            if (n.ShowsFor(running)) shown++;
            if (n.ShowsFor(running) != want) { wrong++; Console.Error.WriteLine($"selftest: menu \"{n.Text}\" shown={n.ShowsFor(running)} for {running}"); }
        }
        Check(wrong == 0 && tagged > 0, $"menus for {(running is { } s ? ConsoleSystems.Name(s) : "no game")}: {shown} of {tagged} system items shown");
    }

    static bool Lit(PictureComposer c)
    {
        var s = c.Source;
        for (int y = s.Y; y < s.Y + s.H; y++)
            for (int x = s.X; x < s.X + s.W; x++) if ((c.Pixels[y * c.Stride + x] & 0xFFFFFF) != 0) return true;
        return false;
    }

    static void SavePng(PictureComposer c, string path)
    {
        var s = c.Source;
        var px = new uint[s.W * s.H];
        for (int y = 0; y < s.H; y++)
            for (int x = 0; x < s.W; x++) px[y * s.W + x] = 0xFF000000u | c.Pixels[(s.Y + y) * c.Stride + s.X + x];
        PngWriter.Save(path, px, s.W, s.H);
    }

    sealed class TestUi : IAppUi
    {
        public string Last { get; private set; } = "";
        public string HdrStatus => "HDR: needs the Direct3D 11 game view";
        /// <summary>How often the renderer settings changed, and the VR settings window was asked for.</summary>
        public int RendererChanges { get; private set; }
        public int VrSettingsShown { get; private set; }
        public void RendererSettingsChanged() => RendererChanges++;
        public string RendererName => "CPU filters";
        public void ShowVrSettings() => VrSettingsShown++;
        /// <summary>The help page last asked for (F1).</summary>
        public string? HelpTarget { get; private set; }
        public void OpenGameDialog(ConsoleSystem? asSystem = null) { }
        public void ShowLibrary(bool systemsIfMany = false) { }
        public void ShowControllers() { }
        public void ShowBarcode() { }
        /// <summary>How often File &gt; Memory cards was opened.</summary>
        public int MemoryCardsShown { get; private set; }
        public void ShowMemoryCards() => MemoryCardsShown++;
        /// <summary>The Settings pages asked for (null: the default page).</summary>
        public List<string?> SettingsPages { get; } = [];
        public void ShowSettings(string? pageId) => SettingsPages.Add(pageId);
        public void ShowTiltControls() { }
        public void ShowHelp(string target) => HelpTarget = target;
        public void Exit() { }
        public void Status(string text) { Last = text; Console.WriteLine("selftest: status: " + text); }
        public void ChooseGwArtworkFolder() { }
        public void OpenLuaDialog() { }
        /// <summary>The last warning shown.</summary>
        public string? Warning { get; private set; }
        public void Warn(string title, string text) { Warning = text; Console.WriteLine("selftest: warning: " + text.Split('\n')[0]); }
        /// <summary>The answer to every question (and the questions asked).</summary>
        public bool Answer { get; set; }
        public List<string> Questions { get; } = [];
        public Task<bool> Ask(string title, string text) { Questions.Add(text); return Task.FromResult(Answer); }
        /// <summary>The files the next file dialogs return, in order (none left: cancelled).</summary>
        public Queue<string> Files { get; } = new();
        public Task<string?> PickFile(string title, IReadOnlyList<(string Name, string[] Patterns)> types, string? folder) => Task.FromResult(Files.Count > 0 ? Files.Dequeue() : null);
        public int RaLogins { get; set; }
        public List<bool> NetplayShown { get; } = [];
        public void ShowNetplay(bool host) => NetplayShown.Add(host);
        public void ShowNetplayStats() { }
        public List<ToolWindow> Tools { get; } = [];
        public void ShowTool(ToolWindow tool) => Tools.Add(tool);
        public Task<string?> PickFolder(string title) => Task.FromResult(Files.Count > 0 ? Files.Dequeue() : null);
        public void ShowRaLogin() => RaLogins++;
        public void ShowAchievements() { }
        public List<string> Opened { get; } = [];
        public Task<bool> OpenUrl(string url) { Opened.Add(url); return Task.FromResult(true); }
        public Task<string?> PickSaveFile(string title, (string Name, string[] Patterns) type, string suggestedName) => Task.FromResult(Files.Count > 0 ? Files.Dequeue() : null);
        public List<string> Folders { get; } = [];
        public void OpenFolder(string path) => Folders.Add(path);
        /// <summary>The text the clipboard holds (Paste text into the machine).</summary>
        public string? Clipboard { get; set; }
        public Task<string?> ClipboardText() => Task.FromResult(Clipboard);
        public bool IsFullscreen { get; private set; }
        public void ToggleFullscreen() => IsFullscreen = !IsFullscreen;
        public List<InfoWindow> Infos { get; } = [];
        public void ShowInfo(InfoWindow window) => Infos.Add(window);
        /// <summary>Render movie to video: the real progress window, shown headless; its result goes to the status line.</summary>
        public Func<NesCore.Movie, string, string, Task<string?>>? Render { get; set; }
        public Task<string?> RenderMovie(NesCore.Movie movie, string path, string movieName) => Render?.Invoke(movie, path, movieName) ?? Task.FromResult<string?>("no renderer");
    }

    /// <summary>The sound device with a tap: the loudest sample queued since <see cref="Reset"/>.</summary>
    sealed class CaptureAudio(IHostAudio inner) : IHostAudio
    {
        float _peak;
        long _frames;
        public float Peak => Volatile.Read(ref _peak);
        public long Frames => Interlocked.Read(ref _frames);
        public void Reset() { Volatile.Write(ref _peak, 0); Interlocked.Exchange(ref _frames, 0); }
        public int SampleRate => inner.SampleRate;
        public int TargetSamples => inner.TargetSamples;
        public int QueuedSamples => inner.QueuedSamples;
        public bool Available => inner.Available;
        public string Info => inner.Info;
        public int PreciseQueued => inner.PreciseQueued;
        public long Starved => inner.Starved;
        public void Enqueue(float[] samples, int n, int channels)
        {
            ArgumentNullException.ThrowIfNull(samples);
            float p = Volatile.Read(ref _peak);
            for (int i = 0; i < n * channels && i < samples.Length; i++) p = Math.Max(p, Math.Abs(samples[i]));
            Volatile.Write(ref _peak, p);
            Interlocked.Add(ref _frames, n);
            inner.Enqueue(samples, n, channels);
        }
        public void Pump() => inner.Pump();
        public void Clear() => inner.Clear();
        public void TrimTo(int samples) => inner.TrimTo(samples);
        public void Dispose() => inner.Dispose();
    }
}
