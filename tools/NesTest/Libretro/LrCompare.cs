using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BeamRacer.Libretro.Abi;

/// <summary>
/// Black-box comparison of BeamRacer's cores with public libretro cores (docs/cleanroom/LIBRETRO-REFERENCE.md):
///   NesTest lrcompare run [--system id,id|all] [--count 20] [--frames 1800] [--jobs 2] [--window 10] [--out dir] [--cores dir]
///                         [--roms dir] [--json docs/site/data/compare] [--keep]
///                         [--ours-opt key=value ...] (a BeamRacer core option for this run, e.g. beamracer_mcd_bios=builtin)
///   NesTest lrcompare capture ...      (one side of one game, run by "run" in a child process; LrCapture.cs)
///   NesTest lrcompare replay &lt;core.dll|ours&gt; &lt;rom&gt; &lt;inputs&gt; ... (one game with a recorded pad, RAM words per frame; LrReplay.cs)
///   NesTest lrcompare pair &lt;oursDir&gt; &lt;refDir&gt; &lt;outDir&gt;   (compare two captures again)
/// Per game both sides run from power-on with the same scripted pad (the compat sweep's: <see cref="CompatTest.ScriptedInput"/>,
/// buttons translated through each core's input descriptors) for N frames. Compared per frame, each after finding the frame offset
/// within ±window that lines the two up best (boot timing differs between emulators):
///   RAM     system RAM (the reference core's SYSTEM_RAM against our work RAM of the same size, byte order found), in blocks:
///           frames identical, mean share of identical blocks, the first identical frame and the first divergence after it, with
///           the differing addresses;
///   video   SSIM of the luma at 160x120 (a common size whatever each core outputs), and where both report the same size the
///           frames identical pixel for pixel and identical up to a palette (each of our colours one of theirs);
///   audio   per second, the correlation of the 64-band spectra at 16 kHz mono, and the lag of the loudness envelopes.
/// Writes per game &lt;out&gt;/&lt;system&gt;/&lt;game&gt;.json and .md, side-by-side PNGs (ours | reference | difference) of the first
/// divergent frames and the last frame, and per system the site's docs/site/data/compare/&lt;set&gt;.json (verdict and note fields
/// already there are kept: they are the hand triage).
/// </summary>
static class LrCompare
{
    /// <summary>A system compared: its set id (as docs/site/data/compat), the reference core, where its games are, core options
    /// for the reference core, firmware it needs (a zip on X: and the name it is copied as into the temp system directory). Pattern: the
    /// game files (cue sheets for discs, searched in subfolders too); Tree: a folder copied whole into the system directory (a
    /// reference core's own machine files); Window: the frame offsets searched, when the reference core runs a boot animation
    /// longer than the command's window (0: the command's); RamRegion: our memory space the reference core's SYSTEM_RAM is the start
    /// of, where its size alone would pick another (mGBA's 32 KB SYSTEM_RAM is the start of EWRAM, not IWRAM).</summary>
    internal sealed record LrSystem(string Id, string Name, string Core, string[] Folders, string[] Options, (string Zip, string As)[] Firmware,
        string Pattern = "*.zip", string? Tree = null, int Window = 0, string? RamRegion = null);

    const string Console_ = @"X:\Emulators\Console";
    const string SegaCdBios = @"X:\Emulators\Roms\cylums-sega-cd-rom-collection\Cylum's Sega CD ROM Collection (02-19-2021)\BIOS Files";

