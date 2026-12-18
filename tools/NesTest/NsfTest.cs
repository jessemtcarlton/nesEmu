using NesCore;
using NesCore.Nsf;

/// <summary>
/// NSF / NSFe / NSF2 player tests (`NesTest nsftest [--root dir-containing-testroms]`). Fixtures are assembled here from
/// raw 6502 bytes: header/chunk parsing, init register values, play-call timing (NTSC, PAL, custom period), RAM clearing
/// between tracks, bankswitching and padding, each expansion chip producing sound (and muting), NSF2 non-returning init
/// (NMI-driven play, registers preserved) and the IRQ timer, playlist / fade / silence detection / repeat modes, WAV
/// export, save states and a pinned audio hash. When testroms/ is present, blargg's nes_instr_test NSF builds must pass
/// ($6000 protocol) and the other/*.nsf tunes must play.
/// </summary>
static class NsfTest
{
    static int _fail;
    static void Check(string name, bool ok, string extra = "")
    {
        if (!ok) _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {extra}");
    }

    // ---- tiny assembler helpers
    static byte Lo(int a) => (byte)a;
    static byte Hi(int a) => (byte)(a >> 8);
    /// <summary>LDA #v / STA addr for each pair.</summary>
    static IEnumerable<byte> Pokes(params (int addr, int v)[] w)
    {
        foreach (var (a, v) in w) { yield return 0xA9; yield return (byte)v; yield return 0x8D; yield return Lo(a); yield return Hi(a); }
    }

    /// <summary>32 KB program at $8000 with code blocks placed at the given addresses.</summary>
    static byte[] Program(params (int addr, IEnumerable<byte> code)[] blocks)
    {
        var d = new byte[0x8000];
        foreach (var (a, c) in blocks) { var b = c.ToArray(); Array.Copy(b, 0, d, a - 0x8000, b.Length); }
        return d;
    }

    // ================================================================== scrubbing, A-B loop, clips
    /// <summary>A tune whose pitch and RAM change on every play call, so positions are distinguishable (default length 2:30 + fade).</summary>
    static byte[] SeekTune()
    {
        var init = Pokes((0x4000, 0xBF)).Append((byte)0x60);
        byte[] play =
        {
            0xE6, 0x20, 0xA5, 0x20, 0x8D, 0x02, 0x40,             // INC $20; LDA $20; STA $4002
            0xA5, 0x20, 0x4A, 0x4A, 0x4A, 0x4A, 0x4A, 0x29, 0x01, // LDA $20; LSR x5; AND #1
            0x09, 0x08, 0x8D, 0x03, 0x40,                         // ORA #8; STA $4003
            0xE6, 0x10, 0xD0, 0x02, 0xE6, 0x11, 0x60,             // play counter; RTS
        };
        return NsfFile.BuildNsf(Program((0x8000, init), (0x8100, play)), 0x8000, 0x8000, 0x8100, 1, 1, "Seek Test", "NesTest", "2026 public domain");
    }

    /// <summary>Plays from power-on until the current position of track time, then returns the next <paramref name="spanMs"/> of output and the RAM.</summary>
    static (float[] Audio, byte[] Ram) Listen(Nes nes, NsfPlayer p, double spanMs)
    {
        var outp = new List<float>();
        var buf = new float[8192];
        nes.Apu.ClearAudioBuffer();
        var ram = (byte[])nes.Ram.Clone();
        double end = p.ElapsedMs + spanMs;
        while (p.ElapsedMs < end) { nes.RunFrame(); p.Update(); int n; while ((n = nes.Apu.ReadSamples(buf)) > 0) outp.AddRange(buf.Take(n)); }
        return (outp.ToArray(), ram);
    }

    static (Nes, NsfPlayer) NewPlayer(byte[] nsf, bool scan)
    {
        var (nes, _) = Load(nsf);
        return (nes, new NsfPlayer(nes, scan));
    }

    static void PlayTo(Nes nes, NsfPlayer p, double ms) { while (p.ElapsedMs < ms) { nes.RunFrame(); p.Update(); } nes.Apu.ClearAudioBuffer(); }

    static void SeekTests()
    {
        var tune = SeekTune();
        // reference: straight play to 5.3 s
        var (rn, rp) = NewPlayer(tune, false);
        PlayTo(rn, rp, 5300);
        var refAt = Listen(rn, rp, 500);
        PlayTo(rn, rp, 9000);

        // scan
        var (sn, sp) = NewPlayer(tune, true);
        var scan = sp.Scan!;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!scan.Done && sw.Elapsed.TotalSeconds < 60) Thread.Sleep(20);
        var peaks = new List<float>(); var clips = new List<int>();
        int buckets = scan.CopyOutline(peaks, clips);
        Check("scan: finished", scan.Done && scan.Error == null, $"({sw.ElapsedMilliseconds} ms for {scan.ScannedMs / 1000:0.0} s of track; {scan.ScannedMs / Math.Max(1, sw.ElapsedMilliseconds):0}x real time; error {scan.Error ?? "none"})");
        Check("scan: track end = length + fade", Math.Abs(scan.EndMs - sp.TotalMs(sp.Song)) < 40, $"(end {scan.EndMs:0} ms, total {sp.TotalMs(sp.Song)} ms)");
        Check("scan: outline covers the track", Math.Abs(buckets - scan.EndMs / NsfTrackScan.BucketMs) <= 2 && peaks.Take(buckets - 100).Count(v => v < 0.01f) < buckets / 20,
            $"({buckets} buckets, peak {peaks.Min():0.000}..{peaks.Max():0.000})");
        Check("scan: snapshots usable", scan.TryGetSnapshot(long.MaxValue, out long lastSnap, out _) && lastSnap > 0);

