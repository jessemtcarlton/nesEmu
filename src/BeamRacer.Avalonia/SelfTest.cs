using System.Diagnostics;
using System.Runtime.InteropServices;
using NesCore.Display;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// <c>BeamRacer.Avalonia --selftest &lt;rom&gt; --out &lt;dir&gt; [--also &lt;rom&gt;]...</c>: the app without a window, so it runs where
/// there is no display (a Linux build machine). It starts the same session as the window (settings in a throwaway folder,
/// plugins, the host, SDL sound on its silent "dummy" driver, SDL controllers read-only), checks the menus' per-system scope,
/// then for each game: opens it, runs frames, checks the sound reaches the device (and that some game is not silent), draws the picture through every CPU filter, saves
/// a state, runs 60 frames, loads it and checks the same 60 frames give the same picture, and closes the game. Exit code 0 =
/// every check passed. Never drives the screen or the GPU.
/// </summary>
static class SelfTest
{
    static int _fail, _heard;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "selftest: ok   " : "selftest: FAIL ") + what);
        if (!ok) _fail++;
    }

    public static int Run(string rom, List<string> also, string outDir)
    {
        Directory.CreateDirectory(outDir);
        new Thread(() => { Thread.Sleep(240_000); Console.Error.WriteLine("selftest: hard timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        Environment.SetEnvironmentVariable("SDL_AUDIO_DRIVER", "dummy"); // silent: a test never plays sound
        Console.WriteLine($"selftest: {RuntimeInformation.OSDescription}, {RuntimeInformation.RuntimeIdentifier}, .NET {Environment.Version}");
        CaptureAudio? capture = null;
        using var session = AppSession.Create(testRun: true, audio: rate => capture = new CaptureAudio(new SdlAudio(rate)));
        var host = session.Host;
        Console.WriteLine("selftest: audio " + host.AudioInfo);
        Check(capture != null && capture.Available, "SDL audio stream open (dummy driver)");
        session.Platform.Controllers.Poll();
        Console.WriteLine($"selftest: controllers {session.Platform.Controllers.Connected.Length}{(session.Platform.Controllers.Status.Length > 0 ? " - " + session.Platform.Controllers.Status : "")}");
        Console.WriteLine($"selftest: platforms {Platforms.BuiltIn.Count} built in, {Platforms.Plugins.Count} plugin ({string.Join(", ", Platforms.Plugins.Select(p => p.Id))})");
        Check(Platforms.Plugins.Any(p => p.Id.StartsWith("atari", StringComparison.Ordinal)), "the built-in Atari platforms are registered");

        var types = GameFileTypes.All();
        var games = types[0].Patterns;
        Check(new[] { "*.nes", "*.chd", "*.cue", "*.atr", "*.xex", "*.car", "*.zip" }.All(games.Contains) && types[^1].Patterns.SequenceEqual(["*.*"]),
            $"Open game file types: {types.Count} entries, {games.Length} extensions under Games (with .chd and the Atari computers)");

        var ui = new TestUi();
        var commands = new AppCommands(session, ui);
        var menus = AppMenus.Build(commands);
        MenuScope(menus, null);
        // the help: the embedded pages read, and the menu item that opens them (the window itself needs a display)
        var lib = NesEmu.HelpContent.Library;
        Check(lib.Files.Count > 20 && lib.Page(NesCore.Help.HelpLibrary.Home) != null && lib.Contents.Count == 3 && lib.Search("rewind").Count > 0,
            $"help: {lib.Files.Count} embedded files, {lib.Contents.Count} parts, the contents and search work");
        Check(menus.SelectMany(m => m.All()).Any(n => n.Text == "BeamRacer _help…" && n.Click != null), "help: Help > BeamRacer help is in the menus");
        host.SpeedPercent = 0; // as fast as it goes
        foreach (var game in new[] { rom }.Concat(also)) RunGame(session, commands, ui, menus, capture, game, outDir);
        Check(_heard > 0, $"sound not silent in {_heard} of {also.Count + 1} games");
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
        }
        MenuScope(menus, system);

        // a disc or a computer may still be booting with a black screen: run on (up to 1800 frames) until the picture lights
        var composer = new PictureComposer();
        var display = session.Settings.Display;
        display.Filter = FilterMode.Nearest;
        var lightSw = Stopwatch.StartNew();
        while (!(composer.Compose(host, session.View, 512, 480) && Lit(composer)) && Interlocked.Read(ref host.FramesRun) < 1800 && lightSw.Elapsed.TotalSeconds < 60)
            Thread.Sleep(50);
        if (Interlocked.Read(ref host.FramesRun) > frames + 30) Console.WriteLine($"selftest: {tag}: picture lit after {Interlocked.Read(ref host.FramesRun)} frames");

        // every CPU filter at a 4x view, picture not blank
        foreach (var f in Enum.GetValues<FilterMode>())
        {
            if (f == FilterMode.Ntsc && system != ConsoleSystem.Nes) continue;
            display.Filter = f;
            var o = session.View;
            bool composed = composer.Compose(host, o, 1024, 960);
            var src = composer.Source;
            bool lit = composed && Lit(composer);
            Check(composed && lit, $"{tag}: filter {f,-13} {src.W}x{src.H} -> {composer.Dest.W}x{composer.Dest.H} {(composer.Smooth ? "smooth" : "nearest")}{(lit ? "" : " (blank)")}");
            if (f == FilterMode.Nearest && composed) SavePng(composer, Path.Combine(outDir, "selftest-" + Path.GetFileNameWithoutExtension(rom) + ".png"));
        }
        display.Filter = FilterMode.Nearest;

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

        // Close game: back to no game, the menus show every system again
        commands.CloseGame();
        Check(!host.IsLoaded, $"{tag}: closed ({ui.Last})");
        MenuScope(menus, null);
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
        public void OpenGameDialog(ConsoleSystem? asSystem = null) { }
        public void ShowLibrary() { }
        public void ShowHelp(string target) { }
        public void Exit() { }
        public void Status(string text) { Last = text; Console.WriteLine("selftest: status: " + text); }
        public void ChooseGwArtworkFolder() { }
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
