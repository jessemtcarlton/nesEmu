using System.Diagnostics;
using System.Globalization;
using NesCore.Systems;

/// <summary>
/// layertest [--roms &lt;ROM-set root&gt;]: the hidden-layer check (<see cref="LayerCheck"/>) and the layer reports of the cores.
///   - the report's own bookkeeping (modes matched by name, Clear) and the check's flags on made-up frames;
///   - the SuperGrafx regression: 1941 Counter Attack with the VPC's priority settings as sgxtech.txt has them
///     (<c>Pce.DocumentedVpcOrder</c>) must be flagged "cutout", as the console mixes them not (skipped when the set is missing);
///   - the report changes nothing: the same game with the report on every frame and off gives the same pictures.
/// layertest game &lt;rom&gt; [--seconds S] [--documented-vpc]: runs one game as the compat sweep does and prints the per-layer table.
/// With --film &lt;dir&gt; [--every N] it also writes the picture every N frames (default 300) with the report on, named with the
/// frame, its holes and its least-shown layer, and a contact sheet of them (&lt;dir&gt;/&lt;title&gt;-sheet-1.png).
/// layertest sheet &lt;dir&gt; &lt;out prefix&gt;: contact sheets of a folder of PNGs (48 to a sheet).
/// </summary>
static class LayerTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"  {(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _fail++;
    }

    public static int Run(string[] a)
    {
        string roms = Environment.GetEnvironmentVariable("NES_ROMSETS") ?? @"X:\Emulators\Roms";
        for (int i = 1; i < a.Length - 1; i++) if (a[i] == "--roms") roms = a[++i];
        if (a.Length > 2 && a[1] == "game") return Game(a);
        if (a.Length > 3 && a[1] == "sheet") return PceTest.Sheet(a[2], a[3]);
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id);
        _fail = 0;

        Console.WriteLine("report bookkeeping:");
        var s = new LayerStats(["a", "b"]);
        string dyn = new('m', 3);
        s.Mode("mmm"); s.Mode(dyn); s.Mode("other", 4);
        Check(s.ModeCount == 2 && s.ModeLines(0) == 2 && s.ModeLines(1) == 4, "modes are matched by name, literal or not");
        s.Add(1, 10, 5); s.Line(256); s.Clear();
        Check(s.ModeCount == 0 && s.Drawn[1] == 0 && s.EnabledLines[1] == 0 && s.Lines == 0, "Clear starts a new frame");

        Console.WriteLine("SuperGrafx priority regression:");
        string game = Path.Combine(roms, "NEC - PC Engine SuperGrafx", "1941 - Counter Attack (Japan).zip");
        if (!File.Exists(game)) Console.WriteLine($"  skipped: {game} not found");
        else
        {
            var good = CompatTest.RunOne(game, 0, 60, null);
            Console.WriteLine($"  as the console mixes: {good.Status} {good.Detail}");
            Check(good.Layers != null && !good.Layers.Flags().Contains("cutout"), "1941 Counter Attack is not flagged with the corrected VPC order");
            CompatTest.DocumentedVpcOrder = true;
            try
            {
                var bad = CompatTest.RunOne(game, 0, 60, null);
                Console.WriteLine($"  as sgxtech.txt has it: {bad.Status} {bad.Detail}");
                Check(bad.Status == "cutout", "1941 Counter Attack is flagged \"cutout\" with the documented VPC order");
            }
            finally { CompatTest.DocumentedVpcOrder = false; }
        }

        Console.WriteLine("the report changes nothing:");
        foreach (var dir in new[] { "NEC - PC Engine SuperGrafx", "NEC - PC Engine - TurboGrafx-16", "Nintendo - Nintendo Entertainment System (Headered)",
            "Sega - Mega Drive - Genesis", "Sega - Master System - Mark III", "Nintendo - Game Boy", "Nintendo - Game Boy Color",
            "Nintendo - Super Nintendo Entertainment System", "Nintendo - Game Boy Advance", "Nintendo - Virtual Boy", "Atari - 7800", "Atari - 5200",
            "Atari - Lynx (LYX)", "Sega - 32X", "Microsoft - MSX", "Microsoft - MSX2", "Commodore - 64", "Commodore - VIC-20", "Atari - 8-bit Family" })
        {
            // sets kept as one zip on the ROM-set root (Commodore, MSX) are looked for unpacked under NES_EXTRA_SETS
            string d = Path.Combine(roms, dir);
            if (!Directory.Exists(d) && Environment.GetEnvironmentVariable("NES_EXTRA_SETS") is { Length: > 0 } extra) d = Path.Combine(extra, dir);
            if (!Directory.Exists(d)) continue;
            // the first game that draws through the reported chip (a 7800 multicart of 2600 games never starts MARIA)
            string? first = null; bool same = true; long lines = 0;
            foreach (var f in Directory.EnumerateFiles(d, "*.zip").Order(StringComparer.OrdinalIgnoreCase).Take(5))
            {
                first = f;
                (same, lines) = SamePictures(f, 600);
                if (!same || lines > 0) break;
            }
            if (first == null) continue;
            Check(same && lines > 0, $"{dir}: {Path.GetFileNameWithoutExtension(first)} same pictures with the report on ({lines} lines reported)");
        }

        Console.WriteLine(_fail == 0 ? "layertest: all passed" : $"layertest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>Runs a game twice for <paramref name="frames"/> frames, the report off and on every frame: the picture hashes must
    /// agree. Returns that and how many lines the report saw.</summary>
    static (bool Same, long Lines) SamePictures(string rom, int frames)
    {
        var off = LayerRig.Boot(rom);
        var on = LayerRig.Boot(rom);
        if (off == null || on == null) return (false, 0);
        if (LayerCheck.Source(on) is not { } ls) return (false, 0);
        var s = new LayerStats(ls.LayerNames);
        ls.Layers = s;
        long lines = 0;
        for (int f = 0; f < frames; f++)
        {
            byte b = DiffTest.DefaultInput(f);
            LayerRig.Input(off, b); LayerRig.Input(on, b);
            off.RunFrame(); on.RunFrame();
            lines += s.Lines; s.Clear();
            if (Hash(off) != Hash(on)) return (false, lines);
        }
        return (true, lines);
    }

    static uint Hash(IConsoleCore c)
    {
        uint h = DiffTest.FnvBasis;
        var fb = c.FrameBuffer;
        int n = Math.Min(fb.Length, c.FrameWidth * c.FrameHeight);
        for (int i = 0; i < n; i++) h = (h ^ fb[i]) * DiffTest.FnvPrime;
        return h;
    }

    static int Game(string[] a)
    {
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id);
        string rom = a[2];
        double seconds = 60;
        string? film = null;
        int every = 300;
        for (int i = 3; i < a.Length; i++)
        {
            if (a[i] == "--seconds") seconds = double.Parse(a[++i], CultureInfo.InvariantCulture);
            else if (a[i] == "--documented-vpc") CompatTest.DocumentedVpcOrder = true;
            else if (a[i] == "--film") film = a[++i];
            else if (a[i] == "--every") every = int.Parse(a[++i], CultureInfo.InvariantCulture);
        }
        var sw = Stopwatch.StartNew();
        var sys = RomFiles.Detect(rom);
        if (sys is ConsoleSystem.SuperNes or ConsoleSystem.GameBoyAdvance)
        {
            // not compat's systems (snessweep and gbatest sweep them): the same check with the default script
            var core = LayerRig.Boot(rom);
            var lc = core == null ? null : LayerCheck.For(core);
            if (core == null || lc == null) { Console.WriteLine($"{Path.GetFileName(rom)}: not loaded"); return 1; }
            int n = (int)(seconds * core.FrameRate);
            for (int f = 0; f < n; f++)
            {
                LayerRig.Input(core, DiffTest.DefaultInput(f));
                lc.Before();
                core.RunFrame();
                lc.After();
            }
            var flags = lc.Flags();
            Console.WriteLine($"{Path.GetFileName(rom)}: {(flags.Count == 0 ? "ok" : string.Join("; ", flags))} ({sw.Elapsed.TotalSeconds:F1} s)");
            Console.Write(lc.Table());
        }
        else
        {
            var r = CompatTest.RunOne(rom, 0, seconds, null);
            Console.WriteLine($"{Path.GetFileName(rom)}: {r.Status} {r.Detail} ({sw.Elapsed.TotalSeconds:F1} s)");
            if (r.Layers != null) Console.Write(r.Layers.Table());
            else Console.WriteLine("  no layer report for this core");
        }
        if (film != null) Film(rom, seconds, film, every);
        return 0;
    }

    /// <summary>The pictures of a game every <paramref name="every"/> frames with the report on, each named with the frame, that
    /// frame's holes and its least-shown layer, and their contact sheet.</summary>
    static void Film(string rom, double seconds, string dir, int every)
    {
        var core = LayerRig.Boot(rom);
        if (core == null) { Console.WriteLine("  film: not booted"); return; }
        string title = FileSafe(Path.GetFileNameWithoutExtension(rom));
        string frames = Path.Combine(dir, title);
        Directory.CreateDirectory(frames);
        var ls = LayerCheck.Source(core);
        var s = ls == null ? null : new LayerStats(ls.LayerNames);
        int n = (int)(seconds * core.FrameRate);
        for (int f = 1; f <= n; f++)
        {
            if (core is PluginConsoleCore pc) { core.ApplyInput(CompatTest.PluginInput(pc.Platform, f - 1)); LayerRig.Input(core, null); }
            else LayerRig.Input(core, DiffTest.DefaultInput(f));
            bool shot = f % every == 0;
            if (ls != null) ls.Layers = shot ? s : null;
            core.RunFrame();
            if (!shot) continue;
            string note = "";
            if (s != null)
            {
                int worst = -1;
                double low = 2;
                for (int i = 0; i < s.Drawn.Length; i++)
                    if (s.Drawn[i] >= 64 && (double)s.Shown[i] / s.Drawn[i] < low) { low = (double)s.Shown[i] / s.Drawn[i]; worst = i; }
                note = string.Format(CultureInfo.InvariantCulture, " holes {0}%", s.Front == 0 ? 0 : 100 * s.Holes / s.Front);
                if (worst >= 0) note += string.Format(CultureInfo.InvariantCulture, " {0} {1:0}%", FileSafe(s.Layers[worst]), 100 * low);
                s.Clear();
            }
            CompatTest.Png.Save(core.FrameBuffer, Path.Combine(frames, f.ToString("D6", CultureInfo.InvariantCulture) + note + ".png"), core.FrameWidth, core.FrameHeight);
        }
        PceTest.Sheet(frames, Path.Combine(dir, title + "-sheet"));
        Console.WriteLine($"  film: {frames}; sheet {Path.Combine(dir, title + "-sheet-1.png")}");
    }

    static string FileSafe(string s) => string.Concat(s.Split(Path.GetInvalidFileNameChars()));
}
