using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using NesCore;
using NesCore.HdPacks;
using NesCore.Nsf;

/// <summary>
/// fuzz [--seed N] [--iters N] [--secs N] [--jobs N] [--only name[,name]] [--out dir] [--root dir]: mutation fuzzer for every parser
/// that reads files or packets from outside (ROM formats, patches, save states, movies, cheats, HD packs, PNG, palettes, NSF, FDS,
/// symbols, watch lists, RA game data, settings.json, debugger expressions, netplay datagrams).
/// Each target starts from valid inputs (built here or taken from testroms/ and the fixtures) and mutates them with a seeded
/// generator, so a run is reproducible per target with the same --seed and --iters. A target fails when it throws anything but a
/// clean refusal (InvalidDataException, FormatException, ...), when one input takes longer than the hang limit, or when a loaded
/// cartridge / state cannot run two frames. Bounded: at most 8 worker threads (Limits), a time cap, inputs capped in size.
/// Findings are printed with the iteration and seed; with --out the failing input is written there too.
/// </summary>
static class FuzzTest
{
    sealed record Target(string Name, Func<List<byte[]>> Corpus, Action<byte[]> Run, int Weight = 1);

    /// <summary>Exceptions a parser may use to refuse bad input. Everything else (IndexOutOfRange, NullReference, Overflow,
    /// ArgumentOutOfRange, InvalidCast, OutOfMemory, KeyNotFound, ...) means the parser trusted something it should not have.</summary>
    static bool Refusal(Exception e) => e is InvalidDataException or FormatException or NotSupportedException or EndOfStreamException
        or NetplayException or FdsBiosMissingException or System.Text.Json.JsonException or ExprException or DecoderFallbackException
        or InvalidOperationException or UnauthorizedAccessException or EmulationFaultException;

    /// <summary>A state that loaded cleanly made the emulation throw later (see the statebody target).</summary>
    sealed class EmulationFaultException(Exception inner) : Exception("emulation fault after load: " + inner.Message, inner);

    const int MaxInput = 4 << 20;
    static string _root = ".";
    // replay diagnostics: what the target is doing (racy reads from the watchdog are fine for that)
    static volatile string _phase = "";
    static bool _verbose;
    static void Phase(string p) { _phase = p; if (_verbose) Console.WriteLine("  phase: " + p); }
    static volatile Nes? _current;

