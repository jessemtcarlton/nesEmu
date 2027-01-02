using System.Drawing.Imaging;
using System.Globalization;

namespace NesEmu;

static partial class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        ToolStripManager.Renderer = Theme.Renderer; // every menu, context menu, tool bar and status bar (Night Drive theme)
        // the bundled fonts before the first window: one selftest run drew every window in Segoe UI when they were first loaded
        // while the main window was being built (unverified why); loading them here first has not shown it since
        _ = Theme.UiFont;
        // no blocking full garbage collections while a game runs (background GC only): a long pause would cost frames
        System.Runtime.GCSettings.LatencyMode = System.Runtime.GCLatencyMode.SustainedLowLatency;
        Application.ThreadException += (_, e) => ShowFatal(e.Exception);
        if (args.Length > 0 && args[0] == "--hdrtest") return HdrTest();

        string? selfTest = null, outDir = null, rom = null, display = null, npHost = null, npJoin = null, lua = null, hdPack = null, gbRom = null;
        int npFrames = 600;
        double pacingSecs = 0;
        string? renderer = null, sync = null, hdr = null;
        bool approvePlugins = false;
        int? debugServer = null, gdbServer = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--selftest" && i + 1 < args.Length) selfTest = args[++i];
            else if (args[i] == "--display" && i + 1 < args.Length) display = args[++i];
            else if (args[i] == "--lua" && i + 1 < args.Length) lua = args[++i];
            else if (args[i] == "--hdpack" && i + 1 < args.Length) hdPack = args[++i];
            else if (args[i] == "--gbrom" && i + 1 < args.Length) gbRom = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
            else if (args[i] == "--netplay-host" && i + 1 < args.Length) npHost = args[++i];
            else if (args[i] == "--netplay-join" && i + 1 < args.Length) npJoin = args[++i];
            else if (args[i] == "--np-frames" && i + 1 < args.Length) npFrames = int.Parse(args[++i], CultureInfo.InvariantCulture);
            else if (args[i] == "--pacing" && i + 1 < args.Length) pacingSecs = double.Parse(args[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (args[i] == "--renderer" && i + 1 < args.Length) renderer = args[++i];
            else if (args[i] == "--sync" && i + 1 < args.Length) sync = args[++i];
            else if (args[i] == "--hdr" && i + 1 < args.Length) hdr = args[++i];
            else if (args[i] == "--debug-server" && i + 1 < args.Length) debugServer = MainForm.PortArg(args[++i]) ?? throw new ArgumentException("--debug-server needs a port, 1-65535");
            else if (args[i] == "--gdb-server" && i + 1 < args.Length) gdbServer = MainForm.PortArg(args[++i]) ?? throw new ArgumentException("--gdb-server needs a port, 1-65535");
            else if (args[i] == "--approve-plugins") approvePlugins = true; // test runs: load every plugin found without asking
            else if (args[i] == "--ui-only") _uiOnly = true; // selftest: only the windows and dialogs (shots and theme audit), no cores or GPU
            else if (!args[i].StartsWith("--", StringComparison.Ordinal)) rom ??= args[i];
        }

        if (selfTest != null || pacingSecs > 0)   // test runs: battery saves, RAM watches, screenshots go to a throwaway folder
            Settings.TestDir = Path.Combine(Path.GetTempPath(), "BeamRacer-test-" + Environment.ProcessId);
        var settings = selfTest != null || pacingSecs > 0 ? new Settings() : Settings.Load();
        settings.NoSave = selfTest != null || pacingSecs > 0;   // test runs must not overwrite the user's settings.json
        if (selfTest != null || pacingSecs > 0) InputDevices.AllowDeviceOutput = false; // nor rumble, light or reconfigure a real controller
        if (selfTest != null || pacingSecs > 0) settings.GameBoySensors.CameraSource = "pattern"; // test runs never switch the webcam on
        if (renderer != null) settings.Renderer = renderer.Equals("gdi", StringComparison.OrdinalIgnoreCase) ? "GDI" : "D3D11";
        if (hdr != null) settings.HdrOutput = hdr.Equals("sdr", StringComparison.OrdinalIgnoreCase) ? Controls.HdrOutput.ForceSdr : Controls.HdrOutput.Auto;
        if (sync != null) settings.SyncMode = sync.ToLowerInvariant() switch { "timer" => 1, "vrr" => 2, "display" => 3, _ => 0 };
        HostStartup.ApplyFirmwareChoices(settings); // FDS folder, every system's BIOS choice
        PluginStartup.Load(settings, selfTest != null || pacingSecs > 0, approvePlugins); // before the window: its menus and filters list the plugins' platforms
        using var host = new EmulatorHost(new WindowsPlatform());
        var form = new MainForm(host, settings);
        if (display != null) form.SetDisplayFromString(display);
        host.Start();

        if ((npHost != null || npJoin != null) && rom != null) return NetplaySmoke(form, host, rom, npHost, npJoin, npFrames, outDir ?? ".");
        if (pacingSecs > 0 && rom != null) return PacingTest(form, host, rom, pacingSecs);
        if (selfTest != null) { int rc = SelfTest(form, host, selfTest, outDir ?? ".", lua, hdPack, gbRom); return rc == 0 && SelfTestFatal > 0 ? 34 : rc; }

        form.Shown += (_, _) => form.StartIdeServers(debugServer, gdbServer); // MainForm.IdeDebug.cs: off unless asked for
        if (Settings.LoadError is string settingsError)
            form.Shown += (_, _) => MessageBox.Show(form, settingsError, "BeamRacer settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        if (rom != null) form.Shown += (_, _) => form.BeginInvoke(() => { form.OpenRom(rom); if (lua != null) host.RunLuaScript(lua); });
        else if (settings.Library.ShowOnStartup && settings.Library.EffectiveFolder is string libDir && Directory.Exists(libDir))
            form.Shown += (_, _) => form.BeginInvoke(() => form.ShowLibrary());
        if (Environment.GetEnvironmentVariable("NES_OPEN_VIEWERS") is "1" or "2") form.Shown += (_, _) => { form.ShowMemory(); form.ShowPatterns(); if (Environment.GetEnvironmentVariable("NES_OPEN_VIEWERS") == "2") return; form.ShowNametables(); form.ShowStatus(); form.ShowAudio(); form.ShowDebugger(); form.ShowCdl(); form.ShowRamSearch(); };
        Application.Run(form);
        return 0;
    }

    /// <summary>
    /// BeamRacer.exe --hdrtest: HDR output checks that never present a frame. Lists the DXGI outputs (IDXGIOutput6.GetDesc1),
    /// the output and Windows SDR white level for a test window, compares the GPU HDR pass (8-bit sRGB -> scRGB, run off
    /// screen into an FP16 texture) with the CPU reference at several white levels, switches a swap chain to FP16 scRGB and
    /// back (ResizeBuffers + SetColorSpace1, no Present), and checks that captures are identical in both modes and exactly
    /// the source frame (8-bit sRGB, unconverted).
    /// </summary>
    static int HdrTest()
    {
        int fail = 0;
        void Check(bool ok, string what) { Console.WriteLine((ok ? "hdrtest: ok   " : "hdrtest: FAIL ") + what); if (!ok) fail++; }
        try { Controls.D3DRenderer.CompileShaders(); Check(true, $"shaders compiled (filters + HDR pass) in {Controls.D3DRenderer.CompileMs:0} ms"); }
        catch (Exception ex) { Check(false, "shader compile: " + ex.Message); return 1; }
        using (var fac = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>())
            foreach (var o in Controls.HdrOutput.All(fac)) Console.WriteLine("hdrtest: output " + o);

        // CPU reference spot values (piecewise sRGB EOTF; scRGB 1.0 = 80 nits)
        Check(Controls.HdrOutput.SrgbToScRgb(255, 80) == 1.0, "sRGB 255 at 80 nits = scRGB 1.0");
        Check(Math.Abs(Controls.HdrOutput.SrgbToScRgb(255, 240) - 3.0) < 1e-12, "sRGB 255 at 240 nits = scRGB 3.0");
        Check(Math.Abs(Controls.HdrOutput.SrgbToScRgb(128, 80) - 0.2158605) < 1e-6, $"sRGB 128 at 80 nits = {Controls.HdrOutput.SrgbToScRgb(128, 80):0.0000000} (0.2158605)");
        Check(Math.Abs(Controls.HdrOutput.SrgbToScRgb(10, 80) - 10 / 255.0 / 12.92) < 1e-12, "sRGB 10 is on the linear segment (c / 12.92)");
        Check(Controls.HdrOutput.SrgbToScRgb(0, 480) == 0, "sRGB 0 = scRGB 0 (black stays black)");

        using var win = new Form { ClientSize = new Size(320, 240), ShowInTaskbar = false, StartPosition = FormStartPosition.Manual, Location = new Point(100, 100) };
        win.CreateControl(); // a window handle for the swap chain; never shown, nothing presented
        var r = Controls.D3DRenderer.TryCreate(win.Handle, 320, 240, out var err);
        if (r == null) { Check(false, "Direct3D 11 renderer: " + err); return 1; }
        using (r)
        {
            Controls.HdrOutput.OutputInfo? info;
            using (var fac = Vortice.DXGI.DXGI.CreateDXGIFactory1<Vortice.DXGI.IDXGIFactory1>()) info = Controls.HdrOutput.Find(fac, win.Handle);
            double winWhite = DisplayTiming.SdrWhiteNits(win.Handle);
            Console.WriteLine($"hdrtest: test window's output: {(info?.ToString() ?? "not found")}; Windows SDR white level {winWhite:0.#} nits");

            foreach (double nits in new[] { 80.0, 200.0, winWhite > 0 ? winWhite : 240.0, 480.0 })
            {
                var gpu = r.ConvertTest(nits);
                double maxRel = 0; int worst = 0;
                for (int c = 0; c < 256; c++)
                {
                    double want = Controls.HdrOutput.SrgbToScRgb(c, nits);
                    double rel = Math.Abs(gpu[c] - want) / Math.Max(want, 1e-3);
                    if (rel > maxRel) { maxRel = rel; worst = c; }
                }
                // FP16 has an 11-bit significand: relative error up to ~0.05% from rounding alone
                Check(maxRel < 2e-3, $"GPU HDR pass at {nits:0} nits matches the CPU reference: max rel. error {maxRel:0.00000} (code {worst}); " +
                    $"0->{gpu[0]:0.####} 1->{gpu[1]:0.#####} 128->{gpu[128]:0.####} 255->{gpu[255]:0.####}");
            }

            // fixed synthetic frame: captures (RenderToArgb) must be the 8-bit sRGB picture in both output modes
            var f = new Controls.GpuFrame();
            f.Options = new NesCore.Display.DisplayOptions { Aspect = NesCore.Display.AspectMode.Square, IntegerScaling = false, Filter = NesCore.Display.FilterMode.Nearest };
            for (int y = 0; y < NesCore.Ppu.Height; y++)
                for (int x = 0; x < NesCore.Ppu.Width; x++) f.Frame[y * NesCore.Ppu.Width + x] = (uint)((x << 16) | (y << 8) | ((x ^ y) & 255));
            uint[] Shot(NesCore.Display.FilterMode m) { f.Options.Filter = m; return r.RenderToArgb(f, 512, 480); }
            var filters = new[] { NesCore.Display.FilterMode.Nearest, NesCore.Display.FilterMode.SharpBilinear, NesCore.Display.FilterMode.Smooth, NesCore.Display.FilterMode.Scanlines, NesCore.Display.FilterMode.Crt };
            var sdrShots = filters.Select(Shot).ToArray();
            bool exact = true;
            for (int y = 0; y < 480 && exact; y++)
                for (int x = 0; x < 512; x++) if (sdrShots[0][y * 512 + x] != (0xFF000000u | f.Frame[(y / 2) * 256 + x / 2])) { exact = false; break; }
            Check(exact, "SDR capture (nearest, 2x) is exactly the source frame");

            r.SetOutput(true, winWhite > 0 ? winWhite : 240);
            bool applied = r.ApplyOutputNow();
            Check(applied && r.HdrActive, $"swap chain switched to FP16 scRGB (R16G16B16A16_FLOAT + RGB_FULL_G10_NONE_P709){(r.HdrError != null ? ": " + r.HdrError : "")}");
            var hdrShots = filters.Select(Shot).ToArray();
            for (int i = 0; i < filters.Length; i++)
                Check(hdrShots[i].AsSpan().SequenceEqual(sdrShots[i]), $"capture with filter {filters[i]} identical in HDR and SDR mode");
            r.SetOutput(false, 80);
            Check(r.ApplyOutputNow() && !r.HdrActive, "swap chain switched back to B8G8R8A8 (RGB_FULL_G22_NONE_P709)");
            Check(r.WaitForVBlank(0), "frame-latency waitable still signalled after the format changes (nothing presented yet)");
        }
        Console.WriteLine(fail == 0 ? "hdrtest: all ok" : $"hdrtest: {fail} failure(s)");
        return fail == 0 ? 0 : 1;
    }

    /// <summary>Set for the whole of --selftest: no dialog ever opens in a run (it would wait for a user the run does not have).</summary>
    internal static bool SelfTestMode;
    /// <summary>Failures a selftest run hit outside its checks (an error on the UI or emulation thread). The run ends non-zero.</summary>
    internal static int SelfTestFatal;
    /// <summary>Set during a pass that records its unexpected errors (see the passes' finally blocks).</summary>
    static List<Exception>? _selftestErrors;

    static void ShowFatal(Exception ex)
    {
        if (SelfTestMode)
        {
            _selftestErrors?.Add(ex);
            ReportSelfTestFailure("unexpected error: " + ex.GetType().Name + ": " + ex.Message + "\n" + ex.StackTrace);
            return;
        }
        MessageBox.Show("Unexpected error:\n\n" + ex.Message, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    /// <summary>A selftest failure reported from any thread: printed, counted, and the run exits non-zero.</summary>
    internal static void ReportSelfTestFailure(string what)
    {
        Console.Error.WriteLine("selftest: FAIL " + what);
        System.Threading.Interlocked.Increment(ref SelfTestFatal);
    }

    static void Pump(int ms)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(5); }
    }

    // Hidden smoke test: BeamRacer.exe <rom> --netplay-host <port> | --netplay-join <host:port> [--np-frames N] [--out dir]
    static int NetplaySmoke(MainForm form, EmulatorHost host, string rom, string? hostPort, string? join, int frames, string outDir)
    {
        Directory.CreateDirectory(outDir);
        bool isHost = hostPort != null;
        string tag = isHost ? "host" : "client";
        new Thread(() => { Thread.Sleep(120000); Console.Error.WriteLine(tag + ": hard timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        form.Show();
        Pump(100);
        try { host.LoadRom(rom); } catch (Exception ex) { Console.Error.WriteLine(tag + ": load failed: " + ex.Message); return 1; }
        host.Notice += m => Console.WriteLine(tag + ": " + m);
        var t = form.StartNetplayFromCommandLine(isHost, isHost ? hostPort! : join!, s => Console.WriteLine(tag + ": " + s));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!t.IsCompleted && sw.Elapsed.TotalSeconds < 100) Pump(20);
        if (t.IsFaulted || host.Netplay == null) { Console.Error.WriteLine(tag + ": netplay failed: " + t.Exception?.GetBaseException().Message); return 2; }
        var ses = host.Netplay;
        while (ses.Frame < frames && !ses.Closed && sw.Elapsed.TotalSeconds < 100)
        {
            long f = ses.Frame;
            host.Sampler.Pad1 = (int)(((f / 7) * 2654435761L >> 9) & 0xFF);
            Pump(10);
        }
        Pump(500);
        Console.WriteLine($"{tag}: frame={ses.Frame} delay={ses.Delay} rtt={ses.RttMs:F1}ms desyncFrame={ses.DesyncFrame} closed={ses.Closed}");
        form.SaveScreenshotTo(Path.Combine(outDir, "netplay-" + tag + ".png"));
        bool ok = ses.Frame >= frames && ses.DesyncFrame < 0 && !ses.Closed;
        Console.WriteLine(tag + ": " + (ok ? "NETPLAY OK" : "NETPLAY FAILED"));
        Pump(1500); // let the peer finish before we drop the connection
        return ok ? 0 : 4;
    }

    /// <summary>
    /// GPU part of the selftest: compiles every HLSL program (shared filter shaders) and renders each filter to a texture,
    /// read back to gpu-(filter).png: the picture exactly as the Direct3D path draws it. Returns 0 or a failure code.
    /// </summary>
    static int GpuShots(MainForm form, string outDir)
    {
        try { Controls.D3DRenderer.CompileShaders(); Console.WriteLine($"selftest: HLSL: {NesCore.Display.ShaderSources.AllPrograms.Length} programs compiled in {Controls.D3DRenderer.CompileMs:0} ms"); }
        catch (Exception ex) { Console.Error.WriteLine("selftest: shader compile failed: " + ex.Message); return 6; }
        var view = form.GameView;
        if (!view.GpuActive) { Console.WriteLine("selftest: Direct3D 11 renderer not active (" + view.RendererName + "), GPU shots skipped"); return 0; }
        Console.WriteLine("selftest: renderer " + view.RendererName);
        Console.WriteLine($"selftest: {view.HdrStatus}; swap chain {(view.HdrActive ? "FP16 scRGB" : "8-bit sRGB")}; {view.Output?.ToString() ?? "output unknown"}");
        var keep = view.Options;
        var ntsc = keep.Clone(); ntsc.Signal = NesCore.Display.SignalMode.Composite;
        view.Options = ntsc; // the presenter captures palette indices while the composite signal is selected
        Pump(300);
        // every screen over RGB, the composite signal on the plain screen (the old NTSC filter) and under the scanline screens,
        // and the other signals
        var shots = new List<(string Name, NesCore.Display.SignalMode Signal, NesCore.Display.FilterMode Filter)>();
        foreach (var f in new[] { NesCore.Display.FilterMode.Nearest, NesCore.Display.FilterMode.SharpBilinear, NesCore.Display.FilterMode.Smooth,
                                  NesCore.Display.FilterMode.Scanlines, NesCore.Display.FilterMode.Crt })
            shots.Add((f.ToString().ToLowerInvariant(), NesCore.Display.SignalMode.Rgb, f));
        shots.Add(("ntsc", NesCore.Display.SignalMode.Composite, NesCore.Display.FilterMode.Nearest));
        shots.Add(("composite-scanlines", NesCore.Display.SignalMode.Composite, NesCore.Display.FilterMode.Scanlines));
        shots.Add(("composite-crt", NesCore.Display.SignalMode.Composite, NesCore.Display.FilterMode.Crt));
        shots.Add(("svideo-crt", NesCore.Display.SignalMode.SVideo, NesCore.Display.FilterMode.Crt));
        shots.Add(("rf-scanlines", NesCore.Display.SignalMode.Rf, NesCore.Display.FilterMode.Scanlines));
        foreach (var (name, signal, f) in shots)
        {
            var o = keep.Clone(); o.Filter = f; o.Signal = signal; o.Aspect = NesCore.Display.AspectMode.Ntsc87; o.CropTop = o.CropBottom = 8;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var px = view.CaptureGpu(o, true, out int w, out int h, 896);
            if (px == null) { Console.Error.WriteLine("selftest: GPU capture failed"); return 7; }
            long sum = 0; foreach (var c in px) sum += (c & 0xFF) + ((c >> 8) & 0xFF) + ((c >> 16) & 0xFF);
            NesCore.Display.PngWriter.Save(Path.Combine(outDir, "gpu-" + name + ".png"), px, w, h);
            Console.WriteLine($"selftest: gpu-{name,-19} {w}x{h} mean {sum / (3.0 * px.Length):0.0} ({sw.Elapsed.TotalMilliseconds:0.0} ms)");
            if (sum == 0) { Console.Error.WriteLine("selftest: GPU picture " + name + " drew nothing"); return 8; }
        }
        // TV frame (CRT filter): the whole 1280x720 view; where the frame is opaque the GPU must show exactly the CPU-made frame
        var tvo = keep.Clone();
        tvo.Filter = NesCore.Display.FilterMode.Crt; tvo.TvFrame = NesCore.Display.TvFrameStyle.BlackTv; tvo.Aspect = NesCore.Display.AspectMode.Ntsc87; tvo.IntegerScaling = false;
        var tsw = System.Diagnostics.Stopwatch.StartNew();
        var tpx = view.CaptureGpuView(tvo, 1280, 720);
        if (tpx == null) { Console.Error.WriteLine("selftest: GPU TV frame capture failed"); return 7; }
        var cpuTv = new NesCore.Display.TvFrameCache();
        cpuTv.Update(tvo, 1280, 720);
        int same = 0, opaque = 0;
        for (int i = 0; i < tpx.Length; i += 7)
            if (cpuTv.Pixels[i] >> 24 == 255) { opaque++; if ((cpuTv.Pixels[i] & 0xFFFFFFu) == (tpx[i] & 0xFFFFFFu)) same++; }
        var pic = cpuTv.Layout.Picture;
        uint mid = tpx[(pic.Y + pic.H / 2) * 1280 + pic.X + pic.W / 2];
        NesCore.Display.PngWriter.Save(Path.Combine(outDir, "gpu-tvframe.png"), tpx, 1280, 720);
        Console.WriteLine($"selftest: gpu-tvframe      1280x720 frame px matching the CPU image {same}/{opaque} ({tsw.Elapsed.TotalMilliseconds:0.0} ms)");
        if (opaque == 0 || same < opaque * 99 / 100) { Console.Error.WriteLine("selftest: GPU TV frame differs from the CPU image"); return 9; }
        if ((mid & 0xFFFFFFu) == 0) Console.WriteLine("selftest: note: the picture centre is black under the TV frame (blank game frame?)");
        // every style (each with its era's phosphor mask), one with another filter and one without the glass: the GPU frame
        // matches the CPU image where it is opaque; the captures show the mask and the picture's fit in the opening
        foreach (var (style, filter, glass) in new[] { (NesCore.Display.TvFrameStyle.WoodConsole, NesCore.Display.FilterMode.Crt, true),
                     (NesCore.Display.TvFrameStyle.SilverPortable, NesCore.Display.FilterMode.Crt, true), (NesCore.Display.TvFrameStyle.Arcade, NesCore.Display.FilterMode.Crt, true),
                     (NesCore.Display.TvFrameStyle.BlackTv, NesCore.Display.FilterMode.Crt, false), (NesCore.Display.TvFrameStyle.SilverPortable, NesCore.Display.FilterMode.SharpBilinear, true) })
        {
            var so = tvo.Clone(); so.TvFrame = style; so.Filter = filter; so.TvGlass = glass;
            var spx = view.CaptureGpuView(so, 1280, 720);
            if (spx == null) { Console.Error.WriteLine("selftest: GPU TV frame capture failed"); return 7; }
            var cpu = new NesCore.Display.TvFrameCache();
            cpu.Update(so, 1280, 720);
            int sm = 0, op = 0;
            for (int i = 0; i < spx.Length; i += 7)
                if (cpu.Pixels[i] >> 24 == 255) { op++; if ((cpu.Pixels[i] & 0xFFFFFFu) == (spx[i] & 0xFFFFFFu)) sm++; }
            string name = $"gpu-tvframe-{style.ToString().ToLowerInvariant()}-{filter.ToString().ToLowerInvariant()}{(glass ? "" : "-noglass")}";
            NesCore.Display.PngWriter.Save(Path.Combine(outDir, name + ".png"), spx, 1280, 720);
            Console.WriteLine($"selftest: {name} frame px matching the CPU image {sm}/{op}");
            if (op == 0 || sm < op * 99 / 100) { Console.Error.WriteLine("selftest: GPU TV frame differs from the CPU image"); return 9; }
        }
        // the CRT filter's layers, each tunable: every mask type large enough to see, and the 0 % settings switch a layer off.
        // The game is paused meanwhile: the comparisons below need the same picture in every capture (a blinking cursor or a
        // demo would differ between them)
        bool wasPaused = form.Host.Paused;
        form.Host.Paused = true;
        Pump(100);
        var crtShots = new Dictionary<string, uint[]>();
        foreach (var (name, edit) in new (string, Action<NesCore.Display.DisplayOptions>)[]
                 {
                     ("grille", o => o.CrtMaskType = NesCore.Display.CrtMaskChoice.ApertureGrille), ("slot", o => o.CrtMaskType = NesCore.Display.CrtMaskChoice.SlotMask),
                     ("dot", o => o.CrtMaskType = NesCore.Display.CrtMaskChoice.ShadowMask), ("nomask", o => o.CrtMaskType = NesCore.Display.CrtMaskChoice.None),
                     ("grille0", o => { o.CrtMaskType = NesCore.Display.CrtMaskChoice.ApertureGrille; o.CrtMaskStrength = 0; }),
                     ("bloom0", o => o.CrtBloom = 0), ("bloom100", o => o.CrtBloom = 100), ("scan0", o => o.ScanlineStrength = 0),
                 })
        {
            var o = keep.Clone(); o.Filter = NesCore.Display.FilterMode.Crt; o.Aspect = NesCore.Display.AspectMode.Ntsc87; o.CropTop = o.CropBottom = 8; o.TvFrame = NesCore.Display.TvFrameStyle.None;
            edit(o);
            var px = view.CaptureGpu(o, true, out int w, out int h, 1344);
            if (px == null) { Console.Error.WriteLine("selftest: GPU capture failed"); return 7; }
            crtShots[name] = px;
            NesCore.Display.PngWriter.Save(Path.Combine(outDir, "gpu-crt-" + name + ".png"), px, w, h);
        }
        static double Mean(uint[] px) { long s = 0; foreach (var c in px) s += (c & 0xFF) + ((c >> 8) & 0xFF) + ((c >> 16) & 0xFF); return s / (3.0 * px.Length); }
        bool maskOff = crtShots["nomask"].AsSpan().SequenceEqual(crtShots["grille0"]);
        bool masksDiffer = !crtShots["grille"].AsSpan().SequenceEqual(crtShots["slot"]) && !crtShots["slot"].AsSpan().SequenceEqual(crtShots["dot"]);
        bool bloom = Mean(crtShots["bloom100"]) > Mean(crtShots["bloom0"]);
        Console.WriteLine($"selftest: CRT layers: mask None = strength 0 {maskOff}, the three masks differ {masksDiffer}, bloom 0/100 mean {Mean(crtShots["bloom0"]):0.0}/{Mean(crtShots["bloom100"]):0.0}");
        if (!maskOff || !masksDiffer || !bloom) { form.Host.Paused = wasPaused; Console.Error.WriteLine("selftest: CRT layer settings have no effect"); return 10; }
        int rot = RotationShots(view, keep, outDir);
        form.Host.Paused = wasPaused;
        view.Options = keep;
        return rot;
    }

    /// <summary>
    /// Selftest: the picture's rotation and the tube's mounting on the GPU. On a fixed synthetic frame (the GPU and the CPU see
    /// the same picture): nearest turned 90 is the CPU's turned picture exactly; scanlines turned 90 on a tube on its side match
    /// the CPU filter; the CRT shader turned 90 on a tube on its side is the standing picture on a standing tube with the whole
    /// screen turned. Then the game's picture turned, with and without a TV frame, saved for a look.
    /// </summary>
    static int RotationShots(Controls.DisplayControl view, NesCore.Display.DisplayOptions keep, string outDir)
    {
        if (view.Gpu is not { } r) return 0;
        var f = new Controls.GpuFrame();
        for (int y = 0; y < NesCore.Ppu.Height; y++)
            for (int x = 0; x < NesCore.Ppu.Width; x++) f.Frame[y * NesCore.Ppu.Width + x] = (uint)(((x * 5) & 255) << 16 | ((y * 3) & 255) << 8 | ((x ^ y) & 255));
        static NesCore.Display.DisplayOptions Opt(NesCore.Display.FilterMode m, NesCore.Display.PictureRotation turn, NesCore.Display.TubeOrientation tube) =>
            new() { Aspect = NesCore.Display.AspectMode.Square, IntegerScaling = false, Filter = m, Rotation = turn, Tube = tube, ScanlineStrength = 50 };
        uint[] Gpu(NesCore.Display.DisplayOptions o, int w, int h) { f.Options = o; return r.RenderToArgb(f, w, h); }
        static (int Same, int All) Near(uint[] a, uint[] b, int tol)
        {
            int same = 0;
            for (int i = 0; i < a.Length; i++)
            {
                uint p = a[i], q = b[i];
                if (Math.Abs((int)(p & 255) - (int)(q & 255)) <= tol && Math.Abs((int)(p >> 8 & 255) - (int)(q >> 8 & 255)) <= tol
                    && Math.Abs((int)(p >> 16 & 255) - (int)(q >> 16 & 255)) <= tol) same++;
            }
            return (same, a.Length);
        }
        uint[] Cpu(NesCore.Display.DisplayOptions o, int k, out int w, out int h)
        {
            var ff = new NesCore.Display.FrameFilter();
            var src = f.Frame.Select(c => c | 0xFF000000u).ToArray();
            if (!ff.Apply(o, src, null, 0, k)) { w = h = 0; return []; }
            w = ff.OutW; h = ff.OutH;
            return ff.Output.AsSpan(0, w * h).ToArray();
        }
        int fails = 0;
        void Report(string name, bool ok, string detail)
        {
            Console.WriteLine($"selftest: {name} {detail}{(ok ? "" : " - FAIL")}");
            if (!ok) fails++;
        }
        var V = NesCore.Display.TubeOrientation.Vertical; var H = NesCore.Display.TubeOrientation.Horizontal;
        var R90 = NesCore.Display.PictureRotation.Cw90; var R0 = NesCore.Display.PictureRotation.None;

        // nearest turned 90 at exactly 2x: the CPU's turned picture, pixel for pixel
        var n90 = Gpu(Opt(NesCore.Display.FilterMode.Nearest, R90, H), 480, 512);
        var cn = Cpu(Opt(NesCore.Display.FilterMode.Nearest, R90, H), 1, out int cw, out int ch);
        bool exact = cw == 240 && ch == 256;
        for (int y = 0; y < 512 && exact; y++)
            for (int x = 0; x < 480; x++) if ((n90[y * 480 + x] & 0xFFFFFFu) != (cn[(y / 2) * 240 + x / 2] & 0xFFFFFFu)) { exact = false; break; }
        NesCore.Display.PngWriter.Save(Path.Combine(outDir, "gpu-rot90-nearest.png"), n90, 480, 512);
        Report("gpu-rot90-nearest", exact, "480x512: turned 90, 2x, identical to the CPU's turned picture");

        // scanlines at 3x: turned 90 on a tube on its side (the scanlines are columns) and on a standing tube, GPU vs CPU
        foreach (var tube in new[] { V, H })
        {
            var o = Opt(NesCore.Display.FilterMode.Scanlines, R90, tube);
            var g = Gpu(o, 720, 768);
            var c = Cpu(o, 3, out int w, out int h);
            var (same, all) = w == 720 && h == 768 ? Near(g, c, 2) : (0, 1);
            string name = $"gpu-rot90-scanlines-{(tube == V ? "sidetube" : "standingtube")}";
            NesCore.Display.PngWriter.Save(Path.Combine(outDir, name + ".png"), g, 720, 768);
            Report(name, same >= all * 99 / 100, $"720x768 vs the CPU filter: {same}/{all} px within 2");
        }

        // the CRT shader: turned 90 on a tube on its side = the standing game on a standing tube, the whole screen turned
        foreach (var mask in new[] { NesCore.Display.CrtMaskChoice.ApertureGrille, NesCore.Display.CrtMaskChoice.SlotMask, NesCore.Display.CrtMaskChoice.ShadowMask })
            foreach (bool curved in new[] { false, true })
            {
                var side = Opt(NesCore.Display.FilterMode.Crt, R90, V); side.CrtMaskType = mask; side.CrtCurvature = curved;
                var stand = Opt(NesCore.Display.FilterMode.Crt, R0, H); stand.CrtMaskType = mask; stand.CrtCurvature = curved;
                var g = Gpu(side, 720, 768);
                var gs = NesCore.Display.FrameFilter.Turned(Gpu(stand, 768, 720), 768, 720, 1, out _, out _);
                var (same, all) = Near(g, gs, 2);
                string name = $"gpu-rot90-sidetube-crt-{mask.ToString().ToLowerInvariant()}{(curved ? "-curved" : "")}";
                if (curved || mask == NesCore.Display.CrtMaskChoice.ApertureGrille) NesCore.Display.PngWriter.Save(Path.Combine(outDir, name + ".png"), g, 720, 768);
                Report(name, same >= all * 99 / 100, $"720x768 = the standing CRT turned: {same}/{all} px within 2");
            }

        // the game's own picture (for a look): turned 90 on a tube on its side, plain and in the arcade cabinet
        foreach (var (name, tv, filter) in new[] { ("gpu-rot90-sidetube-crt-game", NesCore.Display.TvFrameStyle.None, NesCore.Display.FilterMode.Crt),
                                                    ("gpu-rot90-sidetube-scanlines-game", NesCore.Display.TvFrameStyle.None, NesCore.Display.FilterMode.Scanlines),
                                                    ("gpu-tvframe-arcade-rot90-sidetube", NesCore.Display.TvFrameStyle.Arcade, NesCore.Display.FilterMode.Crt),
                                                    ("gpu-tvframe-blacktv-rot90-sidetube", NesCore.Display.TvFrameStyle.BlackTv, NesCore.Display.FilterMode.Crt) })
        {
            var o = keep.Clone(); o.Filter = filter; o.Aspect = NesCore.Display.AspectMode.Ntsc87; o.IntegerScaling = false; o.TvFrame = tv;
            o.Rotation = R90; o.Tube = V;
            if (tv == NesCore.Display.TvFrameStyle.None)
            {
                var px = view.CaptureGpu(o, true, out int w, out int h, 1024);
                if (px == null) { Console.Error.WriteLine("selftest: GPU capture failed"); return 7; }
                NesCore.Display.PngWriter.Save(Path.Combine(outDir, name + ".png"), px, w, h);
                Report(name, w < h, $"{w}x{h} (portrait)");
                continue;
            }
            var spx = view.CaptureGpuView(o, 1280, 720);
            if (spx == null) { Console.Error.WriteLine("selftest: GPU TV frame capture failed"); return 7; }
            var cpu = new NesCore.Display.TvFrameCache();
            cpu.Update(o, 1280, 720);
            int sm = 0, op = 0;
            for (int i = 0; i < spx.Length; i += 7)
                if (cpu.Pixels[i] >> 24 == 255) { op++; if ((cpu.Pixels[i] & 0xFFFFFFu) == (spx[i] & 0xFFFFFFu)) sm++; }
            NesCore.Display.PngWriter.Save(Path.Combine(outDir, name + ".png"), spx, 1280, 720);
            var pic = cpu.Layout.Picture;
            Report(name, op > 0 && sm >= op * 99 / 100 && pic.H > pic.W, $"frame px matching the CPU image {sm}/{op}, picture {pic.W}x{pic.H}");
        }
        if (fails > 0) { Console.Error.WriteLine($"selftest: {fails} rotation check(s) failed"); return 11; }
        return 0;
    }

    /// <summary>
    /// BeamRacer.exe (rom) --pacing (seconds) [--renderer d3d|gdi] [--sync auto|timer|vrr|display]: runs the game at 1x and reports frame
    /// pacing (present intervals vs the display's vblanks; DXGI frame statistics on Direct3D), the audio rate control and the
    /// emulation speed (frames run vs the console's frame rate). NES_PACING_STALL=ms: every 2 s the UI thread holds the renderer
    /// for that long (what a window drag / system menu does to the display) - the emulation should not notice.
    /// </summary>
    static int PacingTest(MainForm form, EmulatorHost host, string rom, double secs)
    {
        new Thread(() => { Thread.Sleep((int)(secs * 1000) + 60000); Console.Error.WriteLine("pacing: hard timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        form.Show();
        Pump(300);
        // test-only: NES_PACING_RUNAHEAD=n, NES_PACING_REWIND=0|1 reproduce a user's run-ahead / rewind settings
        if (int.TryParse(Environment.GetEnvironmentVariable("NES_PACING_RUNAHEAD"), out int ra)) host.RunAhead = ra;
        if (Environment.GetEnvironmentVariable("NES_PACING_REWIND") is { Length: > 0 } rw) host.RewindEnabled = rw != "0";
        host.Pal60 = Environment.GetEnvironmentVariable("NES_PACING_PAL60") == "1"; // "Run 50 Hz games at 60 Hz"
        try { host.LoadRom(rom); } catch (Exception ex) { Console.Error.WriteLine("pacing: load failed: " + ex.Message); return 1; }
        host.SpeedPercent = 100;
        var view = form.GameView;
        Pump(int.TryParse(Environment.GetEnvironmentVariable("NES_PACING_SETTLE"), out int settle) ? settle : 4000); // settle: refresh measurement, audio queue, DRC
        var gpu = view.Gpu;
        Vortice.DXGI.FrameStatistics fs0 = default, fs1 = default;
        bool dxgi = gpu != null && gpu.GetStats(out fs0);
        var stats = new NesCore.Pacing.PacingStats();
        long starved0 = host.AudioStarved;
        int gc0 = GC.CollectionCount(0), gc1 = GC.CollectionCount(1), gc2 = GC.CollectionCount(2); long lc0 = Monitor.LockContentionCount;
        double rMin = 9, rMax = 0; int qMin = int.MaxValue, qMax = 0; int lockedSamples = 0, samples = 0;
        host.Stats = stats;
        int stallMs = int.TryParse(Environment.GetEnvironmentVariable("NES_PACING_STALL"), out int sm) ? sm : 0;
        long slow0 = host.SlowEvents, drop0 = host.DropEvents, frames0 = Interlocked.Read(ref host.FramesRun);
        var speedClock = System.Diagnostics.Stopwatch.StartNew();
        int stalls = 0;
        var trace = Environment.GetEnvironmentVariable("NES_PACING_TRACE") is { Length: > 0 } tp ? new List<(long, long, long, int)>(1 << 16) : null;
        host.Trace = trace;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (sw.Elapsed.TotalSeconds < secs)
        {
            Pump(50);
            double r = host.AudioRatio; int q = host.AudioQueued;
            rMin = Math.Min(rMin, r); rMax = Math.Max(rMax, r); qMin = Math.Min(qMin, q); qMax = Math.Max(qMax, q);
            samples++; if (host.PacingLocked) lockedSamples++;
            if (stallMs > 0 && gpu != null && sw.Elapsed.TotalSeconds > (stalls + 1) * 2.0)
            {
                stalls++;
                lock (gpu.Lock) Thread.Sleep(stallMs); // the display is held up (presents block)
            }
        }
        double emuSecs = speedClock.Elapsed.TotalSeconds;
        long emuFrames = Interlocked.Read(ref host.FramesRun) - frames0;
        host.Stats = null;
        host.Trace = null;
        if (trace != null)
        {
            DisplayTiming.DwmVBlank(out long tvb, out long tper, out _);
            using var tw = new StreamWriter(Environment.GetEnvironmentVariable("NES_PACING_TRACE")!);
            tw.WriteLine($"# freq {System.Diagnostics.Stopwatch.Frequency} vblank {tvb} period {tper}");
            foreach (var (a, b, c, d) in trace) tw.WriteLine($"{a},{b},{c},{d}");
        }
        if (dxgi) dxgi = gpu!.GetStats(out fs1);
        long starved = host.AudioStarved - starved0;
        double hz = host.MeasuredRefreshHz;
        double? phase = null;
        if (DisplayTiming.DwmVBlank(out long vb, out long per, out double dwmHz))
        {
            hz = System.Diagnostics.Stopwatch.Frequency / (double)per;
            phase = vb / (double)System.Diagnostics.Stopwatch.Frequency;
        }
        int expected = Math.Max(1, host.PacingInterval);
        var res = stats.Analyze(hz, expected, phase);
        Console.WriteLine("pacing: displays: " + DisplayTiming.Describe());
        Console.WriteLine($"pacing: {view.HdrStatus}; swap chain {(view.HdrActive ? "FP16 scRGB" : "8-bit sRGB")}");
        Console.WriteLine($"pacing: renderer {view.RendererName}, sync {host.Sync} (effective {host.EffectiveSync}{(host.AutoVrrReason is { } vr ? ": " + vr : "")}), locked {100.0 * lockedSamples / Math.Max(1, samples):0}% of the time (N={host.PacingInterval}), refresh {hz:0.0000} Hz (measured {host.MeasuredRefreshHz:0.0000}, DWM {dwmHz:0.0000})");
        Console.WriteLine("pacing: " + res);
        if (dxgi)
        {
            long shown = fs1.PresentCount - fs0.PresentCount, vblanks = fs1.SyncRefreshCount - fs0.SyncRefreshCount;
            Console.WriteLine($"pacing: DXGI: {vblanks} vblanks, {shown} frames reached the screen, " +
                              $"{Math.Max(0, res.Presented - shown)} presents never shown, {Math.Max(0, vblanks - shown * expected)} vblanks without a new frame");
        }
        Console.WriteLine("pacing: audio: " + host.AudioInfo);
        Console.WriteLine($"pacing: audio ratio {rMin:0.00000}..{rMax:0.00000}, queue {qMin}..{qMax} samples, starved buffers {starved}; GCs gen0/1/2 {GC.CollectionCount(0) - gc0}/{GC.CollectionCount(1) - gc1}/{GC.CollectionCount(2) - gc2}, lock contentions {Monitor.LockContentionCount - lc0}");
        double fps = host.PacedFps; // the console's rate, or 60.0988 for a 50 Hz game with "Run 50 Hz games at 60 Hz"
        Console.WriteLine($"pacing: emulation speed {emuFrames / emuSecs / fps * 100:0.000}% ({emuFrames} frames in {emuSecs:0.000} s, paced rate {fps} fps{(host.RateText is { Length: > 0 } rt ? ", " + rt : "")}); " +
                          $"slowed {host.SlowEvents - slow0}x, dropped {host.DropEvents - drop0}x; {stalls} display stalls of {stallMs} ms; last present {host.LastPresentMicroseconds} us");
        form.Close();
        return 0;
    }

    /// <summary>Selftest part 2: opens the library window (configured / default folder), screenshots it, types a search, screenshots again.</summary>
    static int LibraryShots(MainForm form, EmulatorHost host, string rom, Action<Form, string> shot)
    {
        if (form.AppSettings.Library.EffectiveFolder is not string dir || !Directory.Exists(dir)) { Console.WriteLine("selftest: no library folder, library shots skipped"); return 0; }
        // the selftest ROM counts as played and favourite (settings are not saved in test runs)
        LibraryForm.RecordPlayed(form.AppSettings, rom);
        form.AppSettings.Library.State.Favourites.Add(NesCore.Library.RomIndex.KeyForFile(rom));
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var lib = form.ShowLibrary();
        while (!lib.IndexLoaded && sw.Elapsed.TotalSeconds < 20) Pump(10);
        if (!lib.IndexLoaded) { Console.Error.WriteLine("selftest: library did not load"); return 9; }
        while (lib.Scanning && sw.Elapsed.TotalSeconds < 300) Pump(50); // a folder without index.csv: the search below needs the whole list
        Console.WriteLine($"selftest: library {dir}: {lib.RowCount} rows shown, window + index ready in {sw.Elapsed.TotalMilliseconds:0} ms");
        Pump(200);
        shot(lib, "library");
        // one system filter: the Systems button and its tiles, no system drop-down beside the search box
        var systemNames = Enum.GetValues<NesCore.Systems.ConsoleSystem>().Select(s => NesCore.Systems.ConsoleSystems.Name(s)).Append("All systems").ToHashSet();
        var systemCombos = AllControls(lib).OfType<ComboBox>().Where(c => c.Items.Cast<object>().Any(i => systemNames.Contains(c.GetItemText(i) ?? ""))).ToList();
        if (systemCombos.Count > 0) { Console.Error.WriteLine("selftest: library: FAIL a system drop-down besides the Systems button"); return 15; }
        // the System button: in the search bar, between the search box and the region filter
        var sb = lib.SystemButton;
        if (sb.Parent is not { } bar || bar.Controls.GetChildIndex(sb) != 1 || bar.Controls[0] is not TextBox || bar.Controls[2] is not ComboBox || !sb.Text.StartsWith("System: ", StringComparison.Ordinal))
        { Console.Error.WriteLine($"selftest: library: FAIL the System button is not between the search box and Region (\"{sb.Text}\")"); return 15; }
        Console.WriteLine($"selftest: library system filter: \"{lib.SystemsButtonText}\" (no system drop-down)");
        foreach (var q in new[] { "z", "ze", "zel", "zelda" }) { lib.SetSearch(q); Pump(40); }
        lib.SelectView("*all");
        Pump(200);
        Console.WriteLine($"selftest: library search \"zelda\" (All): {lib.RowCount} rows");
        shot(lib, "library-search");
        if (lib.RowCount == 0) { Console.Error.WriteLine("selftest: library: FAIL no game matches \"zelda\"" + (lib.Scanning ? " (the folder scan had not finished)" : "")); return 10; }
        // Open a game from the list the way a user does (Enter, then double-click), which closes the window from inside
        // the ListView's own message handling; that used to throw "Cannot access a disposed object: ListView".
        _selftestErrors = new();
        foreach (bool dbl in new[] { false, true })
        {
            lib = form.ShowLibrary();
            while (!lib.IndexLoaded || lib.Scanning) Pump(10);
            lib.SetSearch("zelda"); lib.SelectView("*all"); Pump(100);
            lib.TestActivateFirst(dbl);
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            while (!lib.IsDisposed && t0.Elapsed.TotalSeconds < 10) Pump(20);
            Pump(300);
            Console.WriteLine($"selftest: library open via {(dbl ? "double-click" : "Enter")}: window closed={lib.IsDisposed}, rom={host.RomName}, errors={_selftestErrors.Count}");
            if (!lib.IsDisposed || _selftestErrors.Count > 0) return 11;
        }
        _selftestErrors = null;
        return 0;
    }

    /// <summary>Selftest part 3: a ROM + patch as its own game - a patch that does not fit leaves the game running, applying a
    /// (synthetic, no-op) IPS gives the patched identity (own save name, title, recent entry, remembered combination, library entry
    /// opened with Enter), removing it goes back to the unpatched game. Questions are answered "No" without dialogs.</summary>
    static int PatchedGameTest(MainForm form, EmulatorHost host, string rom, Action<Form, string> shot)
    {
        rom = Path.GetFullPath(rom);
        var data = File.ReadAllBytes(rom);
        if (data.Length < 32 || data[0] != 'N' || data[1] != 'E' || data[2] != 'S') { Console.WriteLine("selftest: not an iNES file, patched-game test skipped"); return 0; }
        var s = form.AppSettings;
        string dir = Path.Combine(Settings.TestDir!, "patches");
        Directory.CreateDirectory(dir);
        var ips = new List<byte>("PATCH"u8.ToArray()) { 0, 0, 16, 0, 8 };   // rewrites the first 8 PRG bytes with their own values
        ips.AddRange(data[16..24]); ips.AddRange("EOF"u8.ToArray());
        string patch = Path.Combine(dir, "Selftest Patch.ips"), bad = Path.Combine(dir, "Truncated.ips");
        File.WriteAllBytes(patch, ips.ToArray());
        File.WriteAllBytes(bad, new byte[] { (byte)'P', (byte)'A', (byte)'T', (byte)'C', (byte)'H', 0, 0, 16, 0, 8, 1, 2 });
        _selftestErrors = new();
        form.TestAnswer = q => { Console.WriteLine("selftest: asked: " + q.Split('\n')[0] + " -> No"); return false; };
        try
        {
            int fail = 0;
            void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: patched game: FAIL " + what); } }
            if (!form.OpenRom(rom)) return 20;
            string plainName = host.RomName, plainSave = EmulatorHost.SavePathFor(plainName);
            Check(!form.ApplyPatch(bad, false) && host.IsLoaded && host.PatchPath == null && host.RomName == plainName, "a patch that does not fit leaves the game unpatched");
            Check(form.ApplyPatch(patch, false), "apply patch");
            Check(host.PatchPath == patch, "host patch path");
            Check(host.RomName == NesCore.Library.PatchedGame.SaveName(rom, patch) && host.RomName != plainName, "own save name: " + host.RomName);
            Check(EmulatorHost.SavePathFor(host.RomName) != plainSave, "own battery save file");
            Pump(150);
            Check(form.Text.Contains("[Selftest Patch]"), "window title: " + form.Text);
            Check(s.PatchedGames.Count == 1 && s.PatchedGames[0].Is(rom, patch) && s.PatchedGames[0].LastPlayed > 0, "remembered combination");
            Check(s.RecentFiles.Count > 0 && s.RecentFiles[0] == NesCore.Library.PatchedGame.EncodeRecent(rom, patch), "recent entry: " + s.RecentFiles.FirstOrDefault());
            Console.WriteLine($"selftest: patched game \"{s.PatchedGames[0].Name}\": saves \"{host.RomName}\", title \"{form.Text}\"");
            if (s.Library.EffectiveFolder is string libDir && Directory.Exists(libDir))
            {
                Check(form.RemovePatch(false) && host.PatchPath == null && host.RomName == plainName, "remove patch");
                var lib = form.ShowLibrary();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while (!lib.IndexLoaded && sw.Elapsed.TotalSeconds < 20) Pump(10);
                lib.SetSearch("zelda"); lib.SelectView("*all"); Pump(200);
                shot(lib, "library-patched");
                lib.SetSearch("selftest patch"); Pump(100);
                Console.WriteLine($"selftest: library search \"selftest patch\": {lib.RowCount} rows");
                Check(lib.RowCount == 1, "library lists the patched entry");
                lib.SetSearch(""); lib.SelectView("*recent"); Pump(100);
                Check(lib.RowCount >= 1, "library recent view");
                lib.SetSearch("selftest patch"); lib.SelectView("*all"); Pump(100);
                lib.TestActivateFirst(false);
                var t0 = System.Diagnostics.Stopwatch.StartNew();
                while (!lib.IsDisposed && t0.Elapsed.TotalSeconds < 10) Pump(20);
                Pump(200);
                Check(lib.IsDisposed && host.PatchPath == patch, "library entry opens ROM + patch");
            }
            Check(form.RemovePatch(false) && host.PatchPath == null && host.RomName == plainName, "remove patch");
            Check(_selftestErrors.Count == 0, "no errors");
            Console.WriteLine("selftest: patched game " + (fail == 0 ? "ok" : fail + " failures"));
            return fail == 0 ? 0 : 21;
        }
        finally { form.TestAnswer = null; _selftestErrors = null; }
    }

    /// <summary>Selftest part 4: Input > Controllers opens (each tab captured), a hotkey edited in it applies through OK (bindings,
    /// key dispatch, menu text, settings), Cancel changes nothing, and the defaults come back.</summary>
    static int ControllersTest(MainForm form, EmulatorHost host, Action<Form, string> shot)
    {
        _selftestErrors = new();
        try
        {
            int fail = 0;
            void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: controllers: FAIL " + what); } }
            var devs = host.Input.Devices.Connected;
            Console.WriteLine($"selftest: controllers connected: {devs.Length}" + (devs.Length > 0 ? " (" + string.Join(", ", devs.Select(d => d.Name)) + ")" : "") +
                              (host.Input.Devices.Status.Length > 0 ? " - " + host.Input.Devices.Status : ""));
            var dlg = form.ShowControllers(false);
            Pump(300);
            string[] names = { "players", "buttons", "hotkeys" };
            for (int t = 0; t < names.Length; t++) { dlg.TestSelectTab(t); Pump(150); shot(dlg, "controllers-" + names[t]); }
            fail += DiagramShots(dlg, shot, "");
            dlg.TestSetBind(new BindTarget(BindTarget.HotkeyTable, (int)Hotkey.Pause, 1), Bind.Key(0x70)); // F1
            dlg.TestSetBind(new BindTarget(BindTarget.Keyboard1, (int)NesButton.B, 1), Bind.Key('X'));     // conflicts with A
            Pump(100);
            Check(dlg.TestConflictText.Contains("Keyboard 1: A"), "conflict shown: " + dlg.TestConflictText);
            shot(dlg, "controllers-conflict");
            dlg.TestOk();
            Pump(200);
            Check(dlg.IsDisposed, "dialog closed");
            var m = form.InputBindings;
            Check(m.Hotkeys[(int)Hotkey.Pause, 1] == Bind.Key(0x70), "edited hotkey applied");
            Check(host.Input.Resolver.MatchKey(0x70, 0, false) == (int)Hotkey.Pause, "key dispatch uses the new binding");
            Check(form.AppSettings.InputMap?.Hotkeys["Pause"].Contains("F1") == true, "settings hold the binding");
            Check(form.PauseMenuText.Contains("F1"), "menu shows the binding: " + form.PauseMenuText);
            dlg = form.ShowControllers(false);
            Pump(100);
            dlg.TestSetBind(new BindTarget(BindTarget.HotkeyTable, (int)Hotkey.Pause, 0), default);
            dlg.Close();
            Pump(200);
            Check(form.InputBindings.Hotkeys[(int)Hotkey.Pause, 0] == Bind.Key('P'), "Cancel keeps the bindings");
            form.SetInputMap(InputMap.Defaults());
            Check(host.Input.Resolver.MatchKey(0x70, 0, false) < 0 && host.Input.Resolver.MatchKey('P', 0, false) == (int)Hotkey.Pause, "defaults restored");
            fail += PlayStationNamesTest(form, host, shot);
            Check(_selftestErrors.Count == 0, "no errors");
            Console.WriteLine("selftest: controllers dialog " + (fail == 0 ? "ok" : fail + " failures"));
            return fail == 0 ? 0 : 30;
        }
        finally { _selftestErrors = null; }
    }

    /// <summary>Selftest: the Buttons tab's controller diagram for the NES, Super NES and Game Boy Advance with a few buttons held
    /// (shots), every button reachable by clicking its box and its drawn button, the boxes inside the control and apart, and a click
    /// starting a capture for that button.</summary>
    static int DiagramShots(ControllersForm dlg, Action<Form, string> shot, string prefix)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: controllers: FAIL diagram " + what); } }
        dlg.TestSelectTab(1);
        foreach (var (sys, name, held) in new[] { (NesCore.Systems.ConsoleSystem.Nes, "nes", 0x91u), (NesCore.Systems.ConsoleSystem.SuperNes, "snes", 0x184u), (NesCore.Systems.ConsoleSystem.GameBoyAdvance, "gba", 0xA8u), (NesCore.JissenMahjong.SetupId, "mahjong", 0x10005u) })
        {
            dlg.TestShowConsole(sys);
            dlg.TestHeld = held;
            Pump(150);
            var c = dlg.TestDiagram;
            var d = c.Diagram;
            Check(d != null && d.System == sys && d.Callouts.Count == InputMap.RowsFor(sys).Count, name + ": built for the console");
            if (d != null)
            {
                Check(d.Height <= c.Height && d.Width <= c.Width, $"{name}: fits the control ({d.Width}x{d.Height} in {c.Width}x{c.Height})");
                Console.WriteLine($"selftest: controllers diagram {prefix}{name}: {c.Width}x{c.Height}, drawing x{d.Scale:0.##}, boxes {d.Callouts[0].W:0}x{d.Callouts[0].H:0}, font {c.Font.Height}px");
                foreach (var b in d.Callouts)
                {
                    Check(d.HitTest(b.X + b.W / 2, b.Y + b.H / 2) == b.Button, $"{name}: box of {b.Name} hits it");
                    Check(float.IsNaN(b.AnchorX) || d.HitTest(b.AnchorX, b.AnchorY) == b.Button, $"{name}: drawn {b.Name} hits it");
                    Check(b.X >= 0 && b.Y >= 0 && b.X + b.W <= c.Width && b.Y + b.H <= c.Height, $"{name}: box of {b.Name} inside");
                    Check(b.H >= c.Font.Height, $"{name}: box of {b.Name} tall enough for its text ({b.H} < {c.Font.Height})");
                }
            }
            shot(dlg, "controllers-" + prefix + "diagram-" + name);
        }
        dlg.TestHeld = null;
        dlg.TestShowConsole(NesCore.Systems.ConsoleSystem.SuperNes);
        Pump(100);
        dlg.TestDiagramClick(4); // the Super NES A
        Pump(100);
        Check(dlg.TestCapturing && dlg.TestDiagram.Capturing == 4 && dlg.TestStatus.Contains("for A", StringComparison.Ordinal), "click starts a capture: " + dlg.TestStatus);
        shot(dlg, "controllers-" + prefix + "diagram-capture");
        dlg.TestEndCapture();
        dlg.TestShowConsole(NesCore.Systems.ConsoleSystem.Nes);
        Pump(100);
        Check(!dlg.TestCapturing && dlg.TestDiagram.Capturing == -1, "capture ends");
        return fail;
    }

    /// <summary>Selftest: a pretend DualSense (no hardware) drives player 1; controller setup names its buttons the PlayStation
    /// way (players tab: Cross / touchpad pressed; buttons tab: player 1's controller column) and hotkeys follow it.</summary>
    static int PlayStationNamesTest(MainForm form, EmulatorHost host, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: controllers: FAIL " + what); } }
        var devices = (InputDevices)host.Input.Devices;
        var pad = devices.AddTestDevice("test:dualsense", "DualSense Wireless Controller (selftest)", NesCore.PadFamily.DualSense);
        try
        {
            pad.State = new PadState { Buttons = 1u << PadElem.A | 1u << PadElem.Misc };
            bool alone = devices.Connected.Length == 1;
            if (alone) Check(Bind.Pad(PadElem.Back, PadElem.RB).Display == "Pad Create + R1", "hotkey names follow the DualSense: " + Bind.Pad(PadElem.Back, PadElem.RB).Display);
            var dlg = form.ShowControllers(false);
            Pump(300);
            dlg.TestSelectTab(0); Pump(150); shot(dlg, "controllers-dualsense-players");
            dlg.TestSelectTab(1); Pump(150); shot(dlg, "controllers-dualsense-buttons");
            fail += DiagramShots(dlg, shot, "dualsense-");
            Check(dlg.TestBindText(0, 2).Length > 0, "player 1 controller column filled");
            if (alone) Check(dlg.TestBindText((int)NesButton.A, 2) == "Pad Cross \u2715",
                "player 1's A shows a PlayStation name: " + dlg.TestBindText((int)NesButton.A, 2));
            dlg.Close();
            Pump(150);
        }
        finally { devices.RemoveTestDevice(pad); }
        Check(devices.Connected.Length > 0 || PadLabels.Default == NesCore.PadFamily.Generic, "names back to generic without controllers");
        Console.WriteLine("selftest: controllers PlayStation names " + (fail == 0 ? "ok" : fail + " failures"));
        return fail;
    }

    /// <summary>Selftest: TAS editor (new project, drawn input, marker, branch, greenzone seeks, playback) and the TAS OSD; screenshots both.</summary>
    static int TasShots(MainForm form, EmulatorHost host, Action<Form, string> shot)
    {
        _selftestErrors = new();
        try
        {
            lock (host.EmuLock) if (host.Nes.Debugger != null) host.Nes.DetachDebugger();
            var view = form.GameView;
            var osd0 = view.Osd;
            view.Osd = NesCore.OsdItems.FrameCounter | NesCore.OsdItems.LagCounter | NesCore.OsdItems.InputDisplay | NesCore.OsdItems.Rerecords | NesCore.OsdItems.MovieMode;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var ed = form.ShowTasEditor();
            Pump(200);
            if (host.Tas == null) { Console.Error.WriteLine("selftest: TAS editor did not open a project"); return 12; }
            Console.WriteLine($"selftest: TAS editor open ({sw.Elapsed.TotalMilliseconds:0} ms): {ed.Demo()}");
            host.Paused = false;
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            while (host.Tas!.Frame < 240 && t0.Elapsed.TotalSeconds < 10) Pump(20);
            host.Paused = true;
            Pump(100);
            Console.WriteLine($"selftest: TAS playback reached frame {host.Tas.Frame} (end of log {host.Tas.Length}), OSD: {host.OsdNow()}");
            host.TasSeek(130);
            t0.Restart();
            while ((host.Tas.Seeking || host.Tas.Frame != 130) && t0.Elapsed.TotalSeconds < 10) Pump(20);
            Console.WriteLine($"selftest: TAS seek back to 130: frame {host.Tas.Frame} in {t0.Elapsed.TotalMilliseconds:0} ms");
            ed.SafeRefresh();
            Pump(150);
            shot(ed, "tas-editor");
            shot(form, "main-tas-osd");
            using (var hud = view.RenderHudForTest())
            {
                Console.WriteLine($"selftest: TAS OSD bitmap {hud?.Width}x{hud?.Height}");
                if (hud == null) { Console.Error.WriteLine("selftest: TAS OSD empty"); return 14; }
                hud.Save(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(Environment.GetCommandLineArgs().SkipWhile(a => a != "--out").Skip(1).FirstOrDefault() ?? "."))!, Path.GetFileName(Environment.GetCommandLineArgs().SkipWhile(a => a != "--out").Skip(1).FirstOrDefault() ?? "."), "tas-osd.png"), ImageFormat.Png);
            }
            int fail = 0;
            if (host.Tas.Frame != 130) { Console.Error.WriteLine("selftest: TAS seek failed"); fail++; }
            lock (host.EmuLock) host.Tas.Dirty = false; // no save prompt
            ed.Close();
            Pump(100);
            if (host.Tas != null) { Console.Error.WriteLine("selftest: TAS editor close did not end the session"); fail++; }
            view.Osd = osd0;
            if (_selftestErrors.Count > 0) fail++;
            Console.WriteLine("selftest: TAS editor " + (fail == 0 ? "ok" : fail + " failures"));
            return fail == 0 ? 0 : 13;
        }
        finally { _selftestErrors = null; }
    }

    /// <summary>
    /// --selftest &lt;rom&gt; --hdpack &lt;pack folder or zip&gt;: attaches the pack to the selftest ROM (e.g. testroms/spritecans-2011/spritecans.nes
    /// with tools/NesTest/fixtures/HdPacks/spritecans), checks that composed HD frames reach the view, saves the raw HD
    /// screenshot and the GPU capture (hdpack-raw.png / hdpack-gpu.png), and that turning packs off restores the normal picture.
    /// </summary>
    static int HdPackSelfTest(MainForm form, EmulatorHost host, string pack, string outDir)
    {
        form.AppSettings.HdPackPaths[host.RomName] = Path.GetFullPath(pack);
        host.SetHdPacks(true);
        Console.WriteLine("selftest: hd pack: " + (host.HdPackStatus ?? "(no status)"));
        var hd = host.HdPack;
        if (hd == null) { Console.Error.WriteLine("selftest: HD pack not attached"); return 15; }
        long f0 = Interlocked.Read(ref host.FramesRun);
        var t0 = System.Diagnostics.Stopwatch.StartNew();
        while (Interlocked.Read(ref host.FramesRun) < f0 + 60 && t0.Elapsed.TotalSeconds < 20) Pump(20);
        bool valid; int w, h;
        lock (host.FrontLock) { valid = host.HdValid; w = host.HdW; h = host.HdH; }
        Console.WriteLine($"selftest: hd pack frames: valid={valid} {w}x{h}, compose {hd.LastRenderMs:0.00} ms, {(Interlocked.Read(ref host.FramesRun) - f0) / t0.Elapsed.TotalSeconds:0.0} fps");
        if (!valid || w != 256 * hd.Scale || h != 240 * hd.Scale) { Console.Error.WriteLine("selftest: no HD frame"); return 16; }
        if (form.GameView.CaptureRawHd(out int rw, out int rh) is { } raw) NesCore.Display.PngWriter.Save(Path.Combine(outDir, "hdpack-raw.png"), raw, rw, rh);
        if (form.GameView.CaptureGpu(form.GameView.Options, false, out int gw, out int gh) is { } gpx)
        {
            NesCore.Display.PngWriter.Save(Path.Combine(outDir, "hdpack-gpu.png"), gpx, gw, gh);
            Console.WriteLine($"selftest: hd pack GPU capture {gw}x{gh}");
        }
        host.SetHdPacks(false);
        Pump(300);
        lock (host.FrontLock) valid = host.HdValid;
        if (valid || host.HdPack != null || host.Nes.Ppu.HdCapture != null) { Console.Error.WriteLine("selftest: HD pack did not detach"); return 17; }
        Console.WriteLine("selftest: hd pack ok (detached: normal picture, recording off)");
        return 0;
    }

    /// <summary>
    /// Selftest: NSF player view. Writes a small generated NSFe (2A03 + VRC6, three labelled tracks) to the output folder, opens
    /// it like File > Open, plays, skips a track, screenshots the player view, then reopens the selftest ROM and checks
    /// that the game picture is back.
    /// </summary>
    static int NsfPlayerTest(MainForm form, EmulatorHost host, string rom, string outDir, Action<Form, string> shot)
    {
        _selftestErrors = new();
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: NSF player: FAIL " + what); } }
        try
        {
            string path = Path.Combine(outDir, "selftest.nsfe");
            File.WriteAllBytes(path, SelftestNsfe());

            host.SpeedPercent = 100;
            Check(form.OpenRom(path), "open the NSFe");
            host.Paused = false;
            long f0 = Interlocked.Read(ref host.FramesRun);
            var t0 = System.Diagnostics.Stopwatch.StartNew();
            while (Interlocked.Read(ref host.FramesRun) < f0 + 60 && t0.Elapsed.TotalSeconds < 10) Pump(20);
            var view = form.NsfView;
            view.RefreshNow();
            Check(host.Nsf != null && view.Visible && !form.GameView.Visible, "player view replaces the game picture");
            Check(view.TitleText == "Selftest Tune" && view.TrackCount == 3, $"header/track list (title \"{view.TitleText}\", {view.TrackCount} tracks)");
            host.NsfNext();
            Pump(300);
            view.RefreshNow();
            Check(host.Nsf?.Song == 1 && host.Nsf.ElapsedMs > 50, $"next track plays (song {host.Nsf?.Song}, {host.Nsf?.ElapsedMs:0} ms)");
            Console.WriteLine($"selftest: NSF player: {host.Nsf?.File.Title}, track {host.Nsf?.Index + 1}/{host.Nsf?.Order.Length}, {host.Nsf?.ElapsedMs:0} ms played, {host.Fps:0.0} fps");
            // scrubbing + A-B loop on track 1 (3 s + 8 s fade: its background scan finishes quickly)
            host.NsfPlay(0);
            var scan = host.Nsf?.Scan;
            t0.Restart();
            while (scan is { Done: false } && t0.Elapsed.TotalSeconds < 20) Pump(50);
            Check(scan is { Done: true, Error: null, EndMs: > 0 }, $"track scan finished ({scan?.EndMs:0} ms, error {scan?.Error ?? "none"})");
            host.NsfSeek(2000);
            Pump(60);
            double at = host.Nsf?.ElapsedMs ?? -1;
            Check(at >= 2000 && at < 2400, $"seek to 0:02 ({at:0} ms)");
            host.NsfDoQuiet(p => { p.SetLoopA(1000); p.SetLoopB(2500); });
            double lo = double.MaxValue, hi = 0;
            t0.Restart();
            while (t0.Elapsed.TotalSeconds < 2.5)
            {
                Pump(30);
                double e; lock (host.EmuLock) e = host.Nsf?.ElapsedMs ?? 0; // under the lock: not mid-seek
                lo = Math.Min(lo, e); hi = Math.Max(hi, e);
            }
            Check(lo >= 990 && hi <= 2550, $"A-B loop keeps the position in 1.0-2.5 s ({lo:0}..{hi:0} ms)");
            Console.WriteLine($"selftest: NSF scrub: scan {scan?.ScannedMs:0} ms of track, seek ok, A-B loop {lo:0}..{hi:0} ms");
            host.Paused = true;
            Pump(150);
            view.RefreshNow();
            shot(form, "nsf-player");
            Check(form.OpenRom(rom), "reopen the game");
            Pump(100);
            Check(host.Nsf == null && !view.Visible && form.GameView.Visible, "game picture back after loading a game");
            Check(_selftestErrors.Count == 0, "no errors");
            Console.WriteLine("selftest: NSF player " + (fail == 0 ? "ok" : fail + " failures"));
            return fail == 0 ? 0 : 30;
        }
        finally { _selftestErrors = null; }
    }

    /// <summary>
    /// Selftest: Tools > Lua Script Window with the editor and a canvas script (scripts/canvas_ram_watch.lua, or a generated one when
    /// the scripts folder is not found): lua-editor.png (editor + console), lua-canvas.png (the canvas window); then a script with a
    /// runtime error: lua-editor-error.png (error line marked in the gutter and selected). Stopping the script closes the canvas.
    /// </summary>
    static int LuaEditorTest(MainForm form, EmulatorHost host, string outDir)
    {
        _selftestErrors = new();
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: lua editor: FAIL " + what); } }
        void RunFrames(int n)
        {
            host.Paused = false;
            long f0 = Interlocked.Read(ref host.FramesRun);
            var t = System.Diagnostics.Stopwatch.StartNew();
            while (Interlocked.Read(ref host.FramesRun) < f0 + n && t.Elapsed.TotalSeconds < 10) Pump(20);
            host.Paused = true;
            Pump(250); // canvas timer + Lua window tick
        }
        void Save(Bitmap b, string name) { using (b) b.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png); }
        try
        {
            string? script = null;
            foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
                for (var d = new DirectoryInfo(start); d != null && script == null; d = d.Parent)
                    if (File.Exists(Path.Combine(d.FullName, "scripts", "canvas_ram_watch.lua"))) script = Path.Combine(d.FullName, "scripts", "canvas_ram_watch.lua");
            if (script == null)
            {
                script = Path.Combine(outDir, "selftest-canvas.lua");
                File.WriteAllText(script, "local c = gui.canvas(160, 90, 'selftest canvas')\nwhile true do\n  c:Clear(0xFF102030)\n  c:DrawText(4, 4, 'frame ' .. emu.framecount(), 'white')\n  c:graph('ram', memory.readbyte(0x09), 4, 20, 150, 60)\n  emu.frameadvance()\nend\n");
            }
            var lf = form.ShowLua();
            Pump(150);
            lf.OpenScript(script, run: true);
            RunFrames(90);
            Check(host.Lua.Running, "canvas script running: " + (host.Lua.LastError ?? ""));
            var cf = form.CanvasForms.FirstOrDefault();
            Check(cf != null && cf.Visible, "canvas window opened");
            Console.WriteLine($"selftest: lua editor: {Path.GetFileName(script)}, {lf.Editor.Code.Split('\n').Length} lines, canvas {(cf != null ? cf.Canvas.Width + "x" + cf.Canvas.Height + " \"" + cf.Canvas.Title + "\" v" + cf.Canvas.Version : "none")}");
            Save(lf.CaptureWindow(), "lua-editor");
            AuditShot(lf, "lua-editor");
            if (cf != null) { Save(cf.CaptureWindow(), "lua-canvas"); AuditShot(cf, "lua-canvas"); }

            string bad = Path.Combine(outDir, "selftest-error.lua");
            File.WriteAllText(bad, "-- selftest: a runtime error on line 6\nlocal t = nil\nlocal n = 0\nwhile n < 3 do n = n + 1; emu.frameadvance() end\ngui.text(8, 8, 'about to fail')\nprint(t.field)\n");
            lf.OpenScript(bad, run: true);
            RunFrames(10);
            Check(!host.Lua.Running && host.Lua.Failed, "error script stopped with an error");
            Check(lf.Editor.ErrorLine == 6, "error line marked in the editor: " + lf.Editor.ErrorLine + " (" + host.Lua.LastError + ")");
            Check(!form.CanvasForms.Any(f => f.Visible), "canvas window closed when the script stopped");
            Save(lf.CaptureWindow(), "lua-editor-error");
            lf.Close();
            Check(_selftestErrors.Count == 0, "no errors");
            Console.WriteLine("selftest: lua editor " + (fail == 0 ? "ok" : fail + " failures"));
            return fail == 0 ? 0 : 31;
        }
        finally { _selftestErrors = null; }
    }

    /// <summary>--ui-only: the selftest runs only its windows and dialogs (shots and theme audit).</summary>
    static bool _uiOnly;

    static int SelfTest(MainForm form, EmulatorHost host, string rom, string outDir, string? lua = null, string? hdPack = null, string? gbRom = null)
    {
        Directory.CreateDirectory(outDir);
        SelfTestMode = true;
        // 600 s (a full run took about 300 s in December; now 320 s on a quiet PC and over 420 s under load, with the Nintendo 64
        // and Saturn passes and their games in the Close game pass): the Settings window pass (Program.Settings.cs) shoots 40 pages
        new Thread(() => { Thread.Sleep(600000); Console.Error.WriteLine("selftest: FAIL hard timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        // no auto states in the user's save folder and no "Resume?" question, except in the Close game pass (Program.CloseGame.cs)
        form.AppSettings.AutoStateOnClose = host.AutoStateOnClose = false;
        form.ResumeAnswer = () => false;
        // the user's library firmware (File > Library) must not change what the passes run on, and the selftest's library scans
        // must not replace the user's list of it
        NesCore.Firmware.FirmwareIndex.Current = new NesCore.Firmware.FirmwareIndex();
        LibraryForm.FirmwareFileOverride = Path.Combine(Path.GetFullPath(outDir), "firmware.json");
        form.Show();
        Console.WriteLine($"selftest: UI font {Theme.UiFont.Name} {Theme.UiFont.SizeInPoints} pt (bundled fonts: {Theme.BundledFontsLoaded})");
        host.SpeedPercent = 0;
        Pump(100);
        try { host.LoadRom(rom); }
        catch (Exception ex) { Console.Error.WriteLine("selftest: load failed: " + ex.Message); return 1; }

        if (lua != null) host.RunLuaScript(lua);
        { long f0 = Interlocked.Read(ref host.FramesRun); var t0 = System.Diagnostics.Stopwatch.StartNew(); while (Interlocked.Read(ref host.FramesRun) < f0 + 30 && t0.Elapsed.TotalSeconds < 10) Pump(20); }
        if (!_uiOnly && GpuShots(form, outDir) is int gpuFail and > 0) return gpuFail;
        if (hdPack != null && HdPackSelfTest(form, host, hdPack, outDir) is int hdFail and > 0) return hdFail;
        form.ShowMemory(); form.ShowPatterns(); form.ShowNametables(); form.ShowStatus(); form.ShowAudio(); form.ShowDebugger(); form.ShowCdl(); var ramForm = form.ShowRamSearch();
        lock (host.EmuLock) host.Nes.Debugger!.StartCdl();
        ramForm.DemoFirst();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Interlocked.Read(ref host.FramesRun) < 120 && sw.Elapsed.TotalSeconds < 30) Pump(20);
        if (Interlocked.Read(ref host.FramesRun) < 120) { Console.Error.WriteLine("selftest: emulation too slow / stalled"); return 2; }
        // cost of one refresh per viewer while the game runs (each viewer is refreshed once per presented frame)
        foreach (var v in form.OpenViewers)
        {
            var t = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 30; i++) { v.SafeRefresh(); v.Update(); }
            Console.WriteLine($"selftest: refresh {v.GetType().Name,-22} {t.Elapsed.TotalMilliseconds / 30,6:0.00} ms (incl. paint)");
        }
        { long f0 = Interlocked.Read(ref host.FramesRun); var t = System.Diagnostics.Stopwatch.StartNew(); Pump(2000);
          Console.WriteLine($"selftest: with all viewers open: {(Interlocked.Read(ref host.FramesRun) - f0) / t.Elapsed.TotalSeconds:0.0} emulated fps"); }
        ramForm.DemoNext();
        {
            var d = host.Nes.Debugger!;
            d.RequestBreak();
            for (int i = 0; i < 100 && !d.Broken; i++) Pump(20);
            if (!d.Broken) { Console.Error.WriteLine("selftest: debugger break failed"); return 4; }
            lock (host.EmuLock)
            {
                var pc0 = host.Nes.Cpu.PC;
                d.Symbols.Add(pc0, "selftest_pc", "a user label");
                var bp0 = d.AddBreakpoint(pc0); d.SetCondition(bp0, "A == $10 && X > 3 || scanline == 100");
                var bp1 = d.AddBreakpoint((ushort)(pc0 + 1)); d.SetLogMessage(bp1, "log A={A:X2} X={X:X2}");
                d.AddWatchpoint(0x0000, 0x00FF, false, true).BreakAfter = 5;
                d.StepInto();
            }
            for (int i = 0; i < 100 && !d.Broken; i++) Pump(20);
            if (!d.Broken) { Console.Error.WriteLine("selftest: debugger step failed"); return 5; }
            Console.WriteLine("selftest: debugger stopped: " + d.ReasonText);
        }
        host.Paused = true;
        Pump(150);

        foreach (var v in form.OpenViewers) v.SafeRefresh();
        Pump(100);


        void Shot(Form f, string name)
        {
            using var bmp = new Bitmap(f.Width, f.Height, PixelFormat.Format32bppArgb);
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
            AuditShot(f, name, bmp);
        }
        Shot(form, "main");
        // a drop-down menu as drawn by the theme's renderer (opened, captured, closed again)
        foreach (var (index, name) in new[] { (1, "menu-emulation"), (2, "menu-view") })
        {
            var dd = form.OpenMenuForShot(index);
            Pump(150);
            using (var bmp = new Bitmap(dd.Width, dd.Height, PixelFormat.Format32bppArgb))
            {
                dd.DrawToBitmap(bmp, new Rectangle(0, 0, dd.Width, dd.Height));
                bmp.Save(Path.Combine(outDir, name + ".png"), ImageFormat.Png);
            }
            dd.Close();
            Pump(50);
        }
        foreach (var v in form.OpenViewers)
            Shot(v, v.GetType().Name.Replace("ViewerForm", "").Replace("Form", "").ToLowerInvariant());
        foreach (var v in form.OpenViewers.ToList()) v.Close();
        // dialogs (layout at the current DPI); shown modeless, nothing applied
        CheatDbForm cheatDb;
        using (var cf = new CheatsForm(host)) cheatDb = cf.CreateDatabaseForm();
        Console.WriteLine("selftest: cheat database match: " + cheatDb.MatchSummary);
        foreach (var (dlg, name) in new (Form, string)[] { (new CheatsForm(host), "cheats"), (cheatDb, "cheat-database") })
        {
            dlg.StartPosition = FormStartPosition.Manual;
            dlg.Show(form);
            Pump(150);
            Shot(dlg, name);
            dlg.Close(); dlg.Dispose();
        }
        int idFail = 0;
        InputDisplayShots(form, host, outDir, "nes", (ok, what) => { if (!ok) { idFail++; Console.Error.WriteLine("selftest: input display: FAIL " + what); } }); // Program.InputDisplay.cs
        if (idFail > 0) return 50;
        if (TasShots(form, host, Shot) is int tasFail and > 0) return tasFail;
        if (LibraryShots(form, host, rom, Shot) is int libFail and > 0) return libFail;
        if (LibraryFilterSelfTest(form, host, rom, outDir) is int filterFail and > 0) return filterFail; // Program.LibraryFilter.cs
        if (LibraryGroupsSelfTest(form, host, rom, outDir, Shot) is int groupFail and > 0) return groupFail; // Program.LibraryGroups.cs
        if (ThemeRowSelfTest() is int rowFail and > 0) return rowFail; // Program.LibraryFilter.cs
        if (PatchedGameTest(form, host, rom, Shot) is int patchFail and > 0) return patchFail;
        if (ControllersTest(form, host, Shot) is int ctlFail and > 0) return ctlFail;
        if (HelpSelfTest(form, Shot) is int helpFail and > 0) return helpFail; // Program.Help.cs
        if (SettingsSelfTest(form, host, rom, outDir, Shot) is int settingsFail and > 0) return settingsFail; // Program.Settings.cs
        if (_uiOnly)
        {
            // --ui-only: the windows and dialogs, shot and audited, without the cores' passes
            if (NsfPlayerTest(form, host, rom, outDir, Shot) is int nsfUiFail and > 0) return nsfUiFail;
            if (LuaEditorTest(form, host, outDir) is int luaUiFail and > 0) return luaUiFail;
            if (ThemeListTest(outDir) is int themeUiFail and > 0) return themeUiFail;
            if (AchievementsWindowTest(outDir) is int raUiFail and > 0) return raUiFail;
            if (UiScreensSelfTest(form, host, Shot) is int uiOnlyFail and > 0) return uiOnlyFail;
            if (_auditFails > 0) { Console.Error.WriteLine($"selftest: theme audit: {_auditFails} problem(s) in the windows shot (see above)"); return 60; }
            Console.WriteLine($"selftest ok (windows only): out={outDir}");
            form.Close();
            return 0;
        }
        if (FamilyBasicSelfTest(form, host, rom, outDir) is int fbFail and > 0) return fbFail; // Program.FamilyBasic.cs
        if (CommodoreSelfTest(form, host, outDir) is int cbmFail and > 0) return cbmFail; // Program.Commodore.cs
        if (NsfPlayerTest(form, host, rom, outDir, Shot) is int nsfFail and > 0) return nsfFail;
        if (MusicPlayerTest(form, host, rom, outDir, Shot) is int musicFail and > 0) return musicFail; // Program.Music.cs
        if (LuaEditorTest(form, host, outDir) is int luaFail and > 0) return luaFail;
        if (ThemeListTest(outDir) is int themeFail and > 0) return themeFail; // Program.Theme.cs
        if (AchievementsWindowTest(outDir) is int raFail and > 0) return raFail; // Program.Achievements.cs
        if (ToastTest() is int toastFail and > 0) return toastFail;
        if (VideoSelfTest(form, host, outDir) is int videoFail and > 0) return videoFail; // Program.Video.cs
        if (LabelFitSelfTest() is int labelFail and > 0) return labelFail; // Program.Labels.cs
        if (LayersSelfTest(form, host, rom) is int layersFail and > 0) return layersFail; // Program.Layers.cs
        if (HardcoreMenusSelfTest(form, host, rom, gbRom) is int hcMenuFail and > 0) return hcMenuFail; // Program.HardcoreMenus.cs
        if (MenusSelfTest(form, host, rom) is int menusFail and > 0) return menusFail; // Program.Menus.cs: lists that stay open, names, volume
        if (GameBoySelfTest(form, host, outDir, gbRom, Shot) is int gbFail and > 0) return gbFail; // Program.GameBoy.cs
        if (ViewersSelfTest(form, host, rom, gbRom, Shot) is int viewersFail and > 0) return viewersFail; // Program.Viewers.cs
        if (ChipStudioSelfTest(form, host, rom, gbRom, Shot) is int chipFail and > 0) return chipFail; // Program.ChipStudio.cs
        if (SuperNesSelfTest(form, host, outDir, Shot) is int snesFail and > 0) return snesFail; // Program.Consoles.cs
        if (GbaSelfTest(form, host, outDir, Shot) is int gbaFail and > 0) return gbaFail;
        if (SegaSelfTest(form, host, outDir, Shot) is int segaFail and > 0) return segaFail; // Program.Sega.cs
        if (VirtualBoySelfTest(form, host, outDir, Shot) is int vbFail and > 0) return vbFail; // Program.VirtualBoy.cs
        if (PokemonMiniSelfTest(form, host, outDir, Shot) is int pmFail and > 0) return pmFail; // Program.PokemonMini.cs
        if (GameAndWatchSelfTest(form, host, outDir, Shot) is int gwFail and > 0) return gwFail; // Program.GameAndWatch.cs
        if (MegaDriveSelfTest(form, host, outDir, Shot) is int mdFail and > 0) return mdFail; // Program.MegaDrive.cs
        if (MarsSelfTest(form, host, outDir, Shot) is int marsFail and > 0) return marsFail; // Program.Mars.cs
        if (SegaCdSelfTest(form, host, outDir, Shot) is int cdFail and > 0) return cdFail; // Program.SegaCd.cs
        if (PcEngineSelfTest(form, host, outDir, Shot) is int pceFail and > 0) return pceFail; // Program.PcEngine.cs
        if (PluginSelfTest(form, host, outDir, Shot) is int pluginFail and > 0) return pluginFail; // Program.Plugins.cs
        if (AtariSelfTest(form, host, outDir, Shot) is int atariFail and > 0) return atariFail; // Program.Atari.cs
        if (MsxSelfTest(form, host, outDir, Shot) is int msxFail and > 0) return msxFail; // Program.Msx.cs
        if (FmTownsSelfTest(form, host, outDir, Shot) is int townsFail and > 0) return townsFail; // Program.FmTowns.cs
        if (Nintendo64SelfTest(form, host, outDir, Shot) is int n64Fail and > 0) return n64Fail; // Program.Nintendo64.cs
        if (SaturnSelfTest(form, host, outDir, Shot) is int saturnFail and > 0) return saturnFail; // Program.Saturn.cs
        if (SensorSelfTest(form, host, outDir) is int sensorFail and > 0) return sensorFail; // Program.GameBoySensors.cs
        if (CloseGameSelfTest(form, host, rom, outDir, Shot) is int closeFail and > 0) return closeFail; // Program.CloseGame.cs
        if (UiScreensSelfTest(form, host, Shot) is int uiFail and > 0) return uiFail; // Program.Theme.cs
        if (_auditFails > 0) { Console.Error.WriteLine($"selftest: theme audit: {_auditFails} problem(s) in the windows shot (see above)"); return 60; }
        Console.WriteLine($"selftest ok: frames={host.FramesRun} out={outDir}");
        form.Close();
        return 0;
    }
}
