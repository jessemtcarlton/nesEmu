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

        Console.WriteLine("hidden-layer rules on made-up frames (each threshold on both sides):");
        RuleChecks();

        Console.WriteLine("baseline --update-flags:");
        Check(Baseline.Decide(true, 0, 3) == (true, 0), "flag-only changes are written with --update-flags (exit 0)");
        Check(Baseline.Decide(true, 0, 0) == (true, 0), "--update-flags with nothing changed writes and exits 0");
        Check(Baseline.Decide(true, 1, 3) == (false, 1), "a hash change stops --update-flags (exit 1), flag-only changes too");
        Check(Baseline.Decide(false, 0, 2) == (false, 1), "check without --update-flags exits 1 on a flag-only change");
        Check(Baseline.Decide(false, 0, 0) == (false, 0), "check with nothing changed exits 0");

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
        string extra = Environment.GetEnvironmentVariable("NES_EXTRA_SETS") ?? "";
        foreach (var dir in CoveredSets)
        {
            // sets kept as one zip on the ROM-set root (Commodore, MSX, Atari 8-bit) are looked for unpacked under NES_EXTRA_SETS
            string d = Path.Combine(roms, dir);
            if (!Directory.Exists(d) && extra.Length > 0) d = Path.Combine(extra, dir);
            if (!Directory.Exists(d))
            {
                Console.WriteLine($"  skipped: {dir} (not unpacked under {roms}{(extra.Length > 0 ? " or " + extra : "")})");
                continue;
            }
            var games = GameFiles(d).Take(5).ToList();
            if (games.Count == 0)
            {
                Console.WriteLine($"  skipped: {dir} (no game file in it)");
                continue;
            }
            if (LayerCheck.Source(LayerRig.Boot(games[0])) == null)
            {
                Console.WriteLine($"  skipped: {dir} (its core reports no layers: no check possible)");
                continue;
            }
            // the first game that draws through the reported chip (a 7800 multicart of 2600 games never starts MARIA)
            string? first = null; bool same = true; long lines = 0;
            foreach (var f in games)
            {
                first = f;
                (same, lines) = SamePictures(f, 600);
                if (!same || lines > 0) break;
            }
            Check(same && lines > 0, $"{dir}: {Path.GetFileNameWithoutExtension(first!)} same pictures with the report on ({lines} lines reported)");
        }

        Console.WriteLine("a sampled frame starts clean:");
        CarryOverCheck("Commodore - Commodore 64", roms, extra);
        CarryOverCheck("Commodore - VIC-20", roms, extra);

        Console.WriteLine("the Mega Drive's holes:");
        MdHoleCheck(roms, extra);

        Console.WriteLine(_fail == 0 ? "layertest: all passed" : $"layertest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>The sets the "report changes nothing" check runs, by their folder name on the ROM-set root.</summary>
    static readonly string[] CoveredSets =
    [
        "NEC - PC Engine SuperGrafx", "NEC - PC Engine - TurboGrafx-16", "Nintendo - Nintendo Entertainment System (Headered)",
        "Sega - Mega Drive - Genesis", "Sega - Master System - Mark III", "Sega - Game Gear", "Sega - SG-1000", @"cylums-sega-cd-rom-collection\Cylum's Sega CD ROM Collection (02-19-2021)",
        "Nintendo - Game Boy", "Nintendo - Game Boy Color", "Nintendo - Super Nintendo Entertainment System", "Nintendo - Game Boy Advance",
        "Nintendo - Virtual Boy", "Atari - 7800", "Atari - 5200", "Atari - Lynx (LYX)", "Sega - 32X", "Microsoft - MSX", "Microsoft - MSX2",
        "Commodore - Commodore 64", "Commodore - VIC-20", "Atari - 8-bit Family",
    ];

    /// <summary>A core that only reports layers: the test fills the report of each sampled frame.</summary>
    sealed class FakeLayers(IReadOnlyList<string> names) : ILayerStats
    {
        public IReadOnlyList<string> LayerNames => names;
        public LayerStats? Layers { get; set; }
    }

    /// <summary>Runs <paramref name="frames"/> made-up frames through the check. <paramref name="fill"/> adds the counts of each
    /// sampled frame to a 256 x 240 picture (its frame index, 0-based, is the second argument). Returns the flags.</summary>
    static List<string> Rules(string[] names, int frames, Action<LayerStats, int> fill, string? title = null) => RunRules(names, frames, fill, title).Flags();

    /// <summary>The check after <see cref="Rules"/>'s made-up frames, for the game <paramref name="title"/> (null: none named).</summary>
    static LayerCheck RunRules(string[] names, int frames, Action<LayerStats, int> fill, string? title)
    {
        var core = new FakeLayers(names);
        var lc = LayerCheck.For(core) ?? throw new InvalidOperationException("the check is off");
        lc.Title = title;
        for (int f = 0; f < frames; f++)
        {
            lc.Before();
            if (core.Layers is { } s)
            {
                for (int y = 0; y < 240; y++) s.Line(256);
                fill(s, f);
            }
            lc.After();
        }
        return lc;
    }

    /// <summary>A high-priority sprite pixel the Mega Drive's mixer does not show is a hole (MdVdp.ReportLine's guard). The mixer
    /// gives high sprites their pixels, so a game without a 32X has none; a change that starts to hide them shows here.</summary>
    static void MdHoleCheck(string roms, string extra)
    {
        string d = Path.Combine(roms, "Sega - Mega Drive - Genesis");
        if (!Directory.Exists(d) && extra.Length > 0) d = Path.Combine(extra, "Sega - Mega Drive - Genesis");
        // the first games of the set, 600 frames each: a game with no high-priority sprite over a high plane proves nothing, so the sum counts
        long front = 0, holes = 0;
        string? name = null;
        foreach (var rom in Directory.Exists(d) ? GameFiles(d).Take(6) : Enumerable.Empty<string>())
        {
            var core = LayerRig.Boot(rom);
            if (core == null || LayerCheck.Source(core) is not { } ls) continue;
            var s = new LayerStats(ls.LayerNames);
            ls.Layers = s;
            name = Path.GetFileName(rom);
            for (int f = 0; f < 1800; f++)
            {
                LayerRig.Input(core, DiffTest.DefaultInput(f));
                core.RunFrame();
                front += s.Front; holes += s.Holes;
                s.Clear();
            }
            ls.Layers = null;
        }
        if (name == null) { Console.WriteLine("  skipped: Mega Drive high-sprite holes (no game loaded)"); return; }
        Check(front > 0 && holes == 0, $"Mega Drive: no high-priority sprite pixel is a hole without a 32X, with high sprites on screen ({name}: {front} front sprite pixels, {holes} holes)");
    }

    /// <summary>The game files of a set folder (zips, CD images): a set unpacked from its zip often has one folder more, so the
    /// folder is searched too.</summary>
    static IEnumerable<string> GameFiles(string dir) => Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
        .Where(x => Path.GetExtension(x).ToLowerInvariant() is ".zip" or ".chd" or ".cue")
        .Order(StringComparer.OrdinalIgnoreCase);

    static string Describe(List<string> flags) => flags.Count == 0 ? "no flags" : string.Join("; ", flags);

    /// <summary>The thresholds of the hidden-layer, layer-missing and cutout rules, each at its two sides. The picture is 61,440
    /// pixels: 5% is 3,072 and 20% is 12,288. The layers are "BG" and "sprites" unless a case names others.</summary>
    static void RuleChecks()
    {
        string[] bgSprites = ["BG", "sprites"];
        // hidden-layer: sprites drawing 5% of the picture with none shown (a sprite layer, substantial, hidden in every frame)
        var hidden = Rules(bgSprites, 400, (s, _) => { s.Add(0, 20000, 20000); s.Add(1, 3072, 0); });
        Check(hidden.Contains("hidden-layer: sprites"), $"hidden-layer: sprites drawing 5% with 0% shown is flagged ({Describe(hidden)})");
        var some = Rules(bgSprites, 400, (s, _) => { s.Add(0, 20000, 20000); s.Add(1, 3072, 614); });
        Check(!some.Any(x => x.StartsWith("hidden-layer", StringComparison.Ordinal)), $"... and not with 20% shown ({Describe(some)})");
        var behind = Rules(["BG", "sprites (behind BG)"], 400, (s, _) => { s.Add(0, 20000, 20000); s.Add(1, 3072, 0); });
        Check(behind.Count == 0, $"a part the hardware puts behind (\"sprites (behind BG)\") is never hidden-layer ({Describe(behind)})");
        var plane = Rules(["BG", "BG2"], 400, (s, _) => { s.Add(0, 20000, 20000); s.Add(1, 3072, 0); });
        Check(plane.Count == 0, $"a background under another is never hidden-layer ({Describe(plane)})");

        // layer-missing: BG on in every sampled frame, drawing nothing, while the sprites draw 80% of the picture (20% backdrop)
        var missing = Rules(bgSprites, 100, (s, _) => { s.Add(0, 0, 0); s.Add(1, 49152, 49152); });
        Check(missing.Contains("layer-missing: BG"), $"layer-missing: BG on and empty with 20% backdrop is flagged ({Describe(missing)})");
        var few = Rules(bgSprites, 100, (s, _) => { s.Add(0, 0, 0); s.Add(1, 58368, 58368); });
        Check(!few.Any(x => x.StartsWith("layer-missing", StringComparison.Ordinal)), $"... and not with 5% backdrop ({Describe(few)})");
        var empty = Rules(bgSprites, 100, (s, _) => { s.Add(0, 49152, 49152); s.Add(1, 0, 0); });
        Check(!empty.Any(x => x.StartsWith("layer-missing", StringComparison.Ordinal)), $"a sprite layer on and empty is never layer-missing ({Describe(empty)})");

        // cutout: front sprite pixels, half of them holes, in at least 10 sampled frames (every 4th frame: 40 frames = 10 samples)
        var half = Rules(bgSprites, 40, (s, _) => { s.Add(0, 20000, 20000); s.Front = 100; s.Holes = 50; });
        Check(half.Contains("cutout"), $"cutout: 50% holes in 10 sampled frames is flagged ({Describe(half)})");
        var forty = Rules(bgSprites, 40, (s, _) => { s.Add(0, 20000, 20000); s.Front = 100; s.Holes = 40; });
        Check(!forty.Contains("cutout"), $"... and not at 40% holes ({Describe(forty)})");
        var nine = Rules(bgSprites, 36, (s, _) => { s.Add(0, 20000, 20000); s.Front = 100; s.Holes = 50; });
        Check(!nine.Contains("cutout"), $"... and not over 9 sampled frames ({Describe(nine)})");

        // flags looked at by eye (LayerCheck.Explained): only the listed flag of the listed title is passed over
        Action<LayerStats, int> bare = (s, _) => { s.Add(0, 0, 0); s.Add(1, 49152, 49152); };
        const string listed = "Mikeneko Holmes no Kishidou (Japan)";
        var known = RunRules(bgSprites, 100, bare, listed);
        Check(known.Flags().Count == 0 && known.ExplainedFlags().SequenceEqual(["layer-missing: BG"]) && known.ToJson()["explained"] != null,
            $"a listed game's listed flag is passed over and kept as \"explained\" ({Describe(known.Flags())})");
        var other = Rules(bgSprites, 100, bare, listed + " (Rev 1)");
        Check(other.Contains("layer-missing: BG"), $"... another title (another dump) is still flagged ({Describe(other)})");
        var otherFlag = Rules(bgSprites, 100, bare, "Spanky's Quest (USA)");
        Check(otherFlag.Contains("layer-missing: BG"), $"... a listed game's other flag is still flagged ({Describe(otherFlag)})");
        var none = Rules(bgSprites, 100, bare);
        Check(none.Contains("layer-missing: BG"), $"... and a run that names no game reports every flag ({Describe(none)})");
        string? page = LuaTest.FindUp(Path.Combine("docs", "site", "layercheck.md"));
        if (page == null) Console.WriteLine("  skipped: docs/site/layercheck.md not found (the explained games' entries)");
        else
        {
            string text = File.ReadAllText(page);
            var missingDoc = LayerCheck.Explained.Keys.Where(t => !text.Contains(t.Split(" (")[0], StringComparison.Ordinal)).ToList();
            Check(missingDoc.Count == 0 && LayerCheck.Explained.Values.All(e => e.Flags.Length > 0 && e.Why.Length > 0),
                $"every explained game has flags, a reason and an entry in layercheck.md ({LayerCheck.Explained.Count} games{(missingDoc.Count > 0 ? "; missing: " + string.Join(", ", missingDoc) : "")})");
        }
    }

    /// <summary>A sampled frame's report starts clean: a core whose report was on for the frame before (and is switched off and on
    /// again, as the check does) reports the next frame as one that never had a gap. The VIC writes a line's counts when the next
    /// line starts, so without the reset the last line of the frame before comes into the next report.</summary>
    static void CarryOverCheck(string set, string roms, string extra)
    {
        string d = Path.Combine(roms, set);
        if (!Directory.Exists(d) && extra.Length > 0) d = Path.Combine(extra, set);
        var rom = Directory.Exists(d) ? GameFiles(d).FirstOrDefault() : null;
        if (rom == null) { Console.WriteLine($"  skipped: {set} carry-over (no game unpacked)"); return; }
        var a = LayerRig.Boot(rom);
        var b = LayerRig.Boot(rom);
        if (a == null || b == null || LayerCheck.Source(a) is not { } la || LayerCheck.Source(b) is not { } lb)
        {
            Console.WriteLine($"  skipped: {set} carry-over ({Path.GetFileName(rom)} not loaded)");
            return;
        }
        var sa = new LayerStats(la.LayerNames);
        var sb = new LayerStats(lb.LayerNames);
        // both run 300 frames with the report off (a picture on screen), then a runs frame 301 unreported and reports frame 302;
        // b reports frame 301, is
        // switched off and on again, and reports frame 302. The pictures are the same (the report changes none).
        const int warm = 300;
        for (int f = 0; f < warm; f++) { LayerRig.Input(a, DiffTest.DefaultInput(f)); a.RunFrame(); LayerRig.Input(b, DiffTest.DefaultInput(f)); b.RunFrame(); }
        LayerRig.Input(a, DiffTest.DefaultInput(warm)); a.RunFrame();
        lb.Layers = new LayerStats(lb.LayerNames); LayerRig.Input(b, DiffTest.DefaultInput(warm)); b.RunFrame();
        lb.Layers = null;
        la.Layers = sa; LayerRig.Input(a, DiffTest.DefaultInput(warm + 1)); a.RunFrame(); la.Layers = null;
        lb.Layers = sb; LayerRig.Input(b, DiffTest.DefaultInput(warm + 1)); b.RunFrame(); lb.Layers = null;
        bool same = sa.Lines == sb.Lines && sa.Pixels == sb.Pixels && sa.Front == sb.Front && sa.Holes == sb.Holes
            && sa.Drawn.SequenceEqual(sb.Drawn) && sa.Shown.SequenceEqual(sb.Shown) && sa.EnabledLines.SequenceEqual(sb.EnabledLines);
        Check(same && sa.Lines > 0, $"{set}: the frame after a reported one reports the same counts ({Path.GetFileName(rom)}: lines {sa.Lines} and {sb.Lines})");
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
            // not compat's systems (snessweep and gbatest sweep them): the same check, with snessweep's buttons on the Super NES (so
            // a sweep's flag shows here) and the default script on the Game Boy Advance
            var core = LayerRig.Boot(rom);
            var lc = core == null ? null : LayerCheck.For(core);
            if (core == null || lc == null) { Console.WriteLine($"{Path.GetFileName(rom)}: not loaded"); return 1; }
            lc.Title = Path.GetFileNameWithoutExtension(rom);
            int n = (int)(seconds * core.FrameRate);
            for (int f = 0; f < n; f++)
            {
                if (core is SnesCore.Snes sn) { sn.SetButtons(0, SnesTest.SweepButtons(f + 1)); LayerRig.Input(core, null); }
                else LayerRig.Input(core, DiffTest.DefaultInput(f));
                lc.Before();
                core.RunFrame();
                lc.After();
            }
            var flags = lc.Flags();
            Console.WriteLine($"{Path.GetFileName(rom)}: {(flags.Count == 0 ? "ok" : string.Join("; ", flags))} ({sw.Elapsed.TotalSeconds:F1} s)");
            Console.Write(lc.Table());
            Explained(lc);
        }
        else
        {
            var r = CompatTest.RunOne(rom, 0, seconds, null);
            Console.WriteLine($"{Path.GetFileName(rom)}: {r.Status} {r.Detail} ({sw.Elapsed.TotalSeconds:F1} s)");
            if (r.Layers != null) { Console.Write(r.Layers.Table()); Explained(r.Layers); }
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
            else if (core is SnesCore.Snes sn) { sn.SetButtons(0, SnesTest.SweepButtons(f)); LayerRig.Input(core, null); }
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

    /// <summary>The flags passed over for the game (<see cref="LayerCheck.Explained"/>), with the reason.</summary>
    static void Explained(LayerCheck lc)
    {
        if (lc.ExplainedFlags() is { Count: > 0 } known && lc.Title != null)
            Console.WriteLine($"  explained (looked at): {string.Join("; ", known)}: {LayerCheck.Explained[lc.Title].Why}");
    }

    static string FileSafe(string s) => string.Concat(s.Split(Path.GetInvalidFileNameChars()));
}
