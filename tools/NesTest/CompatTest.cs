using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using GbCore;
using NesCore;
using NesCore.Systems;

/// <summary>
/// Compatibility sweep over a ROM library (NES, Game Boy / Color, SG-1000, Master System, Game Gear, Mega Drive, PC Engine / SuperGrafx; the system comes from the file or the zip's entry):
///   NesTest compat &lt;dir-or-rom&gt;... [--seconds S | --frames N] [--jobs N] [--shots dir] [--csv out.csv] [--md out.md] [--json dir] [--replace] [--recursive] [--no-layers]
/// Sega CD discs (.cue, .chd) run with the built-in BIOS, or with --mcdbios &lt;dir&gt; the user's originals from that folder.
/// The Sega CD boot ROMs (bios_CD_U/E/J.bin, McdBios.FileNames) and the folders named BIOS / BIOS Files are not games and are not run.
/// Each ROM runs headless for S emulated seconds (default 60; --frames sets a frame count instead) with a scripted "press Start /
/// A now and then, then walk right" input, in parallel (at most --jobs workers, NES_TEST_THREADS caps it). Game Boy games run on
/// the model their header asks for (Auto). Statuses, worst first:
///   loadfail (bad file), unsupported (mapper / cartridge type not emulated), exception, jam (NES CPU jam opcode), lock (Game Boy
///   undefined opcode), hang (Game Boy HALT with no interrupt enabled, or STOP that never wakes, for the last 5 s), blank (one
///   colour on every sampled frame), blank-end (one colour for the last 10 s or more; shorter is a fade and passes), frozen (picture unchanged from the 10 s mark to the end
///   although the script kept pressing buttons), audio-nan (NaN or infinite samples), audio-clip (over 1% of samples clipped), then the hidden-layer
///   check's cutout, hidden-layer and layer-missing (LayerCheck.cs; on for every core with a layer report, sampled every fourth
///   frame; --no-layers turns it off), ok; for the Commodore machines also basic-error, basic-ready and utility (CompatTest.Cbm.cs).
/// With --shots, writes a PNG of the final frame per ROM. --csv writes one row per ROM, --md a summary with the titles per status, --json the documentation site's
/// compatibility data, one file per system (docs/site/data/compat, see CompatJson.cs), and the priority-mode log
/// next to it (docs/site/data/modes, LayerModes.cs).
/// </summary>
static partial class CompatTest
{
    internal sealed record Result(string Rom, string System, string Hw, uint Crc, int Mapper, string Status, string Detail, int Colors,
        double Coverage, int LastChange, int Frames, long Samples, long Nan, long Clips, float Peak, double Secs, LayerCheck? Layers = null);