    internal static readonly LrSystem[] Systems =
    [
        new("nes", "NES", "mesen", ["Nintendo - Nintendo Entertainment System (Headered)"], [], []),
        new("gb", "Game Boy", "gambatte", ["Nintendo - Game Boy"], [], []),
        new("gbc", "Game Boy Color", "sameboy", ["Nintendo - Game Boy Color"], ["sameboy_color_correction_mode=off"], [], Window: 240), // SameBoy runs its boot ROM's animation
        new("snes", "Super NES", "bsnes", ["Nintendo - Super Nintendo Entertainment System"], [], []),
        new("gba", "Game Boy Advance", "mgba", ["Nintendo - Game Boy Advance"], [], [], RamRegion: "ewram"), // its SYSTEM_RAM: EWRAM's first 32 KB
        new("sms", "Master System", "genesis_plus_gx", ["Sega - Master System - Mark III"],
            ["genesis_plus_gx_ym2413=disabled", "beamracer_sms_fm=off"], []), // its "auto" gives export consoles the FM unit too: compare the PSG
        new("gg", "Game Gear", "genesis_plus_gx", ["Sega - Game Gear"], [], []),
        new("sg1000", "SG-1000", "genesis_plus_gx", ["Sega - SG-1000"], [], []),
        new("md", "Mega Drive", "genesis_plus_gx", ["Sega - Mega Drive - Genesis"], [], []),
        new("32x", "32X", "picodrive", ["Sega - 32X"], [], [], Window: 60), // the built-in boot program sums the cartridge first: up to ~45 frames later than PicoDrive
        new("pce", "PC Engine", "mednafen_pce", ["NEC - PC Engine - TurboGrafx-16"], [], []),
        new("sgx", "SuperGrafx", "mednafen_supergrafx", ["NEC - PC Engine SuperGrafx"], [], []),
        new("vb", "Virtual Boy", "mednafen_vb", ["Nintendo - Virtual Boy"], ["beamracer_vb_view=left", "vb_cpu_emulation=accurate"], []), // its default shows the left eye only
        new("pm", "Pokemon Mini", "pokemini", ["Nintendo - Pokemon Mini"], ["pokemini_video_scale=1x", "pokemini_60hz_mode=disabled", "pokemini_lcdfilter=none"], []),
        new("a2600", "Atari 2600", "stella", ["Atari - 2600"], [], []),
        new("a7800", "Atari 7800", "prosystem", ["Atari - 7800"], [], []),
        new("lynx", "Atari Lynx", "handy", ["Atari - Lynx (LYX)"], [], [(Console_ + @"\Atari - Lynx\[BIOS] Atari Lynx (USA, Europe).zip", "lynxboot.img")]),
        new("a5200", "Atari 5200", "atari800", ["Atari - 5200"], ["atari800_system=5200"], [(Console_ + @"\Atari - 5200\[BIOS] Atari 5200 (USA).zip", "5200.rom")]),
        new("segacd", "Sega CD", "genesis_plus_gx", [@"F:\beamracer_tmp\lrdiscs"], [],
            [(SegaCdBios + @"\bios_CD_U.bin", "bios_CD_U.bin"), (SegaCdBios + @"\bios_CD_E.bin", "bios_CD_E.bin"), (SegaCdBios + @"\bios_CD_J.bin", "bios_CD_J.bin")], "*.cue"),
        new("msx", "MSX", "bluemsx", [@"F:\beamracer_tmp\lrsets\Microsoft - MSX"], ["bluemsx_msxtype=MSX", "bluemsx_rtc_source=fixed epoch", "bluemsx_vdp_synctype=60Hz"], [], Tree: @"F:\beamracer_tmp\lrcores\bluemsx-system", Window: 300),
        new("msx2", "MSX2", "bluemsx", [@"F:\beamracer_tmp\lrsets\Microsoft - MSX2"], ["beamracer_msx_model=msx2", "bluemsx_msxtype=MSX2", "bluemsx_rtc_source=fixed epoch", "bluemsx_vdp_synctype=60Hz"], [], Tree: @"F:\beamracer_tmp\lrcores\bluemsx-system", Window: 300),
        new("c64", "Commodore 64", "vice_x64", [@"X:\Emulators\Roms\Commodore - Commodore 64"], ["beamracer_cbm_video=ntsc", "vice_c64_model=C64 NTSC", "vice_drive_sound_emulation=disabled"], []),
        new("vic20", "VIC-20", "vice_xvic", [@"X:\Emulators\Roms\Commodore - VIC-20"], ["beamracer_cbm_video=ntsc", "vice_vic20_model=VIC20 NTSC", "vice_drive_sound_emulation=disabled"], []),
    ];

