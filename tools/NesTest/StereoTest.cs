using System.Diagnostics;
using System.Reflection;
using GbCore;
using NesCore;
using NesCore.Audio;
using NesCore.Systems;

/// <summary>
/// Stereo end to end: a Game Boy playing a square wave hard left (NR51 = 0x10, a synthetic ROM) proves that left stays left
/// through the hosts' chain (<see cref="AudioFrames"/>, <see cref="SpeedAudio"/> at 1x and stretched, <see cref="RateResampler"/>),
/// rewind's reversed sound and the "Mono" fold; the Super NES DSP's voice volume and echo volume give different left and right.
/// Parts: "chain" (audiotest), "rewind" (rewindtest), "core" (coretest). The MP4 part is in videotest (it needs the encoder).
/// </summary>
static class StereoTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    /// <summary>Runs a part; returns its failures.</summary>
    public static int Run(string part)
    {
        _fail = 0;
        if (part is "chain" or "all") { Chain(); Fold(); GbPanning(); SnesPanning(); }
        if (part is "rewind" or "all") Rewind();
        if (part is "core" or "all") { GbPanning(); Chain(); }
        if (part is "bench" or "all") Bench();
        return _fail;
    }

    /// <summary>The hosts' per-frame audio work (800 frames at 48 kHz: speed processing at 1x and 1.5x, then the rate control at
    /// 1.003), mono vs stereo, and the old way for a stereo console (mixed to mono first, then the mono chain). Information only.</summary>
    static void Bench()
    {
        double Cost(int ch, double tempo, bool fold)
        {
            var sa = new SpeedAudio(48000) { Channels = fold ? 1 : ch };
            var rr = new RateResampler { Channels = fold ? 1 : ch };
            var src = new float[1600]; var work = new float[1600];
            for (int i = 0; i < src.Length; i++) src[i] = 0.3f * MathF.Sin(i * 0.031f) + (i & 1) * 0.1f;
            const int warm = 200, n = 3000;
            long t0 = 0;
            for (int f = 0; f < warm + n; f++)
            {
                if (f == warm) t0 = Stopwatch.GetTimestamp();
                Array.Copy(src, work, 800 * ch);
                int c = fold ? AudioFrames.FoldToMono(work, 800, ch) : ch;
                var o = sa.Process(work, 800, tempo, out int m, stretch: tempo != 1);
                rr.Process(o, m, 1.003, out _);
                _ = c;
            }
            return (Stopwatch.GetTimestamp() - t0) * 1e6 / Stopwatch.Frequency / n;
        }
        foreach (double tempo in new[] { 1.0, 1.5 })
            Console.WriteLine($"      audio chain per frame at {tempo:0.0}x: mono (NES) {Cost(1, tempo, false):0.0} us, stereo console folded to mono (before) {Cost(2, tempo, true):0.0} us, stereo (now) {Cost(2, tempo, false):0.0} us");
    }

    /// <summary>A 32 KiB ROM-only cartridge that turns the sound on, routes square channel 1 to the left only (NR51 = 0x10) and plays
    /// 512 Hz at full volume forever. No boot ROM: the CPU starts at 0x100.</summary>
    public static byte[] HardLeftRom(byte nr51 = 0x10)
    {
        var rom = new byte[0x8000];
        byte[] entry = [0x00, 0xC3, 0x50, 0x01]; // nop; jp 0150
        entry.CopyTo(rom, 0x100);
        byte[] code =
        [
            0x3E, 0x80, 0xE0, 0x26, // NR52: sound on
            0x3E, 0x77, 0xE0, 0x24, // NR50: both master volumes full
            0x3E, nr51, 0xE0, 0x25, // NR51: panning
            0x3E, 0x80, 0xE0, 0x11, // NR11: 50% duty
            0x3E, 0xF0, 0xE0, 0x12, // NR12: volume 15, no envelope
            0x3E, 0x00, 0xE0, 0x13, // NR13
            0x3E, 0x87, 0xE0, 0x14, // NR14: trigger, frequency 0x700 = 512 Hz
            0x18, 0xFE,             // jr -2
        ];
        code.CopyTo(rom, 0x150);
        return rom;
    }

    /// <summary>A Game Boy running <see cref="HardLeftRom"/>.</summary>
    public static GameBoy HardLeftGb(int sampleRate = 48000, byte nr51 = 0x10)
    {
        var gb = new GameBoy { SampleRate = sampleRate };
        gb.Load(HardLeftRom(nr51), null);
        // the first frame starts from the state the boot ROM leaves (NR51 = 0xF3, its chime's channel 1 on both sides) and
        // the high-pass filter needs a moment to settle: the tone alone is heard from frame 3 on
        for (int f = 0; f < 3; f++) gb.RunFrame();
        ((IConsoleCore)gb).ClearAudio();
        return gb;
    }

    static (double L, double R) Energy(float[] buf, int frames, int ch) => AudioFrames.Energy(buf, frames, ch);

    static void GbPanning()
    {
        IConsoleCore gb = HardLeftGb();
        var buf = new float[16384];
        double l = 0, r = 0; int frames = 0;
        for (int f = 0; f < 60; f++)
        {
            gb.RunFrame();
            int n = AudioFrames.Read(gb, buf, out int ch);
            var (a, b) = Energy(buf, n, ch);
            l += a; r += b; frames += n;
        }
        Check(gb.AudioChannels == 2 && l > 100 && r < l * 1e-6 && Math.Abs(frames - 60 / GameBoy.FrameRate * 48000) < 100,
            $"stereo: Game Boy NR51 = 0x10 (square 1 left only) reaches the host as left only (left energy {l:F0}, right {r:E1}: the high-pass filter's fading charge, {frames} frames a second)");
        IConsoleCore right = HardLeftGb(48000, 0x01);
        double l2 = 0, r2 = 0;
        for (int f = 0; f < 30; f++) { right.RunFrame(); int n = AudioFrames.Read(right, buf, out int ch); var (a, b) = Energy(buf, n, ch); l2 += a; r2 += b; }
        Check(r2 > 100 && l2 < r2 * 1e-6, $"stereo: NR51 = 0x01 gives right only (left {l2}, right {r2:F0})");
    }

    /// <summary>The hosts' chain on the hard-left Game Boy: direct (1x), time-stretched (1.5x, 0.75x) and the dynamic rate control
    /// resampler (+0.3%): the right stays silent, the left keeps its energy, and a frame's two samples keep their timing (a signal
    /// with right = half of left comes out as right = half of left).</summary>
    static void Chain()
    {
        var gb = HardLeftGb();
        var buf = new float[16384];
        foreach (double tempo in new[] { 1.0, 1.5, 0.75 })
        {
            var sa = new SpeedAudio(48000) { Channels = 2 };
            var rr = new RateResampler { Channels = 2 };
            double l = 0, r = 0; long inF = 0, outF = 0, rsOut = 0;
            for (int f = 0; f < 120; f++)
            {
                gb.RunFrame();
                int n = AudioFrames.Read(gb, buf, out _);
                inF += n;
                var o = sa.Process(buf, n, tempo, out int m, stretch: true);
                outF += m;
                var o2 = rr.Process(o, m, 1.003, out int k);
                rsOut += k;
                var (a, b) = Energy(o2, k, 2);
                l += a; r += b;
            }
            double expect = inF / tempo;
            Check(l > 100 && r < l * 1e-6 && Math.Abs(outF - expect) < expect * 0.06 && Math.Abs(rsOut - outF * 1.003) < 8,
                $"stereo: speed {tempo:0.##}x + rate control 1.003: left {l:F0}, right {r}, {inF} -> {outF} frames (expected ~{expect:F0}) -> {rsOut}");
        }
        // timing between the channels: right = 0.5 x left, through stretch and resampler
        {
            var sa = new SpeedAudio(48000) { Channels = 2 };
            var rr = new RateResampler { Channels = 2 };
            double err = 0, en = 0;
            var sig = new float[1600];
            int t = 0;
            for (int f = 0; f < 120; f++)
            {
                for (int i = 0; i < 800; i++, t++) { float v = 0.5f * MathF.Sin(t * 2 * MathF.PI * 440 / 48000); sig[2 * i] = v; sig[2 * i + 1] = 0.5f * v; }
                var o = sa.Process(sig, 800, 1.25, out int m, stretch: true);
                var o2 = rr.Process(o, m, 0.997, out int k);
                for (int i = 0; i < k; i++) { float d = o2[2 * i + 1] - 0.5f * o2[2 * i]; err += d * d; en += o2[2 * i] * o2[2 * i]; }
            }
            Check(en > 100 && err < en * 1e-9, $"stereo: both channels cut and interpolated at the same place (right - left/2 energy {err:E1} of {en:F0})");
        }
        // mono is computed as before: a mono SpeedAudio and a stereo one fed the same signal on both sides agree
        {
            var mono = new SpeedAudio(48000);
            var st = new SpeedAudio(48000) { Channels = 2 };
            var m1 = new float[800]; var s2 = new float[1600];
            double diff = 0; int t = 0;
            for (int f = 0; f < 60; f++)
            {
                for (int i = 0; i < 800; i++, t++) { float v = 0.4f * MathF.Sin(t * 0.05f); m1[i] = v; s2[2 * i] = s2[2 * i + 1] = v; }
                var a = mono.Process(m1, 800, 1.5, out int na);
                var b = st.Process(s2, 800, 1.5, out int nb);
                if (na != nb) { diff = double.MaxValue; break; }
                for (int i = 0; i < na; i++) diff += Math.Abs(a[i] - b[2 * i]) + Math.Abs(a[i] - b[2 * i + 1]);
            }
            Check(diff < 1e-3, $"stereo: a stereo stream with the same signal on both sides stretches exactly like mono (difference {diff:E1})");
        }
    }

    static void Fold()
    {
        float[] b = [0.2f, 0.6f, -1f, 1f, 0.5f, 0f];
        int ch = AudioFrames.FoldToMono(b, 3, 2);
        Check(ch == 1 && b[0] == 0.4f && b[1] == 0f && b[2] == 0.25f, "stereo: the Mono setting folds each frame to (left + right) / 2");
        float[] r = [1, 10, 2, 20, 3, 30];
        AudioFrames.Reverse(r, 3, 2);
        Check(r.SequenceEqual([3f, 30, 2, 20, 1, 10]), "stereo: reversing stereo frames keeps each frame's left and right (" + string.Join(",", r) + ")");
        float[] m = [1, 2, 3];
        AudioFrames.Reverse(m, 3, 1);
        Check(m.SequenceEqual([3f, 2, 1]), "stereo: reversing mono is a plain reverse");
    }

    /// <summary>Rewind's sound on the hard-left Game Boy: the re-rendered frames' samples, reversed by frame as the hosts do, stay on
    /// the left.</summary>
    static void Rewind()
    {
        var gb = HardLeftGb();
        var rb = new RewindBuffer(10, 1);
        var buf = new float[16384];
        for (int f = 0; f < 120; f++) { gb.RunFrame(); ((IConsoleCore)gb).ClearAudio(); rb.Capture(gb); }
        double l = 0, r = 0; int steps = 0;
        var sa = new SpeedAudio(48000) { Channels = 2 };
        for (int k = 0; k < 60 && rb.StepBack(gb, keepAudio: true); k++)
        {
            int n = AudioFrames.Read(gb, buf, out int ch);
            AudioFrames.Reverse(buf, n, ch);
            var o = sa.Process(buf, n, 1.0, out int m);
            var (a, b) = Energy(o, m, 2);
            l += a; r += b; steps++;
        }
        Check(steps == 60 && l > 100 && r < l * 1e-6, $"stereo: rewinding {steps} frames plays the reversed sound on the left only (left {l:F0}, right {r})");
    }

    /// <summary>The Super NES DSP: a voice with VOLL 127 / VOLR 0 is heard left only; a centred voice with the main volume left
    /// only (MVOLR 0) and the echo volume right only (EVOLL 0 / EVOLR 127) gives the dry sound on the left and the echo on the right.
    /// (The echo keeps the voices' panning: it never moves sound from one side to the other.)</summary>
    static void SnesPanning()
    {
        var ram = new byte[0x10000];
        var dsp = new SnesCore.SnesDsp(ram);
        dsp.Reset();
        // a looping BRR square: one block, header shift 10, loop + end
        ram[0x1000] = 0xA3;
        for (int i = 1; i < 9; i++) ram[0x1000 + i] = i <= 4 ? (byte)0x77 : (byte)0x88;
        ram[0x200] = 0x00; ram[0x201] = 0x10; ram[0x202] = 0x00; ram[0x203] = 0x10; // directory entry 0: start and loop at 0x1000
        void W(int a, int v) => dsp.Write(a, (byte)v);
        W(0x5D, 0x02); W(0x0C, 127); W(0x1C, 127); W(0x00, 127); W(0x01, 0); W(0x02, 0); W(0x03, 0x08); W(0x04, 0);
        W(0x05, 0); W(0x07, 0x7F); W(0x2C, 0); W(0x3C, 0); W(0x4D, 0); W(0x5C, 0); W(0x6C, 0x20); W(0x4C, 1);
        var fl = typeof(SnesCore.SnesDsp).GetField("OutL", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var fr = typeof(SnesCore.SnesDsp).GetField("OutR", BindingFlags.NonPublic | BindingFlags.Instance)!;
        double l = 0, r = 0;
        for (int i = 0; i < 16000; i++) { dsp.Sample(); double a = (int)fl.GetValue(dsp)!, b = (int)fr.GetValue(dsp)!; l += a * a; r += b * b; }
        Check(l > 1e6 && r == 0, $"stereo: Super NES voice VOLL 127 / VOLR 0 is left only (left {l:E1}, right {r})");
        // dry left, echo right: echo buffer at 0x4000, 16 ms, FIR tap 0 = 127
        W(0x6D, 0x40); W(0x7D, 1); W(0x0D, 0); W(0x0F, 127); for (int t = 1; t < 8; t++) W(0x0F + 0x10 * t, 0);
        W(0x01, 127); W(0x1C, 0); W(0x2C, 0); W(0x3C, 127); W(0x4D, 1); W(0x6C, 0x00);
        l = r = 0;
        for (int i = 0; i < 32000; i++) { dsp.Sample(); double a = (int)fl.GetValue(dsp)!, b = (int)fr.GetValue(dsp)!; l += a * a; r += b * b; }
        Check(l > 1e6 && r > 1e6, $"stereo: Super NES main volume left only, echo volume right only: dry sound left, echo right (left {l:E1}, right {r:E1})");
    }
}
