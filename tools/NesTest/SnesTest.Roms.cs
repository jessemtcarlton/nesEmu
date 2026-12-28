using System.Diagnostics;
using System.IO.Compression;
using SnesCore;

// snesrun <rom|zip> [--frames N] [--start] [--png out.png] [--trace N] [--gsutrace N [--gsufirst F]]    boot a game headless, print frame
//   hashes, the picture size and the speed; --gsutrace keeps the Super FX's last N steps (or, with --gsufirst, its first N from frame F);
//   --sa1trace N the SA-1's last N steps; --watch-bw OFFSET who changes a BW-RAM byte; --start-until F presses Start / A up to frame F;
//   --msu uses the MSU-1 files beside the game; --spctrace N the SPC700's last N instructions; --ports-from F logs the sound ports from frame F;
//   --watch-bus ADDRESS who changes a byte of the bus (work RAM); --baseline-input plays the baseline's input script on pad 1;
//   --png-at F,F,... writes the picture after those frames as <png name>-<F>.png; --audio keeps the sound and prints, with each
//   frame line, a hash of the samples so far and the level (RMS) since the last line; --substep lists the SPC700 port reads that see a console write made while
//   their instruction was stopped partway (a whole-instruction catch-up made them before the write: they saw the old value);
//   --sweep-input plays snessweep's input (Start and A every two seconds after the first three); --hold MASK[@F] holds buttons
//   from frame F; --input F:MASK,... holds MASK from each frame F; --pulse MASK:PERIOD:LENGTH[@F] presses MASK LENGTH frames of
//   every PERIOD; --overclock N gives the CPU N% more time a frame; --scroll-log F prints BG1-3 HOFS/VOFS after each frame from F;
//   --watch-write LO[-HI][@F] lists the CPU's writes (and DMA's to the B bus) to those addresses with the line and clock
//   (--watch-max N of them, 400 by default); --port-cycles adds the SPC700 cycle and the CPU's line and clock to --ports;
//   --inspect-at F prints the BG mode, the layers and the sprites on screen after frame F (with --png, each layer's map)
// snessweep <dir> [--count N] [--seconds S] [--dat <file>] [--jobs N] [--json <file> [--set <id> --name <text>]] [--list <file>]
//   [--chip <SnesChip name>] [--shots <dir>]: library smoke test (boots / frozen / black / crash / unsupported); --list sweeps only
//   the zips named in the file (one per line); --chip every game whose header asks for that chip; frozen: a picture that changed
//   at most once in the run (sampled every 30 frames), often a hang; --shots writes the last picture of every game not booting
//   to <dir>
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

    /// <summary>FNV-1a of the visible picture (sweep: did it change).</summary>
    static uint PictureHash(Snes s)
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
        // sound: one second of frames gives one second of host samples at each host rate (the DSP's 32 kHz resampled up);
        // it once gave 32000 a second at any rate: two thirds of what a 48 kHz host needs, heard as pulsing.
        foreach (int rate in new[] { 44100, 48000 })
        {
            var s = new Snes { SampleRate = rate };
            s.Load(rom);
            var buf = new float[rate];
            for (int f = 0; f < 30; f++) { s.RunFrame(); s.ReadSamples(buf); }
            long got = 0;
            int frames = (int)Math.Round(s.FrameRate * 2);
            for (int f = 0; f < frames; f++) { s.RunFrame(); got += s.ReadSamples(buf) / 2; }
            double perSecond = got / (frames / s.FrameRate);
            bool ok = Math.Abs(perSecond - rate) < rate * 0.002;
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} sound at {rate} Hz: {perSecond:F0} samples a second");
            if (!ok) failed++;
        }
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
        bool start = false, msu = false, baselineInput = false, sweepInput = false, keepAudio = false, substep = false;
        var pngAt = new HashSet<int>();
        int startUntil = int.MaxValue;
        string? png = null;
        int portLog = 0, trace = 0, sa1Trace = 0, gsuTrace = 0, gsuFirst = -1, spcTrace = 0, portFrom = 0;
        int frameNow = 0, holdFrom = 0, overclock = 0, scrollFrom = int.MaxValue;
        ushort holdMask = 0;
        var script = new List<(int From, ushort Mask)>();
        var pulses = new List<(ushort Mask, int Period, int Length, int From)>();
        uint writeLo = 1, writeHi = 0;
        bool portCycles = false;
        int inspectAt = -1;
        int writeFrom = 0, watchMax = 400, writesShown = 0;
        uint stopAt = uint.MaxValue, countPc = uint.MaxValue;
        int watchBw = -1, watchShown = 0, watchBus = -1, stopFrom = 0;
        long hits = 0;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--frames") frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--start") start = true;
            else if (a[i] == "--audio") keepAudio = true;
            else if (a[i] == "--substep") substep = true;
            else if (a[i] == "--msu") msu = true; // the MSU-1 files beside the game are used, and the sound is kept (counts and levels printed)
            else if (a[i] == "--start-until") { start = true; startUntil = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); }
            else if (a[i] == "--png") png = a[++i];
            else if (a[i] == "--count-pc") countPc = Convert.ToUInt32(a[++i], 16);
            else if (a[i] == "--stop-at") stopAt = Convert.ToUInt32(a[++i], 16);
            else if (a[i] == "--trace") trace = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--watch-bw") watchBw = Convert.ToInt32(a[++i], 16);
            else if (a[i] == "--stop-from") stopFrom = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--watch-bus") watchBus = Convert.ToInt32(a[++i], 16);
            else if (a[i] == "--sa1trace") sa1Trace = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--ports") portLog = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--gsutrace") gsuTrace = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--gsufirst") gsuFirst = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--spctrace") spcTrace = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--baseline-input") baselineInput = true;
            else if (a[i] == "--sweep-input") sweepInput = true;
            else if (a[i] == "--png-at") pngAt.UnionWith(a[++i].Split(',').Select(x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture)));
            else if (a[i] == "--ports-from") portFrom = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            // --hold MASK[@FROM]: these buttons (hex, bit 0..11 = B Y Select Start Up Down Left Right A X L R) held from that frame on
            else if (a[i] == "--hold")
            {
                var hp = a[++i].Split('@');
                holdMask = Convert.ToUInt16(hp[0], 16);
                if (hp.Length > 1) holdFrom = int.Parse(hp[1], System.Globalization.CultureInfo.InvariantCulture);
            }
            // --input F:MASK[,F:MASK...]: pad 1 holds MASK (hex) from frame F until the next entry's frame
            else if (a[i] == "--input")
                foreach (var e in a[++i].Split(','))
                {
                    var ep = e.Split(':');
                    script.Add((int.Parse(ep[0], System.Globalization.CultureInfo.InvariantCulture), Convert.ToUInt16(ep[1], 16)));
                }
            // --pulse MASK:PERIOD:LENGTH[@FROM]: MASK (hex) pressed for LENGTH frames of every PERIOD from that frame on
            else if (a[i] == "--pulse")
            {
                var pp = a[++i].Split('@');
                var q = pp[0].Split(':');
                pulses.Add((Convert.ToUInt16(q[0], 16), int.Parse(q[1], System.Globalization.CultureInfo.InvariantCulture),
                    int.Parse(q[2], System.Globalization.CultureInfo.InvariantCulture),
                    pp.Length > 1 ? int.Parse(pp[1], System.Globalization.CultureInfo.InvariantCulture) : 0));
            }
            // --inspect-at F: after frame F, the BG mode, the layers (scroll, size, enable) and the sprites on screen; with --png,
            // each background's whole map as <png name>-<F>-bgN.png
            else if (a[i] == "--inspect-at") inspectAt = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--overclock") overclock = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            // --scroll-log FROM: BG1-3 HOFS / VOFS at the end of each frame from that frame on (the values the last lines used)
            // --watch-write LO[-HI][@FROM]: CPU writes (and DMA writes to the B bus, marked "dma") to those addresses, with the line and clock
            else if (a[i] == "--watch-write")
            {
                var wp = a[++i].Split('@');
                var r = wp[0].Split('-');
                writeLo = Convert.ToUInt32(r[0], 16);
                writeHi = r.Length > 1 ? Convert.ToUInt32(r[1], 16) : writeLo;
                if (wp.Length > 1) writeFrom = int.Parse(wp[1], System.Globalization.CultureInfo.InvariantCulture);
            }
            else if (a[i] == "--port-cycles") portCycles = true; // --ports lines with the SPC700 cycle and the CPU's line and clock
            else if (a[i] == "--watch-max") watchMax = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--scroll-log") scrollFrom = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
        }
        var s = new Snes { MsuMedia = msu ? SnesMsuMedia.ForPath(a[1]) : null };
        if (overclock > 0) s.Enhancements = new NesCore.Systems.Enhancements(false, overclock, false);
        s.Apu.DiscardOutput = !msu && !keepAudio;
        Console.WriteLine(SnesCartridge.DescribeHeaders(LoadRomFile(a[1])));
        try { s.Load(LoadRomFile(a[1])); }
        catch (Exception e) when (e is InvalidDataException or NotSupportedException) { Console.WriteLine($"not loaded: {e.Message}"); return 1; }
        var c = s.Cart!;
        if (writeLo <= writeHi)
            s.WriteHook = (addr, v, dma) =>
            {
                if (frameNow < writeFrom || writesShown >= watchMax) return;
                uint lin = (addr & 0x400000) == 0 && (addr & 0xFFFF) < 0x8000 ? addr & 0xFFFF : addr;
                if (lin < writeLo || lin > writeHi) return;
                writesShown++;
                var (line, clk) = s.Beam;
                Console.WriteLine($"  write {addr:X6} = {v:X2}{(dma ? " dma" : "")} @ {s.Cpu.PBR:X2}:{s.Cpu.PC:X4} frame {frameNow} line {line} clock {clk}");
            };
        var ring = new string[Math.Max(trace, 1)];
        long steps = 0;
        // --watch-bw OFFSET: print which CPU (and where) changed that BW-RAM byte, checked before each instruction of either CPU
        int watched = watchBw >= 0 ? c.Sram[watchBw] : 0;
        void Watch(string who, uint at)
        {
            if (watchBw < 0 || c.Sram[watchBw] == watched || watchShown >= 40) return;
            Console.WriteLine($"  BW-RAM {watchBw:X5}: {watched:X2} -> {c.Sram[watchBw]:X2} before {who} {at:X6} (frame {s.FrameCount})");
            watched = c.Sram[watchBw];
            watchShown++;
        }
        // --watch-bus ADDRESS: print the instruction (the one before) that changed that byte of the console's bus (work RAM)
        int busWatched = watchBus >= 0 ? s.PeekBus(watchBus) : 0;
        if (trace > 0 || countPc != uint.MaxValue || watchBw >= 0 || watchBus >= 0)
            s.StepHook = () =>
            {
                var cpu = s.Cpu;
                uint at = (uint)cpu.PBR << 16 | cpu.PC;
                Watch("SNES", at);
                if (watchBus >= 0 && s.PeekBus(watchBus) != busWatched && watchShown < 200)
                {
                    Console.WriteLine($"  {watchBus:X6}: {busWatched:X2} -> {s.PeekBus(watchBus):X2} by {(steps > 0 ? ring[(steps - 1) % ring.Length] : "?")} (frame {s.FrameCount})");
                    busWatched = s.PeekBus(watchBus);
                    watchShown++;
                }
                if (at == countPc) hits++;
                if (at == stopAt && frameNow >= stopFrom)
                {
                    stopAt = uint.MaxValue;
                    Console.WriteLine($"  -- reached {at:X6} in frame {s.FrameCount} at line {LinePosition(s)}, the instructions before it:");
                    for (long k = Math.Max(0, steps - ring.Length); k < steps; k++) Console.WriteLine("  " + ring[k % ring.Length]);
                }
                ring[steps++ % ring.Length] = $"{at:X6} {s.PeekBus((int)at):X2} {s.PeekBus((int)at + 1):X2} {s.PeekBus((int)at + 2):X2} {s.PeekBus((int)at + 3):X2}  A={cpu.A:X4} X={cpu.X:X4} Y={cpu.Y:X4} S={cpu.S:X4} D={cpu.D:X4} DB={cpu.DBR:X2} P={cpu.P:X2}{(cpu.E ? " E" : "")} L{s.Beam.Line} C{s.Beam.Clock} M{s.MasterClock}";
            };
        // --sa1trace N: the SA-1 CPU's last N instructions at the end (opcode bytes as the console sees that address)
        var sa1Ring = new string[Math.Max(sa1Trace, 1)];
        long sa1Steps = 0;
        if ((sa1Trace > 0 || watchBw >= 0) && s.Coprocessor is SnesSa1 sa1)
            sa1.StepHook = () =>
            {
                var cpu = sa1.Cpu;
                uint at = (uint)cpu.PBR << 16 | cpu.PC;
                Watch("SA-1", at);
                sa1Ring[sa1Steps++ % sa1Ring.Length] = $"{at:X6} {s.PeekBus((int)at):X2} {s.PeekBus((int)at + 1):X2} {s.PeekBus((int)at + 2):X2} {s.PeekBus((int)at + 3):X2}  A={cpu.A:X4} X={cpu.X:X4} Y={cpu.Y:X4} S={cpu.S:X4} D={cpu.D:X4} DB={cpu.DBR:X2} P={cpu.P:X2}{(cpu.E ? " E" : "")}";
            };
        var gsuRing = new string[Math.Max(gsuTrace, 1)];
        long gsuSteps = 0;
        if (gsuTrace > 0 && s.SuperFx is { } gsu)
            gsu.StepHook = (pbr, pc) =>
            {
                if (gsuFirst >= 0 && (frameNow < gsuFirst || gsuSteps >= gsuRing.Length)) return;
                var sb = new System.Text.StringBuilder();
                sb.Append(System.Globalization.CultureInfo.InvariantCulture, $"{pbr:X2}:{pc:X4} {s.PeekBus(pbr << 16 | pc):X2} SFR {gsu.Sfr:X4}");
                for (int r = 0; r < 16; r++) sb.Append(System.Globalization.CultureInfo.InvariantCulture, $" {gsu.GetRegister(r):X4}");
                gsuRing[gsuSteps++ % gsuRing.Length] = sb.ToString();
            };
        // --spctrace N: the SPC700's last N instructions at the end (opcode bytes from audio RAM, so the boot ROM area shows RAM)
        var spcRing = new string[Math.Max(spcTrace, 1)];
        long spcSteps = 0;
        if (spcTrace > 0)
        {
            var smp = s.Apu.Smp;
            var ram = s.Apu.Ram;
            smp.StepHook = () =>
            {
                int p = smp.PC;
                spcRing[spcSteps++ % spcRing.Length] = $"{p:X4} {ram[p]:X2} {ram[(p + 1) & 0xFFFF]:X2} {ram[(p + 2) & 0xFFFF]:X2}  A={smp.A:X2} X={smp.X:X2} Y={smp.Y:X2} SP={smp.SP:X2} PSW={smp.Psw:X2} cyc {s.Apu.Cycles}";
            };
        }
        // --substep: a console write made while the SPC700 is stopped partway through an instruction, and a read of that port
        // later in the same instruction (no instruction started in between) that sees a new value
        int substepCount = 0;
        if (substep)
        {
            var smp = s.Apu.Smp;
            long starts = 0;
            var chained = smp.StepHook;
            smp.StepHook = () => { starts++; chained?.Invoke(); };
            var writtenIn = new long[4];
            var before = new byte[4];
            Array.Fill(writtenIn, -1);
            s.ApuPortLog = (r, v, w) =>
            {
                if (!w || !smp.InInstruction) return;
                if (writtenIn[r & 3] != starts) before[r & 3] = s.Apu.PortIn[r & 3];
                writtenIn[r & 3] = starts;
            };
            s.Apu.SpcPortRead = (p, v) =>
            {
                if (writtenIn[p] != starts || v == before[p]) return;
                writtenIn[p] = -1;
                if (substepCount++ < 20) Console.WriteLine($"  substep: frame {frameNow} SPC700 {smp.PC:X4} cycle {s.Apu.Cycles} reads port {p} = {v:X2}, was {before[p]:X2} when its instruction stopped");
            };
        }
        if (portLog > 0)
        {
            string last = "";
            int repeat = 0;
            s.ApuPortLog = (r, v, w) =>
            {
                if (portLog <= 0 || frameNow < portFrom) return;
                string line = $"{(w ? "W" : "R")} 21{r:X2} {v:X2} @ {s.Cpu.PBR:X2}:{s.Cpu.PC:X4} SPC {s.Apu.Smp.PC:X4}";
                if (portCycles) line += $" cyc {s.Apu.Cycles} L{s.Beam.Line} C{s.Beam.Clock}";
                if (line == last) { repeat++; return; }
                if (repeat > 0) Console.WriteLine($"    (x{repeat})");
                repeat = 0; last = line; portLog--;
                Console.WriteLine("    " + line);
            };
        }
        Console.WriteLine($"{c.Title} | {c.Mapping} header {c.HeaderOffset:X} | {c.Rom.Length / 1024} KiB ROM, {c.Sram.Length / 1024} KiB RAM{(c.HasBattery ? " battery" : "")} | {(c.FastRom ? "FastROM" : "SlowROM")} | {s.RegionName} {s.FrameRate:F4} Hz");
        var sw = Stopwatch.StartNew();
        var audio = new float[1 << 16];
        long audioSamples = 0, audioNonZero = 0;
        double audioPeak = 0, audioSquares = 0;
        uint audioHash = 2166136261; // FNV-1a over the samples' bits (--audio)
        double lineSquares = 0;
        long lineSamples = 0;
        for (int f = 1; f <= frames; f++)
        {
            frameNow = f;
            if (start) s.SetButtons(0, (ushort)(f > startUntil ? 0 : f % 120 is >= 100 and < 106 ? 0x0008 : f % 120 is >= 60 and < 66 ? 0x0100 : 0));
            if (baselineInput) s.SetButtons(0, SnesAddOnTest.Script(f - 1));
            if (sweepInput) s.SetButtons(0, SweepButtons(f));
            if (holdMask != 0 && f >= holdFrom) s.SetButtons(0, (ushort)(s.GetButtons(0) | holdMask));
            if (script.Count > 0 || pulses.Count > 0)
            {
                ushort b = script.Count > 0 ? (ushort)0 : s.GetButtons(0);
                foreach (var (from, mask) in script) if (f >= from) b = mask;
                foreach (var (mask, period, length, from) in pulses) if (f >= from && (f - from) % period < length) b |= mask;
                s.SetButtons(0, b);
            }
            s.RunFrame();
            if (f == inspectAt) Inspect(s, png, f);
            if (f >= scrollFrom) Console.WriteLine($"  scroll {f}: {ScrollRegisters(s)}{(s.LagFrame ? " lag" : "")}");
            if (png != null && pngAt.Contains(f))
                PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, Path.ChangeExtension(png, null) + $"-{f}.png");
            if (msu)
                for (int n = s.ReadSamples(audio); n > 0; n = s.ReadSamples(audio))
                    for (int k = 0; k < n; k++)
                    {
                        double v = audio[k];
                        audioSamples++;
                        if (v != 0) audioNonZero++;
                        audioPeak = Math.Max(audioPeak, Math.Abs(v));
                        audioSquares += v * v;
                    }
            if (keepAudio && !msu)
                for (int n = s.ReadSamples(audio); n > 0; n = s.ReadSamples(audio))
                    for (int k = 0; k < n; k++)
                    {
                        uint bits = BitConverter.SingleToUInt32Bits(audio[k]);
                        for (int b = 0; b < 32; b += 8) audioHash = (audioHash ^ (bits >> b & 0xFF)) * 16777619;
                        lineSquares += (double)audio[k] * audio[k];
                        lineSamples++;
                    }
            if (keepAudio && f % 60 == 0)
            {
                Console.WriteLine($"  frame {f}: audio {audioHash:X8} level {(lineSamples > 0 ? Math.Sqrt(lineSquares / lineSamples) : 0):F4}");
                lineSquares = 0; lineSamples = 0;
            }
            if (f % 60 == 0) Console.WriteLine($"  frame {f}: hits {hits} {s.FrameWidth}x{s.FrameHeight} hash {FrameHash(s):X8} colours {DistinctColors(s, 256)} PC {s.Cpu.PBR:X2}:{s.Cpu.PC:X4} SPC {s.Apu.Smp.PC:X4}{(s.SuperFx is { } fx ? $" GSU {(fx.Running ? "run" : "stop")} {fx.ReadPort(0x3034, 0):X2}:{fx.GetRegister(15):X4} SFR {fx.Sfr:X4} clock {fx.Clock}" : "")}");
        }
        Console.WriteLine($"{frames} frames in {sw.Elapsed.TotalSeconds:F2} s = {frames / sw.Elapsed.TotalSeconds:F0} fps headless");
        if (substep) Console.WriteLine($"substep: {substepCount} SPC700 port reads saw a console write made while their instruction was stopped");
        if (trace > 0)
            for (long k = Math.Max(0, steps - ring.Length); k < steps; k++) Console.WriteLine("  " + ring[k % ring.Length]);
        if (s.Coprocessor is SnesSa1 chip)
        {
            Console.WriteLine("SA-1 ports: " + chip.Describe());
            var bw = s.Cart!.Sram;
            Console.Write("BW-RAM bytes other than FFh per 2 KiB:");
            for (int k = 0; k < bw.Length; k += 0x800) Console.Write($" {bw.AsSpan(k, Math.Min(0x800, bw.Length - k)).ToArray().Count(b => b != 0xFF)}");
            Console.WriteLine();
            Console.WriteLine($"CGRAM 0-7: {string.Join(' ', Enumerable.Range(0, 8).Select(i => (s.Ppu.Cgram[i * 2] | s.Ppu.Cgram[i * 2 + 1] << 8).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)))}");
        }
        if (sa1Trace > 0)
        {
            Console.WriteLine("  SA-1:");
            for (long k = Math.Max(0, sa1Steps - sa1Ring.Length); k < sa1Steps; k++) Console.WriteLine("  " + sa1Ring[k % sa1Ring.Length]);
        }
        if (spcTrace > 0)
            for (long k = Math.Max(0, spcSteps - spcRing.Length); k < spcSteps; k++) Console.WriteLine("  spc " + spcRing[k % spcRing.Length]);
        if (gsuTrace > 0)
            for (long k = Math.Max(0, gsuSteps - gsuRing.Length); k < gsuSteps; k++) Console.WriteLine("  gsu " + gsuRing[k % gsuRing.Length]);
        uint pc = (uint)s.Cpu.PBR << 16 | s.Cpu.PC;
        Console.Write($"A={s.Cpu.A:X4} X={s.Cpu.X:X4} Y={s.Cpu.Y:X4} S={s.Cpu.S:X4} D={s.Cpu.D:X4} DBR={s.Cpu.DBR:X2} P={s.Cpu.P:X2} E={s.Cpu.E} bytes at PC-16:");
        for (int i = -16; i < 16; i++) Console.Write($" {s.PeekBus((int)(pc + i)):X2}");
        Console.WriteLine();
        Console.Write("direct page:");
        for (int i = 0; i < 0x100; i++) Console.Write($"{(i % 32 == 0 ? "\n  " : " ")}{s.PeekBus(s.Cpu.D + i):X2}");
        Console.WriteLine();
        Console.WriteLine($"APU ports out {s.Apu.PortOut[0]:X2} {s.Apu.PortOut[1]:X2} {s.Apu.PortOut[2]:X2} {s.Apu.PortOut[3]:X2} in {s.Apu.PortIn[0]:X2} {s.Apu.PortIn[1]:X2} {s.Apu.PortIn[2]:X2} {s.Apu.PortIn[3]:X2}");
        if (spcTrace > 0) Console.WriteLine($"SPC700 PC {s.Apu.Smp.PC:X4}, last writes to F0-FF: {string.Join(' ', s.Apu.Ram.AsSpan(0xF0, 16).ToArray().Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)))}");
        if (msu) MsuReport(s, audioSamples, audioNonZero, audioPeak, audioSquares);
        if (png != null) PaletteTest.WritePng(s.FrameBuffer, s.FrameWidth, s.FrameHeight, png);
        return 0;
    }

    /// <summary>The sweep's input on pad 1: Start and A, each for 6 frames, every two seconds after the first three.</summary>
    internal static ushort SweepButtons(int frame)
    {
        int ph = frame % 120;
        return (ushort)(frame > 180 && ph < 6 ? 0x0008 : frame > 180 && ph is >= 60 and < 66 ? 0x0100 : 0);
    }

    /// <summary>Games whose sweep result was looked at by eye (docs/site/data/platforms/snes.json, "Sweep false alarms"): the
    /// check word written instead of the automatic one, and why. Menus in 3 colours are below the 4-colour line; a game that
    /// needs hardware the core does not emulate is unsupported.</summary>
    static readonly Dictionary<string, (string Check, string Note)> SweepNotes = new(StringComparer.Ordinal)
    {
        ["Brain Lord (USA)"] = ("boots", "looked at: a 3-colour menu"),
        ["Paladin's Quest (USA)"] = ("boots", "looked at: a 3-colour menu"),
        ["Hokuto no Ken 5 - Tenma Ryuuseiden Ai Zetsu Shou (Japan)"] = ("boots", "looked at: a 3-colour menu"),
        ["Mouryou Senki Madara 2 (Japan)"] = ("boots", "looked at: black after the name entry until A is held, then the town and its dialogue"),
        ["Ryuukiheidan Dunzarv (Japan)"] = ("boots", "looked at: waits on its map for the D-pad, which the sweep never presses"),
        ["Ganso Pachinko Ou (Japan)"] = ("unsupported", "asks for its pachinko controller (not emulated)"),
        ["Get in the Hole (Japan)"] = ("unsupported", "asks for its sensor mat (not emulated)"),
        ["Super Famicom Box 4S Attraction (Japan)"] = ("unsupported", "made for the Super Famicom Box (unverified)"),
        ["PowerFest 94 (USA) (Competition Cart)"] = ("unsupported", "competition cartridge for event hardware or settings (unverified)"),
        ["Super Nintendo Campus Challenge 1992 (Japan) (En) (Competition Cart)"] = ("unsupported", "competition cartridge for event hardware or settings (unverified)"),
    };

    /// <summary>The chip's name as the documents write it, for a set's title (the SnesChip name otherwise).</summary>
    static string ChipLabel(string chip) => chip switch { "Sa1" => "SA-1", "SuperFx" => "Super FX", "Cx4" => "Cx4", "Dsp" => "DSP-1", _ => chip };

    /// <summary>snessweep: boots a spread of a library's games and sorts them into boots / black screen / crash / unsupported.</summary>
    public static int Sweep(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: snessweep <dir> [--count N] [--seconds S] [--dat file] [--jobs N] [--json file [--set id --name text]] [--list file] [--chip name] [--shots dir] [--progress]"); return 2; }
        int count = 100, seconds = 30, jobs = Limits.MaxThreads;
        string? dat = null, json = null, list = null, shots = null;
        string set = "snes", setName = "Super NES / Super Famicom";
        string? chip = null;
        bool nameGiven = false, progress = false;
        for (int i = 2; i < a.Length; i++)
        {
            if (a[i] == "--count") count = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--seconds") seconds = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture);
            else if (a[i] == "--dat") dat = a[++i];
            else if (a[i] == "--json") json = a[++i];
            else if (a[i] == "--list") list = a[++i];
            else if (a[i] == "--shots") shots = a[++i];
            else if (a[i] == "--set") set = a[++i];
            else if (a[i] == "--name") { setName = a[++i]; nameGiven = true; }
            else if (a[i] == "--jobs") jobs = Math.Min(Limits.MaxThreads, int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture));
            // --chip: every game of the folder whose header asks for that chip (SnesChip name, e.g. Sa1), written as its own --set
            else if (a[i] == "--chip") chip = a[++i];
            // --progress: each game's name on stderr as it starts (a crash that ends the process then names its game)
            else if (a[i] == "--progress") progress = true;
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
        if (list != null)
        {
            var wanted = File.ReadAllLines(list).Select(l => l.Trim()).Where(l => l.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
            all = [.. all.Where(f => wanted.Contains(Path.GetFileName(f)))];
            count = Math.Min(count, all.Length);
        }
        if (chip != null) all = all.Where(f => SnesChipTest.ChipOf(f) == chip).ToArray();
        var pick = new List<string>();
        if (chip != null) pick.AddRange(all);
        else for (int i = 0; i < count && all.Length > 0; i++) pick.Add(all[(int)((long)i * all.Length / count)]);
        var results = new string[pick.Count];
        var checks = new LayerCheck?[pick.Count];
        if (shots != null) Directory.CreateDirectory(shots);
        var sw = Stopwatch.StartNew();
        long totalFrames = 0;
        // --progress: the games running, their frame and the two CPUs' places, every minute, for any running over a minute
        var running = new System.Collections.Concurrent.ConcurrentDictionary<int, (Snes S, int[] Frame, Stopwatch Since)>();
        using var watch = progress ? new System.Threading.Timer(_ =>
        {
            foreach (var (k, r) in running)
                if (r.Since.Elapsed.TotalSeconds >= 60)
                    Console.Error.WriteLine($"running {Path.GetFileNameWithoutExtension(pick[k])} {r.Since.Elapsed.TotalSeconds:F0} s frame {r.Frame[0]} PC {r.S.Cpu.PBR:X2}:{r.S.Cpu.PC:X4} SPC {r.S.Apu.Smp.PC:X4}");
        }, null, 60000, 60000) : null;
        Limits.ForEach(Enumerable.Range(0, pick.Count), jobs, i =>
        {
            string name = Path.GetFileNameWithoutExtension(pick[i]);
            if (progress) Console.Error.WriteLine($"start {name}");
            var frameNow = new int[1];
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
                var layers = checks[i] = LayerCheck.For(s);
                if (layers != null) layers.Title = name;
                var pictures = new HashSet<uint>();
                if (progress) running[i] = (s, frameNow, Stopwatch.StartNew());
                for (int f = 1; f <= frames; f++)
                {
                    frameNow[0] = f;
                    s.SetButtons(0, SweepButtons(f));
                    layers?.Before();
                    s.RunFrame();
                    layers?.After();
                    if (f % 30 == 0 && DistinctColors(s, 8) >= 4) colorful++;
                    if (f % 30 == 0) pictures.Add(PictureHash(s));
                }
                Interlocked.Add(ref totalFrames, frames);
                int last = DistinctColors(s, 64);
                cat = s.Cpu.Stopped ? "crash (STP)" : last >= 4 ? (pictures.Count <= 2 ? "frozen" : "boots") : colorful > 0 ? "boots (blank at the end)" : "black screen";
                detail = $"{s.FrameWidth}x{s.FrameHeight} colours {last} lively {colorful}/{frames / 30} pictures {pictures.Count} {s.Cart!.Mapping}";
                // a game looked at by eye whose result the automatic check misreads: its note replaces the check (a crash stays)
                if (cat is not ("boots" or "crash (STP)") && SweepNotes.TryGetValue(name, out var known))
                {
                    cat = known.Check;
                    detail = $"{known.Note}; {detail}";
                }
                if (layers != null && layers.Flags() is { Count: > 0 } flags)
                {
                    if (cat == "boots") cat = LayerCheck.Kind(flags)!;
                    detail += " " + string.Join("; ", flags);
                }
                if (shots != null && cat != "boots")
                    GbaTest.SavePng(Path.Combine(shots, string.Concat(name.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch)) + ".png"),
                        s.FrameBuffer, s.FrameWidth, s.FrameHeight);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                cat = "crash";
                detail = $"{e.GetType().Name}: {e.Message}";
            }
            results[i] = $"{cat}\t{name}\t{detail}";
            running.TryRemove(i, out _);
            if (progress) Console.Error.WriteLine($"done {name}: {cat}");
        });
        foreach (var g in results.GroupBy(r => r.Split('\t')[0]).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            Console.WriteLine($"{g.Key}: {g.Count()}");
            foreach (var r in g) { var p = r.Split('\t'); Console.WriteLine($"    {p[1]}  {p[2]}"); }
        }
        if (json != null)
        {
            // the documentation site's compat data (CompatJson.cs); a sample of the folder unless --count covers it all
            string tool = $"NesTest snessweep{(chip == null ? "" : $" --chip {chip}")}, {seconds} s per game, scripted input";
            if (chip != null && !nameGiven) setName = $"Super NES / Super Famicom, {ChipLabel(chip)} games";
            CompatJson.Write(json, set, setName, tool, "NesTest snessweep --json",
                pick.Count < all.Length ? $"{pick.Count} of {all.Length}" : null,
                results.Select((r, k) => (P: r.Split('\t'), L: checks[k])).Select(x => new CompatJson.Entry(x.P[1], x.P[0], x.P.Length > 2 ? x.P[2] : "", x.L?.ToJson())));
            LayerModes.Write(LayerModes.DirFor(Path.GetDirectoryName(Path.GetFullPath(json))!), set, setName, tool,
                results.Select((r, k) => (P: r.Split('\t'), L: checks[k])).Where(x => x.L != null).Select(x => new LayerModes.Game(x.P[1], x.P[0], x.L!)));
        }
        Console.WriteLine($"{pick.Count} games, {totalFrames} frames in {sw.Elapsed.TotalSeconds:F0} s ({totalFrames / sw.Elapsed.TotalSeconds:F0} fps over {jobs} threads)");
        return 0;
    }

    /// <summary>snesrun --inspect-at: the PPU's mode and layers and the sprites on screen, through the debug viewers' interfaces.</summary>
    static void Inspect(Snes s, string? png, int f)
    {
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        byte Reg(string name) => (byte)typeof(SnesPpu).GetField(name, F)!.GetValue(s.Ppu)!;
        Console.WriteLine($"  inspect {f}: BGMODE {Reg("Bgmode"):X2} TM {Reg("Tm"):X2} TS {Reg("Ts"):X2} INIDISP {Reg("Inidisp"):X2} OBSEL {Reg("Obsel"):X2} CGWSEL {Reg("CgWSel"):X2} CGADSUB {Reg("CgAdSub"):X2} W12SEL {Reg("W12Sel"):X2} TMW {Reg("Tmw"):X2}");
        var li = (NesCore.Inspect.ILayerInspector)s;
        for (int l = 0; l < li.LayerCount; l++)
        {
            li.GetLayer(l, out var info);
            Console.WriteLine($"    {info.Name}: {(info.Enabled ? "on" : "off")} map {info.MapWidth}x{info.MapHeight} scroll {info.ScrollX},{info.ScrollY} {info.Note}");
            if (png != null && info.MapWidth > 0 && info.MapHeight > 0)
            {
                var buf = new uint[info.MapWidth * info.MapHeight];
                li.RenderLayer(l, buf);
                PaletteTest.WritePng(buf, info.MapWidth, info.MapHeight, Path.ChangeExtension(png, null) + $"-{f}-layer{l}.png");
            }
        }
        var si = (NesCore.Inspect.ISpriteInspector)s;
        for (int n = 0; n < si.SpriteCount; n++)
        {
            si.GetSprite(n, out var sp);
            if (sp.Y >= 224 || sp.Y + sp.Height <= 0 || sp.X >= 256 || sp.X + sp.Width <= 0) continue;
            Console.WriteLine($"    sprite {n}: at {sp.X},{sp.Y} tile {sp.Tile:X3} palette {sp.Palette} {sp.Note}");
        }
    }

    /// <summary>BG1-3 HOFS/VOFS as the PPU holds them, read by reflection: diagnostics only.</summary>
    static string ScrollRegisters(Snes s)
    {
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var h = (ushort[])typeof(SnesPpu).GetField("Hofs", F)!.GetValue(s.Ppu)!;
        var v = (ushort[])typeof(SnesPpu).GetField("Vofs", F)!.GetValue(s.Ppu)!;
        return string.Join(' ', Enumerable.Range(0, 3).Select(k => $"BG{k + 1} {h[k] & 0x3FF,4}/{v[k],4}"));
    }

    /// <summary>The console's line and dot (master clocks into the line), read by reflection: diagnostics only.</summary>
    static string LinePosition(Snes s)
    {
        var t = typeof(Snes);
        const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        return $"{t.GetField("_v", F)?.GetValue(s)} clock {t.GetField("_h", F)?.GetValue(s)}";
    }

    /// <summary>snesrun --msu: the MSU-1 register counts and the sound's levels (counts only, never the game's data).</summary>
    static void MsuReport(Snes s, long samples, long nonZero, double peak, double squares)
    {
        if (s.Msu is not { } m) { Console.WriteLine("MSU-1: no chip (no .msu beside the game, or no files given)"); return; }
        var r = m.ReadCount; var w = m.WriteCount;
        Console.WriteLine($"MSU-1: chip attached; reads: status {r[0]}, data {r[1]}, ID {r[2] + r[3] + r[4] + r[5] + r[6] + r[7]}; writes: seek {w[0] + w[1] + w[2] + w[3]}, track {w[4] + w[5]}, volume {w[6]}, control {w[7]}");
        Console.WriteLine($"MSU-1: last track {m.SelectedTrack}, open {m.TrackOpen}, play bit {m.PlayBit}, error bit {(m.StatusByte & 0x08) != 0}");
        Console.WriteLine(samples == 0
            ? "audio: no samples"
            : $"audio: {samples} samples, {nonZero} non-zero ({100.0 * nonZero / samples:F1}%), peak {peak:F4}, RMS {Math.Sqrt(squares / samples):F4} (full scale 1)");
    }
}
