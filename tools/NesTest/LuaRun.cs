using NesCore;
using NesCore.Scripting;
using NesCore.Systems;

/// <summary>
/// `luarun &lt;rom&gt; &lt;script.lua&gt;... [--frames N] [--out DIR] [--scale K] [--state FILE] [--view WxH] [--superfx-timing emulators|documentation]`: runs Lua scripts against any core
/// headless, like a front end does (BeforeFrame, the frame, AfterFrame for each script in turn), so a driver script can play
/// the game (joypad.set) while another one draws over it. A script prints commands for the harness:
/// "@png NAME" saves the picture with every script's overlay (DIR/NAME.png, scaled K times, and DIR/NAME-1x.png),
/// "@save FILE" / "@load FILE" write / read a save state (the file under DIR), "@quit" ends the run.
/// savestate.saveslot / loadslot use DIR/slotN.state. Prints every console line with the frame number. With --view the
/// pictures are a W x H window: the picture fitted in it as the apps fit it (gui.reserve included), the bars beside it black,
/// and what scripts draw in the bars (gui.margin) saved too; the view is reported to scripts every frame like a front end does.
/// Scripts may open files (io.open). Without --frames the run is 600 frames, or, when every script's main body has ended and
/// they run on callbacks (Mesen scripts, which end with emu.stop), up to 216000 frames (an hour of play) until they stop.
/// </summary>
static class LuaRun
{
    sealed class Env(IConsoleCore core, string dir) : LuaEnvironment
    {
        public override IConsoleCore? Core => core;
        public bool PausedFlag;
        public override bool Paused { get => PausedFlag; set => PausedFlag = value; }
        public override string RomName => "game";
        public override string? SaveSlot(int slot) { File.WriteAllBytes(Path.Combine(dir, $"slot{slot}.state"), core.SaveState()); return null; }
        public override string? LoadSlot(int slot)
        {
            string p = Path.Combine(dir, $"slot{slot}.state");
            if (!File.Exists(p)) return "slot " + slot + " is empty";
            core.LoadState(File.ReadAllBytes(p));
            return null;
        }
        public string? ScriptDir;
        public override bool AllowFileAccess => true;
        public override string? ReadModule(string name) => ReadModuleFrom(ScriptDir, name);
    }

