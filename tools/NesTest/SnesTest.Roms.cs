using System.Diagnostics;
using System.IO.Compression;
using SnesCore;

// snesrun <rom|zip> [--frames N] [--start] [--png out.png]    boot a game headless, print frame hashes, the picture size and the speed
// snessweep <dir> [--count N] [--seconds S] [--dat <file>] [--jobs N]    library smoke test (boots / black / crash / unsupported)
static partial class SnesTest
{
    /// <summary>Reads a .sfc/.smc, or the first one inside a .zip.</summary>
    internal static byte[] LoadRomFile(string path)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(path);
        using var z = ZipFile.OpenRead(path);
        foreach (var e in z.Entries)
        {
            string ext = Path.GetExtension(e.Name).ToLowerInvariant();
            if (ext is not (".sfc" or ".smc" or ".swc" or ".fig" or ".bin")) continue;
            if (e.Length > 16 << 20) throw new InvalidDataException("ROM too large");
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        throw new InvalidDataException("No Super NES ROM in the zip");
    }

    static uint FrameHash(Snes s)
    {
        uint h = 2166136261;
        int n = s.FrameWidth * s.FrameHeight;
        for (int i = 0; i < n; i++) h = (h ^ s.FrameBuffer[i]) * 16777619;
        return h;
    }

    static int DistinctColors(Snes s, int limit)
    {
        var set = new HashSet<uint>();
        int n = s.FrameWidth * s.FrameHeight;
        for (int i = 0; i < n && set.Count < limit; i += 7) set.Add(s.FrameBuffer[i]);
        return set.Count;
    }

    /// <summary>The text a test ROM wrote into a tilemap as ASCII tile numbers (low bytes of VRAM words).</summary>
    static string VramText(Snes s, int word, int len)
    {
        var c = new char[len];
        for (int i = 0; i < len; i++)
        {
            byte b = s.Ppu.Vram[(word + i) * 2];
            c[i] = b is >= 0x20 and < 0x7F ? (char)b : '.';
        }
        return new string(c);
    }

    static bool VramContains(Snes s, string text, int words = 0x8000)
    {
        for (int w = 0; w + text.Length <= words; w++)
        {
            int k = 0;
            while (k < text.Length && s.Ppu.Vram[(w + k) * 2] == text[k]) k++;
            if (k == text.Length) return true;
        }
        return false;
    }

    static int RunRoms(string snes, string? only, bool verbose)
    {
        int failed = 0;
        string gil = Path.Combine(snes, "gilyon");
        foreach (var (file, frames) in new[] { ("cputest/cputest-basic.sfc", 20000), ("cputest/cputest-full.sfc", 20000), ("spctest/spctest.sfc", 20000) })
        {
            string path = Path.Combine(gil, file);
            if (only != null && !file.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
            if (!File.Exists(path)) { Console.WriteLine($"missing {path}"); continue; }
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(File.ReadAllBytes(path));
            string result = "timeout";
            int f;
            for (f = 0; f < frames; f++)
            {
                s.RunFrame();
                if ((f & 15) != 0) continue;
                if (VramContains(s, "Success", 0x400)) { result = "Success"; break; }
                if (VramContains(s, "Failed", 0x400)) { result = "Failed"; break; }
            }
            bool ok = result == "Success";
            if (!ok) failed++;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} gilyon {file}: {result} after {f} frames; test {VramText(s, 0x6E, 4)}{(ok ? "" : "  " + VramText(s, 0xA0, 96))}");
        }
        // krom's CPU and SPC700 instruction tests print PASS / FAIL per line
        string krom = Path.Combine(snes, "peterlemon");
        if (Directory.Exists(krom))
        {
            var files = Directory.GetFiles(Path.Combine(krom, "CPUTest"), "*.sfc", SearchOption.AllDirectories).Order(StringComparer.Ordinal).ToList();
            int pass = 0, total = 0;
            foreach (var path in files)
            {
                if (only != null && !path.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                var s = new Snes();
                s.Apu.DiscardOutput = true;
                try { s.Load(File.ReadAllBytes(path)); }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException) { Console.WriteLine($"  SKIP {Path.GetFileName(path)}: {e.Message}"); continue; }
                for (int f = 0; f < 600; f++) s.RunFrame();
                bool anyFail = VramContains(s, "FAIL"), anyPass = VramContains(s, "PASS");
                total++;
                bool ok = anyPass && !anyFail;
                if (ok) pass++;
                if (!ok || verbose) Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} krom {Path.GetFileName(path)} (PASS text {anyPass}, FAIL text {anyFail})");
            }
            Console.WriteLine($"krom CPU tests: {pass}/{total}");
            failed += total - pass;
            // picture tests: boot and show something
            var pics = Directory.GetFiles(krom, "*.sfc", SearchOption.AllDirectories)
                .Where(p => !p.Contains("CPUTest", StringComparison.Ordinal) && !p.Contains("CHIP", StringComparison.Ordinal) && !p.Contains("MSU", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal).ToList();
            int shown = 0;
            foreach (var path in pics)
            {
                if (only != null && !path.Contains(only, StringComparison.OrdinalIgnoreCase)) continue;
                var s = new Snes();
                s.Apu.DiscardOutput = true;
                try { s.Load(File.ReadAllBytes(path)); }
                catch (Exception e) when (e is InvalidDataException or NotSupportedException) { continue; }
                for (int f = 0; f < 120; f++) s.RunFrame();
                int colors = DistinctColors(s, 3);
                if (colors > 1) shown++;
                if (verbose || colors <= 1) Console.WriteLine($"  {(colors > 1 ? "shows" : "BLANK")} {Path.GetRelativePath(krom, path)} {s.FrameWidth}x{s.FrameHeight} {FrameHash(s):X8}");
            }
            Console.WriteLine($"krom picture ROMs with a picture after 2 s: {shown}/{pics.Count}");
        }
        return failed;
    }