    public static int Run(string[] a)
    {
        int seed = 1, iters = 3000, secs = 300, jobs = 8;
        string? only = null, outDir = null, replay = null;
        for (int i = 1; i < a.Length; i++)
            switch (a[i])
            {
                case "--seed": seed = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--iters": iters = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--secs": secs = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--jobs": jobs = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--only": only = a[++i]; break;
                case "--out": outDir = a[++i]; break;
                case "--root": _root = a[++i]; break;
                case "--replay": replay = a[++i]; break; // run one saved input (with --only target)
                default: Console.Error.WriteLine("fuzz: unknown option " + a[i]); return 2;
            }
        jobs = Limits.Jobs(jobs);
        FdsBios.Override = FdsTest.IdleBios();
        var targets = Targets().Where(t => only == null || only.Split(',').Contains(t.Name)).ToList();
        if (targets.Count == 0) { Console.Error.WriteLine("fuzz: no such target"); return 2; }
        if (replay != null)
        {
            var sw0 = Stopwatch.StartNew();
            int rc = 2;
            _verbose = true;
            var th = new Thread(() =>
            {
                try { targets[0].Run(File.ReadAllBytes(replay)); Console.WriteLine($"replay: accepted ({sw0.ElapsedMilliseconds} ms)"); rc = 0; }
                catch (Exception e) { Console.WriteLine($"replay: {e.GetType().Name}: {e.Message} ({sw0.ElapsedMilliseconds} ms)\n{e.StackTrace}"); rc = Refusal(e) ? 0 : 1; }
            }) { IsBackground = true };
            th.Start();
            while (!th.Join(2000))
            {
                var n = _current;
                Console.WriteLine($"  still running after {sw0.Elapsed.TotalSeconds:F0} s: {_phase}" +
                    (n == null ? "" : $", PC={n.Cpu.PC:X4} cycle {n.CycleCount} scanline {n.Ppu.Scanline} dot {n.Ppu.Dot} mapper {n.Cart?.MapperNumber}"));
                if (sw0.Elapsed.TotalSeconds > 12) return 3;
            }
            return rc;
        }
        if (outDir != null) Directory.CreateDirectory(outDir);

        var deadline = Stopwatch.StartNew();
        var findings = new ConcurrentBag<string>();
        var running = new ConcurrentDictionary<string, (Stopwatch Sw, int Iter, byte[] Input)>();
        using var done = new CancellationTokenSource();
        // hang watchdog: one input may not take longer than this (the slowest legit case, a 4 MB ROM + 2 frames, is ~50 ms)
        var watchdog = new Thread(() =>
        {
            while (!done.Token.WaitHandle.WaitOne(1000))
                foreach (var (name, (sw, it, inp)) in running)
                    if (sw.Elapsed.TotalSeconds > 30)
                    {
                        Console.WriteLine($"FAIL {name}: iteration {it} (seed {seed}) still running after 30 s: hang");
                        if (outDir != null) File.WriteAllBytes(Path.Combine(outDir, $"{name}-{seed}-{it}-hang.bin"), inp);
                        Console.Out.Flush();
                        Environment.Exit(3);
                    }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
        watchdog.Start();

        var results = new ConcurrentDictionary<string, string>();
        Parallel.ForEach(targets, new ParallelOptions { MaxDegreeOfParallelism = jobs }, t =>
        {
            var corpus = t.Corpus().Where(c => c.Length <= MaxInput).ToList();
            if (corpus.Count == 0) { results[t.Name] = "skipped (no corpus: run from the repo root, testroms/ missing?)"; return; }
            var rnd = new Random(seed * 7919 + StableHash(t.Name));
            var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
            int ok = 0, n = 0, bad = 0;
            var places = new HashSet<string>(StringComparer.Ordinal); // print each distinct failure place once
            int budget = Math.Max(1, iters * t.Weight);
            // every corpus entry once unmodified: the target must accept its own valid inputs
            for (int i = -corpus.Count; i < budget && deadline.Elapsed.TotalSeconds < secs; i++)
            {
                byte[] input = i < 0 ? corpus[corpus.Count + i] : Mutate(rnd, corpus[rnd.Next(corpus.Count)], corpus);
                var sw = Stopwatch.StartNew();
                running[t.Name] = (sw, i, input);
                try { t.Run(input); ok++; }
                catch (Exception e) when (i >= 0 && Refusal(e))
                {
                    string k = e.GetType().Name;
                    kinds[k] = kinds.GetValueOrDefault(k) + 1;
                }
                catch (Exception e)
                {
                    bad++;
                    string where = e.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains("NesCore", StringComparison.Ordinal))?.Trim() ?? "";
                    string msg = $"FAIL {t.Name}: iteration {i} (seed {seed}): {e.GetType().Name}: {e.Message} {where}";
                    findings.Add(msg);
                    if (places.Add(e.GetType().Name + where))
                    {
                        Console.WriteLine(msg);
                        if (outDir != null) File.WriteAllBytes(Path.Combine(outDir, $"{t.Name}-{seed}-{i}.bin"), input);
                    }
                    if (i < 0) break; // a valid input fails: the target itself is broken
                }
                n++;
                if (sw.Elapsed.TotalSeconds > 5) Console.WriteLine($"  slow {t.Name}: iteration {i} took {sw.Elapsed.TotalSeconds:F1} s");
            }
            running.TryRemove(t.Name, out _);
            results[t.Name] = $"{n,6} inputs, {ok,6} accepted, refused: {(kinds.Count == 0 ? "-" : string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}")))}" +
                (bad > 0 ? $", {bad} FAILURES" : "");
        });
        done.Cancel();
        foreach (var t in targets) Console.WriteLine($"  {t.Name,-12} {results.GetValueOrDefault(t.Name, "not run (time cap)")}");
        Console.WriteLine($"fuzz: {targets.Count} targets, seed {seed}, {deadline.Elapsed.TotalSeconds:F0} s, peak working set {Process.GetCurrentProcess().PeakWorkingSet64 >> 20} MB: " +
            (findings.IsEmpty ? "no findings" : $"{findings.Count} FINDINGS"));
        return findings.IsEmpty ? 0 : 1;
    }

    static int StableHash(string s) { int h = 17; foreach (char c in s) h = h * 31 + c; return h; }

    // ------------------------------------------------------------------ mutation
    static readonly byte[] Interesting = { 0, 1, 2, 0x7F, 0x80, 0xFE, 0xFF, 0x10, 0x20, 0x40 };

    static byte[] Mutate(Random r, byte[] src, List<byte[]> corpus)
    {
        var d = new List<byte>(src);
        int ops = 1 + r.Next(r.Next(2) == 0 ? 3 : 16);
        for (int k = 0; k < ops; k++)
        {
            int p = d.Count == 0 ? 0 : r.Next(d.Count);
            switch (r.Next(d.Count == 0 ? 1 : 10))
            {
                case 0: d.Insert(p, (byte)r.Next(256)); break;
                case 1: d[p] ^= (byte)(1 << r.Next(8)); break;
                case 2: d[p] = Interesting[r.Next(Interesting.Length)]; break;
                case 3: d[p] = (byte)r.Next(256); break;
                case 4: // 16/32-bit boundary value (sizes, counts, offsets)
                {
                    uint v = r.Next(4) switch { 0 => 0xFFFFFFFF, 1 => 0x7FFFFFFF, 2 => 0x80000000, _ => (uint)r.Next(1, 0x10000) };
                    for (int b = 0; b < 4 && p + b < d.Count; b++) d[p + b] = (byte)(v >> (8 * b));
                    break;
                }
                case 5: d.RemoveRange(p, Math.Min(d.Count - p, 1 + r.Next(64))); break; // delete a run
                case 6: if (d.Count > 1) d.RemoveRange(p, d.Count - p); break;            // truncate
                case 7: // duplicate a run
                {
                    int len = Math.Min(d.Count - p, 1 + r.Next(256));
                    d.InsertRange(r.Next(d.Count + 1), d.GetRange(p, len));
                    break;
                }
                case 8: // splice from another corpus entry
                {
                    var o = corpus[r.Next(corpus.Count)];
                    if (o.Length == 0) break;
                    int s = r.Next(o.Length), len = Math.Min(o.Length - s, 1 + r.Next(512));
                    for (int b = 0; b < len && p + b < d.Count; b++) d[p + b] = o[s + b];
                    break;
                }
                default: // text-ish: swap in a digit, sign, separator or a huge number
                {
                    string[] tok = { "-1", "0", "4294967296", "99999999999", ",", ":", "\n", "<", ">", "=", "$", "0x", "[", "]", "\"", "{", "}", "NaN" };
                    d.InsertRange(p, Encoding.ASCII.GetBytes(tok[r.Next(tok.Length)]));
                    break;
                }
            }
        }
        if (d.Count > MaxInput) d.RemoveRange(MaxInput, d.Count - MaxInput);
        return d.ToArray();
    }

    // ------------------------------------------------------------------ targets
    static string Txt(byte[] d) => Encoding.UTF8.GetString(d);
    static byte[] B(string s) => Encoding.UTF8.GetBytes(s);
    static string P(params string[] parts) => Path.Combine(new[] { _root }.Concat(parts).ToArray());

    static IEnumerable<byte[]> Files(string dir, string pattern, int max, long maxBytes = 1 << 20)
    {
        if (!Directory.Exists(dir)) return Array.Empty<byte[]>();
        return Directory.EnumerateFiles(dir, pattern).Order(StringComparer.Ordinal)
            .Where(f => new FileInfo(f).Length <= maxBytes).Take(max).Select(File.ReadAllBytes).ToList();
    }

    static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
            foreach (var (name, data) in entries)
                using (var s = z.CreateEntry(name, CompressionLevel.Fastest).Open()) s.Write(data);
        return ms.ToArray();
    }

    /// <summary>Loads like the front ends do and, when the image is accepted, runs two frames on it (mapper setup, first bank switches).</summary>
    static void LoadAndRun(byte[] d, string name)
    {
        var nes = new Nes();
        var cart = Cartridge.Load(nes, d, name);
        nes.LoadCartridge(cart);
        nes.RunFrame(); nes.RunFrame();
    }

    internal static Nes FreshTestRom() { var n = new Nes(); n.LoadCartridge(Cartridge.Load(n, StateCompatTest.MakeRom(), "statecompat.nes")); return n; }

    static List<Target> Targets() => new()
    {
        new("ines", () =>
        {
            var c = Files(P("testroms", "other"), "*.nes", 16, 256 << 10).Where(d => d.Length > 16 && d[0] == 'N' && d[1] == 'E' && d[2] == 'S' && d[3] == 0x1A).Take(12).ToList();
            c.Add(StateCompatTest.MakeRom());
            // NES 2.0 header variants of the synthetic ROM (exponent sizes, submappers, RAM shifts)
            var n2 = StateCompatTest.MakeRom(); n2[7] = (byte)((n2[7] & 0xF3) | 0x08); n2[9] = 0; n2[10] = 0x07; n2[11] = 0x07; c.Add(n2);
            return c;
        }, d => LoadAndRun(d, "fuzz.nes"), 3),
        new("unif", () => new List<byte[]>
        {
            UnifTest.Build("NES-SNROM", 1, true, 0, true, 16, 2), UnifTest.Build("HVC-NROM-256", 0, false, 1, false, 2, 1),
            UnifTest.Build("UNL-TLROM", 4, false, -1, false, 8, 0), UnifTest.Build("HVC-ELROM", 1, false, -1, false, 8, 8),
        }, d => LoadAndRun(d, "fuzz.unf"), 2),
        new("fds", () => new List<byte[]>
        {
            FdsDisk.Join(new[] { FdsTest.MakeSide(0, 100, 300), FdsTest.MakeSide(1, 50) }),
            FdsDisk.Join(new[] { FdsTest.MakeSide(0, 2000) }, header: false),
        }, d => { FdsDisk.ParseSides(d); LoadAndRun(d, "fuzz.fds"); }, 2),
        new("nsf", () =>
        {
            var c = Files(P("testroms", "other"), "*.NSF", 4, 256 << 10).ToList();
            c.Add(NsfTest.BasicNsf()); c.Add(NsfTest.BasicNsf(region: 1, nsf2: 0x80, meta: NsfFile.Chunk("auth", B("a\0b\0c\0d\0"))));
            return c;
        }, d => { NsfFile.Parse(d); LoadAndRun(d, "fuzz.nsf"); }, 2),
        new("zip", () => new List<byte[]>
        {
            Zip(("game.nes", StateCompatTest.MakeRom())),
            Zip(("game.nes", StateCompatTest.MakeRom()), ("game.ips", PatchIps())),
            Zip(("readme.txt", B("hello")), ("disk.fds", FdsDisk.Join(new[] { FdsTest.MakeSide(0, 64) }))),
        }, d => LoadAndRun(d, "fuzz.zip"), 2),
        new("patch", () =>
        {
            var rom = PatchTest.MakeRom(40000, 3); var outp = (byte[])rom.Clone();
            for (int i = 0; i < outp.Length; i += 997) outp[i] ^= 0x5A;
            var big = new byte[70000]; outp.CopyTo(big, 0);
            var c = new List<byte[]> { PatchIps(), PatchTest.BuildUps(rom, outp), PatchTest.BuildUps(rom, big) };
            c.AddRange(Files(P("tools", "NesTest", "fixtures", "HdPacks", "spritecans"), "*.ips", 2));
            // a tiny hand-made BPS: header, sizes, no metadata, one TargetRead action, CRCs
            c.Add(Bps(rom, outp));
            return c;
        }, d => RomPatcher.Apply(PatchTest.MakeRom(40000, 3), d), 2),
        new("state", () =>
        {
            var c = Files(P("tools", "NesTest", "fixtures", "States"), "*.ss", 8).ToList();
            var n = FreshTestRom(); for (int i = 0; i < 30; i++) n.RunFrame();
            c.Add(n.SaveState());
            return c;
        }, d =>
        {
            var n = FreshTestRom();
            n.LoadState(d);
            n.RunFrame(); n.RunFrame();
        }, 3),
        // the same, one level deeper: mutate the decompressed body (layout table + fields) and compress it again, so the
        // mutations reach the field parser instead of failing the Brotli stream
        new("statebody", () =>
        {
            var c = Files(P("tools", "NesTest", "fixtures", "States"), "*.ss", 8).ToList();
            var n = FreshTestRom(); for (int i = 0; i < 30; i++) n.RunFrame();
            c.Add(n.SaveState());
            return c.Select(Unwrap).ToList();
        }, d =>
        {
            if (d.Length < 20) throw new InvalidDataException("short");
            var n = FreshTestRom();
            _current = n; Phase("LoadState");
            n.LoadState(Wrap(d));
            Phase("frames");
            // a state can set any register to any value; LoadState checks the ones that could hang or corrupt memory, the rest
            // (a mapper bank index, a sequencer step) can still make the emulation throw later. The hosts catch that ("Emulation
            // error"), so it is counted, not failed. Exceptions in LoadState itself are failures.
            try { n.RunFrame(); n.RunFrame(); }
            catch (Exception e) when (e is IndexOutOfRangeException or ArgumentOutOfRangeException or NullReferenceException or DivideByZeroException)
            { throw new EmulationFaultException(e); }
            Phase("done");
        }, 3),
        new("movie", () =>
        {
            var nes = FreshTestRom(); var ms = new MovieSession(); var mv = ms.StartRecording(nes, false, "fuzz", "fuzz corpus");
            for (int i = 0; i < 40; i++) { nes.ApplyInput(ms.Process(MovieTest.Script(i))); nes.RunFrame(); }
            ms.Stop(nes);
            mv.Markers[3] = "marker";
            return new List<byte[]> { mv.ToBytes(), B(mv.ToFm2()), mv.ToBk2("fuzz") };
        }, d =>
        {
            Movie? m = null;
            try { m = Movie.FromBytes(d); } catch (Exception e) when (Refusal(e)) { }
            try { Movie.FromFm2(Txt(d), new List<string>()); } catch (Exception e) when (Refusal(e)) { }
            if (d.Length > 1 && d[0] == 'P' && d[1] == 'K') Movie.FromBk2(d, new List<string>());
            if (m?.StartState != null) { var n = FreshTestRom(); n.LoadState(m.StartState); n.RunFrame(); }
        }, 2),
        new("cheats", () => new List<byte[]>
        {
            B("SXIOPO\nAEKPTZGA\n0x0075:09\n079F:02:FF\nGame Genie: YEUZUGAA + YEUZUGAZ Infinite lives\n"),
            B("cheats = 2\ncheat0_desc = \"Lives\"\ncheat0_code = \"SXIOPO\"\ncheat0_enable = true\ncheat1_desc = \"x\"\ncheat1_code = \"0075:09+0076:01\"\ncheat1_enable = false\n"),
        }, d =>
        {
            string t = Txt(d);
            CheatImport.Parse(t);
            foreach (var line in t.Split('\n').Take(64)) _ = CheatSet.TryParse(line, out _, out _);
            new CheatSet().LoadText(t);
        }),
        // the other systems' decoders (src/NesCore/Cheats/CheatCodes*.cs): typed codes, pasted lists, .cht and cheat files
        new("cheats-systems", () => new List<byte[]>
        {
            B("01FF23C0\n3E5-C0F-4C1 lives\n7E0DBF09\nDD32-6DAD\n32000010 0063\nC415A6AF 6F085D31\nRFAA-A6VR\nFFFE10:0063\n00C0-1A09\n1F0010=05\n000100?11:5A\n"),
            B("cheats = 1\ncheat0_desc = \"x\"\ncheat0_code = \"8200A554+009F\"\ncheat0_enable = false\n"),
        }, d =>
        {
            string t = Txt(d);
            foreach (var sys in new[] { NesCore.Systems.ConsoleSystem.GameBoy, NesCore.Systems.ConsoleSystem.SuperNes, NesCore.Systems.ConsoleSystem.GameBoyAdvance,
                         NesCore.Systems.ConsoleSystem.MegaDrive, NesCore.Systems.ConsoleSystem.SegaCd, NesCore.Systems.ConsoleSystem.MasterSystem,
                         NesCore.Systems.ConsoleSystem.PcEngine, NesCore.Systems.ConsoleSystem.Msx })
            {
                CheatImport.Parse(t, sys);
                foreach (var line in t.Split('\n').Take(64)) _ = CheatCodes.TryParse(sys, line, out _, out _);
                var set = new CheatSet { System = sys };
                set.LoadText(t);
                _ = set.Patches;
            }
        }),
        new("hdpack", () =>
        {
            string dir = P("tools", "NesTest", "fixtures", "HdPacks", "spritecans");
            var c = new List<byte[]>();
            if (File.Exists(Path.Combine(dir, "hires.txt"))) c.Add(File.ReadAllBytes(Path.Combine(dir, "hires.txt")));
            c.Add(B("<ver>106\n<scale>2\n<img>bg.png\n<condition>c1,tileAtPosition,10,10,0x12,0F102030\n<condition>c2,memoryCheckConstant,0x0010,==,0x05\n" +
                    "[c1&!c2]<tile>0,0x12,0F102030,0,0,1,N\n<tile>0,ABCDEF0123456789ABCDEF0123456789,0F102030,8,8,0.5,Y\n<background>bg.png,1,0,0\n" +
                    "<bgm>0,1,bgm.wav\n<sfx>0,2,sfx.wav\n<fallback>0x12,0x13\n<addition>0x12,0F102030,0x14,0F102030,8,0\n"));
            return c;
        }, d =>
        {
            var pack = HdPack.Parse(Txt(d), name => name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? (new uint[64 * 64], 64, 64) : null);
            if (pack.Tiles.Count > 0 && pack.Tiles.Count < 5000) _ = new HdRenderer(pack); // builds the lookup tables from the parsed rules
        }, 2),
        new("png", () =>
        {
            var c = Files(P("tools", "NesTest", "fixtures", "HdPacks", "spritecans"), "*.png", 4).ToList();
            var ms = new MemoryStream(); NesCore.Display.PngWriter.Write(ms, new uint[16 * 9], 16, 9); c.Add(ms.ToArray());
            ms = new MemoryStream(); NesCore.Display.PngWriter.WriteRgba(ms, new uint[7 * 5], 7, 5); c.Add(ms.ToArray());
            return c;
        }, d => NesCore.Display.PngReader.Decode(d, out _, out _), 2),
        new("cardboard", () =>
        {
            // the first byte picks the parser: 0 the viewer profile protobuf (sample_params.txt: hex, then its URL), 1 the URL text
            var lines = File.ReadAllLines(P("tools", "NesTest", "fixtures", "cardboard", "sample_params.txt"));
            return [[0, .. Convert.FromHexString(lines[0])], [0, .. NesCore.Vr.CardboardParams.Default.Encode()], [1, .. Encoding.UTF8.GetBytes(lines[1])]];
        }, d =>
        {
            if (d.Length == 0) return;
            if ((d[0] & 1) == 0) NesCore.Vr.CardboardParams.Decode(d.AsSpan(1));
            else NesCore.Vr.CardboardParams.FromUrl(Encoding.UTF8.GetString(d, 1, d.Length - 1), out _);
        }, 2),
        new("qr", () =>
        {
            // two bytes of width, then a greyscale picture of that width (the fixtures' small codes)
            var c = new List<byte[]>();
            foreach (var f in new[] { "qr_short_l.png", "qr_hello_q.png", "qr_digits_h.png" })
            {
                var px = NesCore.Display.PngReader.Decode(File.ReadAllBytes(P("tools", "NesTest", "fixtures", "cardboard", f)), out int w, out int h);
                var b = new byte[2 + w * h];
                b[0] = (byte)w; b[1] = (byte)(w >> 8);
                for (int i = 0; i < w * h; i++) b[2 + i] = (byte)NesCore.Display.StereoComposer.Luma(px[i]);
                c.Add(b);
            }
            return c;
        }, d =>
        {
            if (d.Length < 3) return;
            int w = Math.Max(1, d[0] | d[1] << 8), h = (d.Length - 2) / w;
            NesCore.Vr.QrDecoder.Decode(d.AsSpan(2), w, h);
        }, 2),
        new("palette", () => new List<byte[]> { new byte[192], Enumerable.Range(0, 1536).Select(i => (byte)i).ToArray() },
            d => Palettes.ParsePal(d)),
        new("symbols", () => new List<byte[]>
        {
            B("$0010#Lives#player lives\n$8000#Reset#\n$C000-$C00F#Table#\n"),
            B("P:0010:Reset:entry\nR:0010:lives\nG:2000:PPUCTRL\nS:0000:save\nP:8000-800F:table\n"),
            B("version\tmajor=2,minor=0\nseg\tid=0,name=\"CODE\",start=0x008000,size=0x0100,addrsize=absolute,type=ro,oname=\"x.nes\",ooffs=16\n" +
              "sym\tid=0,name=\"main\",addrsize=absolute,scope=0,def=1,ref=2,val=0x8000,seg=0,type=lab\nfile\tid=0,name=\"main.s\",size=10,mtime=0x0,mod=0\n" +
              "line\tid=0,file=0,line=3,span=0\nspan\tid=0,seg=0,start=0,size=3\n"),
        }, d =>
        {
            var s = new Symbols(FreshTestRom());
            string t = Txt(d);
            s.LoadNl(t, 0); s.LoadMlb(t, true); s.LoadDbg(t);
        }),
        new("watch", () => { var w = new WatchList(); w.Items.Add(new WatchEntry { Address = 0x10, Description = "Lives" }); w.Items.Add(new WatchEntry { Address = 0x7FF, Frozen = true, FrozenValue = -5 }); return new List<byte[]> { B(w.ToJson()) }; },
            d => new WatchList().LoadJson(Txt(d))),
        new("raapi", () => new List<byte[]> { B(RaGameJson) }, d =>
        {
            using var doc = System.Text.Json.JsonDocument.Parse(d);
            NesCore.Achievements.RaApi.ParseGameData(doc.RootElement);
        }),
        new("expr", () => new List<byte[]> { B("a == $10 && [$0300] > 3 || pc >= $C000 && scanline < 240 && !(x & 1)"), B("{$10} + {$11} * 256 - y"), B("value != 0 ? 1 : 2") },
            d => { _ = DebugExpr.TryParse(Txt(d), out _, out _); DebugExpr.CompileMessage(Txt(d)); }),
        new("settings", () => new List<byte[]> { B(System.Text.Json.JsonSerializer.Serialize(new NesEmu.Settings())) }, d =>
        {
            string f = Path.Combine(Path.GetTempPath(), $"nesfuzz-settings-{Environment.CurrentManagedThreadId}.json");
            try
            {
                File.WriteAllBytes(f, d);
                var s = NesEmu.Settings.Load(f);
                if (s == null) throw new InvalidOperationException("Load returned null");
            }
            finally { File.Delete(f); File.Delete(f + ".bad"); }
        }),
        new("netplay", () => new List<byte[]> { Array.Empty<byte>() }, NetplayFuzz.Run, 1),
        new("netplaylobby", () => new List<byte[]> { Array.Empty<byte>() }, NetplayLobbyFuzz.Run, 1), // FuzzTest.NetplayLobby.cs
        new("gbrom", GbRomFuzz.Corpus, GbRomFuzz.Run, 1),
        // the music player (FuzzTest.Music.cs): each engine's rips and the playlists
        new("music-vgm", MusicFuzz.VgmCorpus, MusicFuzz.Vgm, 1),
        new("music-gbs", MusicFuzz.GbsCorpus, MusicFuzz.Gbs, 1),
        new("music-spc", MusicFuzz.SpcCorpus, MusicFuzz.Spc, 1),
        new("music-gsf", MusicFuzz.GsfCorpus, MusicFuzz.Gsf, 1),
        new("music-hes", MusicFuzz.HesCorpus, MusicFuzz.Hes, 1),
        new("music-kss", MusicFuzz.KssCorpus, MusicFuzz.Kss, 1),
        new("music-sid", MusicFuzz.SidCorpus, MusicFuzz.Sid, 1),
        new("music-sap", MusicFuzz.SapCorpus, MusicFuzz.Sap, 1),
        new("music-m3u", MusicFuzz.PlaylistCorpus, MusicFuzz.Playlist, 1),
    };

    /// <summary>State file → its 20-byte header + the decompressed body.</summary>
    static byte[] Unwrap(byte[] state)
    {
        using var z = new System.IO.Compression.BrotliStream(new MemoryStream(state, 20, state.Length - 20), CompressionMode.Decompress);
        var body = new MemoryStream(); z.CopyTo(body);
        return state.AsSpan(0, 20).ToArray().Concat(body.ToArray()).ToArray();
    }

    /// <summary>Header + body → state file (length field fixed up, body compressed).</summary>
    static byte[] Wrap(byte[] d)
    {
        var o = new MemoryStream();
        o.Write(d, 0, 16); o.Write(BitConverter.GetBytes(d.Length - 20));
        using (var z = new System.IO.Compression.BrotliStream(o, CompressionLevel.Fastest, true)) z.Write(d, 20, d.Length - 20);
        return o.ToArray();
    }

    static byte[] PatchIps()
    {
        var p = new List<byte>("PATCH"u8.ToArray());
        p.AddRange(new byte[] { 0x00, 0x00, 0x20, 0x00, 0x04, 1, 2, 3, 4 });      // 4 bytes at $20
        p.AddRange(new byte[] { 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x10, 0xEA }); // RLE: 16 x $EA at $100
        p.AddRange("EOF"u8.ToArray());
        return p.ToArray();
    }

    static byte[] Bps(byte[] src, byte[] dst)
    {
        var p = new List<byte>("BPS1"u8.ToArray());
        void V(ulong v) { while (true) { byte x = (byte)(v & 0x7F); v >>= 7; if (v == 0) { p.Add((byte)(0x80 | x)); break; } p.Add(x); v--; } }
        V((ulong)src.Length); V((ulong)dst.Length); V(0);
        V(((ulong)dst.Length - 1) << 2 | 1); // TargetRead the whole output
        p.AddRange(dst);
        void U32(uint v) { for (int i = 0; i < 4; i++) p.Add((byte)(v >> (8 * i))); }
        U32(RomPatcher.Crc32(src)); U32(RomPatcher.Crc32(dst)); U32(RomPatcher.Crc32(p.ToArray()));
        return p.ToArray();
    }

    const string RaGameJson = """
        {"Success":true,"GameId":1234,"Title":"Test Game","ConsoleId":7,"ImageIconUrl":"","RichPresenceGameId":1234,
         "RichPresencePatch":"Lookup:Mode\n0=Title\n1=Game\n\nDisplay:\n@Mode(0xH0010) Lives @Number(0xH0013)",
         "Sets":[{"AchievementSetId":1,"GameId":1234,"Title":null,"Type":"core","ImageIconUrl":"",
           "Achievements":[
             {"ID":101,"Title":"Five","Description":"Set $10 to 5","Flags":3,"Points":5,"MemAddr":"0xH0010=5_R:0xH0011=1.2.","BadgeName":"00001","Type":""},
             {"ID":104,"Title":"Bad","Description":"reads past $FFFF","Flags":3,"Points":1,"MemAddr":"0xH12345=1","BadgeName":"00004","Type":"progression"}
           ],
           "Leaderboards":[
             {"ID":201,"Title":"Score","Description":"best score","Mem":"STA:0xH0011=1::CAN:0xH0011=2::SUB:0xH0011=3::VAL:0xH0012","Format":"VALUE","LowerIsBetter":false,"Hidden":false}
           ]}]}
        """;
}

