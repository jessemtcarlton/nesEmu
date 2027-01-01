using System.Runtime.InteropServices;
using NesCore;

/// <summary>
/// `slowdowntest [romDir] [--frames N]`: the "Reduce slowdown" option (NesCore/Nes.Slowdown.cs).
///  (1) off (and on but blocked) the timeline is identical to a plain run: per-frame state hash and audio hash;
///  (2) on, games known to slow down show fewer lag frames over the same scripted input (Off / Adaptive / Fixed 100% counts);
///  (3) audio: every frame produces exactly as many samples as a plain run, and the pitch (zero crossings per second) is unchanged;
///  (4) it blocks itself for movies (recording and playback), netplay sessions and the hosts' hardcore / TAS / NSF rule;
///  (5) consistency: run-ahead's real timeline and a save-state round trip mid-run are identical with the option on.
/// Games are looked up in <c>romDir</c> (default the library's Definitive folder) and skipped with a message when missing.
/// </summary>
static class SlowdownTest
{
    const string DefaultDir = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Definitive";
    static int _fail, _pass;
    static void Check(bool ok, string what)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
    }

    /// <summary>Game file, whether it must show fewer lag frames with the option on, and its input script.</summary>
    sealed record Game(string File, bool MustImprove, Func<int, byte> Script);

    static ulong HashBytes(ReadOnlySpan<byte> d)
    {
        ulong h = 14695981039346656037UL;
        foreach (byte b in d) { h ^= b; h *= 1099511628211UL; }
        return h;
    }

    static Nes Load(string rom) { var n = new Nes(); n.LoadCartridge(Cartridge.Load(n, rom)); return n; }

    /// <summary>Shoot-'em-up / action script: Start through the title and menus, then move about and fire constantly.</summary>
    static byte Shooter(int f)
    {
        if (f is >= 90 and < 96 or >= 240 and < 246 or >= 390 and < 396) return Controller.Start;
        if (f < 450) return 0;
        byte p = (f & 4) != 0 ? Controller.B : Controller.A;
        p |= (f / 90 % 4) switch { 0 => Controller.Up, 1 => Controller.Right, 2 => Controller.Down, _ => Controller.Left };
        return p;
    }

    /// <summary>Platformer script: Start through the title, then run right, jumping and attacking.</summary>
    static byte Runner(int f)
    {
        if (f is >= 90 and < 96 or >= 240 and < 246 or >= 390 and < 396) return Controller.Start;
        if (f < 450) return 0;
        byte p = Controller.Right;
        if (f % 50 < 20) p |= Controller.A;
        if ((f & 8) != 0) p |= Controller.B;
        if (f / 400 % 4 == 3) p = (byte)((p & ~Controller.Right) | Controller.Left);
        return p;
    }

    static readonly Game[] Games =
    {
        // MustImprove: these slow down in the scripted play (lag frames with the picture on, in bursts) and extra time removes
        // much of it. Found with `slowdowntest --survey`. Double Dragon II lags in half its frames by design (30 Hz game logic),
        // which no extra time changes; Gradius reads the pads every frame even while it slows down, so lag frames don't show
        // its slowdown; Kid Icarus only lags between screens (picture off).
        new("Crisis Force (J).nes", true, Shooter),
        new("Gun.Smoke (U).nes", true, Shooter),
        new("Battletoads & Double Dragon - The Ultimate Team (U).nes", true, Shooter),
        new("Double Dragon II - The Revenge (U) (PRG1).nes", false, Shooter),
        new("Gradius (U).nes", false, Shooter),
        new("Kid Icarus (UE).nes", false, Runner),
    };

    sealed class RunResult
    {
        public ulong[] State = Array.Empty<ulong>(), Audio = Array.Empty<ulong>(), Picture = Array.Empty<ulong>();
        public int[] Samples = Array.Empty<int>();
        public int Lag;
        public long Extra, ZeroCrossings, TotalSamples;
    }

    /// <summary>Runs <paramref name="frames"/> frames of the script. <paramref name="setup"/> runs after loading (option settings);
    /// <paramref name="frame"/> replaces the plain RunFrame call (run-ahead, state round trips).</summary>
    static RunResult RunGame(string rom, Game g, int frames, Action<Nes>? setup, bool hashes, Func<Nes, int, Nes>? frame = null)
    {
        var n = Load(rom);
        setup?.Invoke(n);
        var r = new RunResult { State = new ulong[hashes ? frames : 0], Audio = new ulong[hashes ? frames : 0], Samples = new int[frames], Picture = new ulong[frames] };
        var buf = new float[16384];
        var ms = new MemoryStream();
        float prev = 0;
        for (int f = 0; f < frames; f++)
        {
            n.ApplyInput(new PortInput { Pad1 = g.Script(f) });
            if (frame != null) n = frame(n, f); else n.RunFrame();
            if (n.LagFrame) r.Lag++;
            int c = n.Apu.ReadSamples(buf);
            r.Samples[f] = c;
            r.TotalSamples += c;
            r.Picture[f] = HashBytes(MemoryMarshal.AsBytes(n.Ppu.FrameBuffer.AsSpan()));
            for (int i = 0; i < c; i++)
            {
                if ((prev < 0) != (buf[i] < 0)) r.ZeroCrossings++;
                prev = buf[i];
            }
            if (!hashes) continue;
            r.Audio[f] = HashBytes(MemoryMarshal.AsBytes(buf.AsSpan(0, c)));
            n.SaveStateRaw(ms);
            r.State[f] = HashBytes(ms.GetBuffer().AsSpan(0, (int)ms.Length));
        }
        r.Extra = n.ExtraCyclesGiven;
        return r;
    }

    /// <summary>Largest difference between the running sample totals of two runs.</summary>
    static long MaxDrift(RunResult a, RunResult b)
    {
        long ta = 0, tb = 0, max = 0;
        for (int f = 0; f < a.Samples.Length; f++) { ta += a.Samples[f]; tb += b.Samples[f]; max = Math.Max(max, Math.Abs(ta - tb)); }
        return max;
    }

    static int FirstDiff(RunResult a, RunResult b)
    {
        for (int f = 0; f < a.State.Length; f++)
            if (a.State[f] != b.State[f] || a.Audio[f] != b.Audio[f]) return f;
        return -1;
    }

    public static int Run(string[] a)
    {
        string dir = a.Length > 1 && !a[1].StartsWith("--", StringComparison.Ordinal) ? a[1] : DefaultDir;
        int frames = 2400;
        int fi = Array.IndexOf(a, "--frames");
        if (fi > 0 && fi + 1 < a.Length) frames = int.Parse(a[fi + 1], System.Globalization.CultureInfo.InvariantCulture);
        if (Array.IndexOf(a, "--pitch-only") > 0) { Pitch(); Console.WriteLine($"slowdowntest: {_pass} passed, {_fail} failed"); return _fail == 0 ? 0 : 1; }
        if (Array.IndexOf(a, "--modes") > 0) { Modes(dir, frames); return 0; }
        int li = Array.IndexOf(a, "--list");
        if (Array.IndexOf(a, "--survey") > 0)
            return Survey(dir, Array.IndexOf(a, "--frames") > 0 ? frames : 2400, li > 0 && li + 1 < a.Length ? File.ReadAllLines(a[li + 1]) : null);
        if (Array.IndexOf(a, "--irq-only") > 0) { RasterIrqGames(dir); Helpless(dir, frames); Console.WriteLine($"slowdowntest: {_pass} passed, {_fail} failed"); return _fail == 0 ? 0 : 1; }
        var present = Games.Where(g => File.Exists(Path.Combine(dir, g.File))).ToList();
        foreach (var g in Games.Except(present)) Console.WriteLine("SKIP  " + g.File + " not found in " + dir);
        if (present.Count == 0) { Console.WriteLine("slowdowntest: no game found, skipped"); return 0; }

        Console.WriteLine($"{"game",-40} {"lag off",8} {"adaptive",8} {"fixed100",8}   extra cycles (adaptive / fixed)");
        foreach (var g in present)
        {
            string rom = Path.Combine(dir, g.File);
            string name = Path.GetFileNameWithoutExtension(g.File);
            var plain = RunGame(rom, g, frames, null, true);

            // (1) off and blocked are the real console
            var off = RunGame(rom, g, frames, n => { n.ReduceSlowdown = SlowdownReduction.Fixed100; n.ReduceSlowdown = SlowdownReduction.Off; }, true);
            Check(FirstDiff(plain, off) < 0 && off.Extra == 0, name + ": Off is identical to a plain run (state + audio every frame)");
            var blocked = RunGame(rom, g, frames, n => { n.ReduceSlowdown = SlowdownReduction.Fixed100; n.ReduceSlowdownBlocked = true; }, true);
            Check(FirstDiff(plain, blocked) < 0 && blocked.Extra == 0, name + ": on but blocked is identical to a plain run");

            // (2) lag frames
            var adaptive = RunGame(rom, g, frames, n => n.ReduceSlowdown = SlowdownReduction.Adaptive, true);
            var fixed100 = RunGame(rom, g, frames, n => n.ReduceSlowdown = SlowdownReduction.Fixed100, false);
            Console.WriteLine($"{name,-40} {plain.Lag,8} {adaptive.Lag,8} {fixed100.Lag,8}   {adaptive.Extra} / {fixed100.Extra}");
            if (g.MustImprove)
            {
                Check(adaptive.Lag < plain.Lag, $"{name}: adaptive has fewer lag frames ({adaptive.Lag} < {plain.Lag})");
                Check(fixed100.Lag < plain.Lag, $"{name}: fixed 100% has fewer lag frames ({fixed100.Lag} < {plain.Lag})");
            }

            // (3) audio length: the frames may end a few CPU cycles apart (the hold moves instruction boundaries), so a frame
            // can get a sample more or less, but the running total never drifts
            // A frame with rendering on is a third of a CPU cycle shorter every other frame (the skipped dot), so a run whose
            // game turns the picture on and off at other times drifts by a few samples: 1 per 100 frames is allowed
            Check(MaxDrift(plain, adaptive) <= 1 + frames / 100 && MaxDrift(plain, fixed100) <= 1 + frames / 100,
                $"{name}: audio length unchanged ({plain.TotalSamples} samples; largest running difference {Math.Max(MaxDrift(plain, adaptive), MaxDrift(plain, fixed100))})");

            // (5) consistency: run-ahead's real timeline, and a state saved and loaded into a fresh console mid-run
            var ahead = RunGame(rom, g, frames, n => n.ReduceSlowdown = SlowdownReduction.Adaptive, true, (n, f) => { n.RunFrameAhead(2); return n; });
            Check(FirstDiff(adaptive, ahead) < 0, name + ": adaptive with run-ahead 2 has the same real timeline");
            int at = frames / 2;
            var trip = RunGame(rom, g, frames, n => n.ReduceSlowdown = SlowdownReduction.Adaptive, true, (n, f) =>
            {
                if (f == at)
                {
                    var fresh = Load(rom);
                    fresh.ReduceSlowdown = SlowdownReduction.Adaptive;
                    fresh.LoadState(n.SaveState());
                    fresh.ExtraCyclesGiven = n.ExtraCyclesGiven;
                    fresh.ApplyInput(new PortInput { Pad1 = g.Script(f) });
                    n = fresh;
                }
                n.RunFrame();
                return n;
            });
            Check(FirstDiff(adaptive, trip) < 0, name + ": adaptive survives a save-state round trip mid-run");
        }

        RasterIrqGames(dir);
        Helpless(dir, frames);
        Blocking(Path.Combine(dir, present[0].File), present[0]);
        Pitch();
        Console.WriteLine($"slowdowntest: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    /// <summary>
    /// `slowdowntest --survey [dir] [--frames N] [--list names.txt]`: finds games that really slow down with a blind script (Start through the
    /// menus, then move and fire): per ROM, the lag frames with the picture on that come within 8 frames of another (what
    /// Adaptive reacts to), and how many Adaptive leaves. Prints the 30 games with the most. Not part of the normal run.
    /// </summary>
    static int Survey(string dir, int frames, string[]? names)
    {
        var roms = names != null ? names.Where(x => x.Length > 0).Select(x => Path.Combine(dir, x)).Where(File.Exists).ToArray()
            : Directory.GetFiles(dir, "*.nes");
        var rows = new System.Collections.Concurrent.ConcurrentBag<(string, int, int, int)>();
        int threads = Math.Clamp(int.TryParse(Environment.GetEnvironmentVariable("NES_TEST_THREADS"), out int t) ? t : 4, 1, 4);
        Parallel.ForEach(roms, new ParallelOptions { MaxDegreeOfParallelism = threads }, rom =>
        {
            try
            {
                int off = SlowdownLag(rom, frames, SlowdownReduction.Off, out int lag);
                if (off < 4) return;
                var row = (Path.GetFileNameWithoutExtension(rom), lag, off, SlowdownLag(rom, frames, SlowdownReduction.Adaptive, out _));
                rows.Add(row);
                Console.WriteLine($"  {row.Item1}: lag {row.lag}, slowdown lag off {row.off}, adaptive {row.Item4}");
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException or ArgumentException or IndexOutOfRangeException) { } // not a loadable game
        });
        Console.WriteLine($"{"game",-50} {"lag",6} {"slow off",9} {"adaptive",9}");
        foreach (var (name, lag, off, ad) in rows.OrderByDescending(r => r.Item3).Take(30))
            Console.WriteLine($"{name,-50} {lag,6} {off,9} {ad,9}");
        return 0;
    }

    /// <summary>`slowdowntest --modes`: lag frames of the test games in every mode (diagnostics).</summary>
    static void Modes(string dir, int frames)
    {
        var modes = Enum.GetValues<SlowdownReduction>();
        Console.WriteLine($"{"game",-50} " + string.Join(" ", modes.Select(m => $"{m,9}")));
        foreach (var g in Games.Concat(new[] { new Game("Batman - Return of the Joker (U).nes", false, Runner), new Game("River City Ransom (U).nes", false, Shooter) }))
        {
            string rom = Path.Combine(dir, g.File);
            if (!File.Exists(rom)) continue;
            var lags = modes.Select(m => RunGame(rom, g, frames, n => n.ReduceSlowdown = m, false).Lag);
            Console.WriteLine($"{Path.GetFileNameWithoutExtension(g.File),-50} " + string.Join(" ", lags.Select(l => $"{l,9}")));
        }
    }

    /// <summary>Slowdown lag frames (picture on, within 8 frames of the previous one) over the shooter script.</summary>
    static int SlowdownLag(string rom, int frames, SlowdownReduction mode, out int lag)
    {
        var n = Load(rom);
        n.ReduceSlowdown = mode;
        int slow = 0, last = -100;
        lag = 0;
        var buf = new float[16384];
        for (int f = 0; f < frames; f++)
        {
            n.ApplyInput(new PortInput { Pad1 = Shooter(f) });
            n.RunFrame();
            n.Apu.ReadSamples(buf);
            if (!n.LagFrame) continue;
            lag++;
            if ((n.Ppu.Mask & 0x18) == 0) continue;
            if (f - last <= 8) slow++;
            last = f;
        }
        return slow;
    }

    /// <summary>
    /// (7) Games that lag on purpose (logic and pad reads every other frame) or that extra time can't help: Adaptive must give
    /// up on them instead of spending a second frame of CPU time on every frame, and must not make them lag more.
    /// </summary>
    static void Helpless(string dir, int frames)
    {
        foreach (var file in new[] { "Sky Shark (U).nes", "Zanac (U).nes", "Contra Spirits (1996) (Unl).nes" })
        {
            string rom = Path.Combine(dir, file);
            if (!File.Exists(rom)) { Console.WriteLine("SKIP  " + file + " not found"); continue; }
            string name = Path.GetFileNameWithoutExtension(file);
            var g = new Game(file, false, Shooter);
            var plain = RunGame(rom, g, frames, null, false);
            var adaptive = RunGame(rom, g, frames, n => n.ReduceSlowdown = SlowdownReduction.Adaptive, false);
            var n0 = Load(rom);
            double share = adaptive.Extra / (double)(frames * (n0.Region == Region.Ntsc ? 29780L : 33247L));
            Console.WriteLine($"      {name}: lag frames off {plain.Lag}, adaptive {adaptive.Lag}; adaptive extra time {share:P0} of a frame on average");
            Check(share < 0.4 && adaptive.Lag <= plain.Lag + plain.Lag / 10, $"{name}: adaptive gives up rather than doubling the CPU time");
        }
    }

    /// <summary>
    /// (6) Games with CPU-cycle or scanline IRQ raster splits (VRC4, FME-7, MMC5, MMC3), no input (title and attract screens).
    /// Fixed +100%: the pictures are compared with the plain run's, allowing the whole run to be a few frames early or late
    /// (the program can see the power-on vblank a frame sooner); a split that moved would change every frame it is on screen.
    /// Reported, not checked: games with an RNG in their wait loop legitimately draw other pictures. Adaptive (the setting
    /// people use) must not add lag frames to any of them.
    /// </summary>
    static void RasterIrqGames(string dir)
    {
        string[] files =
        {
            "Gradius II (J).nes", "Crisis Force (J).nes", "Batman - Return of the Joker (U).nes", "Mr. Gimmick (E).nes",
            "Castlevania III - Dracula's Curse (U).nes", "Just Breed (J).nes", "Kirby's Adventure (U) (PRG1).nes",
        };
        const int Frames = 1200;
        var idle = new Game("", false, _ => 0);
        foreach (var file in files)
        {
            string rom = Path.Combine(dir, file);
            if (!File.Exists(rom)) { Console.WriteLine("SKIP  " + file + " not found"); continue; }
            string name = Path.GetFileNameWithoutExtension(file);
            var plain = RunGame(rom, idle, Frames, null, false);
            var fixed100 = RunGame(rom, idle, Frames, n => n.ReduceSlowdown = SlowdownReduction.Fixed100, false);
            var adaptive = RunGame(rom, idle, Frames, n => n.ReduceSlowdown = SlowdownReduction.Adaptive, false);
            int best = 0, bestShift = 0;
            for (int sh = -3; sh <= 3; sh++)
            {
                int same = 0;
                for (int f = Math.Max(0, -sh); f < Frames && f + sh < Frames; f++) if (plain.Picture[f + sh] == fixed100.Picture[f]) same++;
                if (same > best) { best = same; bestShift = sh; }
            }
            Console.WriteLine($"      {name}: fixed 100%: {best} of {Frames} pictures identical (shift {bestShift}); lag frames off {plain.Lag}, "
                + $"fixed {fixed100.Lag}, adaptive {adaptive.Lag} ({adaptive.Extra} extra cycles)");
            Check(adaptive.Lag <= plain.Lag, $"{name}: adaptive adds no lag frames ({adaptive.Lag} vs {plain.Lag})");
        }
    }

    /// <summary>(4) Movies, netplay sessions and the hosts' rule switch the extra time off.</summary>
    static void Blocking(string rom, Game g)
    {
        const int Frames = 900;
        var plain = RunGame(rom, g, Frames, null, true);

        // movie recording: the session blocks it at its start, whatever the setting
        var movies = new MovieSession();
        var rec = RunGame(rom, g, Frames, n => { n.ReduceSlowdown = SlowdownReduction.Fixed100; movies.StartRecording(n, true); }, true,
            (n, f) => { n.ApplyInput(movies.Process(new PortInput { Pad1 = g.Script(f) })); n.RunFrame(); movies.AfterFrame(n); return n; });
        Check(FirstDiff(plain, rec) < 0 && rec.Extra == 0, "movie recording: no extra time, timeline identical to a plain run");
        var movie = movies.Movie!;
        var n2 = Load(rom);
        n2.ReduceSlowdown = SlowdownReduction.Fixed100;
        movies.Stop(n2);
        n2.BlockExtraTimeFor(false, movies, false, false, false);
        Check(!n2.ReduceSlowdownBlocked, "no movie, netplay or hardcore: not blocked");
        movies.StartPlayback(n2, movie);
        Check(n2.ReduceSlowdownBlocked, "movie playback start blocks it");
        for (int f = 0; f < Frames; f++) { n2.ApplyInput(movies.Process(default(PortInput))); n2.RunFrame(); movies.AfterFrame(n2); }
        var ms = new MemoryStream();
        n2.SaveStateRaw(ms);
        Check(n2.ExtraCyclesGiven == 0 && HashBytes(ms.GetBuffer().AsSpan(0, (int)ms.Length)) == plain.State[Frames - 1],
            "movie playback: no extra time, ends in the recorded state");

        // the hosts' per-frame rule
        movies.Stop(n2);
        n2.BlockExtraTimeFor(false, movies, false, true, false);
        Check(n2.ReduceSlowdownBlocked, "hardcore achievements block it");
        n2.BlockExtraTimeFor(true, movies, false, false, false);
        Check(n2.ReduceSlowdownBlocked, "netplay blocks it");
        n2.BlockExtraTimeFor(false, movies, true, false, false);
        Check(n2.ReduceSlowdownBlocked, "TAS editor blocks it");
        n2.BlockExtraTimeFor(false, movies, false, false, true);
        Check(n2.ReduceSlowdownBlocked, "NSF player blocks it");
        n2.BlockExtraTimeFor(false, movies, false, false, false);
        n2.RunFrame();
        Check(n2.ExtraCyclesGiven > 0, "unblocked: fixed 100% gives extra time again");

        // a netplay session blocks it as soon as it exists (and again every frame)
        var n3 = Load(rom);
        n3.ReduceSlowdown = SlowdownReduction.Adaptive;
        using (var ses = NetplaySession.CreateHost(new UdpTransport(0, System.Net.Sockets.AddressFamily.InterNetwork, true), n3, new object(), new NetplayOptions()))
            Check(n3.ReduceSlowdownBlocked, "netplay session blocks it");
    }

    /// <summary>
    /// (3) pitch and tempo with a known tune: a 24 KB NROM image built here (nothing written to the repo) plays pulse 1 with a
    /// looping envelope and switches its pitch every 16 frames from the NMI, while the main loop spins (picture on: blank tiles). Fixed +100% gives it
    /// a whole frame of extra CPU time every frame; the sound must not change: same samples per frame and the same audio.
    /// </summary>
    static void Pitch()
    {
        byte[] code =
        {
            0x78, 0xD8, 0xA2, 0xFF, 0x9A,             // SEI, CLD, LDX #$FF, TXS
            0xA9, 0x00, 0x8D, 0x00, 0x20, 0xA9, 0x1E, 0x8D, 0x01, 0x20, 0xEA, 0xEA, // PPUCTRL = 0, picture on (extra time needs it)
            0x2C, 0x02, 0x20, 0x10, 0xFB,             // wait for vblank
            0x2C, 0x02, 0x20, 0x10, 0xFB,             // and again
            0xA9, 0x01, 0x8D, 0x15, 0x40,             // $4015 = pulse 1 on
            0xA9, 0xAF, 0x8D, 0x00, 0x40,             // $4000: duty 2, looping envelope, period 15
            0xA9, 0x00, 0x8D, 0x01, 0x40,             // $4001: no sweep
            0xA9, 0xFD, 0x8D, 0x02, 0x40,             // $4002/$4003: period $0FD
            0xA9, 0x00, 0x8D, 0x03, 0x40,
            0xA9, 0x80, 0x8D, 0x00, 0x20,             // NMI on
            0x4C, 0x39, 0xC0,                         // $C039: JMP $C039
            // $C03C: NMI
            0x48, 0xE6, 0x00, 0xA5, 0x00, 0x29, 0x0F, 0xD0, 0x0B, // PHA, INC $00, LDA $00, AND #$0F, BNE $C050
            0xA5, 0x01, 0x49, 0x40, 0x85, 0x01, 0x09, 0x80, 0x8D, 0x02, 0x40, // toggle the period between $080 and $0C0
            0x68, 0x40,                               // $C050: PLA, RTI
        };
        var rom = new byte[16 + 0x4000 + 0x2000];
        "NES\x1A"u8.CopyTo(rom);
        rom[4] = 1; rom[5] = 1;
        code.CopyTo(rom, 16);
        void Vec(int at, int addr) { rom[16 + at] = (byte)addr; rom[16 + at + 1] = (byte)(addr >> 8); }
        Vec(0x3FFA, 0xC03C); Vec(0x3FFC, 0xC000); Vec(0x3FFE, 0xC051);
        string path = Path.Combine(Path.GetTempPath(), "nes_slowdown_tone_" + Environment.ProcessId + ".nes");
        File.WriteAllBytes(path, rom);
        try
        {
            var g = new Game("tone", false, _ => 0);
            const int Frames = 600;
            var plain = RunGame(path, g, Frames, null, true);
            var fixed100 = RunGame(path, g, Frames, n => n.ReduceSlowdown = SlowdownReduction.Fixed100, true);
            Check(fixed100.Extra > 0, $"tone ROM: fixed 100% gave {fixed100.Extra} extra CPU cycles");
            Check(MaxDrift(plain, fixed100) <= 1, $"tone ROM: audio length unchanged ({plain.TotalSamples} samples)");
            double ratio = (double)fixed100.ZeroCrossings / Math.Max(1, plain.ZeroCrossings);
            Check(plain.ZeroCrossings > 1000 && Math.Abs(ratio - 1) < 0.002,
                $"tone ROM: pitch and tempo unchanged (zero crossings {fixed100.ZeroCrossings} vs {plain.ZeroCrossings})");
            // frame by frame from the tone's start: the program may see the vblank flag one frame earlier or later at power
            // on (the hold moves its $2002 polls against the flag), so the two tones are aligned on their first sample; then
            // every frame-long window must hold the same number of zero crossings (same pitch), which also shows the NMI's
            // pitch changes land on the same frames (same tempo)
            float[] a = Stream(path, Frames, null), b = Stream(path, Frames, SlowdownReduction.Fixed100);
            int fa = Array.FindIndex(a, x => x != a[0]), fb = Array.FindIndex(b, x => x != b[0]);
            int w = plain.Samples[Frames / 2], windows = (Math.Min(a.Length - fa, b.Length - fb) / w) - 1, worst = 0;
            int sumA = 0, sumB = 0;
            for (int k = 0; k < windows; k++)
            {
                int ca = Crossings(a, fa + k * w, w), cb = Crossings(b, fb + k * w, w);
                sumA += ca; sumB += cb;
                worst = Math.Max(worst, Math.Abs(ca - cb));
            }
            // a window edge can cut one crossing either way at each end: up to 2 per window, and the totals stay together
            Check(fa > 0 && fb > 0 && windows > 400 && worst <= 2 && Math.Abs(sumA - sumB) <= 2 + sumA / 1000,
                $"tone ROM: {windows} frames from the tone's start keep their zero crossings ({sumB} vs {sumA}; largest per-frame difference {worst})");
        }
        finally { File.Delete(path); }
    }

    static int Crossings(float[] d, int from, int len)
    {
        int c = 0;
        for (int i = from + 1; i < from + len; i++) if ((d[i - 1] < 0) != (d[i] < 0)) c++;
        return c;
    }

    static float[] Stream(string rom, int frames, SlowdownReduction? mode)
    {
        var n = Load(rom);
        if (mode is { } m) n.ReduceSlowdown = m;
        var all = new List<float>();
        var buf = new float[16384];
        for (int f = 0; f < frames; f++) { n.RunFrame(); all.AddRange(buf.AsSpan(0, n.Apu.ReadSamples(buf))); }
        return all.ToArray();
    }
}
