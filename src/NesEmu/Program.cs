using System.Drawing.Imaging;

namespace NesEmu;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        Application.ThreadException += (_, e) => ShowFatal(e.Exception);

        string? selfTest = null, outDir = null, rom = null, display = null;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--selftest" && i + 1 < args.Length) selfTest = args[++i];
            else if (args[i] == "--display" && i + 1 < args.Length) display = args[++i];
            else if (args[i] == "--out" && i + 1 < args.Length) outDir = args[++i];
            else if (!args[i].StartsWith("--")) rom ??= args[i];
        }

        var settings = selfTest != null ? new Settings() : Settings.Load();
        EmulatorHost.InitFds();
        using var host = new EmulatorHost();
        var form = new MainForm(host, settings);
        if (display != null) form.SetDisplayFromString(display);
        host.Start();

        if (selfTest != null) return SelfTest(form, host, selfTest, outDir ?? ".");

        if (rom != null) form.Shown += (_, _) => form.BeginInvoke(() => form.OpenRom(rom));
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

    static int SelfTest(MainForm form, EmulatorHost host, string rom, string outDir)
    {
        Directory.CreateDirectory(outDir);
        new Thread(() => { Thread.Sleep(90000); Console.Error.WriteLine("selftest: hard timeout"); Environment.Exit(3); }) { IsBackground = true }.Start();
        form.Show();
        host.SpeedPercent = 0;
        Pump(100);
        try { host.LoadRom(rom); }
        catch (Exception ex) { Console.Error.WriteLine("selftest: load failed: " + ex.Message); return 1; }

        form.ShowMemory(); form.ShowPatterns(); form.ShowNametables(); form.ShowStatus(); form.ShowAudio(); form.ShowDebugger(); form.ShowCdl();
        lock (host.EmuLock) host.Nes.Debugger!.StartCdl();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Interlocked.Read(ref host.FramesRun) < 120 && sw.Elapsed.TotalSeconds < 30) Pump(20);
        if (Interlocked.Read(ref host.FramesRun) < 120) { Console.Error.WriteLine("selftest: emulation too slow / stalled"); return 2; }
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