/// <summary>
/// Netplay datagram fuzzing on the simulated network of rollbacktest: a real 2-player rollback session is set up and run; then
/// every fuzz input is a seed for a burst of hostile datagrams (mutated copies of real traffic plus random bytes) sent to the host
/// and the client from the real peer's address and from strangers, while both keep running frames. A session may close (that is
/// the correct reaction to garbage from a peer it trusts); it must not throw anything but a refusal or stop making progress.
/// </summary>
static class NetplayFuzz
{
    sealed class Tap : INetplayTransport
    {
        readonly SimTransport _in; public readonly List<byte[]> Seen;
        public Tap(SimTransport inner, List<byte[]> seen) { _in = inner; Seen = seen; }
        public void Send(object to, ReadOnlySpan<byte> datagram) { if (Seen.Count < 4096) Seen.Add(datagram.ToArray()); _in.Send(to, datagram); }
        public bool TryReceive(out object from, out byte[] datagram) => _in.TryReceive(out from, out datagram);
        public bool WaitReceive(int ms) => false;
        public void Dispose() { }
    }

    [ThreadStatic] static Pair? _pair;

    sealed class Pair : IDisposable
    {
        public SimNet Net = null!; public NetplaySession Host = null!, Client = null!; public Nes HostNes = null!, ClientNes = null!;
        public readonly List<byte[]> Traffic = new(); public int Frame;
        public void Dispose() { Host?.Dispose(); Client?.Dispose(); }
    }

