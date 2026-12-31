using System.Diagnostics;
using System.Globalization;
using MusicCore.Studio.Export;
using NesCore.Audio;
using Ps1Core;
using SnesCore;

// sndinterp (--snes <rom|zip> | --ps1 <disc> --bios <file>) [--frames N] [--from F] [--press N] [--out <dir>]
//   The output-only sample interpolation on a real game: runs it headless once with each choice (no input; --press N: Start
//   pressed for 6 frames every N), prints the state hash at the end (it must be the same for every choice), the time, and the
//   level of six frequency bands of the sound from frame F against Gaussian's; with --out, writes each choice's sound from frame F
//   as a 48 kHz WAV there. Then the chip alone (the snestest / ps1test scenario, no game): the time a sample takes with each choice.
static partial class SoundInterpTest
{
    static readonly (double Lo, double Hi)[] Bands = [(0, 1000), (1000, 2000), (2000, 4000), (4000, 8000), (8000, 12000), (12000, 16000), (16000, 24000)];

    public static int Tool(string[] a)
    {
        string? snes = null, ps1 = null, biosPath = null, outDir = null;
        int frames = 1800, from = 600, press = 0;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--snes" when i + 1 < a.Length: snes = a[++i]; break;
                case "--ps1" when i + 1 < a.Length: ps1 = a[++i]; break;
                case "--bios" when i + 1 < a.Length: biosPath = a[++i]; break;
                case "--out" when i + 1 < a.Length: outDir = a[++i]; break;
                case "--frames" when i + 1 < a.Length: frames = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--from" when i + 1 < a.Length: from = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
                case "--press" when i + 1 < a.Length: press = int.Parse(a[++i], CultureInfo.InvariantCulture); break;
            }
        }
        if ((snes == null) == (ps1 == null) || (ps1 != null && biosPath == null))
        {
            Console.WriteLine("usage: sndinterp (--snes <rom|zip> | --ps1 <disc> --bios <file>) [--frames N] [--from F] [--press N] [--out <dir>]");
            return 2;
        }
        if (outDir != null) Directory.CreateDirectory(outDir);
        string name = Path.GetFileNameWithoutExtension(snes ?? ps1)!;
        var results = new List<(SampleInterpolation Mode, uint State, double Seconds, float[] Sound)>();
        // a short run first so the first choice's time is not the JIT's
        if (snes != null) RunSnes(snes, SampleInterpolation.Gaussian, Math.Min(frames, 300), frames, 0);
        else RunPs1(ps1!, biosPath!, SampleInterpolation.Gaussian, Math.Min(frames, 300), frames, 0);
        foreach (var mode in AllModes)
        {
            var (state, seconds, sound) = snes != null ? RunSnes(snes, mode, frames, from, press) : RunPs1(ps1!, biosPath!, mode, frames, from, press);
            results.Add((mode, state, seconds, sound));
            if (outDir != null)
                File.WriteAllBytes(Path.Combine(outDir, $"{(snes != null ? "snes" : "ps1")}-{SampleInterpolator.Keys[(int)mode]}.wav"), WavFile.Write(sound, 48000));
        }
        int failed = 0;
        var gauss = BandLevels(results[0].Sound);
        Console.WriteLine($"{name}: {frames} frames, the sound from frame {from} ({results[0].Sound.Length / 2 / 48000.0:F1} s at 48 kHz)");
        Console.WriteLine("  bands (Hz): " + string.Join("  ", Bands.Select(b => $"{b.Lo / 1000:0.#}-{b.Hi / 1000:0.#}k")));
        foreach (var r in results)
        {
            bool same = r.State == results[0].State;
            if (!same) failed++;
            var lv = BandLevels(r.Sound);
            string bands = string.Join("  ", lv.Select((v, k) => r.Mode == SampleInterpolation.Gaussian
                ? $"{10 * Math.Log10(v + 1e-30):F1}dB" : $"{10 * Math.Log10((v + 1e-30) / (gauss[k] + 1e-30)):+0.0;-0.0}dB"));
            Console.WriteLine($"  {r.Mode,-8} state {r.State:X8}{(same ? "" : " DIFFERENT")}  {frames / r.Seconds,6:F0} fps  {bands}");
        }
        Console.WriteLine("  (Gaussian: each band's level in dB of full scale; the others: the change against Gaussian)");
        // the chip alone: the choices in turn, eight rounds, the fastest round of each (the PC may be busy with other work)
        var best = new double[AllModes.Length];
        Array.Fill(best, double.MaxValue);
        for (int round = 0; round < 8; round++)
            for (int k = 0; k < AllModes.Length; k++)
            {
                var mode = AllModes[k];
                var sw = Stopwatch.StartNew();
                int n = 0;
                if (snes != null) for (; sw.ElapsedMilliseconds < 250; n += 16000) SnesScenario(d => d.Interpolation = mode, 16000, measure: false);
                else for (; sw.ElapsedMilliseconds < 250; n += 22050) Ps1Scenario(s => s.Interpolation = mode, 22050, measure: false);
                best[k] = Math.Min(best[k], sw.Elapsed.TotalMilliseconds * 1e6 / n);
            }
        for (int k = 0; k < AllModes.Length; k++)
            Console.WriteLine($"  {(snes != null ? "S-DSP" : "SPU")} alone, {AllModes[k],-8}: {best[k],5:F0} ns a sample, {best[k] - best[0]:+0;-0} ns against Gaussian ({(snes != null ? "6 of 8 voices, 32 kHz" : "8 of 24 voices, 44.1 kHz")}: {(best[k] - best[0]) * (snes != null ? 32000 : 44100) / 1e7:F2}% of one core)");
        Console.WriteLine(failed == 0 ? "sndinterp: the same state under every choice" : $"sndinterp: {failed} choices changed the state");
        return failed == 0 ? 0 : 1;
    }

    static (uint, double, float[]) RunSnes(string path, SampleInterpolation mode, int frames, int from, int press)
    {
        var s = new Snes();
        s.Load(SnesTest.LoadRomFile(path));
        s.Apu.Dsp.Interpolation = mode;
        var sound = new List<float>();
        var buf = new float[16384];
        var sw = Stopwatch.StartNew();
        for (int f = 1; f <= frames; f++)
        {
            s.SetButtons(0, (ushort)(press > 0 && f % press < 6 ? 0x0008 : 0));
            s.RunFrame();
            for (int n = s.ReadSamples(buf); n > 0; n = s.ReadSamples(buf))
                if (f > from) sound.AddRange(buf.AsSpan(0, n));
        }
        return (s.StateHash(), sw.Elapsed.TotalSeconds, [.. sound]);
    }

    static (uint, double, float[]) RunPs1(string path, string biosPath, SampleInterpolation mode, int frames, int from, int press)
    {
        Ps1BiosFile.Chosen = biosPath; // read where it is (never copied)
        var (discs, names, first) = NesEmu.EmulatorHost.OpenDiscSet(path);
        var ps = new Playstation { BiosFor = r => Ps1BiosFile.Find(r, path) };
        ps.LoadDiscs(discs, names, first);
        ps.Machine.Spu.Interpolation = mode;
        var sound = new List<float>();
        var buf = new float[16384];
        var sw = Stopwatch.StartNew();
        for (int f = 1; f <= frames; f++)
        {
            var input = new NesCore.Systems.InputFrame();
            if (press > 0 && f % press < 6) input[1] = 1; // Start
            ps.ApplyInput(input);
            ps.RunFrame();
            for (int n = ps.ReadSamples(buf); n > 0; n = ps.ReadSamples(buf))
                if (f > from) sound.AddRange(buf.AsSpan(0, n));
        }
        double seconds = sw.Elapsed.TotalSeconds;
        uint state = ps.StateHash();
        ps.CloseDiscs();
        return (state, seconds, [.. sound]);
    }

    /// <summary>The mean power of each of <see cref="Bands"/> in the mono mix of <paramref name="stereo"/> (48 kHz): 4096-point
    /// Hann-windowed FFTs, half overlapped, averaged.</summary>
    static double[] BandLevels(float[] stereo)
    {
        const int N = 4096;
        int frames = stereo.Length / 2;
        var power = new double[N / 2];
        int count = 0;
        var re = new double[N];
        var im = new double[N];
        for (int start = 0; start + N <= frames; start += N / 2, count++)
        {
            for (int k = 0; k < N; k++)
            {
                double w = 0.5 - 0.5 * Math.Cos(2 * Math.PI * k / (N - 1));
                re[k] = (stereo[(start + k) * 2] + stereo[(start + k) * 2 + 1]) * 0.5 * w;
                im[k] = 0;
            }
            Fft(re, im);
            for (int k = 0; k < N / 2; k++) power[k] += re[k] * re[k] + im[k] * im[k];
        }
        var levels = new double[Bands.Length];
        for (int b = 0; b < Bands.Length; b++)
        {
            double sum = 0;
            for (int k = 0; k < N / 2; k++)
            {
                double hz = k * 48000.0 / N;
                if (hz >= Bands[b].Lo && hz < Bands[b].Hi) sum += power[k];
            }
            levels[b] = sum / Math.Max(1, count) / (N * N / 4.0); // about the power of a full-scale sine as 0 dB, Hann-scaled
        }
        return levels;
    }

    /// <summary>An in-place radix-2 FFT (the length a power of two).</summary>
    static void Fft(double[] re, double[] im)
    {
        int n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            int bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (int len = 2; len <= n; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (int i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (int k = 0; k < len / 2; k++)
                {
                    int p = i + k, q = p + len / 2;
                    double xr = re[q] * cr - im[q] * ci, xi = re[q] * ci + im[q] * cr;
                    re[q] = re[p] - xr; im[q] = im[p] - xi;
                    re[p] += xr; im[p] += xi;
                    double t = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr; cr = t;
                }
            }
        }
    }
}
