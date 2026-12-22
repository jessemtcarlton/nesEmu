using NesCore.Display;
using NesCore.Systems;
using PmCore;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Pokémon Mini pass on a small program written here (no game is needed; it goes to the output folder as
    /// pm-selftest.min): it fills the PRC's frame buffer with a pattern, turns on the copy to the LCD and the rumble motor, then
    /// halts. Opened through the main window on the built-in BIOS: the 96x64 picture in the tiny handheld frame with the NES-only
    /// menus hidden, the input display, the handheld frame on the GPU, a save state, frame rewind, the EEPROM as the battery save
    /// (written, saved and read back), "original BIOS only" refusing to start without a bios.min, and the controller setup's
    /// Pokémon Mini diagram.
    /// </summary>
    static int PokemonMiniSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: Pokémon Mini: FAIL " + what); } }
        string rom = Path.Combine(outDir, "pm-selftest.min");
        try { File.WriteAllBytes(rom, PmSelfTestRom()); }
        catch (IOException e) { Console.WriteLine("selftest: Pokémon Mini pass skipped (" + e.Message + ")"); return 0; }
        _selftestErrors = new();
        form.TestAnswer = _ => true;
        var keepMode = PmBios.Mode;
        try
        {
            PmBios.Mode = PmBiosMode.BuiltIn;
            if (!OpenAndRun(form, host, rom, 120)) { Check(false, "open " + rom); return 65; }
            Check(host.PmActive && host.RunningSystem == ConsoleSystem.PokemonMini, "the program runs on the Pokémon Mini (" + host.RunningSystem + ")");
            Check(SystemMenusScoped(form, host, out var scopeWhy), scopeWhy); // Program.CloseGame.cs: no other system's menus
            Check(Math.Abs(host.Pm.FrameRate - 71.89) < 0.01, $"frame rate {host.Pm.FrameRate:0.000}");
            Check(host.Pm.BiosId == BiosIds.BuiltIn, "the built-in BIOS runs");
            var px = form.GameView.CaptureRaw(out int w, out int h);
            PngWriter.Save(Path.Combine(outDir, "pm-raw.png"), px, w, h);
            Check(w == 96 && h == 64, $"picture is 96x64 ({w}x{h})");
            Check(Colours(px) >= 2 && px.Any(c => (c & 0xFF) < ((Pm.ColorOn & 0xFF) + (Pm.ColorOff & 0xFF)) / 2), $"the frame buffer's pattern shows dark pixels ({Colours(px)} colours)");
            var drawn = form.GameView.DrawnOptions;
            Check(drawn.ActiveTvFrame == TvFrameStyle.HandheldTiny && drawn.Aspect == AspectMode.Square && drawn.SourceWidth == 96 && drawn.SourceHeight == 64,
                $"drawn 96x64 with square pixels in the tiny handheld ({drawn.ActiveTvFrame}, {drawn.SourceWidth}x{drawn.SourceHeight})");
            Check(host.Pm.Rumble, "the program's rumble motor runs (the controller follows it; test runs touch no real controller)");
            shot(form, "pm-main");
            InputDisplayShots(form, host, outDir, "pm", Check);
            fail += PmHandheldShots(form.GameView, outDir);

            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, $"load state restores the frame ({host.FrameCounter} vs {saved})");
            RunFrames(host, 30);
            long now = host.FrameCounter;
            string r = host.FrameRewind();
            Check(r.Length == 0 && host.FrameCounter < now, $"frame rewind steps back ({now} -> {host.FrameCounter}: {r})");

            // the EEPROM is the battery save: a byte written to it reaches the save file when the game is closed (here: opened
            // again) and comes back from it
            lock (host.EmuLock) host.Pm.Memory.First(m => m.Name == "eeprom").Poke(0x10, 0x5A);
            if (!OpenAndRun(form, host, rom, 10)) Check(false, "reopen " + rom);
            byte[]? ram;
            lock (host.EmuLock) ram = host.Pm.GetBatteryRam();
            Check(ram is { Length: 8192 } && ram[0x10] == 0x5A && ram[0] == 0xFF, "the EEPROM is the battery save (8 KB, saved and loaded back)");

            // "original BIOS only" without a bios.min: refused, the running game untouched
            PmBios.Mode = PmBiosMode.Original;
            if (PmBios.Find(rom) == null)
            {
                bool refused = false;
                try { host.LoadRom(rom); }
                catch (PmBiosMissingException) { refused = true; }
                Check(refused && host.PmActive && host.Pm.IsLoaded, "original BIOS only: no bios.min, the game is refused and the running one kept");
            }
            PmBios.Mode = PmBiosMode.BuiltIn;

            // the controller setup's drawing of the Pokémon Mini: the NES rows under its names, turbo beside the drawing
            var dlg = form.ShowControllers(false);
            try
            {
                Pump(300);
                dlg.TestSelectTab(1);
                dlg.TestShowConsole(ConsoleSystem.PokemonMini);
                dlg.TestHeld = 0x11; // Up, A
                Pump(150);
                var dg = dlg.TestDiagram.Diagram;
                Check(dg != null && dg.System == ConsoleSystem.PokemonMini && dg.Callouts.Count == 10
                    && dg.Callouts.Take(8).All(c => !float.IsNaN(c.AnchorX)) && dg.Callouts.Any(c => c.Name == "C") && dg.Callouts.Any(c => c.Name == "Power"),
                    "controller diagram: the d-pad, A, B, C and Power on the Pokémon Mini");
                shot(dlg, "controllers-diagram-pm");
                dlg.TestHeld = null;
            }
            finally { dlg.Close(); dlg.Dispose(); }
            Check(_selftestErrors.Count == 0, "no errors");
        }
        finally { form.TestAnswer = null; _selftestErrors = null; host.Paused = true; PmBios.Mode = keepMode; }
        Console.WriteLine($"selftest: Pokémon Mini pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 67;
    }

    /// <summary>The tiny handheld frame on the GPU around the running Pokémon Mini picture, landscape and portrait: where the CPU
    /// frame image is opaque the GPU shows exactly it, and the picture shows through the LCD.</summary>
    static int PmHandheldShots(Controls.DisplayControl view, string outDir)
    {
        if (!view.GpuActive) { Console.WriteLine("selftest: Pokémon Mini handheld shots skipped (no Direct3D)"); return 0; }
        int fail = 0;
        var o = view.DrawnOptions.Clone();
        o.HandheldFrame = HandheldFrameChoice.Auto; o.Filter = FilterMode.Crt; o.IntegerScaling = true; o.TvGlass = true;
        o = o.ForSystem(ConsoleSystem.PokemonMini, 96, 64);
        foreach (var (name, w, h) in new[] { ("pm-gpu-handheld-tiny", 1280, 720), ("pm-gpu-handheld-tiny-portrait", 720, 1280) })
        {
            bool ok = o.ActiveTvFrame == TvFrameStyle.HandheldTiny && o.Filter == FilterMode.Nearest;
            var px = view.CaptureGpuView(o, w, h);
            if (px == null) ok = false;
            else
            {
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
                Console.WriteLine($"selftest: {name} {w}x{h}: frame px matching the CPU image {same}/{opaque}, picture {pic.W}x{pic.H}{(cpu.Layout.CloseUp ? " (close-up)" : "")}");
                ok &= opaque > 0 && same >= opaque * 99 / 100 && n > 0 && sum > 0;
            }
            if (!ok) { fail++; Console.Error.WriteLine($"selftest: Pokémon Mini: FAIL {name}: the tiny handheld on the GPU (LCD instead of the CRT filter, frame as the CPU image, picture through the LCD)"); }
        }
        return fail;
    }

    /// <summary>A 16 KiB Pokémon Mini cartridge (S1C88 code, encodings from the pokemon-mini.net instruction set): the header's
    /// reset entry jumps to 2300h, which fills the PRC frame buffer (1000h-12FFh) with the low byte of each address, turns on
    /// the PRC's copy to the LCD (PRC_MODE = 08h) and the rumble motor (IO_DIR / IO_DATA bit 4), then halts.</summary>
    static byte[] PmSelfTestRom()
    {
        var rom = new byte[0x4000];
        Array.Fill(rom, (byte)0xFF);
        int at = 0x2300;
        void B(params int[] bytes) { foreach (int v in bytes) rom[at++] = (byte)v; }
        B(0xC5, 0x00, 0x10);          // ld hl, 1000h
        int fill = at;
        B(0x6A);                      // ld [hl], l
        B(0x91);                      // inc hl
        B(0xD5, 0x00, 0x13);          // cp hl, 1300h
        B(0xE7, fill - (at + 1));     // jrs nz, fill (the target is the address of the instruction's last byte + the displacement)
        B(0xC5, 0x80, 0x20, 0xB5, 0x08); // PRC_MODE: copy the frame buffer to the LCD
        B(0xC5, 0x60, 0x20, 0xB5, 0x10); // IO_DIR: the rumble pin is an output
        B(0xC5, 0x61, 0x20, 0xB5, 0x10); // IO_DATA: rumble on
        int halt = at;
        B(0xCE, 0xAE);                // halt
        B(0xF1, halt - (at + 1));     // jrs halt
        rom[0x2100] = (byte)'M'; rom[0x2101] = (byte)'N';
        int d = 0x2300 - 0x2104;      // jrl from the reset entry: the displacement's last byte is at 2104h
        rom[0x2102] = 0xF3; rom[0x2103] = (byte)d; rom[0x2104] = (byte)(d >> 8);
        "BEAMRACER"u8.CopyTo(rom.AsSpan(0x21B0));
        return rom;
    }
}