    static Pair Make(int seed, Random rnd)
    {
        var p = new Pair { Net = new SimNet(seed, 20, 10, 0.02) };
        p.HostNes = FuzzTest.FreshTestRom(); p.ClientNes = FuzzTest.FreshTestRom();
        Func<double> clock = () => p.Net.Now;
        p.Host = NetplaySession.CreateHost(new Tap(new SimTransport(p.Net, 0), p.Traffic), p.HostNes, new object(),
            new NetplayOptions { Delay = 1, MaxRollback = 8, Players = 2, PlayerName = "H", ClockMs = clock, ManualService = true });
        // strangers knock on the lobby first: the host must not crash or let them fill it up for good
        for (int k = 0; k < 12; k++) p.Net.Send(100 + k, 0, Garbage(rnd, p.Traffic));
        p.Client = NetplaySession.CreateJoin(new Tap(new SimTransport(p.Net, 1), p.Traffic), 0, p.ClientNes, new object(),
            new NetplayOptions { PlayerName = "C", ClockMs = clock, ManualService = true });
        for (int t = 0; t < 20000 && !(p.Host.IsRunning && p.Client.IsRunning) && !p.Host.Closed && !p.Client.Closed; t++)
        { p.Net.Now += 1; p.Host.Service(); p.Client.Service(); }
        return p;
    }