        // forward seek through a snapshot matches straight play (audio and RAM)
        sw.Restart();
        sp.Seek(5300);
        long seekMs = sw.ElapsedMilliseconds;
        var got = Listen(sn, sp, 500);
        Check("seek forward (snapshot): same audio as playing there", got.Audio.SequenceEqual(refAt.Audio) && got.Ram.SequenceEqual(refAt.Ram),
            $"({got.Audio.Length} vs {refAt.Audio.Length} samples, seek {seekMs} ms)");
        // backward seek
        PlayTo(sn, sp, 7000);
        sp.Seek(5300);
        got = Listen(sn, sp, 500);
        Check("seek backward (snapshot): same audio", got.Audio.SequenceEqual(refAt.Audio) && got.Ram.SequenceEqual(refAt.Ram));
        Check("seek: position", sp.ElapsedMs >= 5800 && sp.ElapsedMs < 5835, $"({sp.ElapsedMs:0} ms)");
        // past the end clamps; before 0 clamps
        sp.Seek(1e9);
        Check("seek past the end clamps inside the track", sp.ElapsedMs < sp.TotalMs(sp.Song) + 20 && !sp.TrackFinished, $"({sp.ElapsedMs:0} ms)");
        sp.Seek(-50);
        Check("seek before 0 = track start", sp.ElapsedMs < 20, $"({sp.ElapsedMs:0} ms)");

        // seeking to a whole second uses that second's snapshot (no long catch-up), and lands on the same frame as playing there
        {
            var (wn, wp) = NewPlayer(tune, false);
            PlayTo(wn, wp, 3000);
            var refSec = Listen(wn, wp, 300);
            PlayTo(sn, sp, 6000);
            sw.Restart();
            sp.Seek(3000);
            Check("seek to a snapshot time uses that snapshot", sp.ElapsedMs >= 3000 && sp.ElapsedMs < 3000 + 17, $"({sp.ElapsedMs:0.0} ms after the seek, {sw.ElapsedMilliseconds} ms)");
            got = Listen(sn, sp, 300);
            Check("seek to a snapshot time: same audio", got.Audio.SequenceEqual(refSec.Audio) && got.Ram.SequenceEqual(refSec.Ram));
        }

        // without a scan: forward by emulation, backward by restart
        var (un, up) = NewPlayer(tune, false);
        up.Seek(5300);
        got = Listen(un, up, 500);
        Check("seek forward (no scan): same audio", got.Audio.SequenceEqual(refAt.Audio) && got.Ram.SequenceEqual(refAt.Ram));
        PlayTo(un, up, 7000);
        up.Seek(5300);
        got = Listen(un, up, 500);
        Check("seek backward (no scan, restart): same audio", got.Audio.SequenceEqual(refAt.Audio) && got.Ram.SequenceEqual(refAt.Ram));

        // mutes survive a snapshot seek
        sn.Apu.MuteMask = 1; sp.Mapper.ChipMuteMask = 0;
        sp.Seek(3000);
        Check("seek keeps channel mutes", sn.Apu.MuteMask == 1);
        sn.Apu.MuteMask = 0;

        // A-B loop: stays inside, no fade, and loops gaplessly
        sp.Seek(0);
        sp.SetLoopA(1000); sp.SetLoopB(2000);
        Check("A-B loop set", sp.Looping && sp.LoopA == 1000 && sp.LoopB == 2000);
        sp.Seek(1000);
        double lo = double.MaxValue, hi = 0; int samples = 0, wraps = 0; double prev = sp.ElapsedMs;
        var buf = new float[8192];
        for (int f = 0; f < 60 * 4; f++)
        {
            sn.RunFrame(); sp.Update();
            int n; while ((n = sn.Apu.ReadSamples(buf)) > 0) samples += n;
            double t = sp.ElapsedMs;
            if (t < prev) wraps++;
            prev = t; lo = Math.Min(lo, t); hi = Math.Max(hi, t);
        }
        Check("A-B loop: stays in [A, B + 1 frame]", lo >= 1000 - 1 && hi <= 2000 + 17 && wraps >= 3, $"({lo:0}..{hi:0} ms, {wraps} wraps)");
        Check("A-B loop: no gap (one frame of audio per frame)", Math.Abs(samples - 4 * 44100) < 44100 * 0.03, $"({samples} samples in 4 s)");
        Check("A-B loop: full volume", sn.Apu.OutputGain == 1f);
        sp.SetLoopA(2500);
        Check("setting A after B drops B", sp.LoopA == 2500 && sp.LoopB == null && !sp.Looping);
        sp.ClearLoop();
        sp.Start(0);
        Check("track change clears the loop", sp.LoopA == null && sp.LoopB == null);

        // clip export = that slice of the full render (apart from the 5 ms edge ramps)
        var full = NsfPlayer.Render(tune, 0, 44100, maxMs: 4000);
        var clipA = NsfPlayer.Render(tune, 0, 44100, fromMs: 1000, toMs: 1500);
        int a0 = 44100, len = 22050, ramp = 44100 / 200;
        bool same = clipA.Length == len;
        for (int i = ramp; same && i < len - ramp; i++) same = clipA[i] == full[a0 + i];
        Check("clip export: the A-B slice of the track", same, $"({clipA.Length} samples, expected {len})");
        Check("clip export: ramps at the edges", clipA.Length > 2 && clipA[0] == 0f && Math.Abs(clipA[^1]) < 1e-6);