    /// <summary>A cue sheet's FILE line: the track file's name (quoted or not), then its type.</summary>
    static readonly System.Text.RegularExpressions.Regex CueFileLine = new(@"^\s*FILE\s+""?([^""]+?)""?\s+\S+\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>Statuses in report order (worst first).</summary>
    static readonly string[] Order = ["loadfail", "unsupported", "exception", "jam", "lock", "hang", "basic-error", "blank", "blank-end", "frozen", "audio-nan", "audio-clip", "cutout", "hidden-layer", "layer-missing", "ok", "utility", "firmware"];

    public static int Run(string[] a)
    {
        int frames = 0; double seconds = 60; string? shots = null, csv = null, md = null, json = null; bool recursive = false, replace = false; int jobs = Limits.MaxThreads;
        var inputs = new List<string>();
        SetMcdBios("builtin");
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--seconds": seconds = double.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--shots": shots = a[++i]; break;
                case "--csv": csv = a[++i]; break;
                case "--md": md = a[++i]; break;
                case "--json": json = a[++i]; break;
                case "--jobs": jobs = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--recursive": recursive = true; break;
                case "--no-layers": LayerCheck.Disabled = true; break; // the hidden-layer check off (speed comparisons)
                case "--replace": replace = true; break;
                case "--mcdbios": SetMcdBios(a[++i]); break;
                default:
                    if (a[i].StartsWith('@')) inputs.AddRange(File.ReadAllLines(a[i][1..]).Where(l => l.Length > 0)); // @list.txt = one ROM path per line
                    else inputs.Add(a[i]);
                    break;
            }
        }
        CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id); // the platforms built in from source, registered as the apps do
        var roms = new List<string>();
        foreach (var p in inputs)
        {
            if (File.Exists(p)) { roms.Add(p); continue; }
            foreach (var f in FilesOf(p, recursive))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext is ".cue" or ".chd" or ".nes" or ".zip" or ".fds" or ".unf" or ".gb" or ".gbc" or ".sms" or ".gg" or ".sg" or ".sc" or ".mk3" or ".md" or ".gen" or ".smd" or ".bin" or ".32x" or ".pce" or ".sgx" or ".vb" || Platforms.PluginExtensions.Contains(ext)) roms.Add(f);
            }
        }
        // a BIOS file is a .bin that would run as a Mega Drive game: it is firmware, and it is not swept (it would replace md.json)
        roms.RemoveAll(IsBiosFile);
        // the track files a cue sheet names are the sheet's disc, not games of their own (a Sega CD .bin would run as Mega Drive)
        var tracks = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var cue in roms.Where(r => Path.GetExtension(r).Equals(".cue", StringComparison.OrdinalIgnoreCase)))
            try
            {
                foreach (var line in File.ReadLines(cue))
                    if (CueFileLine.Match(line) is { Success: true } m) tracks.Add(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(cue)!, m.Groups[1].Value)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // an unreadable sheet is swept as it is: it fails there, with its reason
        roms.RemoveAll(r => tracks.Contains(Path.GetFullPath(r)));
        roms.Sort(StringComparer.OrdinalIgnoreCase);
        if (shots != null) Directory.CreateDirectory(shots);
        Console.WriteLine($"compat: {roms.Count} ROMs, {(frames > 0 ? frames + " frames" : seconds + " s")} each, {Limits.Jobs(jobs)} workers");

        var results = new ConcurrentBag<Result>();
        int done = 0;
        var sw = Stopwatch.StartNew();
        Limits.ForEach(roms, jobs, rom =>
        {
            var r = RunOne(rom, frames, seconds, shots);
            results.Add(r);
            int n = Interlocked.Increment(ref done);
            if (r.Status != "ok" || n % 50 == 0)
                lock (results) Console.WriteLine($"[{n}/{roms.Count}] {r.Status,-11} {r.System,-3} m{r.Mapper,-3} {Path.GetFileName(rom)} {r.Detail}");
        });

        var list = results.OrderBy(r => r.Rom, StringComparer.OrdinalIgnoreCase).ToList();
        if (csv != null)
        {
            var sb = new StringBuilder("rom,system,hw,crc32,mapper,status,detail,colors,coverage,lastchange,frames,samples,nan,clips,peak,secs\n");
            foreach (var r in list)
                sb.Append(FormattableString.Invariant($"\"{Path.GetFileName(r.Rom).Replace("\"", "\"\"")}\",{r.System},{r.Hw},{r.Crc:X8},{r.Mapper},{r.Status},\"{r.Detail.Replace("\"", "\"\"")}\",{r.Colors},{r.Coverage:F3},{r.LastChange},{r.Frames},{r.Samples},{r.Nan},{r.Clips},{r.Peak:F3},{r.Secs:F1}\n"));
            File.WriteAllText(csv, sb.ToString());
        }
        if (md != null) File.WriteAllText(md, Markdown(list, sw.Elapsed));
        bool jsonWritten = true;
        string tool = FormattableString.Invariant($"NesTest compat, {(frames > 0 ? frames + " frames" : seconds + " s")} per game, scripted input");
        if (json != null) { jsonWritten = CompatJson.WriteSystems(json, list, tool, replace); LayerModes.WriteSystems(json, list, tool); }
        Console.WriteLine();
        foreach (var sys in list.GroupBy(r => r.System).OrderBy(g => g.Key))
        {
            Console.WriteLine($"{sys.Key}: {sys.Count()} ROMs");
            foreach (var g in sys.GroupBy(r => r.Status).OrderBy(g => Array.IndexOf(Order, g.Key)))
                Console.WriteLine($"  {g.Key,-11} {g.Count()}");
        }
        var unsup = list.Where(r => r.Status == "unsupported").GroupBy(r => (r.System, r.Mapper)).OrderByDescending(g => g.Count()).ToList();
        if (unsup.Count > 0)
            Console.WriteLine("unsupported: " + string.Join(", ", unsup.Select(g => $"{g.Key.System} {(g.Key.System is "NES" or "FDS" ? g.Key.Mapper.ToString() : "0x" + g.Key.Mapper.ToString("X2"))} (x{g.Count()})")));
        Console.WriteLine($"compat: {list.Count} ROMs in {sw.Elapsed.TotalMinutes:F1} min");
        return jsonWritten ? 0 : 1;
    }

    /// <summary>The files of a folder, and with <paramref name="recursive"/> those of its subfolders, except the BIOS folders: a Sega CD
    /// collection keeps the boot ROMs in one.</summary>
    static IEnumerable<string> FilesOf(string dir, bool recursive)
    {
        foreach (var f in Directory.EnumerateFiles(dir)) yield return f;
        if (!recursive) yield break;
        foreach (var sub in Directory.EnumerateDirectories(dir))
            if (!IsBiosFolder(sub))
                foreach (var f in FilesOf(sub, true)) yield return f;
    }

    /// <summary>A Sega CD boot ROM by the names the finder looks for (bios_CD_U.bin and the others, <see cref="MdCore.McdBios.FileNames"/>).</summary>
    internal static bool IsBiosFile(string path) =>
        MdCore.McdBios.FileNames.Any(names => names.Contains(Path.GetFileName(path), StringComparer.OrdinalIgnoreCase));

    /// <summary>A folder of firmware, not games: named BIOS or BIOS Files (in any case, with spaces, _ or - ignored), or named for a boot ROM.</summary>
    static bool IsBiosFolder(string dir)
    {
        string name = Path.GetFileName(dir);
        string key = name.Replace(" ", "").Replace("_", "").Replace("-", "").ToLowerInvariant();
        return key is "bios" or "biosfiles" || IsBiosFile(name);
    }

    static string Markdown(List<Result> list, TimeSpan took)
    {
        var sb = new StringBuilder("# Compatibility sweep\n\n");
        sb.Append($"{list.Count} ROMs, {took.TotalMinutes:F0} min. Statuses are explained in `tools/NesTest/CompatTest.cs`.\n\n| System | ROMs | " + string.Join(" | ", Order) + " |\n|---|---|" + string.Concat(Order.Select(_ => "---|")) + "\n");
        foreach (var sys in list.GroupBy(r => r.System).OrderBy(g => g.Key))
            sb.Append($"| {sys.Key} | {sys.Count()} | " + string.Join(" | ", Order.Select(o => sys.Count(r => r.Status == o))) + " |\n");
        foreach (var sys in list.GroupBy(r => r.System).OrderBy(g => g.Key))
            foreach (var g in sys.Where(r => r.Status != "ok").GroupBy(r => r.Status).OrderBy(g => Array.IndexOf(Order, g.Key)))
            {
                sb.Append($"\n## {sys.Key}: {g.Key} ({g.Count()})\n\n");
                foreach (var r in g) sb.Append($"- {Path.GetFileNameWithoutExtension(r.Rom)} ({r.Hw}{(r.Mapper >= 0 ? (r.System is "NES" or "FDS" ? $", mapper {r.Mapper}" : $", type 0x{r.Mapper:X2}") : "")}){(r.Detail.Length > 0 ? ": " + r.Detail : "")}\n");
            }
        return sb.ToString();
    }

    /// <summary>The compat sweep's scripted pad input for frame <paramref name="f"/>: Start taps, A taps, then walk right.</summary>
    internal static byte ScriptedInput(int f)
    {
        byte b = 0;
        int t = f % 600;
        if (f >= 240 && t is >= 0 and < 8) b |= Controller.Start;
        if (f >= 240 && t is >= 300 and < 308) b |= Controller.A;
        if (f >= 900 && t is >= 100 and < 260) b |= Controller.Right;
        return b;
    }

    /// <summary>jamtrace &lt;rom&gt; &lt;jamFrame&gt; [n]: replays the compat input and prints the last n (default 80) instructions before the CPU jams in that frame.</summary>
    public static int JamTrace(string[] a)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, a[1]));
        int jf = int.Parse(a[2]), n = a.Length > 3 ? int.Parse(a[3]) : 80;
        for (int f = 0; f < jf; f++) { nes.Pads[0].Buttons = ScriptedInput(f); nes.RunFrame(); }
        nes.Pads[0].Buttons = ScriptedInput(jf);
        var ring = new Queue<string>();
        long fc = nes.Ppu.FrameCount;
        var c = nes.Cpu;
        bool brk = a.Length > 4 && a[4] == "brk"; // stop at the first BRK opcode, scanning up to 400 frames from jf
        long fc0 = fc, endFc = brk ? fc + 400 : fc + 1;
        while (!c.Jammed && fc < endFc &&!(brk && nes.Peek(c.PC) == 0 && ring.Count > 0))
        {
            ring.Enqueue($"{c.PC:X4}  {Disassembler.Disassemble(nes.Peek, c.PC, out _),-14} A:{c.A:X2} X:{c.X:X2} Y:{c.Y:X2} P:{c.P:X2} SP:{c.SP:X2} PPU:{nes.Ppu.Scanline,3},{nes.Ppu.Dot,3} CYC:{nes.CycleCount}");
            if (ring.Count > n) ring.Dequeue();
            c.Step();
            if (nes.Ppu.FrameCount != fc) { fc = nes.Ppu.FrameCount; nes.Pads[0].Buttons = ScriptedInput(jf + (int)(fc - fc0)); }
        }
        foreach (var l in ring) Console.WriteLine(l);
        Console.WriteLine(c.Jammed ? "JAMMED" : "no jam");
        for (var t = nes.Cart!.Mapper.GetType(); t != null; t = t.BaseType)
        {
            if (t.GetField("PrgMap", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)?.GetValue(nes.Cart.Mapper) is int[] pm)
            { Console.WriteLine("PrgMap(8K banks)=" + string.Join(' ', pm.Select(x => (x / 0x2000).ToString()))); break; }
        }
        Console.WriteLine($"PC={c.PC:X4} SP={c.SP:X2} stack[SP+1..+8]={string.Join(' ', Enumerable.Range(1, 8).Select(i => nes.Peek((ushort)(0x100 + ((c.SP + i) & 0xFF))).ToString("X2")))}");
        return 0;
    }

    /// <summary>Per-run measurements shared by both systems.</summary>
    internal sealed class Probe
    {
        readonly float[] _buf = new float[16384];
        uint _lastHash; bool _any;
        /// <summary>Frame of the last picture change; 1 or 2 = one colour / more on any sampled frame; frames run.</summary>
        public int LastChange, MaxColors, Frame;
        public long Samples, Nan, Clips;
        public float Peak;

        /// <summary>After each frame: picture hash (last change), colours every 30 frames, audio drained and checked.</summary>
        public void After(uint[] fb, int len, Func<float[], int> read, bool countClips)
        {
            uint h = Hash(fb, len);
            if (!_any || h != _lastHash) { _lastHash = h; _any = true; LastChange = Frame; }
            if (Frame % 30 == 0 && MaxColors < 2) MaxColors = Math.Max(MaxColors, AllOneColour(fb, len) ? 1 : 2);
            int n;
            while ((n = read(_buf)) > 0)
            {
                Samples += n;
                for (int i = 0; i < n; i++)
                {
                    float s = _buf[i];
                    if (!float.IsFinite(s)) { Nan++; continue; }
                    float m = Math.Abs(s);
                    if (m > Peak) Peak = m;
                    if (countClips && m > 1f) Clips++;
                }
            }
            Frame++;
        }
    }

    /// <summary>Test switch for layertest: SuperGrafx games mix the VPC priority settings as sgxtech.txt has them.</summary>
    internal static bool DocumentedVpcOrder;

    internal static Result RunOne(string rom, int frames, double seconds, string? shots)
    {
        var sw = Stopwatch.StartNew();
        ConsoleSystem sys;
        try { sys = RomFiles.Detect(rom); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return new Result(rom, "?", "", 0, -1, "loadfail", ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }
        if (sys == ConsoleSystem.SegaCd) return RunSegaCd(rom, frames, seconds, shots, sw);
        if (sys == ConsoleSystem.PcEngineCd) return RunPceCd(rom, frames, seconds, shots, sw);
        if (RomFiles.IsSega8(sys)) return RunSms(rom, sys, frames, seconds, shots, sw);
        if (RomFiles.IsMegaDriveFamily(sys)) return RunMd(rom, frames, seconds, shots, sw);
        if (RomFiles.IsPcEngineFamily(sys)) return RunPce(rom, frames, seconds, shots, sw);
        // a "[BIOS]" zip of the Commodore sets is a KERNAL, BASIC or drive ROM: firmware for the machines, not a program to run
        if (RomFiles.IsCommodore(sys) && Path.GetFileName(rom).StartsWith("[BIOS]", StringComparison.Ordinal))
            return new Result(rom, sys == ConsoleSystem.Vic20 ? "VIC20" : "C64", "", 0, -1, "firmware", "firmware dump (KERNAL, BASIC or drive ROM), not a program", 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds);
        if (RomFiles.IsCommodore(sys)) return RunCbm(rom, frames, seconds, shots, sw);
        if (sys == ConsoleSystem.VirtualBoy) return RunVb(rom, frames, seconds, shots, sw);
        if (sys == ConsoleSystem.Atari8Bit) return RunA8(rom, frames, seconds, shots, sw);
        if (RomFiles.IsMsx(sys)) return RunMsx(rom, frames, seconds, shots, sw);
        if (Platforms.Find(sys) is { Platform: not null } plugin) return RunPlugin(rom, plugin, frames, seconds, shots, sw);
        return RomFiles.IsGameBoy(sys) ? RunGb(rom, frames, seconds, shots, sw) : RunNes(rom, frames, seconds, shots, sw);
    }

    static Result RunNes(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        var nes = new Nes();
        Cartridge cart;
        try { cart = Cartridge.Load(nes, rom); nes.LoadCartridge(cart); }
        catch (NotSupportedException ex)
        {
            int m = -1;
            var parts = ex.Message.Split(' ');
            if (parts.Length > 1) _ = int.TryParse(parts[1], out m);
            return new Result(rom, "NES", "", 0, m, "unsupported", ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds);
        }
        catch (Exception ex) { return new Result(rom, "NES", "", 0, -1, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }

        int mapper = cart.MapperNumber;
        string hw = cart.Region.ToString();
        if (frames <= 0) frames = (int)Math.Round(seconds * nes.FrameRate);
        var layers = LayerCheck.For(nes);
        var p = new Probe();
        string status = "ok", detail = "";
        // the header's devices (the Zapper, the Hyper Shot, the mahjong controller...), as Choose devices by the game does in the apps
        if (InputConfig.FromHeader(cart.DefaultInputDevice) is { } cfg) nes.InputConfig = cfg;
        var start = NesSweepNotes.TryGetValue(Path.GetFileNameWithoutExtension(rom), out var note) ? note.Start : null;
        try
        {
            for (int f = 0; f < frames; f++)
            {
                var input = new PortInput { Pad1 = ScriptedInput(f) };
                start?.Invoke(f, nes, ref input);
                nes.ApplyInput(input);
                layers?.Before();
                nes.RunFrame();
                layers?.After();
                p.After(nes.Ppu.FrameBuffer, nes.Ppu.FrameBuffer.Length, nes.Apu.ReadSamples, false);
                if (nes.Cpu.Jammed) { status = "jam"; detail = $"CPU jammed at frame {f} PC=${nes.Cpu.PC:X4}"; break; }
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        p.Clips += nes.Apu.TakeClips();
        return Finish(rom, cart.IsFds ? "FDS" : "NES", hw, cart.Crc, mapper, status, detail, nes.Ppu.FrameBuffer, 256, 240, p, frames, shots, sw, layers);
    }

    static Result RunGb(string rom, int frames, double seconds, string? shots, Stopwatch sw)
    {
        var gb = new GameBoy { RequestedModel = GbModel.Auto };
        string sysName = "GB";
        int type = -1;
        try
        {
            var file = GbRomFile.Read(File.ReadAllBytes(rom), rom);
            if (file.Image.Length >= 0x150) type = file.Image[0x147];
            if (RomFiles.SystemOfName(file.Name) == ConsoleSystem.GameBoyColor) sysName = "GBC";
            gb.Load(file.Image, null);
        }
        catch (InvalidDataException ex) when (ex.Message.StartsWith("Unsupported", StringComparison.Ordinal))
        {
            return new Result(rom, sysName, "", 0, type, "unsupported", ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds);
        }
        catch (Exception ex) { return new Result(rom, sysName, "", 0, type, "loadfail", ex.GetType().Name + ": " + ex.Message, 0, 0, 0, 0, 0, 0, 0, 0, sw.Elapsed.TotalSeconds); }

        string hw = gb.IsCgbHardware ? (gb.CgbMode ? "CGB" : "CGB-compat") : "DMG";
        if (frames <= 0) frames = (int)Math.Round(seconds * GameBoy.FrameRate);
        var layers = LayerCheck.For(gb);
        var p = new Probe();
        string status = "ok", detail = "";
        int stuckSince = -1; string stuckWhy = "";
        try
        {
            for (int f = 0; f < frames; f++)
            {
                gb.SetButtons(ScriptedInput(f));
                layers?.Before();
                gb.RunFrame();
                layers?.After();
                p.After(gb.FrameBuffer, GameBoy.ScreenWidth * GameBoy.ScreenHeight, gb.ReadSamples, true);
                if (gb.Cpu.Locked) { status = "lock"; detail = $"undefined opcode locked the CPU at frame {f} PC=${gb.Cpu.PC:X4}"; break; }
                string? why = gb.Cpu.Halted && (gb.IE & 0x1F) == 0 ? "HALT with IE=0" : gb.Cpu.Stopped ? "STOP" : null;
                if (why == null) stuckSince = -1;
                else if (stuckSince < 0) { stuckSince = f; stuckWhy = why; }
            }
        }
        catch (Exception ex) { status = "exception"; detail = ex.GetType().Name + ": " + ex.Message; }
        if (status == "ok" && stuckSince >= 0 && frames - stuckSince >= 300) { status = "hang"; detail = $"{stuckWhy} since frame {stuckSince} PC=${gb.Cpu.PC:X4}"; }
        if (!gb.Ppu.LcdOn) detail = (detail + " LCD off at end").Trim();
        return Finish(rom, sysName, hw, gb.RomCrc, type, status, detail, gb.FrameBuffer, GameBoy.ScreenWidth, GameBoy.ScreenHeight, p, frames, shots, sw, layers);
    }

    internal static Result Finish(string rom, string sys, string hw, uint crc, int mapper, string status, string detail, uint[] fb, int w, int h, Probe p,
        int frames, string? shots, Stopwatch sw, LayerCheck? layers = null)
    {
        int len = w * h;
        var counts = new Dictionary<uint, int>();
        for (int i = 0; i < len; i++) { counts.TryGetValue(fb[i], out int n); counts[fb[i]] = n + 1; }
        double coverage = 1.0 - counts.Values.Max() / (double)len;
        if (status == "ok")
        {
            int stillFrom = p.LastChange;
            if (p.MaxColors <= 1 && counts.Count <= 1) { status = "blank"; detail = ("never more than one colour " + detail).Trim(); }
            else if (counts.Count <= 1 && stillFrom < frames - 600) { status = "blank-end"; detail = ($"one colour since frame {stillFrom} " + detail).Trim(); }
            else if (counts.Count <= 1) detail = ($"one colour for the last {frames - stillFrom} frames (a fade) " + detail).Trim();
            else if (stillFrom < Math.Min(600, frames / 2)) { status = "frozen"; detail = ($"picture unchanged since frame {stillFrom} " + detail).Trim(); }
            else if (p.Nan > 0) { status = "audio-nan"; detail = $"{p.Nan} non-finite samples"; }
            else if (p.Samples > 0 && p.Clips > p.Samples / 100) { status = "audio-clip"; detail = $"{p.Clips} of {p.Samples} samples clipped"; }
        }
        if (layers != null)
        {
            // the picture's layers: a game that runs and draws can still hide a layer or cut holes in its sprites (less the flags
            // looked at by eye for this game)
            layers.Title ??= Path.GetFileNameWithoutExtension(rom);
            var flags = layers.Flags();
            if (status == "ok" && LayerCheck.Kind(flags) is { } kind) status = kind;
            if (flags.Count > 0) detail = (detail + " " + string.Join("; ", flags)).Trim();
        }
        if (shots != null)
        {
            try { Png.Save(fb, Path.Combine(shots, Path.GetFileNameWithoutExtension(rom) + ".png"), w, h); }
            catch (IOException) { } // a screenshot is a convenience; the result stands without it
        }
        return new Result(rom, sys, hw, crc, mapper, status, detail, counts.Count, coverage, p.LastChange, p.Frame, p.Samples, p.Nan, p.Clips, p.Peak, sw.Elapsed.TotalSeconds, layers);
    }

    static uint Hash(uint[] fb, int len)
    {
        uint h = 2166136261;
        for (int i = 0; i < len; i++) h = (h ^ fb[i]) * 16777619;
        return h;
    }

    static bool AllOneColour(uint[] fb, int len)
    {
        for (int i = 1; i < len; i++) if (fb[i] != fb[0]) return false;
        return true;
    }

    internal static class Png
    {
        public static void Save(uint[] argb, string path, int w = 256, int h = 240)
        {
            var raw = new byte[h * (w * 3 + 1)];
            int o = 0;
            for (int y = 0; y < h; y++)
            {
                raw[o++] = 0;
                for (int x = 0; x < w; x++)
                {
                    uint c = argb[y * w + x];
                    raw[o++] = (byte)(c >> 16); raw[o++] = (byte)(c >> 8); raw[o++] = (byte)c;
                }
            }
            using var ms = new MemoryStream();
            using (var z = new ZLibStream(ms, CompressionLevel.Fastest, true)) z.Write(raw);
            using var fs = File.Create(path);
            fs.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A });
            var ihdr = new byte[13];
            BE(ihdr, 0, (uint)w); BE(ihdr, 4, (uint)h); ihdr[8] = 8; ihdr[9] = 2;
            Chunk(fs, "IHDR", ihdr); Chunk(fs, "IDAT", ms.ToArray()); Chunk(fs, "IEND", Array.Empty<byte>());
        }
        static void BE(byte[] b, int i, uint v) { b[i] = (byte)(v >> 24); b[i + 1] = (byte)(v >> 16); b[i + 2] = (byte)(v >> 8); b[i + 3] = (byte)v; }
        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; BE(len, 0, (uint)data.Length); s.Write(len);
            var td = new byte[4 + data.Length]; Encoding.ASCII.GetBytes(type).CopyTo(td, 0); data.CopyTo(td, 4);
            s.Write(td);
            var crc = new byte[4]; BE(crc, 0, Crc(td)); s.Write(crc);
        }
        static uint Crc(byte[] d)
        {
            uint c = 0xFFFFFFFF;
            foreach (var b in d) { c ^= b; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; }
            return ~c;
        }
    }
}
