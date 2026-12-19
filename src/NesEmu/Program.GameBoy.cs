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
        Check(form.NesOnlyItemsAvailable == 0, $"NES-only menus hidden ({form.NesOnlyItemsAvailable} still shown)");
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
            tvo = tvo.ForSource(160, 144);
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
        }
        Pump(100);
        shot(form, "gb-main");
        Console.WriteLine($"selftest: Game Boy pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 21;
    }

    /// <summary>A file by its path relative to the working folder or one of its parents, or null.</summary>
    static string? FindUp(string relative)
    {
        for (var d = new DirectoryInfo(Environment.CurrentDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, relative);
            if (File.Exists(p)) return p;
        }
        return null;
    }
}
