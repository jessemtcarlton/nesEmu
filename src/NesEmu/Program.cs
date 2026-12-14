using System.Drawing.Imaging;

namespace NesEmu;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => ShowFatal(e.Exception);

        string? selfTest = null, outDir = null, rom = null, display = null, npHost = null, npJoin = null, lua = null;
        int npFrames = 600;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--selftest" && i + 1 < args.Length) selfTest = args[++i];
            else if (args[i] == "--display" && i + 1 < args.Length) display = args[++i];
            else if (args[i] == "--lua" && i + 1 < args.Length) lua = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
            else if (args[i] == "--netplay-host" && i + 1 < args.Length) npHost = args[++i];
            else if (args[i] == "--netplay-join" && i + 1 < args.Length) npJoin = args[++i];
            else if (args[i] == "--np-frames" && i + 1 < args.Length) npFrames = int.Parse(args[++i]);
            else if (!args[i].StartsWith("--")) rom ??= args[i];
        }

        var settings = selfTest != null ? new Settings() : Settings.Load();
        EmulatorHost.InitFds();
        using var host = new EmulatorHost();
        var form = new MainForm(host, settings);
        if (display != null) form.SetDisplayFromString(display);
        host.Start();

        if ((npHost != null || npJoin != null) && rom != null) return NetplaySmoke(form, host, rom, npHost, npJoin, npFrames, outDir ?? ".");
        if (selfTest != null) return SelfTest(form, host, selfTest, outDir ?? ".", lua);

        if (rom != null) form.Shown += (_, _) => form.BeginInvoke(() => { form.OpenRom(rom); if (lua != null) host.RunLuaScript(lua); });
        if (Environment.GetEnvironmentVariable("NES_OPEN_VIEWERS") is "1" or "2") form.Shown += (_, _) => { form.ShowMemory(); form.ShowPatterns(); if (Environment.GetEnvironmentVariable("NES_OPEN_VIEWERS") == "2") return; form.ShowNametables(); form.ShowStatus(); form.ShowAudio(); form.ShowDebugger(); form.ShowCdl(); form.ShowRamSearch(); };
        Application.Run(form);
        return 0;
    }

    static void ShowFatal(Exception ex) =>
        MessageBox.Show("Unexpected error:\n\n" + ex.Message, "NesEmu", MessageBoxButtons.OK, MessageBoxIcon.Error);

    static void Pump(int ms)
    {
        var end = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < end) { Application.DoEvents(); Thread.Sleep(5); }
    }

    // Hidden smoke test: NesEmu.exe <rom> --netplay-host <port> | --netplay-join <host:port> [--np-frames N] [--out dir]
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

    static int SelfTest(MainForm form, EmulatorHost host, string rom, string outDir, string? lua = null)
    {
        Directory.CreateDirectory(outDir);
        new Thread(() => { Thread.Sleep(90000); Console.Error.WriteLine("selftest: hard timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        form.Show();
        host.SpeedPercent = 0;
        Pump(100);
        try { host.LoadRom(rom); }
        catch (Exception ex) { Console.Error.WriteLine("selftest: load failed: " + ex.Message); return 1; }

        if (lua != null) host.RunLuaScript(lua);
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
        }
        Shot(form, "main");
        foreach (var v in form.OpenViewers)
            Shot(v, v.GetType().Name.Replace("ViewerForm", "").Replace("Form", "").ToLowerInvariant());
        Console.WriteLine($"selftest ok: frames={host.FramesRun} out={outDir}");
        foreach (var v in form.OpenViewers.ToList()) v.Close();
        form.Close();
        return 0;
    }
}