    static byte[] Garbage(Random r, List<byte[]> traffic)
    {
        if (traffic.Count > 0 && r.Next(4) != 0)
        {
            var d = (byte[])traffic[r.Next(traffic.Count)].Clone();
            int n = 1 + r.Next(6);
            for (int i = 0; i < n && d.Length > 0; i++)
                switch (r.Next(4))
                {
                    case 0: d[r.Next(d.Length)] = (byte)r.Next(256); break;
                    case 1: d[r.Next(d.Length)] ^= (byte)(1 << r.Next(8)); break;
                    case 2: Array.Resize(ref d, r.Next(d.Length)); break;
                    default: { int p = r.Next(d.Length); for (int b = 0; b < 4 && p + b < d.Length; b++) d[p + b] = 0xFF; break; }
                }
            // keep the header valid most of the time so the payload parsers get exercised
            if (d.Length >= 4 && r.Next(3) != 0) { var h = traffic[0]; d[0] = h[0]; d[1] = h[1]; d[2] = h[2]; }
            return d;
        }
        var g = new byte[r.Next(0, 1400)]; r.NextBytes(g);
        if (g.Length >= 4 && traffic.Count > 0) { var h = traffic[0]; g[0] = h[0]; g[1] = h[1]; g[2] = h[2]; g[3] = (byte)r.Next(4); }
        return g;
    }

