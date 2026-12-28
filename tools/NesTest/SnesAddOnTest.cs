using System.Diagnostics;
using System.IO.Compression;
using NesCore.Systems;
using SnesCore;

// addontest [--sets <ROM-set root>] [--st-bios <file>] [--bs-bios <file>] [--frames N] [--shots <dir>] [--part unit|st|bs|probe]
//           [--jobs N] [--json <compat data dir>]
//   The Sufami Turbo and Satellaview on the Super NES core: the built-in BIOSes run small test programs (boot, the Sufami
//   Turbo BIOS functions, the BS-X memory map), then a sweep of the No-Intro sets (read in place) with the built-in BIOS and,
//   when given, the original one (black box). "probe" prints the CPU state the original Sufami Turbo BIOS starts a game with.
static class SnesAddOnTest
{
    static int _failed;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failed++;
    }

    public static int Run(string[] a)
    {
        string sets = Environment.GetEnvironmentVariable("NES_ROMSETS") ?? @"X:\Emulators\Roms";
        string? stBios = null, bsBios = null, shots = null, part = null, json = null;
        int frames = 1800, jobs = 2;
        for (int i = 1; i < a.Length; i++)
            switch (a[i])
            {
                case "--sets": sets = a[++i]; break;
                case "--st-bios": stBios = a[++i]; break;
                case "--bs-bios": bsBios = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--shots": shots = a[++i]; break;
                case "--part": part = a[++i]; break;
                case "--jobs": jobs = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--json": json = a[++i]; break;
            }
        var sw = Stopwatch.StartNew();
        if (part is null or "unit") Unit();
        string stDir = Path.Combine(sets, "Nintendo - Sufami Turbo"), bsDir = Path.Combine(sets, "Nintendo - Satellaview");
        byte[]? stImage = stBios == null ? null : SnesAddOnBios.Check(SnesAddOn.SufamiTurbo, File.ReadAllBytes(stBios));
        if (part == "probe") { Probe(stDir, stImage); return 0; }
        if (part == "trace") { Trace(a[^1], stImage, frames); return 0; }
        if (part is null or "st") Sweep(stDir, null, frames, shots, "st", jobs, json);
        if (part is null or "st" && stImage != null) Sweep(stDir, stImage, frames, shots, "st-orig", jobs, json);
        if (part is null or "bs") Sweep(bsDir, null, frames, shots, "bs", jobs, json);
        if (part == "bs" && bsBios != null) Sweep(bsDir, SnesAddOnBios.Check(SnesAddOn.Satellaview, File.ReadAllBytes(bsBios)), frames, shots, "bs-orig", jobs, json);
        Console.WriteLine($"addontest: {_failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return _failed == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- unit checks with small test programs

    /// <summary>A mini-cartridge whose program (at 20:8100) calls the BIOS functions and stores what they return in WRAM 0100h-.</summary>
    internal static byte[] FakeSufamiGame(int sramUnits)
    {
        var rom = new byte[0x80000];
        "BANDAI SFC-ADX"u8.ToArray().CopyTo(rom, 0);
        "TEST GAME     "u8.ToArray().CopyTo(rom, 0x10);
        rom[0x20] = 0x00; rom[0x21] = 0x81; // entry 20:8100
        rom[0x22] = 0x00; rom[0x23] = 0x82; // NMI 20:8200
        rom[0x36] = 4; rom[0x37] = (byte)sramUnits;
        byte[] code =
        [
            0x8B,                         // PHB (proves a stack exists)
            0xAB,                         // PLB
            0xE2, 0x30,                   // SEP #$30
            0x22, 0x14, 0xFF, 0x80,       // JSL GetCartType
            0x8D, 0x00, 0x01,             // STA $0100
            0x22, 0x18, 0xFF, 0x80,       // JSL GetSramSize
            0x8D, 0x01, 0x01,             // STA $0101
            0xC2, 0x30,                   // REP #$30
            0xA9, 0x34, 0x12,             // LDA #$1234
            0x85, 0x09,                   // STA $09      fill word
            0xA9, 0x02, 0x00,             // LDA #$0002   2 pages of slot A
            0xA2, 0x01, 0x00,             // LDX #$0001   from page 1
            0x22, 0x00, 0xFF, 0x80,       // JSL FillSramPages
            0xA9, 0x00, 0x00,             // LDA #$0000   slot A
            0x22, 0x1C, 0xFF, 0x80,       // JSL FindFreeSram
            0x8D, 0x02, 0x01,             // STA $0102
            0xA9, 0x00, 0x00,             // LDA #0 (slot A)
            0xA2, 0x03, 0x00,             // LDX #3 (page 3)
            0x22, 0x20, 0xFF, 0x80,       // JSL GetSramAddrTo6
            0xE2, 0x20,                   // SEP #$20
            0xA9, 0x01, 0x85, 0x00,       // LDA #1, STA $00: the game's NMI handler from now on
            0xA9, 0x80, 0x8D, 0x00, 0x42, // LDA #$80, STA $4200: NMI on
            0x80, 0xFE,                   // BRA *
        ];
        code.CopyTo(rom, 0x100);
        byte[] nmi = [0xEE, 0x10, 0x01, 0x40]; // INC $0110, RTI
        nmi.CopyTo(rom, 0x200);
        return rom;
    }

    /// <summary>A LoROM memory-pack file whose program writes a marker and the byte it reads from its own ROM at 80:9000.</summary>
    internal static byte[] FakeBsFile(bool hiRom)
    {
        var rom = new byte[0x40000];
        int h = hiRom ? 0xFFB0 : 0x7FB0, codeAt = hiRom ? 0x8000 : 0x0000;
        "TEST PACK       "u8.ToArray().CopyTo(rom, h + 0x10);
        rom[h + 0x24] = 0x00; rom[h + 0x25] = 0x80; // limited starts: none
        rom[h + 0x28] = (byte)(hiRom ? 0x21 : 0x20);
        rom[h + 0x2A] = 0x33;
        rom[h + 0x2C] = 0xFF; rom[h + 0x2D] = 0xFF; // complement FFFF, checksum 0
        rom[h + 0x4C] = 0x00; rom[h + 0x4D] = 0x80; // reset 8000
        rom[codeAt + 0x1000] = 0x5A;
        byte[] code =
        [
            0x18, 0xFB, 0xE2, 0x30,       // CLC XCE SEP #$30
            0xA9, 0xA5, 0x8D, 0x00, 0x01, // LDA #$A5 STA $0100
            0xAF, 0x00, 0x90, 0x80,       // LDA $809000
            0x8D, 0x01, 0x01,             // STA $0101
            0xA9, 0x77, 0x8F, 0x00, 0x00, 0x70, // LDA #$77 STA $700000 (PSRAM)
            0xAF, 0x00, 0x00, 0x70, 0x8D, 0x02, 0x01, // LDA $700000 STA $0102
            0xA9, 0x3C, 0x8F, 0x00, 0x60, 0x10, // LDA #$3C STA $106000 -> SRAM? (10:5000 is SRAM; 6000 is PSRAM)
            0x80, 0xFE,                   // BRA *
        ];
        code.CopyTo(rom, codeAt);
        return rom;
    }

    static void Unit()
    {
        var img = SufamiBios.BuiltInImage;
        Check(img.Length == SufamiTurboBoard.BiosSize && img.AsSpan(0, 14).SequenceEqual("BANDAI SFC-ADX"u8) && img[0x7FFC] == 0x00 && img[0x7FFD] == 0x81,
            "sufami bios: 256 KiB, the ID strings at 808000h, reset vector");

        var snes = new Snes { SampleRate = 48000 };
        snes.Load(FakeSufamiGame(4));
        Check(snes.AddOn == SnesAddOn.SufamiTurbo && snes.BiosId == 0 && snes.Cart!.Sram.Length == 0x2000, "sufami: game detected, built-in BIOS, 8 KiB SRAM");
        for (int f = 0; f < 10; f++) snes.RunFrame();
        var w = snes.FindMemory(MemoryKind.WorkRam)!;
        Check(w.Peek(0x100) == 0x03 && w.Peek(0x101) == 0x02, $"sufami: GetCartType {w.Peek(0x100):X2} (ROM+SRAM in A, B empty), GetSramSize {w.Peek(0x101):X2} (8 KiB)");
        var sram = snes.Cart!.Sram;
        Check(sram[0x800] == 0x34 && sram[0x801] == 0x12 && sram[0x17FF] == 0x12 && sram[0x1800] == 0xFF, "sufami: FillSramPages filled pages 1-2 only");
        Check(w.Peek(0x102) == 0x00, $"sufami: FindFreeSram on an empty slot gives page 0 ({w.Peek(0x102):X2})");
        Check(w.Peek(6) == 0x00 && w.Peek(7) == 0x98 && w.Peek(8) == 0x60, $"sufami: GetSramAddrTo6 page 3 = 60:9800 ({w.Peek(8):X2}:{w.Peek(7):X2}{w.Peek(6):X2})");
        Check(w.Peek(0x110) >= 5 && w.Peek(0) == 1, $"sufami: the game's NMI handler runs once WRAM[0] is set ({w.Peek(0x110)} NMIs)");

        // the SRAM file directory: a used page with "SFC-ADX BACKUP" and a size of 2 pages; the free page is then 2
        var s2 = new Snes();
        s2.Load(FakeSufamiGame(4));
        "SFC-ADX BACKUP"u8.ToArray().CopyTo(s2.Cart!.Sram, 0);
        s2.Cart.Sram[0x24] = 2;
        for (int f = 0; f < 3; f++) s2.RunFrame();
        Check(s2.FindMemory(MemoryKind.WorkRam)!.Peek(0x102) == 0x02, "sufami: FindFreeSram skips a 2-page file");

        // slot B
        var s3 = new Snes { SufamiSlotB = FakeSufamiGame(1) };
        s3.Load(FakeSufamiGame(4));
        for (int f = 0; f < 3; f++) s3.RunFrame();
        var w3 = s3.FindMemory(MemoryKind.WorkRam)!;
        Check(w3.Peek(0x100) == 0x03 && s3.SecondBattery?.Length == 0x800 && s3.ContentCrc != snes.ContentCrc,
            $"sufami: slot B is seen ({w3.Peek(0x100):X2}, 2 KiB SRAM) and changes the content CRC");

        // states: round trip, the BIOS id travels
        var st = snes.SaveState();
        for (int f = 0; f < 5; f++) snes.RunFrame();
        uint h1 = snes.StateHash();
        snes.LoadState(st);
        for (int f = 0; f < 5; f++) snes.RunFrame();
        Check(snes.StateHash() == h1, "sufami: state round trip replays the same frames");

        // Satellaview
        foreach (bool hi in new[] { false, true })
        {
            var bs = new Snes();
            bs.Load(FakeBsFile(hi));
            for (int f = 0; f < 3; f++) bs.RunFrame();
            var wb = bs.FindMemory(MemoryKind.WorkRam)!;
            Check(bs.AddOn == SnesAddOn.Satellaview && wb.Peek(0x100) == 0xA5 && wb.Peek(0x101) == 0x5A && wb.Peek(0x102) == 0x77,
                $"satellaview {(hi ? "HiROM" : "LoROM")}: the pack's program starts, reads its ROM at 80:9000 ({wb.Peek(0x101):X2}) and PSRAM at 70:0000 ({wb.Peek(0x102):X2})");
            Check(bs.Cart!.Sram[0x0C3C] == 0xE2 && bs.Cart.Sram[0x0974] == 0x6B, "satellaview: SRAM hooks return, reboot entry written");
        }
        var tok = FakeBsFile(false);
        tok[0x7FB2] = 0; tok[0x7FB3] = 1; tok[0x7FB4] = 0; tok[0x7FB5] = 0;
        bool refused = false;
        try { new Snes().Load(tok); }
        catch (InvalidDataException) { refused = true; }
        Check(refused, "satellaview: a token-language program is refused with the built-in BIOS");
        Check(RomFiles.SystemOfName("x.st") == ConsoleSystem.SuperNes && RomFiles.SystemOfName("x.bs") == ConsoleSystem.SuperNes, "rom files: .st and .bs are Super NES");
    }

    // ---------------------------------------------------------------- set sweep

    static byte[] ReadZip(string path, string ext)
    {
        using var za = ZipFile.OpenRead(path);
        var e = za.Entries.FirstOrDefault(x => x.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) ?? za.Entries[0];
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>Start taps, A taps, then right: the compat sweep's script in Super NES bits.</summary>
    internal static ushort Script(int f)
    {
        int t = f % 600;
        ushort b = 0;
        if (f >= 240 && t < 8) b |= 1 << 3;
        if (f >= 240 && t is >= 300 and < 308) b |= 1 << 8;
        if (f >= 900 && t is >= 100 and < 260) b |= 1 << 7;
        return b;
    }

    static void Sweep(string dir, byte[]? bios, int frames, string? shots, string tag, int jobs, string? json)
    {
        if (!Directory.Exists(dir)) { Console.WriteLine($"{tag}: {dir} not found, skipped"); return; }
        var files = Directory.GetFiles(dir, "*.zip").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        string ext = tag.StartsWith("st", StringComparison.Ordinal) ? ".st" : ".bs";
        if (shots != null) Directory.CreateDirectory(shots);
        var results = new System.Collections.Concurrent.ConcurrentDictionary<string, (string Check, string Reason)>();
        Limits.ForEach(files, jobs, file =>
        {
            string check, reason = "";
            var snes = new Snes { SampleRate = 48000, AddOnBios = bios };
            uint[]? last = null;
            try
            {
                snes.Load(ReadZip(file, ext));
                var seen = new HashSet<uint>();
                int changed = 0; uint prev = 0;
                for (int f = 0; f < frames; f++)
                {
                    snes.SetButtons(0, Script(f));
                    snes.RunFrame();
                    if (f % 30 == 29)
                    {
                        uint hsh = 2166136261;
                        for (int i = 0; i < snes.FrameWidth * snes.FrameHeight; i += 7) hsh = (hsh ^ snes.FrameBuffer[i]) * 16777619;
                        if (hsh != prev) changed++;
                        prev = hsh;
                        for (int i = 0; i < snes.FrameWidth * snes.FrameHeight; i += 97) seen.Add(snes.FrameBuffer[i]);
                    }
                }
                check = seen.Count <= 1 ? "blank" : changed <= 2 ? "static" : "ok";
                reason = $"colours {seen.Count}, picture changes {changed}";
                last = snes.FrameBuffer;
            }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException) { check = "loadfail"; reason = "refused: " + e.Message; }
            catch (Exception e) when (e is InvalidOperationException or IndexOutOfRangeException) { check = "exception"; reason = e.Message; }
            string name = Path.GetFileNameWithoutExtension(file);
            results[name] = (check, reason);
            lock (results) Console.WriteLine($"{tag,-7} {check,-9} {name} {reason}");
            if (shots != null && last != null)
                GbaTest.SavePng(Path.Combine(shots, tag + "-" + name + ".png"), last, snes.FrameWidth, snes.FrameHeight);
        });
        var counts = results.Values.GroupBy(r => r.Check).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key} {g.Count()}");
        Console.WriteLine($"{tag}: {files.Count} files: " + string.Join(", ", counts));
        // --json: the documentation site's compat data, one file per set (bs.json, sufami.json; with the original BIOS
        // bs-orig.json, sufami-orig.json); ok, static (two picture changes or fewer in the run), blank (one colour), loadfail, exception
        if (json != null)
        {
            bool st = tag.StartsWith("st", StringComparison.Ordinal), orig = tag.EndsWith("-orig", StringComparison.Ordinal);
            string set = (st ? "sufami" : "bs") + (orig ? "-orig" : "");
            string name = (st ? "Sufami Turbo" : "Satellaview (BS-X)") + (orig ? " (the user's BIOS)" : " (built-in BIOS)");
            CompatJson.Write(Path.Combine(json, set + ".json"), set, name,
                $"NesTest addontest --part {(st ? "st" : "bs")}, {frames} frames per game, scripted input",
                "NesTest addontest --json; static = the picture changed twice or less, blank = one colour", null,
                results.Select(kv => new CompatJson.Entry(kv.Key, kv.Value.Check, kv.Value.Reason)));
        }
    }

    /// <summary>Where the CPU spends its time in a game (diagnostics): the busiest addresses and the BIOS calls.</summary>
    static void Trace(string file, byte[]? bios, int frames)
    {
        var snes = new Snes { AddOnBios = bios };
        snes.Load(ReadZip(file, Path.GetExtension(file) == ".zip" && file.Contains("Satellaview", StringComparison.Ordinal) ? ".bs" : ".st"));
        var c = snes.Cpu;
        var hist = new Dictionary<uint, int>();
        var calls = new List<string>();
        snes.StepHook = () =>
        {
            uint pc = (uint)c.PBR << 16 | c.PC;
            hist[pc] = hist.GetValueOrDefault(pc) + 1;
            if ((c.PBR & 0x7F) < 0x20 && calls.Count < 60 && (calls.Count == 0 || !calls[^1].StartsWith($"{pc:X6}", StringComparison.Ordinal)))
                calls.Add($"{pc:X6} f{snes.FrameCount} A={c.A:X4} X={c.X:X4} Y={c.Y:X4} P={c.P:X2} S={c.S:X4}");
        };
        for (int f = 0; f < frames; f++) { snes.SetButtons(0, Script(f)); snes.RunFrame(); }
        foreach (var kv in hist.OrderByDescending(kv => kv.Value).Take(25)) Console.WriteLine($"{kv.Key:X6} {kv.Value}");
        Console.WriteLine("BIOS-bank instructions:");
        foreach (var l in calls) Console.WriteLine(l);
    }

    /// <summary>The CPU state at the first instruction the original BIOS runs in slot A's bank (black box).</summary>
    static void Probe(string dir, byte[]? bios)
    {
        if (bios == null) { Console.WriteLine("probe: --st-bios required"); return; }
        foreach (var file in Directory.GetFiles(dir, "*.zip").OrderBy(f => f).Take(4))
        {
            var snes = new Snes { AddOnBios = bios };
            snes.Load(ReadZip(file, ".st"));
            bool hit = false;
            var c = snes.Cpu;
            snes.StepHook = () =>
            {
                if (hit || c.PBR != 0x20) return;
                hit = true;
                var w = snes.FindMemory(MemoryKind.WorkRam)!;
                Console.WriteLine($"{Path.GetFileName(file)}: frame {snes.FrameCount} PC={c.PBR:X2}:{c.PC:X4} A={c.A:X4} X={c.X:X4} Y={c.Y:X4} S={c.S:X4} D={c.D:X4} DB={c.DBR:X2} P={c.P:X2} E={c.E} wram0-F="
                    + string.Concat(Enumerable.Range(0, 16).Select(i => w.Peek(i).ToString("X2"))) + $" apu out {snes.Apu.PortOut[0]:X2} {snes.Apu.PortOut[1]:X2} {snes.Apu.PortOut[2]:X2} {snes.Apu.PortOut[3]:X2} smp pc {snes.Apu.Smp.PC:X4}");
            };
            for (int f = 0; f < 3000 && !hit; f++)
            {
                snes.SetButtons(0, (ushort)(f % 60 < 5 ? 1 << 3 | 1 << 8 : 0)); // Start and A now and then, in case it waits
                snes.RunFrame();
            }
            if (!hit) Console.WriteLine($"{Path.GetFileName(file)}: never reached bank 20h");
        }
    }
}