    static int RunStateChecks(string snes)
    {
        string path = Path.Combine(snes, "gilyon", "spctest", "spctest.sfc");
        if (!File.Exists(path)) { Console.WriteLine($"missing {path}"); return 0; }
        byte[] rom = File.ReadAllBytes(path);
        int failed = 0;
        // determinism: two consoles, the same frames
        var a = new Snes(); var b = new Snes();
        a.Apu.DiscardOutput = b.Apu.DiscardOutput = true;
        a.Load(rom); b.Load(rom);
        for (int f = 0; f < 120; f++) { a.RunFrame(); b.RunFrame(); }
        bool same = a.StateHash() == b.StateHash() && FrameHash(a) == FrameHash(b);
        Console.WriteLine($"  {(same ? "PASS" : "FAIL")} determinism (two consoles, 120 frames)");
        if (!same) failed++;
        // raw state round trip
        var ms = new MemoryStream();
        a.SaveStateRaw(ms);
        byte[] snap = ms.ToArray();
        for (int f = 0; f < 60; f++) a.RunFrame();
        uint h1 = a.StateHash();
        a.LoadStateRaw(snap);
        for (int f = 0; f < 60; f++) a.RunFrame();
        bool raw = a.StateHash() == h1;
        Console.WriteLine($"  {(raw ? "PASS" : "FAIL")} raw save state round trip ({snap.Length} bytes)");
        if (!raw) failed++;
        // file state into another console
        byte[] file = a.SaveState();
        b.LoadState(file);
        for (int f = 0; f < 60; f++) { a.RunFrame(); b.RunFrame(); }
        bool fileOk = a.StateHash() == b.StateHash();
        Console.WriteLine($"  {(fileOk ? "PASS" : "FAIL")} save state file into a second console ({file.Length} bytes)");
        if (!fileOk) failed++;
        // a damaged file is refused and leaves the console as it was
        uint before = b.StateHash();
        file[^5] ^= 0x55;
        bool refused = false;
        try { b.LoadState(file); } catch (InvalidDataException) { refused = true; }
        bool damaged = b.StateHash() == before;
        Console.WriteLine($"  {(damaged ? "PASS" : "FAIL")} damaged save state {(refused ? "refused" : "loaded")}, console unchanged");
        if (!damaged) failed++;
        return failed;
    }