        // clip light: a loud low square through the 2A03 + VRC6 clips; the basic tune does not
        var loudInit = Pokes((0x4000, 0xBF), (0x4002, 0xFF), (0x4003, 0x0F), (0x4004, 0xBF), (0x4006, 0xFF), (0x4007, 0x0F),
            (0x4008, 0xFF), (0x400A, 0xFF), (0x400B, 0x0F), (0x400C, 0x3F), (0x400E, 0x0F), (0x400F, 0x08),
            (0x9000, 0x7F), (0x9001, 0xFF), (0x9002, 0x8F), (0xA000, 0x7F), (0xA001, 0xFF), (0xA002, 0x8F),
            (0xB000, 0x3F), (0xB001, 0xFF), (0xB002, 0x8F)).Append((byte)0x60);
        // play: swing the DMC output level between 0 and 127 every call (a full-scale step through the high-pass filters)
        byte[] loudPlay =
        {
            0xA5, 0x21, 0x49, 0x7F, 0x85, 0x21, 0x8D, 0x11, 0x40, // LDA $21; EOR #$7F; STA $21; STA $4011
            0x29, 0x0F, 0x09, 0x70, 0x8D, 0x00, 0x90, 0x8D, 0x00, 0xA0, // AND #$0F; ORA #$70; STA $9000; STA $A000 (VRC6 volumes 0 / 15)
            0xA5, 0x21, 0x29, 0x3F, 0x8D, 0x00, 0xB0, 0x60,       // LDA $21; AND #$3F; STA $B000 (saw rate 0 / 63); RTS
        };
        var loud = NsfFile.BuildNsf(Program((0x8000, loudInit), (0x8100, loudPlay)), 0x8000, 0x8000, 0x8100, chips: NsfChips.Vrc6);
        var (ln, lp) = NewPlayer(loud, false);
        PlayTo(ln, lp, 1000);
        var loudOut = NsfPlayer.Render(loud, 0, 44100, maxMs: 1000);
        Check("clip light: a clipping tune counts clipped samples", lp.ClipCount > 0 && lp.LastClipMs > 0, $"({lp.ClipCount} clipped samples, peak {loudOut.Max(Math.Abs):0.000})");
        var (qn, qp) = NewPlayer(tune, false);
        PlayTo(qn, qp, 1000);
        Check("clip light: a normal tune does not clip", qp.ClipCount == 0, $"({qp.ClipCount})");
        var (cn, cp) = NewPlayer(loud, true);
        sw.Restart();
        while (!cp.Scan!.Done && sw.Elapsed.TotalSeconds < 60) Thread.Sleep(20);
        cp.Scan.CopyOutline(peaks, clips);
        Check("scan: clip marks in the outline", cp.Scan.TotalClips > 0 && clips.Take(10).Count(c => c > 0) >= 5, $"({cp.Scan.TotalClips} clipped samples)");
        cp.StopScan();
    }

    static readonly byte[] PlayCounter = { 0xE6, 0x10, 0xD0, 0x02, 0xE6, 0x11, 0x60 }; // INC $10; BNE +2; INC $11; RTS

    /// <summary>Basic fixture: init stores A/X/Y to $00-$02, the old $6000 to $03, marks $6000, returns early (silent) for
    /// song 2, else starts pulse 1 with a song-dependent period. Play counts calls in $10/$11.</summary>
    static byte[] BasicCode()
    {
        var init = new List<byte>
        {
            0x85, 0x00, 0x86, 0x01, 0x84, 0x02,       // STA $00; STX $01; STY $02
            0xAD, 0x00, 0x60, 0x85, 0x03,             // LDA $6000; STA $03
            0xA9, 0x5A, 0x8D, 0x00, 0x60,             // LDA #$5A; STA $6000
            0xA5, 0x00, 0xC9, 0x02, 0xD0, 0x01, 0x60, // LDA $00; CMP #2; BNE +1; RTS
        };
        init.AddRange(Pokes((0x4000, 0xBF)));
        init.AddRange(new byte[] { 0xA5, 0x00, 0x0A, 0x69, 0x40, 0x8D, 0x02, 0x40 }); // LDA $00; ASL; ADC #$40; STA $4002
        init.AddRange(Pokes((0x4003, 0x08)));
        init.Add(0x60);
        return Program((0x8000, init), (0x8100, PlayCounter));
    }

    internal static byte[] BasicNsf(int region = 0, int ntscSpeed = 16639, int palSpeed = 19997, int songs = 3, byte nsf2 = 0, byte[]? meta = null)
        => NsfFile.BuildNsf(BasicCode(), 0x8000, 0x8000, 0x8100, songs, 1, "Basic Test", "NesTest", "2026 public domain",
            ntscSpeed: ntscSpeed, palSpeed: palSpeed, region: (byte)region, nsf2Flags: nsf2, metadata: meta);

    static (Nes, NsfMapper) Load(byte[] data)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, data, "test.nsf"));
        return (nes, (NsfMapper)nes.Mapper);
    }

    /// <summary>Runs cycle by cycle and returns the CPU cycle of every play call.</summary>
    static List<long> PlayCycles(Nes nes, NsfMapper m, long cycles)
    {
        var r = new List<long>();
        int seen = m.PlayCalls;
        long end = nes.CycleCount + cycles;
        while (nes.CycleCount < end)
        {
            nes.Cpu.Step();
            if (m.PlayCalls != seen) { seen = m.PlayCalls; r.Add(m.LastPlayCycle); }
        }
        return r;
    }

    static void CheckTiming(string name, byte[] nsf, double expectPeriod, int expectX)
    {
        var (nes, m) = Load(nsf);
        var calls = PlayCycles(nes, m, (long)(expectPeriod * 40));
        Check($"{name}: init got X={expectX}, Y=0", nes.Ram[1] == expectX && nes.Ram[2] == 0, $"(X={nes.Ram[1]} Y={nes.Ram[2]})");
        if (calls.Count < 30) { Check($"{name}: play called", false, $"({calls.Count} calls)"); return; }
        double avg = (double)(calls[^1] - calls[0]) / (calls.Count - 1);
        double maxDev = 0;
        for (int i = 1; i < calls.Count; i++) maxDev = Math.Max(maxDev, Math.Abs(calls[i] - calls[i - 1] - expectPeriod));
        Check($"{name}: play period", Math.Abs(avg - expectPeriod) < 1.0 && maxDev <= 8,
            $"(avg {avg:F2} cycles, expected {expectPeriod:F2}, max jitter {maxDev:F1}, {calls.Count} calls)");
        Check($"{name}: play counter in RAM", Math.Abs(nes.Ram[0x10] + nes.Ram[0x11] * 256 - m.PlayCalls) <= 1, $"({nes.Ram[0x10] + nes.Ram[0x11] * 256} vs {m.PlayCalls})");
        Check($"{name}: first play after init returned", m.InitDoneCycle > 0 && calls[0] > m.InitDoneCycle && calls[0] - m.InitDoneCycle <= expectPeriod + 8,
            $"(init done @{m.InitDoneCycle}, first play @{calls[0]})");
    }

    static float Peak(float[] s, int skip = 4410) { float p = 0; for (int i = Math.Min(skip, s.Length); i < s.Length; i++) p = Math.Max(p, Math.Abs(s[i])); return p; }

    static uint Fnv(float[] s)
    {
        uint h = 2166136261;
        foreach (float f in s) { int v = BitConverter.SingleToInt32Bits(f); for (int k = 0; k < 4; k++) { h = (h ^ (byte)v) * 16777619; v >>= 8; } }
        return h;
    }

    public static int Probe(string[] args)
    {
        var (nes, m) = Load(args[1] == "basic" ? BasicNsf() : File.ReadAllBytes(args[1]));
        var p = new NsfPlayer(nes);
        if (args.Length > 2) p.Start(int.Parse(args[2]));
        for (int i = 0; i < 600; i++)
        {
            nes.RunFrame(); p.Update();
            if (i % 60 == 0) Console.WriteLine($"f{i} song {p.Song} plays {m.PlayCalls} PC {nes.Cpu.PC:X4} 4015 {nes.Apu.PeekStatus():X2} peak {nes.Apu.TakePeak()} gain {nes.Apu.OutputGain} p1 {nes.Apu.Pulse1Period} tri {nes.Apu.TrianglePeriod} dmc {nes.Apu.DmcLevel}");
        }
        return 0;
    }

    public static int Run(string[] args)
    {
        _fail = 0;
        // ------------------------------------------------------------------ header parsing
        var basic = BasicNsf();
        var f = NsfFile.Parse(basic);
        Check("NSF header", f.SongCount == 3 && f.StartSong == 0 && f.LoadAddress == 0x8000 && f.InitAddress == 0x8000 && f.PlayAddress == 0x8100
            && f.Title == "Basic Test" && f.Artist == "NesTest" && f.Copyright == "2026 public domain" && !f.Bankswitched && f.Chips == NsfChips.None
            && f.NtscSpeed == 16639 && !f.IsNsfe, $"(songs {f.SongCount}, title '{f.Title}')");
        Check("NSF detection", NsfFile.IsNsf(basic) && !NsfFile.IsNsf(new byte[] { (byte)'N', (byte)'E', (byte)'S', 0x1A, 0, 0 }) && NsfFile.IsNsfName("a.NSFE"));

        // ------------------------------------------------------------------ timing
        CheckTiming("NTSC 16639us", basic, 16639 * 1789773.0 / 1e6, 0);
        CheckTiming("custom 10000us", BasicNsf(ntscSpeed: 10000), 10000 * 1789773.0 / 1e6, 0);
        CheckTiming("PAL tune 19997us", BasicNsf(region: 1), 19997 * 1662607.0 / 1e6, 1);
        CheckTiming("dual tune plays NTSC", BasicNsf(region: 2), 16639 * 1789773.0 / 1e6, 0);
        {
            var (nes, _) = Load(BasicNsf(region: 1));
            Check("PAL tune runs on PAL timing", nes.Region == Region.Pal);
        }

        // ------------------------------------------------------------------ song select / RAM cleared between tracks
        {
            var (nes, m) = Load(basic);
            var p = new NsfPlayer(nes);
            for (int i = 0; i < 10; i++) { nes.RunFrame(); p.Update(); }
            Check("song 1: A=0, $6000 was clear", nes.Ram[0] == 0 && nes.Ram[3] == 0 && nes.Peek(0x6000) == 0x5A);
            nes.Ram[0x700] = 0x33;
            p.Next();
            for (int i = 0; i < 10; i++) { nes.RunFrame(); p.Update(); }
            Check("next track: A=1, WRAM and RAM cleared", p.Song == 1 && nes.Ram[0] == 1 && nes.Ram[3] == 0 && nes.Ram[0x700] == 0, $"(A={nes.Ram[0]} old6000={nes.Ram[3]:X2})");
            p.Previous();
            Check("previous (early) goes back", p.Song == 0);
            p.Previous();
            Check("previous wraps to last", p.Song == 2);
            Check("sp restored by driver", nes.Cpu.SP >= 0xF0, $"(S={nes.Cpu.SP:X2})");
            _ = m;
        }

        // ------------------------------------------------------------------ bankswitching
        {
            // 12 banks; byte 0 of each = bank number; code in bank 11 mapped at $F000
            var data = new byte[12 * 0x1000];
            for (int b = 0; b < 12; b++) data[b * 0x1000] = (byte)(0xB0 + b);
            var code = new byte[]
            {
                0xAD, 0x00, 0x80, 0x85, 0x00,             // LDA $8000; STA $00
                0xA9, 0x09, 0x8D, 0xF8, 0x5F,             // LDA #9; STA $5FF8
                0xAD, 0x00, 0x80, 0x85, 0x01,             // LDA $8000; STA $01
                0xAD, 0x00, 0x90, 0x85, 0x02,             // LDA $9000; STA $02
                0x60,
            };
            Array.Copy(code, 0, data, 11 * 0x1000 + 0x10, code.Length);
            Array.Copy(PlayCounter, 0, data, 11 * 0x1000 + 0x80, PlayCounter.Length);
            var nsf = NsfFile.BuildNsf(data, 0x8000, 0xF010, 0xF080, banks: new byte[] { 3, 5, 2, 3, 4, 5, 6, 11 });
            var (nes, m) = Load(nsf);
            for (int i = 0; i < 5; i++) nes.RunFrame();
            Check("bankswitch: initial banks from header", nes.Ram[0] == 0xB3 && nes.Ram[2] == 0xB5, $"($8000={nes.Ram[0]:X2} $9000={nes.Ram[2]:X2})");
            Check("bankswitch: $5FF8 write", nes.Ram[1] == 0xB9 && m.CurrentBanks[0] == 9, $"(got {nes.Ram[1]:X2})");
            Check("bankswitch: play runs from switched bank", m.PlayCalls > 3);
            // padding: load address $8123 => image starts with $123 bytes of padding
            var pf = NsfFile.Parse(NsfFile.BuildNsf(new byte[] { 0xEE, 0x77 }, 0x8123, 0x8123, 0x8123, banks: new byte[] { 0, 1, 0, 0, 0, 0, 0, 0 }));
            var (img, ib) = pf.BuildImage();
            Check("bankswitch: load&$FFF padding", pf.Bankswitched && img.Length == 0x1000 && img[0x123] == 0xEE && img[0x124] == 0x77 && img[0] == 0 && ib[1] == 1);
            var nb = NsfFile.Parse(NsfFile.BuildNsf(new byte[] { 0xEE }, 0xC000, 0xC000, 0xC000)).BuildImage();
            Check("no bankswitch: data at load address", nb.Image.Length == 0x8000 && nb.Image[0x4000] == 0xEE);
        }

        // ------------------------------------------------------------------ expansion chips
        ChipTest("VRC6", NsfChips.Vrc6, Pokes((0x9000, 0x3F), (0x9001, 0x80), (0x9002, 0x81), (0xB000, 0x20), (0xB001, 0x80), (0xB002, 0x82)));
        ChipTest("VRC7", NsfChips.Vrc7, Pokes((0x9010, 0x30), (0x9030, 0x10), (0x9010, 0x10), (0x9030, 0x80), (0x9010, 0x20), (0x9030, 0x18)));
        ChipTest("MMC5", NsfChips.Mmc5, Pokes((0x5015, 0x03), (0x5000, 0xBF), (0x5002, 0x80), (0x5003, 0x08)));
        ChipTest("Sunsoft 5B", NsfChips.Sunsoft5B, Pokes((0xC000, 0x07), (0xE000, 0x3E), (0xC000, 0x00), (0xE000, 0x80), (0xC000, 0x01), (0xE000, 0x00), (0xC000, 0x08), (0xE000, 0x0F)));
        {
            var wave = new List<(int, int)> { (0xF800, 0x80) };
            for (int i = 0; i < 16; i++) wave.Add((0x4800, 0xF0));
            wave.AddRange(new (int, int)[] { (0xF800, 0xF8), (0x4800, 0x00), (0x4800, 0), (0x4800, 0x20), (0x4800, 0), (0x4800, 0xE0), (0x4800, 0), (0x4800, 0x00), (0x4800, 0x0F) });
            ChipTest("N163", NsfChips.N163, Pokes(wave.ToArray()));
        }
        {
            var wave = new List<(int, int)> { (0x4089, 0x80) };
            for (int i = 0; i < 64; i++) wave.Add((0x4040 + i, i < 32 ? 0x3F : 0x00));
            wave.AddRange(new (int, int)[] { (0x4089, 0x00), (0x4080, 0xBF), (0x4087, 0x80), (0x4082, 0x00), (0x4083, 0x02) });
            ChipTest("FDS", NsfChips.Fds, Pokes(wave.ToArray()));
            // FDS: $6000-$DFFF is RAM
            var code = Pokes((0x9000, 0xA5)).Concat(new byte[] { 0xAD, 0x00, 0x90, 0x85, 0x00, 0x60 });
            var (nes, _) = Load(NsfFile.BuildNsf(Program((0x8000, code), (0x8100, PlayCounter)), 0x8000, 0x8000, 0x8100, chips: NsfChips.Fds));
            nes.RunFrame(); nes.RunFrame();
            Check("FDS: $8000-$DFFF writable", nes.Ram[0] == 0xA5);
        }

        // ------------------------------------------------------------------ NSF2: non-returning init
        {
            var init = new byte[]
            {
                0xC0, 0x81, 0xF0, 0x07,                   // CPY #$81; BEQ second
                0x84, 0x02, 0x85, 0x00, 0x86, 0x01, 0x60, // STY $02; STA $00; STX $01; RTS
                0x84, 0x03,                               // second: STY $03
                0xA9, 0x77, 0xC9, 0x77, 0xF0, 0x02,       // loop: LDA #$77; CMP #$77; BEQ +2
                0xE6, 0x21,                               //   INC $21 (A was clobbered)
                0xE6, 0x20, 0x4C, 0x0D, 0x80,             //   INC $20; JMP loop
            };
            var play = new byte[] { 0xA9, 0x00, 0xA2, 0x00, 0xA0, 0x00, 0xE6, 0x10, 0xD0, 0x02, 0xE6, 0x11, 0x60 };
            var nsf = NsfFile.BuildNsf(Program((0x8000, init), (0x8100, play)), 0x8000, 0x8000, 0x8100, songs: 2, start: 2, nsf2Flags: 0x20);
            var (nes, m) = Load(nsf);
            var calls = PlayCycles(nes, m, 29780 * 60);
            int plays = nes.Ram[0x10] + nes.Ram[0x11] * 256;
            Check("NSF2 NRI: init Y=$80 then Y=$81, A=song", nes.Ram[2] == 0x80 && nes.Ram[3] == 0x81 && nes.Ram[0] == 1, $"(Y1={nes.Ram[2]:X2} Y2={nes.Ram[3]:X2} A={nes.Ram[0]})");
            Check("NSF2 NRI: play via NMI while init loops", plays >= 58 && plays == m.PlayCalls && nes.Ram[0x20] != 0, $"({plays} plays)");
            Check("NSF2 NRI: wrapper preserves A", nes.Ram[0x21] == 0, $"(clobbered {nes.Ram[0x21]}x)");
            double avg = calls.Count > 1 ? (double)(calls[^1] - calls[0]) / (calls.Count - 1) : 0;
            Check("NSF2 NRI: play period", Math.Abs(avg - 16639 * 1789773.0 / 1e6) < 1.0, $"(avg {avg:F2})");
        }

        // ------------------------------------------------------------------ NSF2: IRQ timer
        {
            var init = new List<byte>();
            init.AddRange(Pokes((0xFFFE, 0x40), (0xFFFF, 0x80), (0x401B, 0xE7), (0x401C, 0x03), (0x401D, 0x01)));
            init.AddRange(new byte[] { 0x58, 0x60 }); // CLI; RTS
            var irq = new byte[] { 0xE6, 0x30, 0xD0, 0x02, 0xE6, 0x31, 0xAD, 0x1D, 0x40, 0x40 }; // INC $30/$31; LDA $401D; RTI
            var nsf = NsfFile.BuildNsf(Program((0x8000, init), (0x8040, irq), (0x8100, new byte[] { 0x60 })), 0x8000, 0x8000, 0x8100, nsf2Flags: 0x10);
            var (nes, m) = Load(nsf);
            PlayCycles(nes, m, 200);
            long start = nes.CycleCount; int c0 = nes.Ram[0x30] + nes.Ram[0x31] * 256;
            PlayCycles(nes, m, 100_000);
            int n = nes.Ram[0x30] + nes.Ram[0x31] * 256 - c0;
            Check("NSF2 IRQ: timer period N+1 cycles", Math.Abs(n - (nes.CycleCount - start) / 1000.0) <= 1.5, $"({n} IRQs in {nes.CycleCount - start} cycles)");
            Check("NSF2 IRQ: $FFFE/$FFFF are RAM", nes.Peek(0xFFFE) == 0x40 && nes.Peek(0xFFFF) == 0x80);
            var (nes1, _) = Load(BasicNsf());
            Check("NSF1: player owns the reset vector", nes1.Peek(0xFFFC) == 0x00 && nes1.Peek(0xFFFD) == 0x41);
        }

        // ------------------------------------------------------------------ NSFe
        {
            byte[] I32(params int[] v) => v.SelectMany(BitConverter.GetBytes).ToArray();
            byte[] Z(params string[] s) => s.SelectMany(x => System.Text.Encoding.UTF8.GetBytes(x).Append((byte)0)).ToArray();
            var info = new byte[] { 0x00, 0x80, 0x00, 0x80, 0x00, 0x81, 0x00, 0x00, 3, 1 };
            var nsfe = new MemoryStream();
            nsfe.Write("NSFE"u8);
            nsfe.Write(NsfFile.Chunk("INFO", info));
            nsfe.Write(NsfFile.Chunk("DATA", BasicCode()));
            nsfe.Write(NsfFile.Chunk("RATE", new byte[] { 0x10, 0x27 }));           // 10000 us
            nsfe.Write(NsfFile.Chunk("plst", new byte[] { 2, 0, 9 }));             // 9 is invalid and dropped
            nsfe.Write(NsfFile.Chunk("time", I32(1000, -1, 500)));
            nsfe.Write(NsfFile.Chunk("fade", I32(500, -1)));
            nsfe.Write(NsfFile.Chunk("tlbl", Z("Intro", "", "Silence ♪")));
            nsfe.Write(NsfFile.Chunk("taut", Z("Composer A")));
            nsfe.Write(NsfFile.Chunk("auth", Z("NSFe Game", "Artist B", "(c) nobody", "Ripper C")));
            nsfe.Write(NsfFile.Chunk("text", Z("line 1\nline 2")));
            nsfe.Write(NsfFile.Chunk("zzzz", new byte[] { 1, 2, 3 }));             // unknown optional chunk: skipped
            nsfe.Write(NsfFile.Chunk("NEND", ReadOnlySpan<byte>.Empty));
            nsfe.Write(NsfFile.Chunk("JUNK", new byte[] { 1 }));                   // after NEND: never read
            var bytes = nsfe.ToArray();
            var e = NsfFile.Parse(bytes);
            Check("NSFe INFO", e.IsNsfe && e.SongCount == 3 && e.StartSong == 1 && e.InitAddress == 0x8000 && e.PlayAddress == 0x8100 && e.NtscSpeed == 10000);
            Check("NSFe auth/text", e.Title == "NSFe Game" && e.Artist == "Artist B" && e.Copyright == "(c) nobody" && e.Ripper == "Ripper C" && e.Text == "line 1\nline 2");
            Check("NSFe tlbl/taut", e.TrackLabel(0) == "Intro" && e.TrackLabel(1) == "Track 2" && e.TrackLabel(2) == "Silence ♪" && e.TrackAuthors[0] == "Composer A");
            Check("NSFe time/fade", e.TrackTime(0) == 1000 && e.TrackTime(1) == -1 && e.TrackTime(2) == 500 && e.TrackFade(0) == 500 && e.TrackFade(2) == -1);
            Check("NSFe plst", e.PlayOrder().SequenceEqual(new[] { 2, 0 }), $"({string.Join(",", e.PlayOrder())})");
            Check("NSFe chunk order", string.Join(",", e.Chunks) == "INFO,DATA,RATE,plst,time,fade,tlbl,taut,auth,text,zzzz,NEND");
            var bad = bytes.ToArray();
            int k = System.Text.Encoding.ASCII.GetString(bad).IndexOf("zzzz"); bad[k] = (byte)'Z';
            bool threw = false; try { NsfFile.Parse(bad); } catch (InvalidDataException) { threw = true; }
            Check("NSFe unknown mandatory chunk rejected", threw);
            threw = false; try { NsfFile.Parse(bytes.AsSpan(0, 30).ToArray()); } catch (InvalidDataException) { threw = true; }
            Check("NSFe truncated rejected", threw);

            // playlist + fade + auto-advance on the NSFe (track 3 = song 2 (silent, 500 ms + default fade), then song 0 (1000 + 500 ms))
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.Load(nes, bytes, "t.nsfe"));
            var p = new NsfPlayer(nes);
            Check("player: start song not in the playlist -> first playlist entry", p.Song == 2 && p.Index == 0, $"(song {p.Song})");
            p.Start(0);
            Check("player: playlist order", p.Song == 2 && p.Order.Length == 2);
            var changes = new List<(int song, double atMs)>();
            double total = 0;
            p.TrackChanged += () => changes.Add((p.Song, total));
            float minGain = 1, gainAt1200 = -1;
            for (int fr = 0; fr < 60 * 12 && !p.Stopped; fr++)
            {
                nes.RunFrame(); p.Update();
                total += 1000.0 / 60.0988;
                if (p.Song == 0 && p.ElapsedMs > 1240 && p.ElapsedMs < 1260 && gainAt1200 < 0) gainAt1200 = nes.Apu.OutputGain;
                minGain = Math.Min(minGain, nes.Apu.OutputGain);
            }
            Check("player: song 2 ends after time+fade (500+8000 ms)", changes.Count >= 1 && changes[0].song == 0 && Math.Abs(changes[0].atMs - 8500) < 40, changes.Count > 0 ? $"(at {changes[0].atMs:F0} ms)" : "(no change)");
            Check("player: fade gain halfway", Math.Abs(gainAt1200 - 0.5f) < 0.06, $"(gain {gainAt1200:F2})");
            Check("player: stops after the playlist (repeat off)", p.Stopped && nes.Apu.OutputGain == 0f);
            p.Repeat = NsfRepeat.All; p.Start(1);
            for (int fr = 0; fr < 120; fr++) { nes.RunFrame(); p.Update(); }
            Check("player: repeat all wraps", p.Song == 2 && !p.Stopped, $"(song {p.Song})");
            p.Repeat = NsfRepeat.One; p.Start(1);
            for (int fr = 0; fr < 150; fr++) { nes.RunFrame(); p.Update(); }
            Check("player: repeat one keeps the track, no fade", p.Song == 0 && nes.Apu.OutputGain == 1f && p.ElapsedMs > 2000);
        }

        // ------------------------------------------------------------------ silence detection
        {
            var (nes, _) = Load(BasicNsf());
            var p = new NsfPlayer(nes) { Repeat = NsfRepeat.All };
            p.Start(2); // song 2 never makes a sound, unknown length; it is last, so repeat-all wraps to song 0
            int fr = 0;
            while (p.Song == 2 && fr < 60 * 20) { nes.RunFrame(); p.Update(); fr++; }
            Check("silence detection ends an unknown-length silent track after ~5 s", p.Song == 0 && fr > 290 && fr < 320, $"({fr} frames)");
            p.Start(0);
            for (fr = 0; fr < 60 * 8; fr++) { nes.RunFrame(); p.Update(); }
            Check("a sounding track is not cut", p.Song == 0 && !p.TrackFinished);
        }

        // ------------------------------------------------------------------ NSF2 with NSFe metadata suffix
        {
            var meta = new MemoryStream();
            meta.Write(NsfFile.Chunk("tlbl", "One\0Two\0Three\0"u8));
            meta.Write(NsfFile.Chunk("time", BitConverter.GetBytes(4000)));
            meta.Write(NsfFile.Chunk("NEND", ReadOnlySpan<byte>.Empty));
            var n2 = NsfFile.Parse(BasicNsf(meta: meta.ToArray()));
            Check("NSF2 metadata suffix", n2.Version == 2 && n2.Data.Length == 0x8000 && n2.TrackLabel(1) == "Two" && n2.TrackTime(0) == 4000);
        }

        // ------------------------------------------------------------------ render / WAV / hash / save state
        {
            var nsf = BasicNsf();
            var a = NsfPlayer.Render(nsf, 0, 44100, maxMs: 2000);
            var b = NsfPlayer.Render(nsf, 0, 44100, maxMs: 2000);
            Check("render deterministic", a.AsSpan().SequenceEqual(b) && Math.Abs(a.Length - 88200) < 1200, $"({a.Length} samples, hash {Fnv(a):X8})");
            const uint Pinned = 0xB6811537; // update deliberately when the APU mix changes
            Check("render hash pinned", Pinned == 0 || Fnv(a) == Pinned, $"({Fnv(a):X8})");
            var muted = NsfPlayer.Render(nsf, 0, 44100, maxMs: 1000, muteMask: 1);
            Check("APU channel mute silences pulse 1", Peak(a) > 0.1 && Peak(muted) < 0.01, $"(peak {Peak(a):F3} / {Peak(muted):F4})");
            var ms = new MemoryStream();
            NsfPlayer.WriteWav(ms, a, 44100);
            var w = ms.ToArray();
            Check("WAV header", w.Length == 44 + a.Length * 2 && System.Text.Encoding.ASCII.GetString(w, 0, 4) == "RIFF" && BitConverter.ToInt32(w, 24) == 44100);
            // short NSFe track renders time + fade
            var e2 = new MemoryStream();
            e2.Write("NSFE"u8);
            e2.Write(NsfFile.Chunk("INFO", new byte[] { 0x00, 0x80, 0x00, 0x80, 0x00, 0x81, 0, 0, 1, 0 }));
            e2.Write(NsfFile.Chunk("DATA", BasicCode()));
            e2.Write(NsfFile.Chunk("time", BitConverter.GetBytes(700)));
            e2.Write(NsfFile.Chunk("fade", BitConverter.GetBytes(300)));
            e2.Write(NsfFile.Chunk("NEND", ReadOnlySpan<byte>.Empty));
            var r = NsfPlayer.Render(e2.ToArray(), 0);
            Check("render stops at time+fade", Math.Abs(r.Length - 44100) < 1500, $"({r.Length} samples)");

            var (nes, m) = Load(nsf);
            for (int i = 0; i < 30; i++) nes.RunFrame();
            var st = nes.SaveState();
            for (int i = 0; i < 30; i++) nes.RunFrame();
            int pc1 = m.PlayCalls; var ram1 = nes.Ram.ToArray();
            nes.LoadState(st);
            for (int i = 0; i < 30; i++) nes.RunFrame();
            Check("save state round trip", m.PlayCalls == pc1 && nes.Ram.AsSpan().SequenceEqual(ram1), $"({pc1} vs {m.PlayCalls})");
        }

        // ------------------------------------------------------------------ real files from testroms/ (optional)
        string? root = FindTestroms(args);
        if (root != null)
        {
            var dir = Path.Combine(root, "nes_instr_test", "nsf_singles");
            if (Directory.Exists(dir))
                foreach (var file in Directory.GetFiles(dir, "*.nsf").Order())
                {
                    var (nes, _) = Load(File.ReadAllBytes(file));
                    byte st = 0xFF; int fr;
                    for (fr = 0; fr < 60 * 120; fr++)
                    {
                        nes.RunFrame();
                        bool sig = nes.Peek(0x6001) == 0xDE && nes.Peek(0x6002) == 0xB0 && nes.Peek(0x6003) == 0x61;
                        st = nes.Peek(0x6000);
                        if (sig && st < 0x80) break;
                    }
                    var text = new System.Text.StringBuilder();
                    for (int i = 0x6004; i < 0x6100 && nes.Peek((ushort)i) != 0; i++) text.Append((char)nes.Peek((ushort)i));
                    Check($"blargg {Path.GetFileName(file)}", st == 0, $"(result {st:X2} after {fr} frames: {text.ToString().Replace('\n', ' ').Trim()})");
                }
            foreach (var file in Directory.GetFiles(Path.Combine(root, "other"), "*.nsf", SearchOption.TopDirectoryOnly)
                         .Concat(Directory.GetFiles(Path.Combine(root, "other"), "*.NSF", SearchOption.TopDirectoryOnly)).Distinct(StringComparer.OrdinalIgnoreCase).Order())
            {
                var data = File.ReadAllBytes(file);
                var nf = NsfFile.Parse(data);
                // informational: some rips in other/ are known-bad (LINUS.NSF's play address points mid-instruction)
                var s = NsfPlayer.Render(data, nf.StartSong, 44100, maxMs: 10_000);
                Check($"tune {Path.GetFileName(file)} runs", s.Length > 0, $"('{nf.Title}', {nf.SongCount} songs, chips {nf.Chips}, peak {Peak(s):F3}, hash {Fnv(s):X8})");
            }
        }
        else Console.WriteLine("SKIP  testroms/ not found (blargg NSF builds, real tunes)");

        SeekTests();
        Console.WriteLine(_fail == 0 ? "nsftest: all passed" : $"nsftest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void ChipTest(string name, NsfChips chip, IEnumerable<byte> initPokes)
    {
        var init = initPokes.Concat(new byte[] { 0x60 });
        var nsf = NsfFile.BuildNsf(Program((0x8000, init), (0x8F00, PlayCounter)), 0x8000, 0x8000, 0x8F00, chips: chip);
        var on = NsfPlayer.Render(nsf, 0, 44100, maxMs: 1000);
        var off = NsfPlayer.Render(nsf, 0, 44100, maxMs: 1000, chipMute: (int)chip);
        var none = NsfPlayer.Render(NsfFile.BuildNsf(Program((0x8000, init), (0x8F00, PlayCounter)), 0x8000, 0x8000, 0x8F00), 0, 44100, maxMs: 1000);
        Check($"{name}: chip sounds, mute silences it, absent without header flag", Peak(on) > 0.02 && Peak(off) < 0.002 && Peak(none) < 0.002,
            $"(peak {Peak(on):F3} / muted {Peak(off):F4} / no flag {Peak(none):F4}, hash {Fnv(on):X8})");
    }

    static string? FindTestroms(string[] args)
    {
        int i = Array.IndexOf(args, "--root");
        if (i >= 0 && i + 1 < args.Length) { var r = Path.Combine(args[i + 1], "testroms"); return Directory.Exists(r) ? r : Directory.Exists(args[i + 1]) ? args[i + 1] : null; }
        for (var d = new DirectoryInfo(Directory.GetCurrentDirectory()); d != null; d = d.Parent)
        {
            var r = Path.Combine(d.FullName, "testroms");
            if (Directory.Exists(r)) return r;
        }
        return null;
    }
}
