using System.Diagnostics;

// gbatest [--root <dir containing testroms/>] [--only <text>] [--part cpu|roms|bios|hw|state|save] [--max N] [--verbose]
//         [--bios <user gba_bios.bin>]  (also runs the test ROMs and an A/B comparison of the BIOS functions on it)
// gbatest --part library --dir <folder of .zip ROMs> [--dat <No-Intro .dat>] [--sample 300] [--seconds 30] [--out <png dir>] [--json <compat data file>] [--jobs 1] [--list <file>] [--film N]
//   (--list: only the zips named in the file, one per line; --film N: with --out, the picture every N frames and a contact sheet)
//   smoke test over a ROM library (not part of the default run)
//   Game Boy Advance core: SingleStepTests for the ARM7TDMI, then test ROMs, the built-in BIOS's functions, hardware rules
//   that games showed (hw), save types,
//   save states and determinism.
static partial class GbaTest
{
    public static int Run(string[] a)
    {
        string root = "testroms";
        string? only = null, part = null, bios = null, libDir = null, dat = null, outDir = null, json = null, list = null;
        int sample = 300, seconds = 30, jobs = 1, film = 0;
        bool verbose = false;
        int max = int.MaxValue;
        for (int i = 1; i < a.Length; i++)
        {
            if (a[i] == "--root") root = Path.Combine(a[++i], "testroms");
            else if (a[i] == "--only") only = a[++i];
            else if (a[i] == "--part") part = a[++i];
            else if (a[i] == "--max") max = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--verbose") verbose = true;
            else if (a[i] == "--bios") bios = a[++i];
            else if (a[i] == "--dir") libDir = a[++i];
            else if (a[i] == "--dat") dat = a[++i];
            else if (a[i] == "--out") outDir = a[++i];
            else if (a[i] == "--json") json = a[++i];
            else if (a[i] == "--sample") sample = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--list") list = a[++i];
            else if (a[i] == "--film") film = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--jobs") jobs = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--seconds") seconds = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
        }
        string gba = Path.Combine(root, "gba");
        int failed = 0;
        var sw = Stopwatch.StartNew();
        if (part == "library")
        {
            if (libDir == null) { Console.WriteLine("gbatest --part library needs --dir <folder of zipped ROMs>"); return 1; }
            return RunLibrary(libDir, dat, sample, seconds, outDir, bios == null ? null : File.ReadAllBytes(bios), json, jobs, list, film);
        }
        if (part is null or "cpu")
        {
            string d = Path.Combine(gba, "singlestep", "arm7tdmi");
            if (Directory.Exists(d))
            {
                var (p, t) = GbaCpuTest.Run(d, max, only, verbose);
                Console.WriteLine($"ARM7TDMI single-step: {p}/{t} ({GbaCpuTest.KnownDivergent} of them differ only in the multiply C flag, documented)");
                failed += t - p;
            }
            else Console.WriteLine($"missing {d}: run scripts/fetch-gba-testroms.sh");
        }
        if (part is null or "roms")
        {
            failed += RunRoms(gba, only, null, verbose);
            if (bios != null) failed += RunRoms(gba, only, File.ReadAllBytes(bios), verbose);
        }
        if (part is null or "bios") failed += RunBios(bios, verbose);
        if (part is null or "hw")
        {
            failed += RunHw();
            if (bios != null) failed += RunHw(File.ReadAllBytes(bios));
        }
        if (part is null or "save") failed += RunSave();
        if (part is null or "state") failed += RunState(gba);
        Console.WriteLine($"gbatest: {failed} failed, {sw.Elapsed.TotalSeconds:F0} s");
        return failed == 0 ? 0 : 1;
    }
}
