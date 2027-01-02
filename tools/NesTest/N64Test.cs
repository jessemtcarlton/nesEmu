using System.Diagnostics;
using System.Globalization;
using N64Core;
using NesCore.Display;
using NesCore.Systems;

/// <summary>
/// n64test: the Nintendo 64 core (N64Core). Always, on small programs this test writes into memory itself (no Nintendo code):
/// the VR4300 (64-bit operations and their 32-bit sign extension, delay slots and branch-likely, exceptions, the TLB, the
/// FPU's rounding modes and FR mode), the RSP's vector unit against hand-worked cases, RDP pixels against hand-worked cases,
/// the DMA and interrupt timing, the joybus commands, the save-type detection, and a save-state round trip with determinism.
/// With cartridges (--rom file, any number, or --romdir folder with --list names): a bounded headless run of each that records
/// how far it gets (the picture, the RSP tasks, the RDP's frames) and the speed. Exit code 1 on any failure.
///   NesTest n64test [--part units|boot|async|sptrace|state|crash|sweep|all] [--rom file]... [--romdir dir --list a;b;c] [--frames N]
///                   [--shots dir] [--shotevery N] [--json file] [--press N] [--nocache] [--sync] [--skipipl3] [--notes file]
/// (--part sweep: every cartridge of --romdir, each in a child process, with the set's compatibility list: N64Test.Sweep.cs;
/// --part crash: where a cartridge first takes an address, bus or reserved-instruction exception: N64Test.Crash.cs)
/// (--press N: Start and A pressed in turn from frame N on; --nocache: the decode caches, the idle-loop skip, the RSP's SIMD and the RDP's fast pixel path off, for the speed comparison;
/// --sync: the RDP on the emulation thread; --part sptrace: the SP's DMAs, status and PC writes of the first frames (a diagnosis);
/// --part state: each cartridge's save-state size and the time to save and load it (the file, and the raw snapshot rewind,
/// run-ahead and rollback use), against the frame time, after --frames frames;
/// --part async: each cartridge run with the fast paths (the RDP worker and fast pixel path, SIMD, idle skip, decode caches) and without, every picture compared; --notes: what a person saw in the --shots pictures, "title&lt;TAB&gt;stage&lt;TAB&gt;what
/// was seen" per line)
/// </summary>
static partial class N64Test
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static int Run(string[] a)
    {
        string part = "all";
        var roms = new List<string>();
        string? romDir = null, shots = null, json = null, notes = null;
        var list = new List<string>();
        int frames = 1800, press = 0;
        bool noCache = false, sync = false, skipIpl3 = false;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part" when i + 1 < a.Length: part = a[++i]; break;
                case "--rom" when i + 1 < a.Length: roms.Add(a[++i]); break;
                case "--romdir" when i + 1 < a.Length: romDir = a[++i]; break;
                case "--list" when i + 1 < a.Length: list.AddRange(a[++i].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                case "--frames" when i + 1 < a.Length: frames = int.Parse(a[++i], Inv); break;
                case "--shots" when i + 1 < a.Length: shots = a[++i]; break;
                case "--json" when i + 1 < a.Length: json = a[++i]; break;
                case "--notes" when i + 1 < a.Length: notes = a[++i]; break;
                case "--press" when i + 1 < a.Length: press = int.Parse(a[++i], Inv); break;
                case "--nocache": noCache = true; break;
                case "--sync": sync = true; break;
                case "--skipipl3": skipIpl3 = true; break;
                case "--shotevery" when i + 1 < a.Length: _shotEvery = Math.Max(1, int.Parse(a[++i], Inv)); break;
                case "--grep" when i + 1 < a.Length: _traceGrep = a[++i]; break;
                case "--noexp": _noExpansion = true; break;
                case "--lines" when i + 1 < a.Length: _traceLines = Math.Max(1, int.Parse(a[++i], Inv)); break;
            }
        }
        if (part is "sweep" or "one") return SweepMain(part, a, roms, romDir, frames, press, shots, json, notes);
        if (romDir != null)
            foreach (var name in list)
            {
                var hit = Directory.EnumerateFiles(romDir).FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase));
                if (hit != null) roms.Add(hit);
                else Console.WriteLine($"SKIP  {name}: not in {romDir}");
            }
        if (part is "units" or "all") Units();
        if (part is "bootcmp") foreach (var rom in roms) BootCompare(rom);
        if (part is "crash")
        {
            int k = Array.IndexOf(a, "--codes");
            int[] codes = k > 0 && k + 1 < a.Length ? [.. a[k + 1].Split(',').Select(s => int.Parse(s, Inv))] : [4, 5, 6, 7, 9, 10];
            foreach (var rom in roms) Crash(rom, frames, press, codes);
        }
        if (part is "sptrace")
        {
            _tracePress = press;
            foreach (var rom in roms) SpTrace(rom, frames);
        }
        if (part is "state")
        {
            if (roms.Count > 0) foreach (var rom in roms) StateCost(rom, frames, press);
            else Console.WriteLine("SKIP  state cost: no cartridges (--rom file)");
        }
        if (part is "async")
        {
            if (roms.Count > 0) AsyncCompare(roms, frames, press);
            else Console.WriteLine("SKIP  async checks: no cartridges (--rom file)");
        }
        if (part is "boot" or "all")
        {
            if (roms.Count > 0) Boot(roms, frames, shots, json, press, noCache, sync, skipIpl3, notes);
            else Console.WriteLine("SKIP  boot checks: no cartridges (--rom file or --romdir dir --list names)");
        }
        Console.WriteLine(_fail == 0 ? "n64test: all passed" : $"n64test: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ boot checks on cartridges

    sealed record BootResult(string Title, string Code, string Cic, string Save, int Frames, int Pictures, int LastChange, double Fps,
        string Stage, string Reason, string Profile)
    {
        /// <summary>Frames the RSP ran in (the sweep classifies by these: <see cref="Classify"/>).</summary>
        public long RspFrames { get; init; }
        /// <summary>The RDP's SYNC_FULLs.</summary>
        public long RdpFrames { get; init; }
        /// <summary>The joybus pad reads.</summary>
        public long PadReads { get; init; }
        /// <summary>Frames the VI's guard ended (its line counter never wrapped).</summary>
        public long ForcedFrames { get; init; }
        /// <summary>The crash exceptions taken, "name xcount".</summary>
        public string Faults { get; init; } = "";
        /// <summary>An exception of the emulator itself that ended the run.</summary>
        public string Error { get; init; } = "";
        /// <summary>The header's name.</summary>
        public string Header { get; init; } = "";
    }

    /// <summary>Called every 60 frames of a cartridge's run (the sweep's child reports its progress to the parent's watchdog);
    /// when set, an emulator exception ends the run with its reason instead of ending the test.</summary>
    static Action<int>? _progress;

    /// <summary>A picture every this many frames in --shots (--shotevery; 300 by default).</summary>
    static int _shotEvery = 300;

    // --part sptrace's filter (--grep), its line limit (--lines) and the frame its Start and A presses begin (--press)
    static string? _traceGrep;
    static int _traceLines = 400, _tracePress;

    /// <summary>--noexp: the Expansion Pak out (4 MB of RDRAM).</summary>
    static bool _noExpansion;

    static void Boot(List<string> roms, int frames, string? shots, string? json, int press, bool noCache, bool sync, bool skipIpl3, string? notesPath)
    {
        var notes = new Dictionary<string, (string Stage, string Seen)>(StringComparer.OrdinalIgnoreCase);
        if (notesPath != null && File.Exists(notesPath))
            foreach (var line in File.ReadAllLines(notesPath))
            {
                var p = line.Split('\t');
                if (p.Length >= 3) notes[p[0]] = (p[1], p[2]);
            }
        var results = new List<BootResult>();
        foreach (var path in roms)
        {
            var r = BootOne(path, frames, shots, press, noCache, sync, skipIpl3);
            if (notes.TryGetValue(r.Title, out var n)) r = r with { Stage = n.Stage, Reason = r.Reason + "; seen: " + n.Seen };
            results.Add(r);
            Console.WriteLine($"BOOT  {r.Title} [{r.Code}, CIC {r.Cic}, save {r.Save}]: {r.Stage} after {r.Frames} frames ({r.Reason}); "
                + $"{r.Fps:0.0} fps; {r.Profile}");
            Check(r.Pictures > 0, $"{r.Title}: the game makes a picture");
        }
        if (json != null)
        {
            // the compatibility list's format (docs/site/data/compat): ok / boots while the picture still changes in the last
            // 600 frames, fails / partial with a picture that has stopped, fails / fail without one
            var w = new System.Text.StringBuilder();
            w.Append("{\n  \"set\": \"n64\",\n  \"name\": \"Nintendo 64\",\n  \"date\": \"").Append(DateTime.UtcNow.ToString("yyyy-MM-dd", Inv))
                .Append("\",\n  \"tool\": ").Append(Q(string.Create(Inv, $"NesTest n64test, {frames} frames per cartridge, booted through the cartridge's own IPL3 (CIC 6105 past it)")
                    + (press > 0 ? string.Create(Inv, $", Start and A pressed in turn from frame {press}") : "")))
                .Append(",\n  \"source\": \"NesTest n64test --json\",\n  \"games\": [\n");
            for (int i = 0; i < results.Count; i++)
            {
                var r = results[i];
                bool moving = r.Pictures > 0 && r.LastChange >= r.Frames - 600;
                string status = moving ? "ok" : "fails", check = moving ? "boots" : r.Pictures > 0 ? "partial" : "fail";
                string reason = string.Create(Inv, $"{r.Frames} frames: {r.Stage}; {r.Reason}; {r.Fps:0.0} fps headless");
                w.Append("    {\n      \"title\": ").Append(Q(r.Title)).Append(",\n      \"status\": ").Append(Q(status))
                    .Append(",\n      \"check\": ").Append(Q(check)).Append(",\n      \"reason\": ").Append(Q(reason)).Append("\n    }")
                    .Append(i + 1 < results.Count ? ",\n" : "\n");
            }
            w.Append("  ]\n}\n");
            File.WriteAllText(json, w.ToString());
        }
    }

    static void SpTrace(string path, int frames)
    {
        var core = new Nintendo64 { ExpansionPak = !_noExpansion };
        core.LoadRom(ReadCartridge(path));
        int lines = 0, frame = 0;
        // --grep text: only the lines holding it; --lines N: at most N lines (400)
        core.Machine.Trace = text =>
        {
            if (_traceGrep != null && !text.Contains(_traceGrep, StringComparison.Ordinal)) return;
            if (lines++ < _traceLines) Console.WriteLine($"TRACE f{frame} c{core.Machine.Cycles}: {text}");
        };
        for (frame = 0; frame < frames && lines < _traceLines; frame++)
        {
            core.ApplyInput(PressFrame(frame, _tracePress));
            core.RunFrame();
        }
        core.Machine.Trace = null;
    }

    static string Q(string s) => "\"" + s.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    static string Sanitize(string s)
    {
        var bad = Path.GetInvalidFileNameChars();
        return new string([.. s.Select(ch => bad.Contains(ch) ? '_' : ch)]);
    }

    static BootResult BootOne(string path, int frames, string? shots, int press, bool noCache, bool sync, bool skipIpl3)
    {
        string title = Path.GetFileNameWithoutExtension(path);
        var core = new Nintendo64 { SkipIpl3 = skipIpl3, ExpansionPak = !_noExpansion };
        core.Machine.Rdp.Threaded = !sync;
        core.Machine.Rdp.Fast = !noCache;
        core.Machine.Cpu.DecodeCache = !noCache;
        core.Machine.Cpu.SkipIdle = !noCache;
        core.Machine.Rsp.UseSimd = !noCache && Rsp.SimdSupported;
        core.Machine.Rsp.DecodeCache = !noCache;
        if (_splitThreads > 0) core.Machine.Rdp.SplitThreads = _splitThreads;
        try { core.LoadRom(ReadCartridge(path)); }
        catch (InvalidDataException e) { return new BootResult(title, "?", "?", "?", 0, 0, 0, 0, "load error", e.Message, ""); }
        var m = core.Machine;
        string? shotDir = shots == null ? null : Path.Combine(shots, Sanitize(title));
        if (shotDir != null) Directory.CreateDirectory(shotDir);
        var hashes = new HashSet<uint>();
        int pictures = 0, lastChange = 0;
        var sw = Stopwatch.StartNew();
        long rspStarts = 0;
        uint digest = 2166136261;
        int f;
        string error = "";
        for (f = 0; f < frames; f++)
        {
            if (_progress != null && f % 60 == 0) _progress(f);
            var input = new InputFrame();
            if (press > 0 && f >= press)
            {
                // Start, then A, held for 10 frames in turn every 60 frames
                int phase = (f - press) % 120;
                if (phase < 10) input[0] = 0x08;
                else if (phase is >= 60 and < 70) input[0] = 0x01;
            }
            core.ApplyInput(input);
            long i0 = m.Rsp.Instructions;
            // in the sweep an emulator exception ends this cartridge's run with its reason, not the sweep
            try { core.RunFrame(); }
            catch (Exception e) when (_progress != null && e is InvalidOperationException or IndexOutOfRangeException or ArgumentException
                or NullReferenceException or InvalidDataException or NotSupportedException or OverflowException or DivideByZeroException)
            {
                error = $"{e.GetType().Name} at frame {f}: {e.Message}";
                break;
            }
            rspStarts += m.Rsp.Instructions > i0 ? 1 : 0;
            uint h = 2166136261;
            var fb = m.Vi.FrameBuffer;
            int n = m.Vi.FrameWidth * m.Vi.FrameHeight;
            bool blank = true;
            for (int i = 0; i < n; i += 7) { h = (h ^ fb[i]) * 16777619; if ((fb[i] & 0xFFFFFF) != 0) blank = false; }
            if (!blank && hashes.Add(h)) { pictures++; lastChange = f; }
            // every pixel of every picture folded into one digest (the proof that a speed change leaves the pictures alone);
            // not timed
            sw.Stop();
            for (int i = 0; i < n; i++) digest = (digest ^ fb[i]) * 16777619;
            digest = (digest ^ (uint)n) * 16777619;
            sw.Start();
            if (shotDir != null && f % _shotEvery == _shotEvery - 1) PngWriter.Save(Path.Combine(shotDir, $"f{f + 1:D5}.png"), fb, m.Vi.FrameWidth, m.Vi.FrameHeight);
        }
        sw.Stop();
        double fps = f / Math.Max(0.001, sw.Elapsed.TotalSeconds);
        string stage = pictures == 0 ? "no picture" : pictures < 3 ? "a still picture" : "pictures";
        string reason = string.Create(Inv, $"{pictures} distinct pictures, last change at frame {lastChange}, RSP ran in {rspStarts} frames, "
            + $"{m.Rdp.FullSyncs} RDP frames, {m.Pif.PadReads} pad reads, PC {m.Cpu.Pc:X8}, VI {m.Vi.FrameWidth}x{m.Vi.FrameHeight} at {m.Vi.Origin:X6}");
        // where the time went: the RSP's slices and the RDP's drawing are timed (the RDP on its worker thread unless --sync,
        // where it runs inside the RSP's or the CPU's time); the VR4300 and the rest are the remainder of the emulation thread
        m.Rdp.WaitIdle();
        double total = sw.Elapsed.TotalSeconds, rspS = m.Rsp.Ticks / (double)Stopwatch.Frequency, rdpS = m.Rdp.Ticks / (double)Stopwatch.Frequency;
        // the waits for the RDP worker (at SYNC_FULL, the VI's scan-out, a save state) fall mostly inside the RSP's slices
        double waitS = sync ? 0 : m.Rdp.WaitTicks / (double)Stopwatch.Frequency;
        double rspOwn = Math.Max(0, rspS - waitS), cpuS = total - rspOwn - waitS;
        string rdpPart = sync ? string.Create(Inv, $" (the RDP's {100 * rdpS / total:0}% inside it or the CPU's)")
            : string.Create(Inv, $", RDP worker busy {100 * rdpS / total:0}% of the time on its own thread");
        string waitPart = sync ? "" : string.Create(Inv, $", waiting for the RDP {100 * waitS / total:0}%");
        string profile = string.Create(Inv, $"pictures digest {digest:X8}, state {core.StateHash():X8}, {m.Cycles} cycles; ")
            + string.Create(Inv, $"time: VR4300 and the rest {100 * cpuS / total:0}%, RSP {100 * (sync ? rspS : rspOwn) / total:0}%{waitPart}{rdpPart}; per frame: ")
            + string.Create(Inv, $"{m.Cycles / Math.Max(1, f)} CPU cycles ({100.0 * m.Cpu.IdleCycles / Math.Max(1, m.Cycles):0}% in waiting loops, skipped), "
                + $"{m.Rsp.Instructions / Math.Max(1, f)} RSP instructions, {m.Rdp.PixelCount / Math.Max(1, f)} RDP pixels ({m.Rdp.Splits / Math.Max(1, f)} triangles and {m.Rdp.RectSplits / Math.Max(1, f)} rectangles split), "
                + $"{m.Rdp.Waits / Math.Max(1, f)} waits for the RDP worker a frame ({m.Rdp.FenceWaits / Math.Max(1, f)} at a page in use)");
        var faults = string.Join(", ", FaultCodes.Where(c => m.Cpu.ExceptionsByCode[c] > 0).Select(c => $"{FaultName(c)} x{m.Cpu.ExceptionsByCode[c]}"));
        if (m.Cpu.FirstFaultCode >= 0) faults += $" (the first, {FaultName(m.Cpu.FirstFaultCode)}, at {m.Cpu.FirstFaultPc:X8}, address {m.Cpu.FirstFaultAddress:X8})";
        return new BootResult(title, m.Cart.GameCode, m.Cart.Cic.ToString(), m.Cart.SaveType.ToString(), f, pictures, lastChange, fps, stage, reason, profile)
        {
            RspFrames = rspStarts, RdpFrames = m.Rdp.FullSyncs, PadReads = m.Pif.PadReads, ForcedFrames = m.Vi.ForcedFrames,
            Faults = faults, Error = error, Header = m.Cart.Title,
        };
    }

    // ------------------------------------------------------------------ the cost of a state (rollback netplay's measure)

    /// <summary>A cartridge run <paramref name="frames"/> frames (Start and A from <paramref name="press"/>), then 20 saves and loads
    /// of the state file and of the raw snapshot timed; the medians against the frame time. Rollback netplay saves a snapshot every
    /// frame and loads one, then runs several frames, on each correction.</summary>
    static void StateCost(string path, int frames, int press)
    {
        var n = new Nintendo64 { SampleRate = 48000 };
        n.LoadRom(File.ReadAllBytes(path));
        var drain = new float[65536];
        var sw = Stopwatch.StartNew();
        for (int f = 0; f < frames; f++)
        {
            var inp = new InputFrame();
            if (press > 0 && f >= press && (f / 20 & 1) == 0) n.Input.SetButtons(ref inp, 0, (f / 40 & 1) == 0 ? 1u << 3 : 1u);
            n.ApplyInput(inp);
            n.RunFrame();
            while (n.ReadSamples(drain) > 0) { }
        }
        double frameMs = sw.Elapsed.TotalMilliseconds / frames;
        static double Median(List<double> v) { v.Sort(); return v[v.Count / 2]; }
        List<double> save = [], load = [], rsave = [], rload = [];
        byte[] file = [];
        var raw = new MemoryStream();
        for (int i = 0; i < 20; i++)
        {
            long t = Stopwatch.GetTimestamp();
            file = n.SaveState();
            save.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            t = Stopwatch.GetTimestamp();
            n.LoadState(file);
            load.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            raw.SetLength(0);
            t = Stopwatch.GetTimestamp();
            n.SaveStateRaw(raw);
            rsave.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            var bytes = raw.ToArray();
            t = Stopwatch.GetTimestamp();
            n.LoadStateRaw(bytes);
            rload.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
        }
        Console.WriteLine(string.Create(Inv, $"STATE {Path.GetFileNameWithoutExtension(path)} after {frames} frames: file {file.Length} bytes, save {Median(save):F2} ms, load {Median(load):F2} ms; "
            + $"raw snapshot {raw.Length} bytes, save {Median(rsave):F2} ms, load {Median(rload):F2} ms; frame {frameMs:F2} ms"));
        Check(file.Length > 0, $"{Path.GetFileNameWithoutExtension(path)}: a state saves and loads");
        n.Dispose();
    }
}
