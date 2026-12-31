using System.Diagnostics;

// snestest [--root <dir containing testroms/>] [--only <text>] [--part cpu|spc|roms|state|hires|joypad|ports|nmi|irq|boards|interp|games] [--max N] [--verbose]
//   [--roms <Super NES folder>]
//   Super NES core: SingleStepTests for the 65C816 and SPC700, then test ROMs, save states and determinism, high-resolution
//   Mode 7 (SnesTest.HiRes.cs), the auto-joypad
//   read's timing (a synthetic program, SnesTest.Joypad.cs), when the CPU sees the SPC700's port writes (SnesTest.Ports.cs),
//   when an NMI enabled during the vblank or raised during a DMA is taken (SnesTest.Nmi.cs), when a write to $4200 or VTIME
//   raises the timer IRQ and when an IRQ waiting at a CLI is taken (SnesTest.Irq.cs), the SpecialLoROM map and the boot
//   program's $FFC9 entry (SnesTest.Boards.cs), the S-DSP's output-only sample interpolation (SoundInterpTest.Checks.cs);
//   with --roms, games that depend on timing (opt-in).
static partial class SnesTest
{
    public static int Run(string[] a)
    {
        string root = "testroms";
        string? only = null, part = null, roms = null;
        bool verbose = false;
        int max = int.MaxValue;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--only") only = a[++i];
            else if (a[i] == "--part") part = a[++i];
            else if (a[i] == "--max") max = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--verbose") verbose = true;
            else if (a[i] == "--roms") roms = a[++i];
        }
        string snes = Path.Combine(root, "snes");
        int failed = 0;
        var sw = Stopwatch.StartNew();
        if (part is null or "cpu")
        {
            string d = Path.Combine(snes, "singlestep", "65816");
            if (Directory.Exists(d))
            {
                var (p, t) = SnesCpuTest.Run65816(d, max, only, verbose, Limits.MaxThreads);
                Console.WriteLine($"65816 single-step: {p}/{t} ({SnesCpuTest.KnownDivergent} of them the documented emulation-mode (dp,X) page wrap)");
                failed += t - p;
            }
            else Console.WriteLine($"missing {d}: run scripts/fetch-snes-testroms.sh");
        }
        if (part is null or "spc")
        {
            string d = Path.Combine(snes, "singlestep", "spc700");
            if (Directory.Exists(d))
            {
                var (p, t) = SnesCpuTest.RunSpc700(d, max, only, verbose, Limits.MaxThreads);
                Console.WriteLine($"SPC700 single-step: {p}/{t}");
                failed += t - p;
            }
            else Console.WriteLine($"missing {d}: run scripts/fetch-snes-testroms.sh");
        }
        if (part is null or "roms") failed += RunRoms(snes, only, verbose);
        if (part is null or "state") failed += RunLayerChecks() + RunStateChecks(snes);
        if (part is null or "hires") failed += RunHiResChecks();
        if (part is null or "joypad") failed += RunJoypadTiming();
        if (part is null or "ports") failed += RunPortTiming();
        if (part is null or "nmi") failed += RunNmiTiming();
        if (part is null or "irq") failed += RunIrqTiming();
        if (part is null or "boards") failed += RunBoardChecks();
        if (part is null or "interp") failed += SoundInterpTest.SnesChecks();
        if (part == "games" || (part == null && roms != null))
        {
            if (roms == null) { Console.WriteLine("  FAIL --part games needs --roms <Super NES folder>"); failed++; }
            else failed += RunGameChecks(roms);
        }
        Console.WriteLine($"snestest: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }
}