    public static int Run(string[] a)
    {
        if (a.Length > 1 && a[1] == "capture") return LrCapture.Run(a);
        if (a.Length > 1 && a[1] == "replay") return LrReplay.Run(a);
        if (a.Length > 4 && a[1] == "pair")
        {
            var r = Compare(a[2], a[3], a[4], Path.GetFileName(a[2]), 10, Arg(a, "--ram-region"));
            Console.WriteLine(r.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        if (a.Length < 2 || a[1] != "run") { Console.WriteLine("usage: lrcompare run [--system id,...] [--count N] [--game words|words] [--idle] [--frames N] [--jobs N] ..."); return 2; }
        string outRoot = Arg(a, "--out") ?? @"F:\beamracer_tmp\lrcompare";
        string cores = Arg(a, "--cores") ?? @"F:\beamracer_tmp\lrcores";
        string roms = Arg(a, "--roms") ?? @"X:\Emulators\Roms";
        string? json = Arg(a, "--json");
        int count = Int(a, "--count", 20), frames = Int(a, "--frames", 1800), jobs = Math.Min(2, Int(a, "--jobs", 2)), window = Int(a, "--window", 10);
        bool keep = a.Contains("--keep");
        NoInput = a.Contains("--idle");
        var oursOpts = new List<string>();
        for (int i = 0; i < a.Length - 1; i++) if (a[i] == "--ours-opt") oursOpts.Add(a[i + 1]);
        var want = (Arg(a, "--system") ?? "all").Split(',');
        int bad = 0;
        foreach (var sys in Systems.Where(s => want.Contains("all") || want.Contains(s.Id)))
        {
            string dll = Path.Combine(cores, sys.Core + "_libretro.dll");
            if (!File.Exists(dll)) { Console.WriteLine($"{sys.Id}: no reference core {dll}; skipped"); continue; }
            string sysOut = Path.Combine(outRoot, sys.Id);
            string sysDir = Path.Combine(outRoot, "system", sys.Id);
            Directory.CreateDirectory(sysOut);
            if (!StageFirmware(sys, sysDir)) { Console.WriteLine($"{sys.Id}: firmware the reference core needs is missing; skipped"); continue; }
            var games = Pick(sys, roms, count);
            // --game: titles containing these words only (a rerun of one game; best with its own --out)
            if (Arg(a, "--game") is { } only)
                games = Pick(sys, roms, int.MaxValue).Where(g => only.Split('|').Any(o => Path.GetFileName(g).Contains(o, StringComparison.OrdinalIgnoreCase))).ToList();
            Console.WriteLine($"{sys.Id}: {games.Count} games against {sys.Core}, {frames} frames, {jobs} workers");
            int win = sys.Window > 0 ? sys.Window : window;
            var results = new List<JsonObject>();
            var sw = Stopwatch.StartNew();
            Limits.ForEach(games, jobs, rom =>
            {
                var res = OneGame(sys, rom, dll, sysDir, sysOut, frames, win, keep, oursOpts);
                lock (results) { results.Add(res); Console.WriteLine($"  {res["status"],-10} {Path.GetFileNameWithoutExtension(rom)}  {Summary(res)}"); }
            });
            results.Sort((x, y) => string.CompareOrdinal((string?)x["title"], (string?)y["title"]));
            WriteSet(sys, results, sysOut, json, frames, win, dll);
            bad += results.Count(r => (string?)r["status"] is "ours-failed");
            Console.WriteLine($"{sys.Id}: done in {sw.Elapsed.TotalMinutes:F1} min");
        }
        return bad == 0 ? 0 : 1;
    }

    static string? Arg(string[] a, string n) { int i = Array.IndexOf(a, n); return i >= 0 && i + 1 < a.Length ? a[i + 1] : null; }
    static int Int(string[] a, string n, int d) => Arg(a, n) is { } s ? int.Parse(s, System.Globalization.CultureInfo.InvariantCulture) : d;

    /// <summary>--idle: no input on either side (to compare attract modes, which the scripted presses would leave).</summary>
    internal static bool NoInput;

    /// <summary>The compat sweep's script as a RetroPad bitmask (NES A / B on RetroPad A / B).</summary>
    public static uint ScriptPad(int f)
    {
        if (NoInput) return 0;
        byte b = CompatTest.ScriptedInput(f);
        uint p = 0;
        if ((b & NesCore.Controller.A) != 0) p |= 1u << (int)RetroDevice.A;
        if ((b & NesCore.Controller.B) != 0) p |= 1u << (int)RetroDevice.B;
        if ((b & NesCore.Controller.Select) != 0) p |= 1u << (int)RetroDevice.Select;
        if ((b & NesCore.Controller.Start) != 0) p |= 1u << (int)RetroDevice.Start;
        if ((b & NesCore.Controller.Up) != 0) p |= 1u << (int)RetroDevice.Up;
        if ((b & NesCore.Controller.Down) != 0) p |= 1u << (int)RetroDevice.Down;
        if ((b & NesCore.Controller.Left) != 0) p |= 1u << (int)RetroDevice.Left;
        if ((b & NesCore.Controller.Right) != 0) p |= 1u << (int)RetroDevice.Right;
        return p;
    }

    /// <summary>The game inside a zip (the largest entry that is not a text file), or the file itself.</summary>
    public static (string Name, byte[]? Data) Extract(string path)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return (Path.GetFileName(path), File.ReadAllBytes(path));
        using var z = ZipFile.OpenRead(path);
        var e = z.Entries.Where(x => x.Length > 0 && x.Length < 64 << 20 && !x.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(x => x.Length).FirstOrDefault();
        if (e == null) return (Path.GetFileName(path), null);
        using var s = e.Open();
        var ms = new MemoryStream();
        s.CopyTo(ms);
        return (e.Name, ms.ToArray());
    }

    static bool StageFirmware(LrSystem sys, string sysDir)
    {
        Directory.CreateDirectory(sysDir);
        if (sys.Tree != null)
        {
            if (!Directory.Exists(sys.Tree)) return false;
            foreach (var f in Directory.EnumerateFiles(sys.Tree, "*", SearchOption.AllDirectories))
            {
                string dest = Path.Combine(sysDir, Path.GetRelativePath(sys.Tree, f));
                if (File.Exists(dest)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(f, dest);
            }
        }
        foreach (var (zip, name) in sys.Firmware)
        {
            string dest = Path.Combine(sysDir, name);
            if (File.Exists(dest)) continue;
            if (!File.Exists(zip)) return false;
            var (_, data) = Extract(zip);
            if (data == null) return false;
            File.WriteAllBytes(dest, data);
        }
        return true;
    }

    /// <summary>~count games spread evenly over the set's sorted list, leaving out BIOS files, betas, prototypes, demos, pirate and
    /// unlicensed releases.</summary>
    static List<string> Pick(LrSystem sys, string roms, int count)
    {
        string[] skip = ["(Beta", "(Proto", "(Demo", "(Pirate", "(Unl", "(Sample", "(Program)", "[BIOS]", "(Aftermarket", "(Kiosk"];
        var all = sys.Folders.Select(f => Path.IsPathRooted(f) ? f : Path.Combine(roms, f)).Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, sys.Pattern, sys.Pattern == "*.zip" ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories))
            .Where(f => !skip.Any(s => Path.GetFileName(f).Contains(s, StringComparison.OrdinalIgnoreCase)))
            .Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (all.Count <= count) return all;
        return [.. Enumerable.Range(0, count).Select(i => all[(int)((long)i * all.Count / count)]).Distinct()];
    }

    static JsonObject OneGame(LrSystem sys, string rom, string dll, string sysDir, string sysOut, int frames, int window, bool keep, List<string> oursOpts)
    {
        string title = Path.GetFileNameWithoutExtension(rom);
        string safe = Safe(title);
        string work = Path.Combine(sysOut, "work", safe);
        string oursDir = Path.Combine(work, "ours"), refDir = Path.Combine(work, "ref");
        JsonObject result;
        try
        {
            var oursArgs = new List<string> { "lrcompare", "capture", "--side", "ours", "--rom", rom, "--frames", frames.ToString(System.Globalization.CultureInfo.InvariantCulture), "--out", oursDir, "--sysdir", sysDir };
            foreach (var o in sys.Options) { oursArgs.Add("--opt"); oursArgs.Add(o); } // ours takes the beamracer_* ones
            foreach (var o in oursOpts) { oursArgs.Add("--opt"); oursArgs.Add(o); }
            if (NoInput) oursArgs.Add("--idle");
            Child([.. oursArgs]);
            var oursMeta = Meta(oursDir);
            var args = new List<string> { "lrcompare", "capture", "--side", "ref", "--core", dll, "--rom", rom, "--frames", frames.ToString(System.Globalization.CultureInfo.InvariantCulture),
                "--out", refDir, "--sysdir", sysDir, "--names", (string?)oursMeta?["names"] ?? "" };
            foreach (var o in sys.Options) { args.Add("--opt"); args.Add(o); }
            if (NoInput) args.Add("--idle");
            Child([.. args]);
            result = Compare(oursDir, refDir, sysOut, title, window, sys.RamRegion);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or TimeoutException)
        {
            result = new JsonObject { ["title"] = title, ["status"] = "error", ["error"] = e.Message };
        }
        if (!keep)
            try { Directory.Delete(work, true); }
            catch (IOException) { } // a capture folder left behind is cleaned with the run's output folder
        return result;
    }

    static string Safe(string s)
    {
        var sb = new StringBuilder();
        foreach (char c in s) sb.Append(char.IsLetterOrDigit(c) || c is ' ' or '-' or '.' or '(' or ')' ? c : '_');
        return sb.ToString().Trim();
    }

    static void Child(string[] args)
    {
        var psi = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var x in args) psi.ArgumentList.Add(x);
        using var p = Process.Start(psi)!;
        try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (InvalidOperationException) { } // already exited
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(TimeSpan.FromMinutes(15)))
        {
            p.Kill(true);
            throw new TimeoutException("capture took over 15 minutes: " + string.Join(' ', args.Take(4)));
        }
        so.Wait(); se.Wait();
    }

    static JsonObject? Meta(string dir)
    {
        string p = Path.Combine(dir, "meta.json");
        return File.Exists(p) ? JsonNode.Parse(File.ReadAllText(p)) as JsonObject : null;
    }

    // ------------------------------------------------------------------ one capture, read back

    sealed class Capture
    {
        public required JsonObject Meta;
        public required string Dir;
        public int Frames, RamSize;
        public long[] VideoAt = [];
        public int[] W = [], H = [];
        public byte[][] Luma = [];
        public short[] Audio = [];
        public double Fps, Rate;

        /// <summary>Reads a capture; <paramref name="cw"/>, <paramref name="ch"/>: the canvas its pictures are centred on before scaling
        /// (see <see cref="LrMetrics.Luma"/>; 0: none).</summary>
        public static Capture Read(string dir, int cw = 0, int ch = 0)
        {
            var meta = LrCompare.Meta(dir) ?? throw new InvalidDataException("no meta.json in " + dir);
            var c = new Capture { Meta = meta, Dir = dir };
            if (meta["error"] != null) return c;
            c.RamSize = (int?)meta["ramSize"] ?? 0;
            c.Fps = (double?)meta["fps"] ?? 60; c.Rate = (double?)meta["sampleRate"] ?? 48000;
            var at = new List<long>(); var w = new List<int>(); var h = new List<int>(); var luma = new List<byte[]>();
            using (var fs = File.OpenRead(Path.Combine(dir, "video.bin")))
            {
                var hdr = new byte[12];
                while (fs.Read(hdr, 0, 12) == 12)
                {
                    int len = BitConverter.ToInt32(hdr, 0);
                    at.Add(fs.Position - 12);
                    w.Add(BitConverter.ToInt32(hdr, 4)); h.Add(BitConverter.ToInt32(hdr, 8));
                    var z = new byte[len];
                    fs.ReadExactly(z);
                    luma.Add(LrMetrics.Luma(Inflate(z, w[^1] * h[^1] * 3), w[^1], h[^1], cw, ch));
                }
            }
            c.VideoAt = [.. at]; c.W = [.. w]; c.H = [.. h]; c.Luma = [.. luma]; c.Frames = luma.Count;
            var ab = File.ReadAllBytes(Path.Combine(dir, "audio.raw"));
            c.Audio = new short[ab.Length / 2];
            Buffer.BlockCopy(ab, 0, c.Audio, 0, c.Audio.Length * 2);
            return c;
        }

        static byte[] Inflate(byte[] z, int size)
        {
            var o = new byte[size];
            using var s = new ZLibStream(new MemoryStream(z), CompressionMode.Decompress);
            s.ReadExactly(o);
            return o;
        }

        public byte[] Rgb(int f)
        {
            using var fs = File.OpenRead(Path.Combine(Dir, "video.bin"));
            fs.Position = VideoAt[f];
            var hdr = new byte[12];
            fs.ReadExactly(hdr);
            var z = new byte[BitConverter.ToInt32(hdr, 0)];
            fs.ReadExactly(z);
            return Inflate(z, W[f] * H[f] * 3);
        }

        public byte[] Ram(FileStream fs, int f, byte[] buf)
        {
            fs.Position = (long)f * RamSize;
            fs.ReadExactly(buf);
            return buf;
        }
    }

    // ------------------------------------------------------------------ comparison

    internal static JsonObject Compare(string oursDir, string refDir, string outDir, string title, int window, string? ramRegion = null)
    {
        var res = new JsonObject { ["title"] = title };
        // pictures of nearly the same size (within 25% on an axis) are compared at the same pixel scale, centred on the larger;
        // others (a doubled width, a scaled output) are stretched to the same size
        var (ow, oh) = FirstSize(oursDir);
        var (tw, th) = FirstSize(refDir);
        static int Canvas(int a, int b) => a > 0 && b > 0 && Math.Max(a, b) * 4 <= Math.Min(a, b) * 5 ? Math.Max(a, b) : 0;
        int cw = Canvas(ow, tw), ch = Canvas(oh, th);
        var ours = Capture.Read(oursDir, cw, ch);
        var theirs = Capture.Read(refDir, cw, ch);
        res["reference"] = $"{theirs.Meta["core"]} {theirs.Meta["version"]}";
        if (ours.Meta["error"] is { } oe) { res["status"] = "ours-failed"; res["error"] = (string?)oe; return Finish(res, outDir); }
        if (theirs.Meta["error"] is { } te) { res["status"] = "ref-failed"; res["error"] = (string?)te; res["refLog"] = theirs.Meta["log"]?.DeepClone(); return Finish(res, outDir); }
        res["size"] = $"{ours.Meta["width"]}x{ours.Meta["height"]} vs {theirs.Meta["width"]}x{theirs.Meta["height"]}";
        res["fps"] = FormattableString.Invariant($"{ours.Fps:F4} vs {theirs.Fps:F4}");
        res["inputMap"] = theirs.Meta["inputMap"]?.DeepClone();
        int n = Math.Min(ours.Frames, theirs.Frames);

        // video: best offset by SSIM, then per frame
        // the visible windows can differ (overscan, borders): the shift of their picture that lines it up with ours, then the frame
        // offset, then the shift again at that offset
        var (sx, sy) = BestShift(ours, theirs, n, 0);
        int kv = BestOffset(n, window, (f, k) => LrMetrics.Ssim(ours.Luma[f], theirs.Luma[f + k], sx, sy), 3);
        (sx, sy) = BestShift(ours, theirs, n, kv);
        var ssim = new List<double>();
        int firstVideo = -1;
        int exact = 0, mapped = 0, sameSize = 0;
        for (int f = 0; f < n; f++)
        {
            int g = f + kv;
            if (g < 0 || g >= n) continue;
            double s = LrMetrics.Ssim(ours.Luma[f], theirs.Luma[g], sx, sy);
            ssim.Add(s);
            if (firstVideo < 0 && f >= 30 && s < 0.90) firstVideo = f;
        }
        // exact comparison where both report the same size (sampled every 10th frame: decoding every frame twice is slow)
        for (int f = 0; f < n; f += 10)
        {
            int g = f + kv;
            if (g < 0 || g >= n || ours.W[f] != theirs.W[g] || ours.H[f] != theirs.H[g]) continue;
            sameSize++;
            var (e, m) = Exact(ours.Rgb(f), theirs.Rgb(g));
            if (e) exact++;
            if (m) mapped++;
        }
        res["video"] = new JsonObject
        {
            ["offset"] = kv, ["shift"] = $"{sx},{sy}", ["ssimMean"] = R(ssim.DefaultIfEmpty(0).Average()), ["ssimMin"] = R(ssim.DefaultIfEmpty(0).Min()),
            ["framesAbove95"] = R(ssim.Count == 0 ? 0 : ssim.Count(s => s >= 0.95) / (double)ssim.Count),
            ["firstDivergence"] = firstVideo, ["sampledSameSize"] = sameSize, ["sampledExact"] = exact, ["sampledPaletteExact"] = mapped,
        };

        // RAM
        int ramDiv = -1;
        var ram = RamCompare(ours, theirs, n, window, ramRegion, out ramDiv);
        res["ram"] = ram;

        // audio
        res["audio"] = AudioCompare(ours, theirs, kv);

        // pictures
        string shots = Path.Combine(outDir, "shots");
        Directory.CreateDirectory(shots);
        var images = new JsonArray();
        void Shot(string what, int f)
        {
            int g = f + kv;
            if (f < 0 || f >= n || g < 0 || g >= n) return;
            string p = Path.Combine(shots, $"{Safe(title)} - {what} f{f}.png");
            SideBySide(ours.Rgb(f), ours.W[f], ours.H[f], theirs.Rgb(g), theirs.W[g], theirs.H[g], p);
            images.Add(p);
        }
        if (firstVideo >= 0) Shot("video", firstVideo);
        if (ramDiv >= 0 && ramDiv != firstVideo) Shot("ram", ramDiv);
        Shot("last", n - 1 - Math.Max(0, kv));
        res["images"] = images;

        double sMean = (double)res["video"]!["ssimMean"]!;
        double aMean = (double?)res["audio"]!["similarityMean"] ?? 0;
        double rSim = (double?)ram["similarity"] ?? -1;
        res["status"] = sMean >= 0.97 && aMean >= 0.85 && (rSim < 0 || rSim >= 0.95) ? "match"
            : sMean >= 0.85 ? "close" : "diverges";
        return Finish(res, outDir);
    }

    static double R(double v) => Math.Round(v, 4);

    /// <summary>The size of a capture's first picture (0, 0 without one).</summary>
    static (int W, int H) FirstSize(string dir)
    {
        string path = Path.Combine(dir, "video.bin");
        if (!File.Exists(path)) return (0, 0);
        using var fs = File.OpenRead(path);
        var hdr = new byte[12];
        return fs.Read(hdr, 0, 12) == 12 ? (BitConverter.ToInt32(hdr, 4), BitConverter.ToInt32(hdr, 8)) : (0, 0);
    }

    /// <summary>The shift (in 160x120 luma pixels, within ±12 x ±12) of the reference picture that best matches ours over frames
    /// spread across the run (offset <paramref name="k"/>); (0, 0) unless another is clearly better.</summary>
    static (int Dx, int Dy) BestShift(Capture ours, Capture theirs, int n, int k)
    {
        var frames = Enumerable.Range(1, 8).Select(i => i * n / 9).Where(f => f + k >= 0 && f + k < n).ToList();
        double Score(int dx, int dy) => frames.Count == 0 ? 0 : frames.Average(f => LrMetrics.Ssim(ours.Luma[f], theirs.Luma[f + k], dx, dy));
        double zero = Score(0, 0), best = zero;
        (int, int) bs = (0, 0);
        for (int dy = -12; dy <= 12; dy++)
            for (int dx = -12; dx <= 12; dx++)
            {
                if (dx == 0 && dy == 0) continue;
                double s = Score(dx, dy);
                if (s > best) { best = s; bs = (dx, dy); }
            }
        return best > zero + 0.02 ? bs : (0, 0);
    }

    /// <summary>The offset k in ±window (our frame f against their f+k) with the best mean score; 0 unless another is clearly better.</summary>
    static int BestOffset(int n, int window, Func<int, int, double> score, int step)
    {
        step = Math.Max(step, window / 8); // a wide search samples fewer frames per offset
        double Mean(int k)
        {
            double s = 0; int c = 0;
            for (int f = Math.Max(0, -k); f + k < n && f < n; f += step) { s += score(f, k); c++; }
            return c == 0 ? 0 : s / c;
        }
        double zero = Mean(0), best = zero; int bk = 0;
        for (int k = -window; k <= window; k++)
        {
            if (k == 0) continue;
            double m = Mean(k);
            if (m > best + 0.002 || (m > best && Math.Abs(k) < Math.Abs(bk))) { best = m; bk = k; }
        }
        return bk;
    }

    /// <summary>Exact and palette-exact: every pixel the same, and every one of our colours always meeting the same colour of theirs.</summary>
    static (bool Exact, bool Mapped) Exact(byte[] a, byte[] b)
    {
        bool exact = a.AsSpan().SequenceEqual(b);
        if (exact) return (true, true);
        var map = new Dictionary<int, int>();
        for (int i = 0; i + 2 < a.Length; i += 3)
        {
            int ca = a[i] << 16 | a[i + 1] << 8 | a[i + 2], cb = b[i] << 16 | b[i + 1] << 8 | b[i + 2];
            if (map.TryGetValue(ca, out int m)) { if (m != cb) return (false, false); }
            else map[ca] = cb;
        }
        return (false, true);
    }

    static JsonObject RamCompare(Capture ours, Capture theirs, int n, int window, string? ramRegion, out int divergence)
    {
        divergence = -1;
        var o = new JsonObject { ["refSource"] = (string?)theirs.Meta["ramSource"], ["refSize"] = theirs.RamSize };
        if (theirs.RamSize == 0 || ours.RamSize == 0) { o["note"] = "no system RAM from the reference core"; return o; }
        // our region: the work-RAM space (or all of them) whose size is the reference's, else the largest, compared over the shorter
        var layout = ours.Meta["ramLayout"]!.AsArray().Select(x => ((string)x!["name"]!, (int)x["size"]!, (int)x["base"]!)).ToList();
        int off = 0, len = 0, baseAddr = 0; string region = "";
        int acc = 0;
        foreach (var (name, size, b) in layout)
        {
            if (ramRegion != null ? name == ramRegion && len == 0 : size == theirs.RamSize && len == 0)
            {
                off = acc; len = Math.Min(size, theirs.RamSize); baseAddr = b;
                region = size == len ? name : name + $" (first {len} bytes)";
            }
            acc += size;
        }
        if (len == 0 && acc == theirs.RamSize) { off = 0; len = acc; region = string.Join('+', layout.Select(l => l.Item1)); baseAddr = layout[0].Item3; }
        if (len == 0)
        {
            var big = layout.OrderByDescending(l => l.Item2).First();
            off = layout.TakeWhile(l => l != big).Sum(l => l.Item2);
            len = Math.Min(big.Item2, theirs.RamSize); region = big.Item1 + $" (first {len} bytes; sizes differ)"; baseAddr = big.Item3;
        }
        o["region"] = region;
        using var fo = File.OpenRead(Path.Combine(ours.Dir, "ram.bin"));
        using var ft = File.OpenRead(Path.Combine(theirs.Dir, "ram.bin"));
        var bo = new byte[ours.RamSize]; var bt = new byte[theirs.RamSize];
        // byte order: 16-bit swapped (big-endian CPUs kept in host order by some cores) if that matches better at the end
        bool swap = false;
        {
            ours.Ram(fo, n - 1, bo); theirs.Ram(ft, n - 1, bt);
            int same = 0, swapped = 0;
            for (int i = 0; i + 1 < len; i += 2)
            {
                same += (bo[off + i] == bt[i] ? 1 : 0) + (bo[off + i + 1] == bt[i + 1] ? 1 : 0);
                swapped += (bo[off + i] == bt[i + 1] ? 1 : 0) + (bo[off + i + 1] == bt[i] ? 1 : 0);
            }
            swap = swapped > same * 1.2;
        }
        o["byteSwapped"] = swap;
        int block = Math.Max(16, len / 2048);
        int blocks = (len + block - 1) / block;
        uint[][] Hashes(Capture c, FileStream fs, byte[] buf, int start, bool sw)
        {
            var all = new uint[n][];
            for (int f = 0; f < n; f++)
            {
                c.Ram(fs, f, buf);
                var h = new uint[blocks];
                for (int k = 0; k < blocks; k++)
                {
                    uint x = 2166136261;
                    for (int i = k * block; i < Math.Min(len, (k + 1) * block); i++)
                        x = (x ^ buf[start + (sw ? i ^ 1 : i)]) * 16777619;
                    h[k] = x;
                }
                all[f] = h;
            }
            return all;
        }
        var ho = Hashes(ours, fo, bo, off, false);
        var ht = Hashes(theirs, ft, bt, 0, swap && len % 2 == 0);
        double Sim(int f, int k)
        {
            int same = 0;
            for (int i = 0; i < blocks; i++) if (ho[f][i] == ht[f + k][i]) same++;
            return same / (double)blocks;
        }
        int kr = BestOffset(n, window, Sim, 2);
        int equal = 0, firstEqual = -1; double total = 0; int counted = 0;
        for (int f = 0; f < n; f++)
        {
            if (f + kr < 0 || f + kr >= n) continue;
            double s = Sim(f, kr);
            total += s; counted++;
            if (s == 1) { equal++; if (firstEqual < 0) firstEqual = f; }
            else if (firstEqual >= 0 && divergence < 0) divergence = f;
        }
        o["offset"] = kr; o["blockSize"] = block;
        o["similarity"] = R(counted == 0 ? 0 : total / counted);
        o["framesIdentical"] = equal; o["firstIdentical"] = firstEqual; o["firstDivergence"] = divergence;
        int at = divergence >= 0 ? divergence : firstEqual < 0 ? n / 2 : -1;
        if (at >= 0 && at + kr >= 0 && at + kr < n)
        {
            ours.Ram(fo, at, bo); theirs.Ram(ft, at + kr, bt);
            var diffs = new JsonArray();
            int total2 = 0;
            for (int i = 0; i < len; i++)
            {
                byte vo = bo[off + i], vt = bt[swap ? i ^ 1 : i];
                if (vo == vt) continue;
                if (total2++ < 24) diffs.Add(FormattableString.Invariant($"{baseAddr + i:X}: {vo:X2} vs {vt:X2}"));
            }
            o["diffFrame"] = at; o["diffBytes"] = total2; o["diffs"] = diffs;
        }
        return o;
    }

    static JsonObject AudioCompare(Capture ours, Capture theirs, int kv)
    {
        var a = LrMetrics.Mono16k(ours.Audio, ours.Rate);
        var b = LrMetrics.Mono16k(theirs.Audio, theirs.Rate);
        int shift = (int)Math.Round(kv * LrMetrics.AudioRate / Math.Max(1, theirs.Fps));
        if (shift > 0) b = b.Length > shift ? b[shift..] : [];
        else if (shift < 0) a = a.Length > -shift ? a[(-shift)..] : [];
        int secs = Math.Min(a.Length, b.Length) / LrMetrics.AudioRate;
        var sims = new JsonArray();
        var list = new List<double>();
        double ra = 0, rb = 0;
        for (int s = 0; s < secs; s++)
        {
            var sa = a.AsSpan(s * LrMetrics.AudioRate, LrMetrics.AudioRate);
            var sb = b.AsSpan(s * LrMetrics.AudioRate, LrMetrics.AudioRate);
            double xa = LrMetrics.Rms(sa), xb = LrMetrics.Rms(sb);
            ra += xa; rb += xb;
            double v = LrMetrics.SpectrumSimilarity(LrMetrics.Bands64(sa), LrMetrics.Bands64(sb), xa, xb);
            list.Add(v); sims.Add(R(v));
        }
        var (lag, corr) = LrMetrics.EnvelopeLag(a, b, 50);
        return new JsonObject
        {
            ["seconds"] = secs, ["similarityMean"] = R(list.DefaultIfEmpty(0).Average()), ["similarityMin"] = R(list.DefaultIfEmpty(0).Min()),
            ["perSecond"] = sims, ["loudnessRatio"] = R(rb > 0 ? ra / rb : ra > 0 ? 99 : 1), ["envelopeLagMs"] = lag * 10, ["envelopeCorr"] = R(corr),
            ["samples"] = $"{ours.Audio.Length / 2} at {ours.Rate} Hz vs {theirs.Audio.Length / 2} at {theirs.Rate} Hz",
        };
    }

    static void SideBySide(byte[] a, int wa, int ha, byte[] b, int wb, int hb, string path)
    {
        int h = Math.Max(ha, hb);
        int wa2 = wa * h / ha, wb2 = wb * h / hb;
        int w = wa2 + wb2 + wa2 + 8;
        var o = new uint[w * h];
        Array.Fill(o, 0xFF202020);
        uint Px(byte[] s, int sw, int x, int y) { int p = (y * sw + x) * 3; return 0xFF000000 | (uint)s[p] << 16 | (uint)s[p + 1] << 8 | s[p + 2]; }
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < wa2; x++) o[y * w + x] = Px(a, wa, x * wa / wa2, y * ha / h);
            for (int x = 0; x < wb2; x++) o[y * w + wa2 + 4 + x] = Px(b, wb, x * wb / wb2, y * hb / h);
            for (int x = 0; x < wa2; x++)
            {
                uint p = Px(a, wa, x * wa / wa2, y * ha / h), q = Px(b, wb, x * wb / wa2, y * hb / h);
                int d = Math.Abs((int)(p >> 16 & 255) - (int)(q >> 16 & 255)) + Math.Abs((int)(p >> 8 & 255) - (int)(q >> 8 & 255)) + Math.Abs((int)(p & 255) - (int)(q & 255));
                uint v = (uint)Math.Min(255, d * 2);
                o[y * w + wa2 + wb2 + 8 + x] = 0xFF000000 | v << 16 | v << 8 | v;
            }
        }
        CompatTest.Png.Save(o, path, w, h);
    }

    static JsonObject Finish(JsonObject res, string outDir)
    {
        string safe = Safe((string)res["title"]!);
        File.WriteAllText(Path.Combine(outDir, safe + ".json"), res.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.WriteAllText(Path.Combine(outDir, safe + ".md"), Markdown(res));
        return res;
    }

    static string Summary(JsonObject r) =>
        r["video"] is { } v ? FormattableString.Invariant($"ssim {(double)v["ssimMean"]!:F3} (offset {v["offset"]}), ram {r["ram"]?["similarity"] ?? "-"}, audio {r["audio"]?["similarityMean"] ?? "-"}")
        : (string?)r["error"] ?? "";

    static string Markdown(JsonObject r)
    {
        var sb = new StringBuilder($"# {r["title"]}\n\nStatus: **{r["status"]}** against {r["reference"]}\n\n");
        if (r["error"] != null) return sb.Append($"Error: {r["error"]}\n").ToString();
        sb.Append($"- picture: {r["size"]}, {r["fps"]} fps\n");
        var v = r["video"]!; var ram = r["ram"]!; var au = r["audio"]!;
        sb.Append($"- video: offset {v["offset"]} frames, reference picture shifted by {v["shift"]} (160x120 pixels), SSIM mean {v["ssimMean"]} min {v["ssimMin"]}, {v["framesAbove95"]} of frames >= 0.95, first below 0.90 at frame {v["firstDivergence"]}; sampled same-size frames {v["sampledSameSize"]}, exact {v["sampledExact"]}, exact up to palette {v["sampledPaletteExact"]}\n");
        sb.Append($"- RAM: {ram["region"]} vs {ram["refSource"]} ({ram["refSize"]} bytes){(ram["byteSwapped"] is { } bs && (bool)bs ? ", 16-bit swapped" : "")}, offset {ram["offset"]}, similarity {ram["similarity"]}, identical frames {ram["framesIdentical"]} (first {ram["firstIdentical"]}), first divergence {ram["firstDivergence"]}\n");
        if (ram["diffs"] is JsonArray d && d.Count > 0) sb.Append($"  - frame {ram["diffFrame"]}: {ram["diffBytes"]} bytes differ (ours vs reference): {string.Join(", ", d.Select(x => (string?)x))}\n");
        sb.Append($"- audio: {au["seconds"]} s, spectral similarity mean {au["similarityMean"]} min {au["similarityMin"]}, loudness ratio {au["loudnessRatio"]}, envelope lag {au["envelopeLagMs"]} ms ({au["samples"]})\n");
        foreach (var img in r["images"]?.AsArray() ?? []) sb.Append($"- ![]({Path.GetFileName((string)img!)})\n");
        return sb.ToString();
    }

    /// <summary>The site's data for a set; verdicts and notes already in the file stay with their titles, and the set's triage list stays.</summary>
    static void WriteSet(LrSystem sys, List<JsonObject> results, string sysOut, string? jsonDir, int frames, int window, string dll)
    {
        var titles = new JsonArray();
        foreach (var r in results)
        {
            var t = new JsonObject { ["title"] = r["title"]?.DeepClone(), ["status"] = r["status"]?.DeepClone() };
            if (r["video"] is { } v) { t["ssim"] = v["ssimMean"]?.DeepClone(); t["videoOffset"] = v["offset"]?.DeepClone(); t["videoDivergence"] = v["firstDivergence"]?.DeepClone(); }
            if (r["ram"] is { } m) { t["ram"] = m["similarity"]?.DeepClone(); t["ramIdentical"] = m["framesIdentical"]?.DeepClone(); t["ramDivergence"] = m["firstDivergence"]?.DeepClone(); }
            if (r["audio"] is { } au) t["audio"] = au["similarityMean"]?.DeepClone();
            if (r["error"] is { } e) t["error"] = e.DeepClone();
            titles.Add(t);
        }
        var set = new JsonObject
        {
            ["set"] = sys.Id, ["name"] = sys.Name, ["date"] = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["tool"] = $"NesTest lrcompare, {frames} frames per game from power-on, compat-sweep input, offsets searched within ±{window} frames",
            ["reference"] = results.Select(r => (string?)r["reference"]).FirstOrDefault(x => x != null && x.Trim().Length > 0) ?? Path.GetFileNameWithoutExtension(dll),
            ["sample"] = results.Count, ["titles"] = titles,
        };
        File.WriteAllText(Path.Combine(sysOut, "summary.json"), set.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        if (jsonDir == null) return;
        Directory.CreateDirectory(jsonDir);
        string path = Path.Combine(jsonDir, sys.Id + ".json");
        var oldSet = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null;
        if (oldSet?["triage"] is JsonArray triage) set["triage"] = triage.DeepClone(); // the set's findings, written by hand after a look
        if (oldSet?["titles"] is JsonArray old)
            foreach (var t in titles.OfType<JsonObject>())
                if (old.OfType<JsonObject>().FirstOrDefault(x => (string?)x["title"] == (string?)t["title"]) is { } prev)
                    foreach (var k in new[] { "verdict", "note" })
                        if (prev[k] != null) t[k] = prev[k]!.DeepClone();
        File.WriteAllText(path, set.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }
}