    public static int Run(string[] a)
    {
        if (a.Length < 3) { Console.WriteLine("usage: luarun <rom> <script.lua>... [--frames N] [--out DIR] [--scale K] [--state FILE] [--view WxH]"); return 2; }
        int frames = 600, scale = 2, viewW = 0, viewH = 0;
        bool framesGiven = false;
        string outDir = Path.Combine(Path.GetTempPath(), "luarun");
        string? state = null;
        var scripts = new List<string>();
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--frames") { frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); framesGiven = true; }
            else if (a[i] == "--out") outDir = a[++i];
            else if (a[i] == "--superfx-timing") SnesCore.SnesSuperFx.DefaultTiming = SuperFxTimingArg(a[++i]);
            else if (a[i] == "--scale") scale = Math.Clamp(int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture), 1, 8);
            else if (a[i] == "--state") state = a[++i];
            else if (a[i] == "--view")
            {
                var wh = a[++i].Split('x', 'X');
                viewW = Math.Clamp(int.Parse(wh[0], System.Globalization.CultureInfo.InvariantCulture), 64, 4096);
                viewH = Math.Clamp(int.Parse(wh[1], System.Globalization.CultureInfo.InvariantCulture), 64, 4096);
            }
            else scripts.Add(a[i]);
        }
        Directory.CreateDirectory(outDir);
        var core = EnhanceTest.Open(a[1], out string why);
        if (core == null) { Console.WriteLine("not loaded: " + why); return 1; }
        if (state != null) core.LoadState(File.ReadAllBytes(Path.IsPathRooted(state) ? state : Path.Combine(outDir, state)));
        Console.WriteLine($"{core.SystemName()}: {scripts.Count} script(s), {frames} frames");

        var dummy = new Nes();
        var hosts = new List<LuaHost>();
        int frame = 0;
        bool quit = false;
        var pngs = new List<string>();
        var drain = new float[65536];
        foreach (var path in scripts)
        {
            var env = new Env(core, outDir) { ScriptDir = Path.GetDirectoryName(Path.GetFullPath(path)) };
            var host = new LuaHost(dummy, env);
            string name = Path.GetFileName(path);
            host.ConsoleLine += line =>
            {
                if (line.StartsWith("@png ", StringComparison.Ordinal)) pngs.Add(Path.Combine(outDir, line[5..].Trim())); // after every script drew this frame
                else if (line.StartsWith("@save ", StringComparison.Ordinal)) File.WriteAllBytes(Path.Combine(outDir, line[6..].Trim()), core.SaveState());
                else if (line.StartsWith("@load ", StringComparison.Ordinal)) core.LoadState(File.ReadAllBytes(Path.Combine(outDir, line[6..].Trim())));
                else if (line.Trim() == "@quit") quit = true;
                else Console.WriteLine($"[{frame,6}] {name}: {line}");
            };
            hosts.Add(host);
            if (!host.Start(File.ReadAllText(path), name)) { Console.WriteLine("script failed to start: " + name); return 1; }
        }
        ScriptMargins.ResetView();
        if (!framesGiven && hosts.All(h => h.MainFinished))
        {
            frames = 216000; // Mesen scripts run on callbacks until emu.stop
            Console.WriteLine($"the scripts run on callbacks: up to {frames} frames, until they stop");
        }
        for (; frame < frames && !quit; frame++)
        {
            if (viewW > 0) ScriptMargins.Report(OverlayView.From(Options(core), viewW, viewH)); // as a front end does when it draws
            var input = default(PortInput);
            foreach (var h in hosts) input = h.BeforeFrame(input);
            core.ApplyInput(input.ToFrame());
            core.RunFrame();
            while (core.ReadSamples(drain) > 0) { }
            foreach (var h in hosts) h.AfterFrame();
            foreach (var p in pngs) { if (viewW > 0) SaveView(core, hosts, p, viewW, viewH); else SavePng(core, hosts, p, scale); }
            pngs.Clear();
            if (hosts.All(h => !h.Running)) break;
        }
        foreach (var h in hosts) { if (h.Failed) Console.WriteLine("error: " + h.LastError); h.Stop(); }
        ScriptMargins.ResetView();
        Console.WriteLine($"ran {frame} frames");
        return hosts.Any(h => h.Failed) ? 1 : 0;
    }

    /// <summary>Display options for the core's picture as the host's front buffer holds it (256 across for a Super NES or wide
    /// picture, half height when interlaced): default settings, square pixels.</summary>
    static NesCore.Display.DisplayOptions Options(IConsoleCore core)
    {
        var (fw, fh) = FrontSize(core);
        return new NesCore.Display.DisplayOptions().ForSource(fw, fh, core.System);
    }

    static (int W, int H) FrontSize(IConsoleCore core)
    {
        int w = core.FrameWidth, h = core.FrameHeight;
        if (core.System == ConsoleSystem.SuperNes || RomFiles.HasWidePicture(core.System)) return (Math.Min(w, Ppu.Width), h > Ppu.Height ? h / 2 : h);
        return (Math.Min(w, Ppu.Width), Math.Min(h, Ppu.Height));
    }

    /// <summary>A W x H window: the core's picture fitted as the apps fit it, black bars, every script's overlay and margins.</summary>
    static void SaveView(IConsoleCore core, List<LuaHost> hosts, string path, int vw, int vh)
    {
        var o = Options(core);
        var view = OverlayView.From(o, vw, vh);
        int w = core.FrameWidth, h = core.FrameHeight;
        var src = core.FrameBuffer;
        var px = new uint[vw * vh];
        Array.Fill(px, 0xFF000000);
        for (int y = 0; y < view.DestH; y++)
            for (int x = 0; x < view.DestW; x++)
            {
                int sx = x * w / Math.Max(1, view.DestW), sy = y * h / Math.Max(1, view.DestH);
                int dx = view.DestX + x, dy = view.DestY + y;
                if ((uint)dx < (uint)vw && (uint)dy < (uint)vh) px[dy * vw + dx] = 0xFF000000 | src[sy * w + sx];
            }
        var ov = new uint[vw * vh];
        foreach (var host in hosts) OverlayRenderer.RenderOnto(host.Overlay, view, ov);
        OverlayRenderer.CompositeOnto(px, ov, px.Length);
        CompatTest.Png.Save(px, path + ".png", vw, vh);
    }

    /// <summary>The core's picture (as the host's front buffer holds it: SNES 256 wide) with every script's overlay.</summary>
    static void SavePng(IConsoleCore core, List<LuaHost> hosts, string path, int k)
    {
        int w = core.FrameWidth, h = core.FrameHeight;
        var src = core.FrameBuffer;
        foreach (int s in new[] { k, 1 })
        {
            int vw = w * s, vh = h * s;
            var px = new uint[vw * vh];
            for (int y = 0; y < vh; y++)
                for (int x = 0; x < vw; x++) px[y * vw + x] = 0xFF000000 | src[(y / s) * w + x / s];
            var ov = new uint[vw * vh];
            var view = new OverlayView(vw, vh, 0, 0, vw, vh, 0, 0, w, h);
            foreach (var host in hosts) OverlayRenderer.RenderOnto(host.Overlay, view, ov);
            OverlayRenderer.CompositeOnto(px, ov, px.Length);
            CompatTest.Png.Save(px, path + (s == 1 && k != 1 ? "-1x" : "") + ".png", vw, vh);
        }
    }

    /// <summary>The Super FX timing named on the command line (Emulation &gt; Super NES &gt; Super FX timing).</summary>
    internal static SnesCore.SuperFxTiming SuperFxTimingArg(string name) => name switch
    {
        "emulators" => SnesCore.SuperFxTiming.Emulators,
        "documentation" => SnesCore.SuperFxTiming.Documentation,
        _ => throw new ArgumentException("--superfx-timing takes emulators or documentation"),
    };
}