    public static void Run(byte[] input)
    {
        var rnd = new Random(input.Length == 0 ? 0 : BitConverter.ToInt32(SHA(input)));
        if (_pair == null || _pair.Host.Closed || _pair.Client.Closed || _pair.Frame > 3000)
        {
            _pair?.Dispose();
            _pair = Make(rnd.Next(), rnd);
            if (!_pair.Host.IsRunning || !_pair.Client.IsRunning)
                throw new InvalidOperationException("netplay handshake did not complete: " + _pair.Host.CloseReason + " / " + _pair.Client.CloseReason);
        }
        var p = _pair;
        int burst = 1 + rnd.Next(20);
        for (int k = 0; k < burst; k++)
        {
            int to = rnd.Next(2);
            int from = rnd.Next(4) == 0 ? 100 + rnd.Next(8) : 1 - to; // mostly spoofing the real peer
            p.Net.Send(from, to, Garbage(rnd, p.Traffic));
        }
        for (int f = 0; f < 6 && !p.Host.Closed && !p.Client.Closed; f++)
        {
            p.Net.Now += 17;
            foreach (var (s, n) in new[] { (p.Host, p.HostNes), (p.Client, p.ClientNes) })
            {
                s.Service();
                var st = s.BeginFrame(MovieTest.Script(p.Frame, s.PlayerIndex), out var merged, 0);
                if (st == NetStep.Run) { n.ApplyInput(merged); n.RunFrame(); s.EndFrame(); }
            }
            p.Frame++;
        }
    }

