using NesCore.Audio;
using Ps1Core;
using SnesCore;

// The output-only sample interpolation of the S-DSP and the SPU (NesCore.Audio.SampleInterpolation): snestest --part interp and
// ps1test run these checks. Gaussian must stay bit for bit what it was (hashes recorded before the choice was added), every
// choice must leave what the CPU can read the same, the other choices give the samples worked by hand below, and the sinc keeps
// more of a high tone than the Gaussian.
static partial class SoundInterpTest
{
    static readonly SampleInterpolation[] AllModes = [SampleInterpolation.Gaussian, SampleInterpolation.Cubic, SampleInterpolation.Sinc, SampleInterpolation.Linear];

    // recorded with the build before the choice was added (commit 633ee35d), on the scenarios of SoundInterpTest.cs
    const uint SnesAudioBefore = 0x7B484EB5, SnesVisibleBefore = 0xA89BAD95;
    const uint Ps1AudioBefore = 0x691CED27, Ps1VisibleBefore = 0xC74E90AE;
    // the SCPH-1001 BIOS alone for 900 frames (its intro's sound), recorded the same way. Re-recorded after GPUSTAT bit 31 began
    // to keep the field through vertical blanking in 480-line mode (commit 3e75bfad, Chrono Cross), which changes the intro's
    // timing: with that one line put back the merged build gives 633ee35d's 9B7CCB86 / 596C489F again, so the SPU's Gaussian
    // path is unchanged
    const uint Ps1BiosAudioBefore = 0xD7B0EC88, Ps1BiosStateBefore = 0xF90BFEB6;

    /// <summary>snestest --part interp: the S-DSP's choices. Returns the failures.</summary>
    internal static int SnesChecks()
    {
        int failed = 0;
        void Check(bool ok, string what, string detail = "")
        {
            Console.WriteLine($"  {(ok ? "PASS" : "FAIL")} {what}{(detail.Length > 0 ? " (" + detail + ")" : "")}");
            if (!ok) failed++;
        }
        var runs = AllModes.Select(m => SnesScenario(d => d.Interpolation = m)).ToArray();
        Check(runs[0].Audio == SnesAudioBefore && runs[0].Visible == SnesVisibleBefore,
            "interp: S-DSP Gaussian output and registers bit for bit as before the choice (six voices, pitch modulation, noise, echo)",
            $"{runs[0].Audio:X8} {runs[0].Visible:X8}");
        for (int k = 1; k < AllModes.Length; k++)
            Check(runs[k].Visible == runs[0].Visible && runs[k].Audio != runs[0].Audio,
                $"interp: S-DSP {AllModes[k]}: OUTX, ENVX, ENDX, every register and the echo buffer the same as Gaussian, the output not",
                $"{runs[k].Audio:X8} {runs[k].Visible:X8}");
        var none = SnesScenario(null);
        Check(none.Audio == runs[0].Audio, "interp: an S-DSP without its own choice follows the default (Gaussian)");

        // hand-worked (HandWorked): an impulse of 8192 (BRR shift 12, nibble 4) read at pitch 0800h
        HandChecks("interp: S-DSP", 16, SnesImpulse, SnesChain, (ok, what) => Check(ok, what));

        // frequency response: a tone at 0.375 of the sample's rate, played at pitch 0C00h (9 kHz at 32 kHz)
        double gauss = SnesTone(SampleInterpolation.Gaussian), sinc = SnesTone(SampleInterpolation.Sinc), cubic = SnesTone(SampleInterpolation.Cubic);
        double db = 20 * Math.Log10(sinc / gauss), dbCubic = 20 * Math.Log10(cubic / gauss);
        Check(db > 3 && dbCubic > 1 && db > dbCubic, "interp: S-DSP sinc keeps a 9 kHz tone louder than Gaussian (cubic between)", $"sinc {db:+0.0;-0.0} dB, cubic {dbCubic:+0.0;-0.0} dB");
        return failed;
    }

