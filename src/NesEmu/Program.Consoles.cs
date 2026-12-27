using System.IO.Compression;
using NesCore.Display;
using NesCore.Systems;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Super NES pass: public test ROMs from testroms/snes (found from the working folder; skipped when missing)
    /// opened through the main window. A low-resolution picture (a photo drawn with HDMA colour changes), the NES-only menus hidden,
    /// GPU filters, a save state and frame rewind, a zipped copy with a copier header plus an IPS patch, a pseudo hi-res (512-wide)
    /// and an interlaced (448 / 478-high) picture through the HD path, a Super FX test program running on the chip, and an S-DD1
    /// header refused with a message naming the chip.
    /// </summary>
    static int SuperNesSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        string? Rom(string rel) => FindUp(Path.Combine("testroms", "snes", "peterlemon", rel));
        var photo = Rom(Path.Combine("PPU", "HDMA", "HiColor128PerTileRow", "TEST", "lenna128PerTileRow.sfc"));
        if (photo == null) { Console.WriteLine("selftest: Super NES pass skipped (testroms/snes not found)"); return 0; }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Super NES: FAIL " + what); } }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            if (!OpenAndRun(form, host, photo, 120)) { Check(false, "open " + photo); return 40; }
            Check(host.SnesActive && host.RunningSystem == ConsoleSystem.SuperNes, "the game runs on the Super NES (" + host.RunningSystem + ")");
            Check(!host.Nes.IsLoaded, "the NES was left empty");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(Math.Abs(host.Snes.FrameRate - 60.0988) < 0.01, $"NTSC frame rate {host.Snes.FrameRate:0.0000}");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "snes-raw.png"), px, w, h);
            Check(w == 256 && (h == 224 || h == 239), $"picture is 256x224 / 239 ({w}x{h})");
            Check(Colours(px) > 200, $"the photo shows ({Colours(px)} colours)");
            var drawn = form.GameView.DrawnOptions;
            Check(drawn.SourceWidth == 256 && drawn.SourceHeight == h && drawn.CroppedHeight == h, $"drawn source 256x{h} uncropped ({drawn.SourceWidth}x{drawn.SourceHeight}, {drawn.CroppedHeight} shown)");
            GpuFilters(form, outDir, "snes", Check);
            shot(form, "snes-main");
            InputDisplayShots(form, host, outDir, "snes", Check); // Program.InputDisplay.cs

            // save state, run on, load: the frame counter and the picture come back
            host.SaveState(9);
            long saved = host.FrameCounter;
            var before = form.GameView.CaptureRaw(out _, out _);
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, $"load state restores the frame ({host.FrameCounter} vs {saved})");
            Check(form.GameView.CaptureRaw(out _, out _).AsSpan().SequenceEqual(before), "load state restores the picture");
            Check(host.StateThumbnailPath(9) != null, "state thumbnail written");
            // rewind: a few frames back through the rewind buffer
            RunFrames(host, 30);
            long now = host.FrameCounter;
            string r = host.FrameRewind();
            Check(r.Length == 0 && host.FrameCounter < now, $"frame rewind steps back ({now} -> {host.FrameCounter}: {r})");

            // a copier-headered .smc in a zip, with an IPS patch: opens as the same game, the patch applied to the image without the header
            var rom = File.ReadAllBytes(photo);
            string zip = Path.Combine(outDir, "selftest-snes.zip");
            File.Delete(zip);
            using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
            using (var e = z.CreateEntry("Selftest Photo.smc").Open()) { e.Write(new byte[512]); e.Write(rom); }
            int at = rom.Length - 1, fileAt = at + 512; // an IPS patch for the headered file counts the header
            string ips = Path.Combine(outDir, "selftest-snes.ips");
            File.WriteAllBytes(ips, [.. "PATCH"u8, (byte)(fileAt >> 16), (byte)(fileAt >> 8), (byte)fileAt, 0, 1, (byte)(rom[at] ^ 0x5A), .. "EOF"u8]);
            Check(OpenAndRun(form, host, zip, 30, ips), "open the zipped .smc with a patch");
            Check(host.SnesActive && host.PatchPath == ips && host.PatchStatus?.StartsWith("Patched", StringComparison.Ordinal) == true, $"patched game ({host.PatchStatus})");
            var img = host.GameImage;
            Check(img != null && img.Length == rom.Length && img[at] == (byte)(rom[at] ^ 0x5A) && img.AsSpan(0, at).SequenceEqual(rom.AsSpan(0, at)),
                $"patched image without the copier header ({img?.Length} bytes)");

            // pseudo hi-res (512 wide): the HD path carries the full picture, the low-resolution one stays for filters and thumbnails
            var hires = Rom(Path.Combine("PPU", "HDMA", "HiColor64PerTileRowPseudoHiRes", "TEST", "lenna64PerTileRowHiRes.sfc"));
            if (hires != null && OpenAndRun(form, host, hires, 120))
            {
                Check(host.Snes.FrameWidth == 512, $"pseudo hi-res frame is 512 wide ({host.Snes.FrameWidth})");
                var hd = form.GameView.CaptureRawHd(out int hw, out int hh);
                Check(hd != null && hw == 512 && hh == 480, $"hi-res picture at 2x through the HD path ({hw}x{hh})");
                if (hd != null) PngWriter.Save(Path.Combine(outDir, "snes-hires-raw.png"), hd, hw, hh);
                var lo = form.GameView.CaptureRaw(out int lw, out int lh);
                Check(lw == 256 && Colours(lo) > 500, $"low-resolution copy {lw}x{lh}");
                GpuFilters(form, outDir, "snes-hires", Check);
                shot(form, "snes-hires");
            }
            else Check(hires == null, "open the pseudo hi-res test");

            var interlace = Rom(Path.Combine("PPU", "Interlace", "InterlaceMoogle", "InterlaceMoogle.sfc"));
            if (interlace != null && OpenAndRun(form, host, interlace, 120))
            {
                int fh = host.Snes.FrameHeight;
                Check(fh is 448 or 478, $"interlaced frame is 448 / 478 high ({host.Snes.FrameWidth}x{fh})");
                var hd = form.GameView.CaptureRawHd(out int hw, out int hh);
                if (hd != null) PngWriter.Save(Path.Combine(outDir, "snes-interlace-raw.png"), hd, hw, hh);
                Check(hd != null && hh == 480, $"interlaced picture through the HD path ({hw}x{hh})");
                Check(form.GameView.DrawnOptions.SourceHeight == fh / 2, $"drawn as {fh / 2} lines ({form.GameView.DrawnOptions.SourceHeight})");
                shot(form, "snes-interlace");
            }

            // a Super FX test program (testroms: PeterLemon's GSUADD): the chip is attached and runs the program
            var gsu = Rom(Path.Combine("CHIP", "GSU", "GSUTest", "ADD", "GSUADD.sfc"));
            if (gsu != null && OpenAndRun(form, host, gsu, 120))
            {
                var fx = host.Snes.SuperFx;
                Check(host.SnesActive && fx != null, "a Super FX game opens with the chip attached");
                Check(fx != null && fx.Clock > 0, $"the Super FX ran its program (clock {fx?.Clock})");
                shot(form, "snes-superfx");
            }

            // a game with an enhancement chip the core lacks: refused, the running game stays. The cartridge is a header only
            // (an S-DD1 map mode and chipset, no game bytes), written next to the pictures.
            {
                var sdd1Rom = new byte[0x8000];
                System.Text.Encoding.ASCII.GetBytes("SELFTEST S-DD1       ").CopyTo(sdd1Rom, 0x7FC0);
                sdd1Rom[0x7FD5] = 0x32; sdd1Rom[0x7FD6] = 0x43; sdd1Rom[0x7FD7] = 0x08; sdd1Rom[0x7FD9] = 0x01;
                sdd1Rom[0x7FDE] = 0xFF; sdd1Rom[0x7FDF] = 0xFF; sdd1Rom[0x7FFC] = 0x00; sdd1Rom[0x7FFD] = 0x80;
                string sdd1 = Path.Combine(outDir, "selftest-sdd1.sfc");
                File.WriteAllBytes(sdd1, sdd1Rom);
                string keep = host.RomName;
                Check(!form.OpenRom(sdd1) && host.RomName == keep && host.SnesActive, "an S-DD1 game is refused and the running game stays");
                try { _ = SnesCore.SnesCartridge.Parse(sdd1Rom); Check(false, "S-DD1 detected"); }
                catch (SnesCore.SnesUnsupportedChipException ex) { Check(ex.Message.Contains("S-DD1", StringComparison.Ordinal), "the message names the chip: " + ex.Message); }
                File.Delete(sdd1);
            }
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: Super NES pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 41;
    }

    /// <summary>
    /// The selftest's Game Boy Advance pass (testroms/gba): a picture test on the built-in BIOS, 240x160 with no TV frame, the
    /// NES-only menus hidden, a save state and frame rewind, and a battery save (.sav) from the SRAM save test. Skipped when missing.
    /// </summary>
    static int GbaSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        string? Rom(params string[] rel) => FindUp(Path.Combine(["testroms", "gba", .. rel]));
        var pic = Rom("jsmolka", "ppu", "stripes.gba");
        if (pic == null) { Console.WriteLine("selftest: GBA pass skipped (testroms/gba not found)"); return 0; }
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: GBA: FAIL " + what); } }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        try
        {
            if (!OpenAndRun(form, host, pic, 120)) { Check(false, "open " + pic); return 42; }
            Check(host.GbaActive && host.RunningSystem == ConsoleSystem.GameBoyAdvance, "the game runs on the GBA (" + host.RunningSystem + ")");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(Math.Abs(host.Gba.FrameRate - 59.7275) < 0.01, $"frame rate {host.Gba.FrameRate:0.0000}");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "gba-raw.png"), px, w, h);
            Check(w == 240 && h == 160, $"picture is 240x160 ({w}x{h})");
            Check(Colours(px) >= 2, $"the stripes show ({Colours(px)} colours)");
            var o = form.GameView.Options.Clone(); o.TvFrame = TvFrameStyle.BlackTv;
            var d = o.ForSystem(ConsoleSystem.GameBoyAdvance, 240, 160);
            Check(d.ActiveTvFrame == TvFrameStyle.HandheldWide && d.SourceWidth == 240 && d.SourceHeight == 160, "GBA drawn in the wide handheld (not the TV frame), 240x160");
            GpuFilters(form, outDir, "gba", Check);
            shot(form, "gba-main");
            InputDisplayShots(form, host, outDir, "gba", Check);

            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, $"load state restores the frame ({host.FrameCounter} vs {saved})");
            RunFrames(host, 30);
            long now = host.FrameCounter;
            string r = host.FrameRewind();
            Check(r.Length == 0 && host.FrameCounter < now, $"frame rewind steps back ({now} -> {host.FrameCounter}: {r})");

            var sram = Rom("jsmolka", "save", "sram.gba");
            if (sram != null && OpenAndRun(form, host, sram, 120))
            {
                Check(host.HasBattery && host.BatteryExtension == ".sav", $"SRAM game has a battery save ({host.HasBattery}, {host.BatteryExtension})");
                var data = host.GetBatteryBytes(); // flushes
                Check(data != null && host.BatteryFile != null && File.Exists(host.BatteryFile), "battery save written: " + host.BatteryFile);
                shot(form, "gba-sram");
            }
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: GBA pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 43;
    }

    /// <summary>Opens a game (optionally with a patch) through the main window and runs it for <paramref name="frames"/> frames, then pauses.</summary>
    static bool OpenAndRun(MainForm form, EmulatorHost host, string path, int frames, string? patch = null)
    {
        host.Paused = false;
        host.SpeedPercent = 0;
        if (!form.OpenRom(path, patch)) return false;
        RunFrames(host, frames);
        return true;
    }

    static void RunFrames(EmulatorHost host, int frames)
    {
        host.Paused = false;
        long end = Interlocked.Read(ref host.FramesRun) + frames;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Interlocked.Read(ref host.FramesRun) < end && sw.Elapsed.TotalSeconds < 30) Pump(20);
        host.Paused = true;
        Pump(100);
    }

    static int Colours(uint[] px) => px.Select(c => c & 0xFFFFFF).Distinct().Count();

    /// <summary>Every GPU filter draws the running console's picture (saved as &lt;prefix&gt;-gpu-&lt;filter&gt;.png).</summary>
    static void GpuFilters(MainForm form, string outDir, string prefix, Action<bool, string> check)
    {
        var view = form.GameView;
        if (!view.GpuActive) return;
        var keep = view.Options;
        foreach (var f in new[] { FilterMode.Nearest, FilterMode.SharpBilinear, FilterMode.Scanlines, FilterMode.Crt, FilterMode.Ntsc })
        {
            // Ntsc: the composite signal under the scanline screen (every console's picture through the RGB encoder)
            var o = keep.Clone(); o.Filter = f == FilterMode.Ntsc ? FilterMode.Scanlines : f; o.Signal = f == FilterMode.Ntsc ? SignalMode.Composite : SignalMode.Rgb;
            var g = view.CaptureGpu(form.Host.OptionsForRunning(o), true, out int gw, out int gh, 720);
            if (g == null) { check(false, prefix + " GPU capture " + f); continue; }
            PngWriter.Save(Path.Combine(outDir, prefix + "-gpu-" + f.ToString().ToLowerInvariant() + ".png"), g, gw, gh);
            check(Colours(g) > 1, $"{prefix} GPU filter {f} draws the picture ({gw}x{gh})");
            Console.WriteLine($"selftest: {prefix} GPU {f}: {gw}x{gh}");
        }
    }
}