    static byte[] SHA(byte[] d) => System.Security.Cryptography.SHA256.HashData(d);
}

/// <summary>
/// leaktest [dir] [--rounds N] [--max N]: loads every ROM of a folder (default testroms/other) several times over, runs frames,
/// saves and loads a state, records and parses a short movie and rewinds, then compares managed heap and OS handle counts
/// between the first and the last round. Anything that keeps growing round after round is a leak.
/// </summary>
static class LeakTest
{
    public static int Run(string[] a)
    {
        string dir = Path.Combine("testroms", "other");
        int rounds = 4, max = 120;
        for (int i = 1; i < a.Length; i++)
            switch (a[i])
            {
                case "--rounds": rounds = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--max": max = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                default: dir = a[i]; break;
            }
        if (!Directory.Exists(dir)) { Console.Error.WriteLine("leaktest: no folder " + dir); return 2; }
        var roms = Directory.EnumerateFiles(dir, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".nes", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal).Take(max).ToList();
        var heap = new List<long>(); var handles = new List<int>();
        var sw = Stopwatch.StartNew();
        int loaded = 0;
        for (int r = 0; r < rounds; r++)
        {
            foreach (var rom in roms)
            {
                try
                {
                    var nes = new Nes();
                    nes.LoadCartridge(Cartridge.Load(nes, rom));
                    var rewind = new RewindBuffer();
                    var ms = new MovieSession(); var mv = ms.StartRecording(nes, false);
                    for (int f = 0; f < 30; f++) { nes.ApplyInput(ms.Process(MovieTest.Script(f))); nes.RunFrame(); rewind.Capture(nes); }
                    ms.Stop(nes);
                    Movie.FromBytes(mv.ToBytes());
                    var st = nes.SaveState(); nes.LoadState(st);
                    for (int k = 0; k < 10; k++) rewind.StepBack(nes);
                    if (r == 0) loaded++;
                }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException or FdsBiosMissingException) { }
            }
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            heap.Add(GC.GetTotalMemory(true));
            handles.Add(Process.GetCurrentProcess().HandleCount);
            Console.WriteLine($"  round {r + 1}: managed heap {heap[^1] >> 10} KB, OS handles {handles[^1]}");
        }
        // round 1 warms caches (game DB, layouts, JIT); compare round 2 with the last
        long dh = heap[^1] - heap[Math.Min(1, heap.Count - 1)];
        int dhd = handles[^1] - handles[Math.Min(1, handles.Count - 1)];
        bool ok = dh < 4 << 20 && dhd < 32;
        Console.WriteLine($"leaktest: {loaded} ROMs x {rounds} rounds in {sw.Elapsed.TotalSeconds:F0} s; heap {(dh >= 0 ? "+" : "")}{dh >> 10} KB, handles {(dhd >= 0 ? "+" : "")}{dhd} after warm-up: {(ok ? "no growth" : "GROWING")}");
        return ok ? 0 : 1;
    }
}