    /// <summary>ps1test: the SPU's choices (with the BIOS: also on its intro). Counts the failures through <paramref name="check"/>.</summary>
    internal static void Ps1Checks(Action<bool, string> check, string? biosPath)
    {
        var runs = AllModes.Select(m => Ps1Scenario(s => s.Interpolation = m)).ToArray();
        check(runs[0].Audio == Ps1AudioBefore && runs[0].Visible == Ps1VisibleBefore,
            $"SPU: Gaussian output, ports and sound RAM bit for bit as before the choice ({runs[0].Audio:X8} {runs[0].Visible:X8})");
        // with every voice sounding: pitch modulation from voice 1, the captures of voices 1 and 3, reverb from three voices
        var loud = AllModes.Select(m => Ps1Scenario(s => s.Interpolation = m, loud: true)).ToArray();
        for (int k = 1; k < AllModes.Length; k++)
            check(runs[k].Visible == runs[0].Visible && loud[k].Visible == loud[0].Visible && runs[k].Audio != runs[0].Audio && loud[k].Audio != loud[0].Audio,
                $"SPU: {AllModes[k]}: the volumes, ADSR, ENDX, pitch modulation, the capture buffers and reverb in sound RAM the same as Gaussian, the output not ({loud[k].Audio:X8} {loud[k].Visible:X8})");
        HandChecks("SPU:", 28, Ps1Impulse, Ps1Chain, check);
        double gauss = Ps1Tone(SampleInterpolation.Gaussian), sinc = Ps1Tone(SampleInterpolation.Sinc), cubic = Ps1Tone(SampleInterpolation.Cubic);
        double db = 20 * Math.Log10(sinc / gauss), dbCubic = 20 * Math.Log10(cubic / gauss);
        check(db > 3 && dbCubic > 1 && db > dbCubic, $"SPU: sinc keeps an 11.8 kHz tone louder than Gaussian, cubic between (sinc {db:+0.0;-0.0} dB, cubic {dbCubic:+0.0;-0.0} dB)");
        if (biosPath == null) { Console.WriteLine("SKIP  SPU on the BIOS intro: no BIOS"); return; }
        var bios = Ps1Bios.FromFile(biosPath);
        var boot = AllModes.Select(m => BiosRun(bios, m, 900)).ToArray();
        check(boot[0].Audio == Ps1BiosAudioBefore && boot[0].State == Ps1BiosStateBefore,
            $"SPU: the BIOS intro's sound and the state after 900 frames as before the choice, Gaussian ({boot[0].Audio:X8} {boot[0].State:X8})");
        for (int k = 1; k < AllModes.Length; k++)
            check(boot[k].State == boot[0].State && boot[k].Audio != boot[0].Audio,
                $"SPU: the BIOS intro with {AllModes[k]}: the same state hash after 900 frames, other sound ({boot[k].Audio:X8} {boot[k].State:X8})");
    }

    /// <summary>The samples worked by hand on an impulse of 8192 at sample <c>At</c> of a looping block (16 samples on the S-DSP,
    /// 28 on the SPU), before the envelope and volumes. Output k reads at counter k * 0800h, that is between samples
    /// (k / 2) - 2 and (k / 2) - 1 of the block (both chips read two samples behind: the three kept from before the block), at
    /// fraction 0 for even k and half way for odd k; L is the block's length (in the end cases k counts on into the second pass).
    /// <list type="bullet">
    /// <item>At fraction 0 every choice but Gaussian gives the sample itself: 8192 on the impulse, 0 beside it.</item>
    /// <item>Linear half way: 8192 / 2 = 4096 on either side of the impulse, 0 further away.</item>
    /// <item>Cubic (Catmull-Rom) half way: the weights -1/16, 9/16, 9/16, -1/16, so 9/16 * 8192 = 4608 next to the impulse and
    /// -1/16 * 8192 = -512 one further.</item>
    /// <item>Sinc half way: the weight of a sample x periods away is sinc(x) * sinc(x / 4), over their sum. At x = 0.5, 1.5, 2.5,
    /// 3.5: 0.63662 * 0.97450 = 0.62038, -0.21221 * 0.78421 = -0.16642, 0.12732 * 0.47053 = 0.05991, -0.09095 * 0.13921 =
    /// -0.01266; the sum (both sides) 1.00243; times 8192: 5070, -1360, 490, -104 (-103.5, the table rounds).</item>
    /// <item>Across the block's end (impulse at sample 0, read in the last samples of the block): the next pass's sample 0 is
    /// decoded ahead, x = 2.5 at k = 2L - 1 (490) and x = 3.5 at k = 2L - 3 (-104).</item>
    /// <item>Across the block's start (impulse at sample L - 4, read on the second pass): the sample four before the block's
    /// first is the previous pass's, kept aside, x = 2.5 at k = 2L + 1 (490) and x = 3.5 at k = 2L + 3 (-104).</item>
    /// </list></summary>
    static (SampleInterpolation Mode, int At, (int K, int Raw)[] Expect)[] HandWorked(int length) =>
    [
        (SampleInterpolation.Linear, 4, [(10, 0), (11, 4096), (12, 8192), (13, 4096), (14, 0), (15, 0)]),
        (SampleInterpolation.Cubic, 4, [(8, 0), (9, -512), (10, 0), (11, 4608), (12, 8192), (13, 4608), (14, 0), (15, -512), (17, 0)]),
        (SampleInterpolation.Sinc, 4, [(5, -104), (7, 490), (9, -1360), (10, 0), (11, 5070), (12, 8192), (13, 5070), (14, 0), (15, -1360), (17, 490), (19, -104)]),
        (SampleInterpolation.Sinc, 0, [(2 * length - 3, -104), (2 * length - 2, 0), (2 * length - 1, 490), (2 * length + 4, 8192)]),
        (SampleInterpolation.Sinc, length - 4, [(2 * length + 1, 490), (2 * length + 2, 0), (2 * length + 3, -104)]),
    ];

