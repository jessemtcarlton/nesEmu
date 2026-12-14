using NesCore;

// testsuite [--root <dir containing testroms/>] [--serial]
//
// Runs every machine-checkable test ROM we have (CI entry point) and prints a summary table:
//   * the blargg-protocol / on-screen-result suites (suite.txt plus extra nes-test-roms suites),
//   * PAL-only suites (run with the region forced to PAL),
//   * nestest.nes against nestest.log,
//   * AccuracyCoin (every test, see AccuracyCoinTest.cs).
// Known failures are listed with the reason; the exit code is non-zero only for unexpected failures.
// Missing ROM directories are reported as SKIP (testroms/ is not part of the repository).
static class TestSuite
{
    record Group(string Name, string[] Paths, bool Pal = false);

    static readonly Group[] Groups =
    {
        // ---- suite.txt
        new("instr_test-v5", new[] { "instr_test-v5/rom_singles" }),
        new("instr_timing", new[] { "instr_timing/rom_singles" }),
        new("instr_misc", new[] { "instr_misc/rom_singles" }),
        new("cpu_interrupts_v2", new[] { "cpu_interrupts_v2/rom_singles" }),
        new("cpu_dummy_writes", new[] { "cpu_dummy_writes" }),
        new("cpu_dummy_reads", new[] { "cpu_dummy_reads" }),
        new("cpu_exec_space", new[] { "cpu_exec_space" }),
        new("cpu_reset", new[] { "cpu_reset" }),
        new("cpu_timing_test6", new[] { "cpu_timing_test6" }),
        new("branch_timing_tests", new[] { "branch_timing_tests" }),
        new("blargg_nes_cpu_test5", new[] { "blargg_nes_cpu_test5" }),
        new("apu_test", new[] { "apu_test/rom_singles" }),
        new("apu_reset", new[] { "apu_reset" }),
        new("blargg_apu_2005.07.30", new[] { "blargg_apu_2005.07.30" }),
        new("ppu_vbl_nmi", new[] { "ppu_vbl_nmi/rom_singles" }),
        new("vbl_nmi_timing", new[] { "vbl_nmi_timing" }),
        new("ppu_open_bus", new[] { "ppu_open_bus" }),
        new("ppu_read_buffer", new[] { "ppu_read_buffer" }),
        new("blargg_ppu_tests_2005.09.15b", new[] { "blargg_ppu_tests_2005.09.15b" }),
        new("oam_read", new[] { "oam_read" }),
        new("oam_stress", new[] { "oam_stress" }),
        new("sprite_hit_tests_2005.10.05", new[] { "sprite_hit_tests_2005.10.05" }),
        new("sprite_overflow_tests", new[] { "sprite_overflow_tests" }),
        new("dmc_dma_during_read4", new[] { "dmc_dma_during_read4" }),
        new("sprdma_and_dmc_dma", new[] { "sprdma_and_dmc_dma" }),
        new("mmc3_test_2", new[] { "mmc3_test_2/rom_singles" }),
        new("mmc3_irq_tests", new[] { "mmc3_irq_tests" }),
        // ---- extra nes-test-roms suites with machine-readable results
        new("mmc3_test (v1)", new[] { "mmc3_test" }),
        new("instr_test-v3", new[] { "instr_test-v3/rom_singles" }),
        new("nes_instr_test", new[] { "nes_instr_test/rom_singles" }),
        new("read_joy3", new[] { "read_joy3/thorough_test.nes" }),
        new("pal_apu_tests (PAL)", new[] { "pal_apu_tests" }, Pal: true),
    };

