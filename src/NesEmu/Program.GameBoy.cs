using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Game Boy pass (after the NES one): opens dmg-acid2 (--gbrom, or testroms/gb/acid2/dmg-acid2.gb found from the
    /// working folder) through the main window, checks that the NES-only menus are hidden, that the picture is exactly the test's
    /// reference image, that every GPU filter and a TV frame draw it, and saves screenshots. Skipped when the ROM is not there.
    /// </summary>
    static int GameBoySelfTest(MainForm form, EmulatorHost host, string outDir, string? gbRom, Action<Form, string> shot)
    {
        gbRom ??= FindUp(Path.Combine("testroms", "gb", "acid2", "dmg-acid2.gb"));
        if (gbRom == null || !File.Exists(gbRom)) { Console.WriteLine("selftest: Game Boy pass skipped (dmg-acid2.gb not found; --gbrom <file>)"); return 0; }
        string reference = Path.Combine(Path.GetDirectoryName(gbRom)!, "dmg-acid2-reference-dmg.png");
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Game Boy: FAIL " + what); } }

        host.Paused = false;
        host.SpeedPercent = 0;
        if (!form.OpenRom(gbRom)) { Console.Error.WriteLine("selftest: Game Boy: could not open " + gbRom); return 20; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Interlocked.Read(ref host.FramesRun) < 130 && sw.Elapsed.TotalSeconds < 20) Pump(20);
        Check(Interlocked.Read(ref host.FramesRun) >= 130, "emulation too slow / stalled");
        host.Paused = true;
        Pump(150);
        Check(host.GbActive && host.RunningSystem == ConsoleSystem.GameBoy, "the game runs on the Game Boy (" + host.RunningSystem + ")");
        Check(!host.Nes.IsLoaded, "the NES was left empty");
        Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
        Check(!form.OpenViewers.Any(v => v is not Viewers.RamSearchForm), "NES viewers closed");

        var px = form.GameView.CaptureRaw(out int w, out int h);
        PngWriter.Save(Path.Combine(outDir, "gb-raw.png"), px, w, h);
        Check(w == 160 && h == 144, $"picture is 160x144 ({w}x{h})");
        if (File.Exists(reference) && w == 160 && h == 144)
        {
            var want = PngReader.Decode(File.ReadAllBytes(reference), out int rw, out int rh);
            int diff = 0;
            for (int i = 0; i < Math.Min(want.Length, px.Length); i++) if ((want[i] | 0xFF000000u) != (px[i] | 0xFF000000u)) diff++;
            Console.WriteLine($"selftest: Game Boy dmg-acid2 vs reference: {diff} pixels differ");
            Check(rw == 160 && rh == 144 && diff == 0, "dmg-acid2 matches its reference picture");
        }

        var view = form.GameView;
        var filtered = view.CaptureFiltered(out int fw, out int fh);
        Check(fw > 0 && fh > 0 && filtered.Any(c => (c & 0xFFFFFF) != 0), "filtered capture shows the picture");
        if (view.GpuActive)
        {
            var keep = view.Options;
            foreach (var f in new[] { FilterMode.Nearest, FilterMode.SharpBilinear, FilterMode.Smooth, FilterMode.Scanlines, FilterMode.Crt })
            {
                var o = keep.Clone(); o.Filter = f; o.Aspect = AspectMode.Ntsc87; o.CropTop = o.CropBottom = 8; // NES-only parts are ignored for the Game Boy
                var g = view.CaptureGpu(o.ForSource(160, 144), true, out int gw, out int gh, 576);
                if (g == null) { Check(false, "GPU capture " + f); continue; }
                PngWriter.Save(Path.Combine(outDir, "gb-gpu-" + f.ToString().ToLowerInvariant() + ".png"), g, gw, gh);
                long sum = 0; foreach (var c in g) sum += (c & 0xFF) + ((c >> 8) & 0xFF) + ((c >> 16) & 0xFF);
                Check(sum > 0, "GPU filter " + f + " draws the picture");
                Check(gh == 576 && Math.Abs(gw - 640) <= 1, $"GPU {f}: square pixels at 10:9 ({gw}x{gh})");
            }
            var tvo = keep.Clone(); tvo.Filter = FilterMode.Crt; tvo.TvFrame = TvFrameStyle.BlackTv; tvo.IntegerScaling = false;
            tvo.HandheldFrame = HandheldFrameChoice.SameAsTv; // a TV around a Game Boy game, as asked
            tvo = tvo.ForSource(160, 144, ConsoleSystem.GameBoy);
            var tv = view.CaptureGpuView(tvo, 1280, 720);
            if (tv == null) Check(false, "GPU TV frame capture");
            else
            {
                PngWriter.Save(Path.Combine(outDir, "gb-gpu-tvframe.png"), tv, 1280, 720);
                var cpuTv = new TvFrameCache();
                cpuTv.Update(tvo, 1280, 720);
                var pic = cpuTv.Layout.Picture;
                int lit = 0, all = 0; // dmg-acid2 is mostly light grey: most of the glass must show it
                for (int y = pic.Y + pic.H / 8; y < pic.Y + pic.H * 7 / 8; y += 4)
                    for (int x = pic.X + pic.W / 8; x < pic.X + pic.W * 7 / 8; x += 4, all++)
                        if ((tv[y * 1280 + x] & 0xFF) > 0x40) lit++;
                Console.WriteLine($"selftest: Game Boy TV frame: {lit}/{all} picture samples lit");
                Check(all > 0 && lit > all / 2, "the picture shows inside the TV frame");
            }
            fail += HandheldFrameShots(view, host, keep, outDir);
        }
        Pump(100);
        shot(form, "gb-main");
        InputDisplayShots(form, host, outDir, "gb", Check); // Program.InputDisplay.cs
        Console.WriteLine($"selftest: Game Boy pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 21;
    }

    /// <summary>
    /// The handheld frames on the GPU (the default for handheld systems): the brick around the Game Boy picture (with the
    /// window's settings, Auto), the pocket handheld as for a Color game, both at a desktop and a portrait size, and the wide
    /// handheld around a synthetic 240x160 picture put in the front buffer (the Advance is not in the app yet). Where the CPU
    /// frame image is opaque the GPU must show exactly it; the picture must show through the LCD.
    /// </summary>
    static int HandheldFrameShots(Controls.DisplayControl view, EmulatorHost host, DisplayOptions keep, string outDir)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: handheld frame: FAIL " + what); } }
        var baseOpt = keep.Clone(); baseOpt.HandheldFrame = HandheldFrameChoice.Auto; baseOpt.Filter = FilterMode.Crt; baseOpt.IntegerScaling = true; baseOpt.TvGlass = true;
        void Shot(string name, DisplayOptions o, int w, int h, TvFrameStyle want)
        {
            Check(o.ActiveTvFrame == want && o.Filter == FilterMode.Nearest, $"{name}: {want} with the LCD instead of the CRT filter ({o.ActiveTvFrame}, {o.Filter})");
            var px = view.CaptureGpuView(o, w, h);
            if (px == null) { Check(false, name + ": GPU capture"); return; }
            PngWriter.Save(Path.Combine(outDir, name + ".png"), px, w, h);
            var cpu = new TvFrameCache();
            cpu.Update(o, w, h);
            int same = 0, opaque = 0;
            for (int i = 0; i < px.Length; i += 7)
                if (cpu.Pixels[i] >> 24 == 255) { opaque++; if ((cpu.Pixels[i] & 0xFFFFFFu) == (px[i] & 0xFFFFFFu)) same++; }
            var pic = cpu.Layout.Picture;
            long sum = 0, n = 0;
            for (int y = pic.Y + pic.H / 8; y < pic.Bottom - pic.H / 8; y += 3)
                for (int x = pic.X + pic.W / 8; x < pic.Right - pic.W / 8; x += 3, n++) sum += (px[y * w + x] & 0xFF) + ((px[y * w + x] >> 8) & 0xFF) + ((px[y * w + x] >> 16) & 0xFF);
            Console.WriteLine($"selftest: {name} {w}x{h}: frame px matching the CPU image {same}/{opaque}, picture {pic.W}x{pic.H}{(cpu.Layout.CloseUp ? " (close-up)" : "")}, mean {sum / (3.0 * Math.Max(1, n)):0}");
            Check(opaque > 0 && same >= opaque * 99 / 100, name + ": the GPU frame matches the CPU image");
            Check(n > 0 && sum > 0, name + ": the picture shows through the LCD");
        }
        Shot("gb-gpu-handheld-brick", baseOpt.ForSource(160, 144, ConsoleSystem.GameBoy), 1280, 720, TvFrameStyle.HandheldBrick);
        Shot("gb-gpu-handheld-brick-portrait", baseOpt.ForSource(160, 144, ConsoleSystem.GameBoy), 720, 1280, TvFrameStyle.HandheldBrick);
        var pocket = baseOpt.Clone(); pocket.HandheldShell = HandheldShell.ClearPurple;
        Shot("gbc-gpu-handheld-pocket", pocket.ForSource(160, 144, ConsoleSystem.GameBoyColor), 1280, 720, TvFrameStyle.HandheldPocket);
        Shot("gbc-gpu-handheld-pocket-portrait", baseOpt.ForSource(160, 144, ConsoleSystem.GameBoyColor), 720, 1280, TvFrameStyle.HandheldPocket);
        // a synthetic Advance picture (colour bars and a checkerboard) in the front buffer, the emulation paused meanwhile
        var saved = new int[host.Front.Length];
        lock (host.FrontLock)
        {
            Array.Copy(host.Front, saved, saved.Length);
            for (int y = 0; y < 160; y++)
                for (int x = 0; x < 240; x++)
                {
                    int bar = x / 30, chk = ((x / 8) + (y / 8)) & 1;
                    int r = (bar & 1) != 0 ? 230 : 40, g = (bar & 2) != 0 ? 220 : 50, b = (bar & 4) != 0 ? 210 : 60;
                    if (y >= 120) r = g = b = chk != 0 ? 200 : 30;
                    host.Front[y * NesCore.Ppu.Width + x] = r << 16 | g << 8 | b;
                }
        }
        try
        {
            Shot("gba-gpu-handheld-wide", baseOpt.ForSource(240, 160, ConsoleSystem.GameBoyAdvance), 1280, 720, TvFrameStyle.HandheldWide);
            var lit = baseOpt.Clone(); lit.HandheldBacklight = true; lit.HandheldShell = HandheldShell.SeaBlue;
            Shot("gba-gpu-handheld-wide-backlit-portrait", lit.ForSource(240, 160, ConsoleSystem.GameBoyAdvance), 720, 1280, TvFrameStyle.HandheldWide);
        }
        finally { lock (host.FrontLock) Array.Copy(saved, host.Front, saved.Length); }
        return fail;
    }

    /// <summary>A file by its path relative to the working folder or one of its parents (or the program's folder or one of its parents), or null.</summary>
    static string? FindUp(string relative)
    {
        // from the working folder, then from the program's own folder (a build in a worktree finds the worktree's fixtures)
        foreach (string start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            {
                var p = Path.Combine(d.FullName, relative);
                if (File.Exists(p)) return p;
            }
        return null;
    }
}
