using System.Diagnostics;
using GbaCore;
using MdCore;
using NesCore;
using NesCore.Media;
using NesCore.Systems;

/// <summary>
/// "dcachetest [--part smc|games|speed] [--frames N] [--state-every N] [--mcdbios builtin|&lt;dir&gt;] [game...]": the cached
/// interpreters against the plain ones (the 68000's code pages, M68k.Code.cs; the ARM7TDMI's decoded ARM table, Arm7.Decoded.cs).
/// <list type="bullet">
/// <item>smc: small programs that rewrite their own code, switch cartridge banks, get cheat codes, a debug hook and a debugger
/// poke while they run, each run with the cache on and off: the results must be the expected ones and the same both ways.</item>
/// <item>games: each game run twice side by side, cache off and on, with the compat sweep's scripted input; the picture and the
/// sound are compared every frame and the state hash every N frames (1 by default). Half way through each core loads the other's
/// state (the cache is not in states and is rebuilt after a load). Mega Drive and Game Boy Advance games (.zip), Sega CD discs
/// (.chd, .cue). Without games: a default set from X:\Emulators\Roms. The frames per second of both are printed too, each
/// frame run in alternating order (A B, then B A) so a change of machine load counts the same for both.</item>
/// <item>speed: the CPU-bound loops (68000 on a flat bus, ARM and THUMB loops from a GBA ROM), cache off and on.</item>
/// </list>
/// Exit code 1 when any check differs.
/// </summary>
static class DecodeCacheTest
{
    const string Roms = @"X:\Emulators\Roms";

    static readonly string[] DefaultMd =
    [
        "Sonic The Hedgehog 2 (World) (Rev B).zip", "Streets of Rage 2 (USA).zip", "Gunstar Heroes (USA).zip", "Aladdin (USA).zip",
        "Contra - Hard Corps (USA, Korea) (En).zip", "Sonic The Hedgehog 3 (USA).zip", "Alien Soldier (Europe).zip",
    ];

    static readonly string[] DefaultGba =
    [
        "Metroid Fusion (USA).zip", "Golden Sun (USA, Europe).zip", "Mario Kart - Super Circuit (USA).zip",
        "Castlevania - Aria of Sorrow (USA).zip", "Advance Wars (USA) (Rev 1).zip", "Pokemon - Ruby Version (USA, Europe) (Rev 2).zip",
        "Super Mario Advance 2 - Super Mario World (USA, Australia).zip",
    ];

    static readonly string[] DefaultScd =
    [
        "Sonic the Hedgehog CD.chd", "Batman Returns.chd", "After Burner III.chd", "Final Fight CD.chd", "Lunar - The Silver Star.chd",
        "Silpheed.chd", "Snatcher.chd",
    ];