    /// <summary>Checks one chip's hand-worked samples: <paramref name="play"/> gives the output for an impulse at a sample.</summary>
    static void HandChecks(string chip, int length, Func<SampleInterpolation, int, int[]> play, Func<int, int> chain, Action<bool, string> check)
    {
        foreach (var (mode, at, expect) in HandWorked(length))
        {
            var got = play(mode, at);
            bool ok = true;
            var detail = new List<string>();
            foreach (var (k, raw) in expect)
            {
                int want = chain(raw);
                ok &= Math.Abs(got[k] - want) <= 1;
                detail.Add($"{k}: {got[k]}/{want}");
            }
            check(ok, $"{chip} {mode} samples worked by hand on an impulse at sample {at} ({string.Join(", ", detail)})");
        }
    }

    /// <summary>An S-DSP playing one block (BRR shift 12, filter 0) whose nibbles are <paramref name="nibbles"/> at pitch
    /// <paramref name="pitch"/>, looping, at full direct GAIN, volume 64 and main volume 127, no echo: the left output from the
    /// voice's first sample (after the key-on's five silent samples).</summary>
    static int[] SnesVoice(SampleInterpolation mode, int[] nibbles, int pitch, int count)
    {
        var ram = new byte[0x10000];
        var dsp = new SnesDsp(ram);
        dsp.Reset();
        dsp.Interpolation = mode;
        ram[0x200] = 0x00; ram[0x201] = 0x10; ram[0x202] = 0x00; ram[0x203] = 0x10;
        ram[0x1000] = 0xC3; // shift 12, filter 0, loop + end
        for (int k = 0; k < 8; k++) ram[0x1001 + k] = (byte)((nibbles[k * 2] & 0xF) << 4 | (nibbles[k * 2 + 1] & 0xF));
        dsp.Write(0x00, 0x40); dsp.Write(0x01, 0x40); dsp.Write(0x02, (byte)pitch); dsp.Write(0x03, (byte)(pitch >> 8)); dsp.Write(0x04, 0);
        dsp.Write(0x05, 0x00); dsp.Write(0x07, 0x7F); // GAIN direct, 7Fh * 16
        dsp.Write(0x0C, 0x7F); dsp.Write(0x1C, 0x7F); dsp.Write(0x5D, 0x02); dsp.Write(0x6C, 0x20); dsp.Write(0x4C, 0x01);
        var out_ = new int[count];
        for (int i = 0; i < count + 5; i++)
        {
            dsp.Sample();
            if (i >= 5) out_[i - 5] = (int)OutLField.GetValue(dsp)!;
        }
        return out_;
    }

    static int[] SnesImpulse(SampleInterpolation mode, int at)
    {
        var nib = new int[16];
        nib[at] = 4; // 8192
        return SnesVoice(mode, nib, 0x0800, 48);
    }

    /// <summary>A raw 15-bit sample through the S-DSP's envelope (2032 / 2048), voice volume (64 / 64) and main volume (127 / 128).</summary>
    static int SnesChain(int raw) => (((raw * 2032) >> 11) * 64 >> 6) * 127 >> 7;

    /// <summary>A tone at 3/8 of the sample rate (period 8/3 samples: nibbles 7 sin(3 pi n / 4)) at pitch 0C00h: its level at
    /// 9 kHz in the 32 kHz output (Goertzel over 16000 samples after the start).</summary>
    static double SnesTone(SampleInterpolation mode)
    {
        int[] nib = [.. Enumerable.Range(0, 16).Select(n => (int)Math.Round(7 * Math.Sin(3 * Math.PI * n / 4)))];
        var s = SnesVoice(mode, nib, 0x0C00, 20000);
        return Goertzel(s.AsSpan(4000), 9000.0 / 32000);
    }