    /// <summary>ROM file name (or AccuracyCoin test name) -> why it is expected to fail.</summary>
    static readonly Dictionary<string, string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        ["6-MMC3_alt.nes"] = "MMC3 rev A IRQ behaviour (we emulate the common rev B)",
        ["5.MMC3_rev_A.nes"] = "MMC3 rev A IRQ behaviour (we emulate the common rev B)",
        ["6-MMC6.nes"] = "MMC6 IRQ behaviour; the ROM's iNES header selects a plain MMC3",
        // AccuracyCoin tests that need a per-dot model of the sprite/BG shifters, OAM2 address counter and PPU address bus
        ["AC: Suddenly Resize Sprite"] = "sprite size change after evaluation: needs latched sprite shifter model",
        ["AC: OAM Corruption"] = "Ppu.EmulateOamCorruption is off by default (conflicts with blargg sprite_overflow 5.Emulator #3)",
        ["AC: $2004 Stress Test"] = "per-dot OAM buffer contents during evaluation with OAMADDR overflow",
        ["AC: $2007 Stress Test"] = "read buffer filled from the in-flight rendering fetch (PPU address bus model)",
        ["AC: Stale BG Shift Registers"] = "BG/sprite shifters must keep stale data through F-blank",
        ["AC: BG Serial In"] = "BG shifters shifting in 1s while reloads are skipped by $2001 toggles",
        ["AC: ALE + Read"] = "$2007 read disturbing the PPU address latch mid-fetch",
        ["AC: Sprites On Scanline 0"] = "pre-render sprite fetch from stale OAM2 (kept off: Ninja Gaiden 3 shakes, as in Mesen)",
        ["AC: Stale Sprite Shift Regs"] = "sprite X counters / shifters clocking during F-blank",
        ["AC: Frozen OAM2 Increment"] = "OAM2 address overflow flag during sprite fetch",
        ["AC: Misaligned OAM2 Address"] = "OAM2 address not advancing while rendering is briefly disabled",
    };

    public static int Run(string[] a, Func<string, int, (bool ok, string text)> runBlargg)
    {
        string root = "testroms";
        bool serial = false;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--serial") serial = true;
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var rows = new List<(string group, int pass, int fail, int known, string note)>();
        var unexpected = new List<string>();
        var knownSeen = new List<string>();
        var nowPassing = new List<string>();

        void Score(string group, IEnumerable<(string name, bool ok, string detail)> results, string note = "")
        {
            int p = 0, f = 0, k = 0;
            foreach (var (name, ok, detail) in results)
            {
                string key = name.StartsWith("AC: ") ? name : Path.GetFileName(name);
                bool isKnown = Known.TryGetValue(key, out var why);
                if (ok) { p++; if (isKnown) nowPassing.Add(name); }
                else if (isKnown) { k++; knownSeen.Add($"{name}: {detail.Split('\n')[0].Trim()} ({why})"); }
                else { f++; unexpected.Add($"{name}: {detail.Trim().Replace("\n", " | ")}"); }
            }
            rows.Add((group, p, f, k, note));
        }

        foreach (var g in Groups)
        {
            var roms = new List<string>();
            foreach (var p in g.Paths)
            {
                string full = Path.Combine(root, p);
                if (Directory.Exists(full)) roms.AddRange(Directory.GetFiles(full, "*.nes", SearchOption.AllDirectories).Order());
                else if (File.Exists(full)) roms.Add(full);
            }
            if (roms.Count == 0) { rows.Add((g.Name, 0, 0, 0, "SKIP (missing)")); continue; }
            var res = new (string, bool, string)[roms.Count];
            Cartridge.ForceRegion = g.Pal ? Region.Pal : null; // static: PAL groups run with the same setting for all ROMs
            void One(int i)
            {
                try { var (ok, text) = runBlargg(roms[i], 60 * 60); res[i] = (roms[i], ok, text); }
                catch (Exception e) { res[i] = (roms[i], false, e.GetType().Name + ": " + e.Message); }
            }
            if (serial) for (int i = 0; i < roms.Count; i++) One(i);
            else Parallel.For(0, roms.Count, One);
            Cartridge.ForceRegion = null;
            Score(g.Name, res);
        }

        // nestest: CPU trace comparison
        {
            string rom = Path.Combine(root, "other/nestest.nes"), log = Path.Combine(root, "other/nestest.log");
            if (File.Exists(rom) && File.Exists(log)) Score("nestest (log)", new[] { ("nestest.nes", NesTestLog(rom, log, out string why), why) });
            else rows.Add(("nestest (log)", 0, 0, 0, "SKIP (missing)"));
        }

        // AccuracyCoin
        {
            string rom = Path.Combine(root, "accuracycoin/AccuracyCoin.nes");
            if (!File.Exists(rom)) rows.Add(("AccuracyCoin", 0, 0, 0, "SKIP (missing)"));
            else
            {
                var r = AccuracyCoinTest.RunAll(rom, 60 * 120, null, out string err);
                if (r == null) Score("AccuracyCoin", new[] { ("AC: (run)", false, err) });
                else Score("AccuracyCoin", r.Where(t => !t.IsDraw).Select(t => ("AC: " + t.Name, t.Pass, t.Status)));
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{"suite",-30} {"pass",5} {"fail",5} {"known",6}  note");
        Console.WriteLine(new string('-', 64));
        foreach (var (group, p, f, k, note) in rows)
            Console.WriteLine($"{group,-30} {p,5} {f,5} {k,6}  {(f > 0 ? "FAIL " : "")}{note}");
        Console.WriteLine(new string('-', 64));
        Console.WriteLine($"{"total",-30} {rows.Sum(r => r.pass),5} {rows.Sum(r => r.fail),5} {rows.Sum(r => r.known),6}  ({sw.Elapsed.TotalSeconds:F0} s)");
        if (knownSeen.Count > 0) { Console.WriteLine("\nknown failures:"); foreach (var s in knownSeen) Console.WriteLine("  " + s); }
        if (nowPassing.Count > 0) { Console.WriteLine("\nknown failures that now PASS (update TestSuite.Known):"); foreach (var s in nowPassing) Console.WriteLine("  " + s); }
        if (unexpected.Count > 0) { Console.WriteLine("\nUNEXPECTED FAILURES:"); foreach (var s in unexpected) Console.WriteLine("  " + s); }
        Console.WriteLine(unexpected.Count == 0 ? "\ntestsuite: OK" : $"\ntestsuite: {unexpected.Count} unexpected failure(s)");
        return unexpected.Count == 0 ? 0 : 1;
    }

    /// <summary>nestest.nes in automation mode ($C000) compared line by line with nestest.log (PC, registers, CPU cycle).</summary>
    static bool NesTestLog(string romPath, string logPath, out string why)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, romPath));
        var lines = File.ReadAllLines(logPath);
        var cpu = nes.Cpu;
        cpu.PC = 0xC000; cpu.SP = 0xFD; cpu.P = 0x24; cpu.A = cpu.X = cpu.Y = 0;
        nes.CycleCount = 7;
        for (int i = 0; i < lines.Length; i++)
        {
            string l = lines[i];
            string exp = $"{l[..4]} A:{Hex(l, "A:")} X:{Hex(l, "X:")} Y:{Hex(l, "Y:")} P:{Hex(l, "P:")} SP:{Hex(l, "SP:")} CYC:{l[(l.IndexOf("CYC:") + 4)..].Trim()}";
            string got = $"{cpu.PC:X4} A:{cpu.A:X2} X:{cpu.X:X2} Y:{cpu.Y:X2} P:{cpu.P:X2} SP:{cpu.SP:X2} CYC:{nes.CycleCount}";
            if (got != exp) { why = $"line {i + 1}: expected {exp}, got {got}"; return false; }
            cpu.Step();
        }
        why = $"all {lines.Length} lines match";
        return true;

        static string Hex(string l, string key) { int i = l.IndexOf(key, 48); return l.Substring(i + key.Length, 2); }
    }
}