    public static int Run(string[] a)
    {
        string? part = null;
        int frames = 3600, stateEvery = 1;
        var games = new List<string>();
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part": part = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
                case "--state-every": stateEvery = Math.Max(1, int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture)); break;
                case "--mcdbios": SetMcdBios(a[++i]); break;
                default: games.Add(a[i]); break;
            }
        }
        int failed = 0;
        if (part is null or "smc") failed += Smc();
        if (part is null or "speed") Speed();
        if (part is null or "games")
        {
            if (games.Count == 0) games = DefaultGames();
            failed += Games(games, frames, stateEvery);
        }
        Console.WriteLine(failed == 0 ? "dcachetest: all identical" : $"dcachetest: {failed} FAILED");
        return failed == 0 ? 0 : 1;
    }

    static void SetMcdBios(string bios)
    {
        McdBiosFile.SearchDirs.Clear();
        if (bios.Equals("builtin", StringComparison.OrdinalIgnoreCase)) McdBiosFile.Mode = McdBiosMode.BuiltIn;
        else
        {
            McdBiosFile.SearchDirs.Add(bios);
            McdBiosFile.Mode = McdBiosMode.Original;
        }
    }

    static List<string> DefaultGames()
    {
        var list = new List<string>();
        void Add(string dir, string[] names)
        {
            foreach (var n in names)
            {
                string p = Path.Combine(Roms, dir, n);
                if (File.Exists(p)) list.Add(p);
                else Console.WriteLine($"   (missing {p})");
            }
        }
        Add("Sega - Mega Drive - Genesis", DefaultMd);
        Add("Nintendo - Game Boy Advance", DefaultGba);
        Add(Path.Combine("cylums-sega-cd-rom-collection", "Cylum's Sega CD ROM Collection (02-19-2021)"), DefaultScd);
        return list;
    }

    /// <summary>The cache of every processor of the core on or off.</summary>
    static void SetCached(IConsoleCore core, bool on)
    {
        switch (core)
        {
            case Md md:
                md.Cpu.CodePageMap = on;
                if (md.Mcd != null) md.Mcd.Sub.CodePageMap = on;
                break;
            case Gba g: g.Cpu.DecodeCache = on; break;
            default: throw new ArgumentException("no cached interpreter in " + core.GetType().Name, nameof(core));
        }
    }

    static IConsoleCore Open(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".chd" or ".cue" or ".iso")
        {
            var md = new Md { DiscardOutput = false, SampleRate = 48000 };
            var disc = CdImage.Open(path);
            try { md.LoadDisc(disc, path); }
            catch { disc.Dispose(); throw; }
            return md;
        }
        return EnhanceTest.Open(path, out string why) ?? throw new InvalidDataException(why);
    }

    // ---------------------------------------------------------------- games

    static uint Fnv(ReadOnlySpan<uint> pixels)
    {
        uint h = 2166136261;
        foreach (uint p in pixels) h = (h ^ p) * 16777619;
        return h;
    }

    static uint Fnv(ReadOnlySpan<float> samples)
    {
        uint h = 2166136261;
        foreach (float s in samples) h = (h ^ BitConverter.SingleToUInt32Bits(s)) * 16777619;
        return h;
    }

    static int Games(List<string> games, int frames, int stateEvery)
    {
        int failed = 0;
        var sa = new float[16384];
        var sb = new float[16384];
        foreach (var path in games)
        {
            IConsoleCore plain, cached;
            try
            {
                plain = Open(path);
                cached = Open(path);
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or McdBiosMissingException)
            {
                Console.WriteLine($"   {Path.GetFileName(path)}: not loaded: {ex.Message}");
                failed++;
                continue;
            }
            SetCached(plain, false);
            SetCached(cached, true);
            string? diff = null;
            double tPlain = 0, tCached = 0;
            long t0;
            for (int f = 0; f < frames && diff == null; f++)
            {
                uint pad = EnhanceTest.Script(plain, f);
                plain.SetPortButtons(0, pad);
                cached.SetPortButtons(0, pad);
                if ((f & 1) == 0)
                {
                    t0 = Stopwatch.GetTimestamp(); plain.RunFrame(); tPlain += Stopwatch.GetTimestamp() - t0;
                    t0 = Stopwatch.GetTimestamp(); cached.RunFrame(); tCached += Stopwatch.GetTimestamp() - t0;
                }
                else
                {
                    t0 = Stopwatch.GetTimestamp(); cached.RunFrame(); tCached += Stopwatch.GetTimestamp() - t0;
                    t0 = Stopwatch.GetTimestamp(); plain.RunFrame(); tPlain += Stopwatch.GetTimestamp() - t0;
                }
                int na = plain.ReadSamples(sa), nb = cached.ReadSamples(sb);
                int px = plain.FrameWidth * plain.FrameHeight;
                if (plain.FrameWidth != cached.FrameWidth || plain.FrameHeight != cached.FrameHeight
                    || Fnv(plain.FrameBuffer.AsSpan(0, px)) != Fnv(cached.FrameBuffer.AsSpan(0, px)))
                    diff = $"picture differs at frame {f}";
                else if (na != nb || Fnv(sa.AsSpan(0, na)) != Fnv(sb.AsSpan(0, nb))) diff = $"sound differs at frame {f} ({na} / {nb} samples)";
                else if ((f + 1) % stateEvery == 0 && plain.StateHash() != cached.StateHash())
                    diff = $"state differs at frame {f} ({plain.StateHash():X8} / {cached.StateHash():X8})";
                if (diff == null && f == frames / 2)
                {
                    // each loads the other's state: nothing of the cache is in a state, and it is rebuilt after the load
                    byte[] p = plain.SaveState(), c = cached.SaveState();
                    cached.LoadState(p);
                    plain.LoadState(c);
                    if (plain.StateHash() != cached.StateHash()) diff = $"state differs after the cross load at frame {f}";
                }
            }
            double fq = Stopwatch.Frequency;
            string speed = FormattableString.Invariant($"{frames * fq / tPlain:F0} -> {frames * fq / tCached:F0} fps ({100 * (tPlain / tCached - 1):+0.0;-0.0}%)");
            string name = $"{ConsoleSystems.Name(plain.System)}: {Path.GetFileNameWithoutExtension(path)}";
            if (diff != null) { failed++; Console.WriteLine($"   FAIL {name}: {diff}"); }
            else Console.WriteLine($"   {name}: {frames} frames identical (picture, sound, state {plain.StateHash():X8}); {speed}");
            (plain as IDisposable)?.Dispose();
            (cached as IDisposable)?.Dispose();
            if (plain is Md m1) m1.CloseDiscs();
            if (cached is Md m2) m2.CloseDiscs();
        }
        return failed;
    }

    // ---------------------------------------------------------------- self-modifying code, banks, cheats, hooks

    static int Smc()
    {
        int failed = 0;
        void Check(string what, bool ok)
        {
            if (!ok) failed++;
            Console.WriteLine($"   smc: {(ok ? "ok  " : "FAIL")} {what}");
        }
        // each check runs the same program with the cache off and on: the results must be the expected ones, both ways
        foreach (bool on in new[] { false, true })
        {
            string how = on ? "cached" : "plain";

            // 68000, a routine in work RAM that bumps its own MOVEQ's immediate after each call
            var md = MdCart(
            [
                0x23FC, 0x7003, 0x4E75, 0x00FF, 0x8000, // MOVE.L #$70034E75,$FF8000 (MOVEQ #3,D0 / RTS)
                0x7A00,                                 // MOVEQ #0,D5
                0x4EB9, 0x00FF, 0x8000,                 // loop: JSR $FF8000
                0xDA80,                                 // ADD.L D0,D5
                0x5239, 0x00FF, 0x8001,                 // ADDQ.B #1,$FF8001 (the MOVEQ's immediate)
                0x0C39, 0x0010, 0x00FF, 0x8001,         // CMPI.B #16,$FF8001
                0x66E8,                                 // BNE loop
                0x60FE,                                 // BRA *
            ], on);
            Frames(md, 3);
            Check($"68000 {how}: a routine in RAM rewritten after each call (MOVEQ #3..#15 summed = 117)", md.Cpu.D[5] == 117);

            // the Super Street Fighter II banks: the same routine address in two banks
            md = MdCart(
            [
                0x13FC, 0x0008, 0x00A1, 0x30F3, // MOVE.B #8,$A130F3 (slot 1 = bank 8)
                0x4EB9, 0x0008, 0x0000,         // JSR $080000
                0x2200,                         // MOVE.L D0,D1
                0x13FC, 0x0001, 0x00A1, 0x30F3, // MOVE.B #1,$A130F3 (slot 1 = bank 1)
                0x4EB9, 0x0008, 0x0000,         // JSR $080000
                0x2400,                         // MOVE.L D0,D2
                0x13FC, 0x0008, 0x00A1, 0x30F3, // MOVE.B #8,$A130F3
                0x4EB9, 0x0008, 0x0000,         // JSR $080000
                0x2600,                         // MOVE.L D0,D3
                0x60FE,                         // BRA *
            ], on, ssf2: true);
            Frames(md, 2);
            Check($"68000 {how}: a bank switch under code (bank 8, 1, 8 return 2, 1, 2)", md.Cpu.D[1] == 2 && md.Cpu.D[2] == 1 && md.Cpu.D[3] == 2);

            // a cheat code patching ROM code while it runs
            md = MdCart(
            [
                0x4EB9, 0x0008, 0x0000,         // loop: JSR $080000 (MOVEQ #1,D0 / RTS)
                0x23C0, 0x00FF, 0x0000,         // MOVE.L D0,$FF0000
                0x60F2,                         // BRA loop
            ], on, ssf2: true);
            Frames(md, 2);
            uint before = md.Cpu.D[0];
            md.CheatPatches = new CheatPatches([(0x080001, 0x05, -1, -1)]);
            Frames(md, 2);
            uint patched = md.Cpu.D[0];
            md.CheatPatches = null;
            Frames(md, 2);
            Check($"68000 {how}: a cheat code over ROM code, then off (1, 5, 1)", before == 1 && patched == 5 && md.Cpu.D[0] == 1);

            // the RAM trace sees fetches from work RAM; a debugger poke rewrites RAM code between frames
            md = MdCart(
            [
                0x23FC, 0x7003, 0x4E75, 0x00FF, 0x8000, // MOVE.L #$70034E75,$FF8000
                0x4EB9, 0x00FF, 0x8000,                 // loop: JSR $FF8000
                0x60F8,                                 // BRA loop
            ], on);
            Frames(md, 2);
            long traced = 0;
            md.RamTrace = (_, w) => { if (!w) traced++; };
            Frames(md, 1);
            md.RamTrace = null;
            long tracedFrame = traced;
            md.Memory.First(m => m.Kind == MemoryKind.Bus).Poke(0xFF8001, 0x09);
            Frames(md, 1);
            Check($"68000 {how}: the RAM trace sees the fetches from RAM ({tracedFrame} reads in a frame), a debugger poke is run (D0 = 9)",
                tracedFrame > 1000 && md.Cpu.D[0] == 9);
            TraceCounts[on ? 1 : 0] = tracedFrame;

            // ARM7TDMI: a routine copied to IWRAM, called, rewritten, called again
            var g = GbaArm(on);
            for (int f = 0; f < 2; f++) g.RunFrame();
            Check($"ARM7TDMI {how}: a routine in IWRAM rewritten between two calls (1, then 2)", g.Cpu.R[5] == 1 && g.Cpu.R[6] == 2);
        }
        Check($"68000: the RAM trace counts the same reads both ways ({TraceCounts[0]} / {TraceCounts[1]})", TraceCounts[0] == TraceCounts[1]);
        failed += WordRamHandOver();
        return failed;
    }

    /// <summary>The Sega CD's Word RAM changing hands under the main CPU's code: a disc is booted, then both CPUs are given small
    /// programs. The sub CPU hands Word RAM to the main CPU (RET = 1) and waits; the main CPU puts MOVEQ #1,D0 / RTS in Word RAM
    /// and calls it (D1), gives Word RAM to the sub CPU (DMNA = 1), waits for the hand-over and calls it again (D2): Word RAM then
    /// reads 0 to the main CPU, so a stale code page would run the MOVEQ (D2 = 1). Plain and cached must agree. Needs a Sega CD
    /// disc (Sonic the Hedgehog CD in the default folder); skipped without one.</summary>
    static int WordRamHandOver()
    {
        string disc = Path.Combine(Roms, "cylums-sega-cd-rom-collection", "Cylum's Sega CD ROM Collection (02-19-2021)", "Sonic the Hedgehog CD.chd");
        if (!File.Exists(disc))
        {
            Console.WriteLine("   smc: skipped the Sega CD Word RAM hand-over (no disc at " + disc + ")");
            return 0;
        }
        int[] main =
        [
            0x13FC, 0x0001, 0x00A1, 0x2001, // MOVE.B #1,$A12001 (sub CPU running, no bus request)
            0x0839, 0x0000, 0x00A1, 0x2003, // wait: BTST #0,$A12003 (RET)
            0x67F6,                         // BEQ wait
            0x23FC, 0x7001, 0x4E75, 0x0020, 0x0000, // MOVE.L #$70014E75,$200000 (MOVEQ #1,D0 / RTS)
            0x4EB9, 0x0020, 0x0000,         // JSR $200000
            0x2200,                         // MOVE.L D0,D1
            0x08F9, 0x0001, 0x00A1, 0x2003, // BSET #1,$A12003 (DMNA: Word RAM to the sub CPU)
            0x0839, 0x0000, 0x00A1, 0x2003, // wait2: BTST #0,$A12003
            0x66F6,                         // BNE wait2
            0x7007,                         // MOVEQ #7,D0
            0x4EB9, 0x0020, 0x0000,         // JSR $200000
            0x2400,                         // MOVE.L D0,D2
            0x60FE,                         // BRA *
        ];
        int[] sub = [0x13FC, 0x0001, 0x00FF, 0x8003, 0x60FE]; // MOVE.B #1,$FF8003 (2M, RET = 1); BRA *
        var r = new (uint D1, uint D2, uint Hash)[2];
        for (int k = 0; k < 2; k++)
        {
            var md = (Md)Open(disc);
            SetCached(md, k == 1);
            Frames(md, 300);
            var bus = md.Memory.First(m => m.Kind == MemoryKind.Bus);
            for (int i = 0; i < main.Length; i++) { bus.Poke(0xFF9000 + i * 2, (byte)(main[i] >> 8)); bus.Poke(0xFF9001 + i * 2, (byte)main[i]); }
            var prg = md.Mcd!.ProgramRam;
            for (int i = 0; i < sub.Length; i++) { prg[0x7F000 + i * 2] = (byte)(sub[i] >> 8); prg[0x7F001 + i * 2] = (byte)sub[i]; }
            foreach (var (cpu, pc) in new[] { (md.Cpu, 0xFF9000u), (md.Mcd.Sub, 0x7F000u) })
            {
                cpu.SetSR(0x2700);
                cpu.PC = pc;
                cpu.Refill();
                cpu.Stopped = false;
            }
            md.Cpu.D[1] = md.Cpu.D[2] = 0xDEAD;
            Frames(md, 3);
            r[k] = (md.Cpu.D[1], md.Cpu.D[2], ((IConsoleCore)md).StateHash());
            md.CloseDiscs();
        }
        bool ok = r[0].D1 == 1 && r[1].D1 == 1 && r[0].D2 != 1 && r[0] == r[1];
        Console.WriteLine($"   smc: {(ok ? "ok  " : "FAIL")} Sega CD: Word RAM given to the sub CPU under the main CPU's code "
            + $"(plain D1 {r[0].D1:X} D2 {r[0].D2:X} state {r[0].Hash:X8}, cached D1 {r[1].D1:X} D2 {r[1].D2:X} state {r[1].Hash:X8})");
        return ok ? 0 : 1;
    }

    static readonly long[] TraceCounts = new long[2];

    static void Frames(Md md, int n)
    {
        for (int i = 0; i < n; i++) md.RunFrame();
    }

    /// <summary>A Mega Drive cartridge: the vectors, the header's "SEGA", <paramref name="code"/> at 200h; with
    /// <paramref name="ssf2"/> 5 MB (the Super Street Fighter II mapper) with MOVEQ #1,D0 / RTS at 080000h and MOVEQ #2,D0 / RTS
    /// in bank 8 (400000h).</summary>
    static Md MdCart(int[] code, bool cached, bool ssf2 = false)
    {
        var rom = new byte[ssf2 ? 0x500000 : 0x20000];
        void W16(int at, int v) { rom[at] = (byte)(v >> 8); rom[at + 1] = (byte)v; }
        W16(0, 0x00FF); W16(2, 0xFE00); // SSP
        W16(4, 0x0000); W16(6, 0x0200); // PC
        "SEGA MEGA DRIVE "u8.ToArray().CopyTo(rom, 0x100);
        for (int i = 0; i < code.Length; i++) W16(0x200 + i * 2, code[i]);
        if (ssf2)
        {
            W16(0x080000, 0x7001); W16(0x080002, 0x4E75);
            W16(0x400000, 0x7002); W16(0x400002, 0x4E75);
        }
        var md = new Md { DiscardOutput = true, SampleRate = 48000 };
        md.Load(rom, "dcachetest.md");
        md.Cpu.CodePageMap = cached;
        return md;
    }

    /// <summary>A GBA ROM in ARM code: copies MOV R0,#1 / BX LR to IWRAM, calls it (R5), adds 1 to the MOV's immediate, calls it
    /// again (R6), then loops.</summary>
    static Gba GbaArm(bool cached)
    {
        var rom = new byte[0x1000];
        void W32(int at, uint v) => BitConverter.GetBytes(v).CopyTo(rom, at);
        W32(0, 0xEA00003E); // B 100h
        uint[] code =
        [
            0xE3A01403, // MOV R1,#03000000h
            0xE59F2038, // LDR R2,[PC,#38h] (MOV R0,#1)
            0xE5812000, // STR R2,[R1]
            0xE59F2034, // LDR R2,[PC,#34h] (BX LR)
            0xE5812004, // STR R2,[R1,#4]
            0xE1A0E00F, // MOV LR,PC
            0xE1A0F001, // MOV PC,R1
            0xE1A05000, // MOV R5,R0
            0xE5912000, // LDR R2,[R1]
            0xE2822001, // ADD R2,R2,#1
            0xE5812000, // STR R2,[R1]
            0xE1A0E00F, // MOV LR,PC
            0xE1A0F001, // MOV PC,R1
            0xE1A06000, // MOV R6,R0
            0xEAFFFFFE, // B *
        ];
        for (int i = 0; i < code.Length; i++) W32(0x100 + i * 4, code[i]);
        W32(0x144, 0xE3A00001);
        W32(0x148, 0xE12FFF1E);
        var g = new Gba { RtcStartTime = 0 };
        g.SampleRate = 48000;
        g.Load(rom);
        g.Cpu.DecodeCache = cached;
        return g;
    }

    // ---------------------------------------------------------------- speed of the processors alone

    static void Speed()
    {
        M68kTest.Run(["m68ktest", "--bench"]);
        foreach (bool arm in new[] { true, false })
        {
            var gs = new[] { GbaLoop(arm, false), GbaLoop(arm, true) };
            var samples = new float[16384];
            long steps = 0;
            gs[0].StepHook = () => steps++;
            for (int f = 0; f < 60; f++) foreach (var g in gs) { g.RunFrame(); g.ReadSamples(samples); }
            gs[0].StepHook = null;
            double perFrame = steps / 60.0;
            var t = new double[2];
            for (int rep = 0; rep < 40; rep++)
                for (int k = 0; k < 2; k++)
                {
                    int i = (rep & 1) == 0 ? k : 1 - k;
                    long t0 = Stopwatch.GetTimestamp();
                    for (int f = 0; f < 30; f++) { gs[i].RunFrame(); gs[i].ReadSamples(samples); }
                    t[i] += Stopwatch.GetTimestamp() - t0;
                }
            double sec0 = t[0] / Stopwatch.Frequency, sec1 = t[1] / Stopwatch.Frequency;
            Console.WriteLine(FormattableString.Invariant(
                $"   ARM7TDMI {(arm ? "ARM" : "THUMB")} loop from ROM: plain {1200 * perFrame / sec0 / 1e6:F1} MIPS, cached {1200 * perFrame / sec1 / 1e6:F1} MIPS ({100 * (sec0 / sec1 - 1):+0.0;-0.0}%)"));
        }
    }

    /// <summary>A GBA ROM that loops forever over moves, ALU operations, a shift, a store and a load to the stack and a compare:
    /// in ARM code or in THUMB code.</summary>
    static Gba GbaLoop(bool arm, bool cached)
    {
        var rom = new byte[0x1000];
        void W32(int a, uint v) => BitConverter.GetBytes(v).CopyTo(rom, a);
        void W16(int a, ushort v) => BitConverter.GetBytes(v).CopyTo(rom, a);
        W32(0, arm ? 0xEA00003Eu : 0xEA00002Eu); // B 100h or B C0h
        W32(0xC0, 0xE28F0001); // ADD R0,PC,#1
        W32(0xC4, 0xE12FFF10); // BX R0 (THUMB at C8h)
        ushort[] thumb = [0x2105, 0x188A, 0x0093, 0x400B, 0x4053, 0x9301, 0x9C01, 0x429C];
        int at = 0xC8;
        foreach (var h in thumb) { W16(at, h); at += 2; }
        W16(at, (ushort)(0xE000 | (((0xC8 - (at + 4)) >> 1) & 0x7FF)));
        uint[] code = [0xE3A01005, 0xE0812002, 0xE1A03102, 0xE0033001, 0xE0233002, 0xE58D3004, 0xE59D4004, 0xE1540003, 0x12855001];
        at = 0x100;
        foreach (var w in code) { W32(at, w); at += 4; }
        W32(at, 0xEA000000u | (uint)(((0x100 - (at + 8)) >> 2) & 0xFFFFFF));
        var g = new Gba { RtcStartTime = 0 };
        g.SampleRate = 48000;
        g.Load(rom);
        g.Cpu.DecodeCache = cached;
        return g;
    }
}