    /// <summary>snesrun: boots one game headless and reports.</summary>
    public static int Boot(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: snesrun <rom|zip> [--frames N] [--start]"); return 2; }
        int frames = 600;
        bool start = false;
        string? png = null;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--start") start = true;
            else if (a[i] == "--png") png = a[++i];
        }
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        try { s.Load(LoadRomFile(a[1])); }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException) { Console.WriteLine($"not loaded: {e.Message}"); return 1; }
        var c = s.Cart!;
        Console.WriteLine($"{c.Title} | {c.Mapping} header {c.HeaderOffset:X} | {c.Rom.Length / 1024} KiB ROM, {c.Sram.Length / 1024} KiB RAM{(c.HasBattery ? " battery" : "")} | {(c.FastRom ? "FastROM" : "SlowROM")} | {s.RegionName} {s.FrameRate:F4} Hz");
        var sw = Stopwatch.StartNew();
        for (int f = 1; f <= frames; f++)
        {
            if (start) s.SetButtons(0, (ushort)(f % 120 is >= 100 and < 106 ? 0x0008 : f % 120 is >= 60 and < 66 ? 0x0100 : 0));
            s.RunFrame();
            if (f % 60 == 0) Console.WriteLine($"  frame {f}: {s.FrameWidth}x{s.FrameHeight} hash {FrameHash(s):X8} colours {DistinctColors(s, 256)} PC {s.Cpu.PBR:X2}:{s.Cpu.PC:X4} SPC {s.Apu.Smp.PC:X4}");
        }
        Console.WriteLine($"{frames} frames in {sw.Elapsed.TotalSeconds:F2} s = {frames / sw.Elapsed.TotalSeconds:F0} fps headless");
        if (png != null) PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png);
        return 0;
    }

    /// <summary>snessweep: boots a spread of a library's games and sorts them into boots / black screen / crash / unsupported.</summary>
    public static int Sweep(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: snessweep <dir> [--count N] [--seconds S] [--dat file] [--jobs N]"); return 2; }
        int count = 100, seconds = 30, jobs = Limits.MaxThreads;
        string? dat = null;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--count") count = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--seconds") seconds = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--dat") dat = a[++i];
            else if (a[i] == "--jobs") jobs = Math.Min(Limits.MaxThreads, int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture));
        }
        var names = new Dictionary<uint, string>();
        if (dat != null)
        {
            var doc = System.Xml.Linq.XDocument.Load(dat);
            foreach (var r in doc.Descendants("rom"))
            {
                string? crc = (string?)r.Attribute("crc");
                string? game = (string?)r.Parent?.Attribute("name");
                if (crc != null && game != null) names[Convert.ToUInt32(crc, 16)] = game;
            }
        }
        var all = Directory.GetFiles(a[1], "*.zip").Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var pick = new List<string>();
        for (int i = 0; i < count && all.Length > 0; i++) pick.Add(all[(int)((long)i * all.Length / count)]);
        var results = new string[pick.Count];
        var sw = Stopwatch.StartNew();
        long totalFrames = 0;
        Limits.ForEach(Enumerable.Range(0, pick.Count), jobs, i =>
        {
            string name = Path.GetFileNameWithoutExtension(pick[i]);
            string cat;
            string detail = "";
            try
            {
                byte[] rom = LoadRomFile(pick[i]);
                var s = new Snes();
                s.Apu.DiscardOutput = true;
                try { s.Load(rom); }
                catch (SnesUnsupportedChipException e) { results[i] = $"unsupported\t{name}\t{e.Message}"; return; }
                catch (InvalidDataException e) { results[i] = $"not loaded\t{name}\t{e.Message}"; return; }
                if (names.Count > 0)
                {
                    using var z = ZipFile.OpenRead(pick[i]);
                    var e0 = z.Entries.FirstOrDefault();
                    if (e0 != null && names.TryGetValue(e0.Crc32, out var dn)) name = dn;
                }
                int frames = seconds * 60, colorful = 0;
                for (int f = 1; f <= frames; f++)
                {
                    // Start and A presses every two seconds after the first three
                    int ph = f % 120;
                    s.SetButtons(0, (ushort)(f > 180 && ph < 6 ? 0x0008 : f > 180 && ph is >= 60 and < 66 ? 0x0100 : 0));
                    s.RunFrame();
                    if (f % 30 == 0 && DistinctColors(s, 8) >= 4) colorful++;
                }
                Interlocked.Add(ref totalFrames, frames);
                int last = DistinctColors(s, 64);
                cat = s.Cpu.Stopped ? "crash (STP)" : last >= 4 ? "boots" : colorful > 0 ? "boots (blank at the end)" : "black screen";
                detail = $"{s.FrameWidth}x{s.FrameHeight} colours {last} lively {colorful}/{frames / 30} {s.Cart!.Mapping}";
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                cat = "crash";
                detail = $"{e.GetType().Name}: {e.Message}";
            }
            results[i] = $"{cat}\t{name}\t{detail}";
        });
        foreach (var g in results.GroupBy(r => r.Split('\t')[0]).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"{g.Key}: {g.Count()}");
            foreach (var r in g) { var p = r.Split('\t'); Console.WriteLine($"    {p[1]}  {p[2]}"); }
        }
        Console.WriteLine($"{pick.Count} games, {totalFrames} frames in {sw.Elapsed.TotalSeconds:F0} s ({totalFrames / sw.Elapsed.TotalSeconds:F0} fps over {jobs} threads)");
        return 0;
    }
}