    /// <summary>The level of the frequency <paramref name="f"/> (cycles a sample) in <paramref name="s"/>.</summary>
    internal static double Goertzel(ReadOnlySpan<int> s, double f)
    {
        double w = 2 * Math.PI * f, c = 2 * Math.Cos(w), p1 = 0, p2 = 0;
        foreach (int x in s) { double p = x + c * p1 - p2; p2 = p1; p1 = p; }
        return Math.Sqrt(p1 * p1 + p2 * p2 - c * p1 * p2) / s.Length;
    }

    /// <summary>An SPU voice playing one block (SPU-ADPCM shift 0, filter 0: nibble * 4096) whose nibbles are
    /// <paramref name="nibbles"/> (28) at pitch <paramref name="pitch"/>, looping, the ADSR at its peak (an attack of three
    /// samples to 7FFFh, then held), volumes 7FFEh: the left output from the key-on.</summary>
    static int[] Ps1Voice(SampleInterpolation mode, int[] nibbles, int pitch, int count)
    {
        var m = new Psx();
        var spu = m.Spu;
        spu.Interpolation = mode;
        spu.Ram[0x1000] = 0x00; spu.Ram[0x1001] = 0x07; // shift 0, filter 0; loop start, repeat, end
        for (int k = 0; k < 14; k++) spu.Ram[0x1002 + k] = (byte)((nibbles[k * 2] & 0xF) | (nibbles[k * 2 + 1] & 0xF) << 4);
        void W(int o, int v) => spu.Write((uint)o, (ushort)v);
        W(0xC00, 0x3FFF); W(0xC02, 0x3FFF); W(0xC04, pitch); W(0xC06, 0x1000 >> 3); W(0xC0E, 0x1000 >> 3);
        W(0xC08, 0x00FF); W(0xC0A, 0x1FC0); // attack: linear, shift 0, step 0; decay shift 15; sustain level 15; sustain held
        W(0xD80, 0x3FFF); W(0xD82, 0x3FFF);
        W(0xDAA, 0xC000);
        W(0xD88, 0x0001);
        var out_ = new int[count];
        var drain = new short[8];
        for (int i = 0; i < count; i++)
        {
            m.Cycles += Spu.SampleCycles;
            spu.CatchUp();
            spu.Drain(drain);
            out_[i] = drain[0];
        }
        return out_;
    }

    static int[] Ps1Impulse(SampleInterpolation mode, int at)
    {
        var nib = new int[28];
        nib[at] = 2; // 8192
        return Ps1Voice(mode, nib, 0x0800, 72);
    }

    /// <summary>A raw sample through the SPU's ADSR volume (7FFFh), voice volume (7FFEh) and main volume (7FFEh).</summary>
    static int Ps1Chain(int raw) => ((raw * 0x7FFF >> 15) * 0x7FFE >> 15) * 0x7FFE >> 15;

    /// <summary>A tone at 10/28 of the sample rate (ten periods a block, so the loop is seamless) at pitch 0C00h (11.8 kHz at
    /// 44.1 kHz): its level (Goertzel).</summary>
    static double Ps1Tone(SampleInterpolation mode)
    {
        int[] nib = [.. Enumerable.Range(0, 28).Select(n => (int)Math.Round(7 * Math.Sin(2 * Math.PI * 10 * n / 28)))];
        var s = Ps1Voice(mode, nib, 0x0C00, 24000);
        return Goertzel(s.AsSpan(4000), 10.0 / 28 * 0.75);
    }

    /// <summary>The BIOS alone for <paramref name="frames"/> frames with <paramref name="mode"/>: the hash of its sound and its
    /// state hash at the end.</summary>
    internal static (uint Audio, uint State) BiosRun(Ps1Bios bios, SampleInterpolation mode, int frames)
    {
        var ps = new Playstation { BiosFor = _ => bios };
        ps.LoadBiosOnly();
        ps.Machine.Spu.Interpolation = mode;
        var buf = new float[16384];
        uint h = 2166136261;
        for (int f = 0; f < frames; f++)
        {
            ps.RunFrame();
            for (int n = ps.ReadSamples(buf); n > 0; n = ps.ReadSamples(buf))
                for (int k = 0; k < n; k++) h = Fnv(h, BitConverter.SingleToInt32Bits(buf[k]));
        }
        return (h, ps.StateHash());
    }
}
