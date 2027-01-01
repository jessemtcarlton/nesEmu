using NesCore;
using NesCore.Audio;

/// <summary>
/// stretchtest [rom] [outDir]: checks the WSOLA time stretcher (length, pitch, discontinuities, bounded queue, speed transitions)
/// and renders a real ROM's audio at 1x / 0.5x / 2x / 4x through SpeedAudio to WAV files.
/// </summary>
static class StretchTest
{
    const int Rate = 44100;
    static int _fail;

    static void Check(string name, bool ok, string detail)
    {
        if (!ok) _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name,-44} {detail}");
    }

    static float[] Sine(double hz, double secs, double amp = 0.5)
    {
        var s = new float[(int)(secs * Rate)];
        for (int i = 0; i < s.Length; i++) s[i] = (float)(amp * Math.Sin(2 * Math.PI * hz * i / Rate));
        return s;
    }

    /// <summary>NES-like pulse: 50% duty, hard edges, DC offset (sampled without band limiting, like the APU).</summary>
    static float[] Square(double hz, double secs)
    {
        var s = new float[(int)(secs * Rate)];
        for (int i = 0; i < s.Length; i++)
        {
            double ph = (hz * i / Rate) % 1.0;
            s[i] = ph < 0.5 ? 0.3f : 0.0f;
        }
        return s;
    }

    static float[] Stretch(float[] input, double tempo, int chunk = 735)
    {
        var ts = new TimeStretch(Rate) { Tempo = tempo };
        var all = new List<float>();
        var buf = new float[8192];
        for (int p = 0; p < input.Length; p += chunk)
        {
            ts.Push(input.AsSpan(p, Math.Min(chunk, input.Length - p)));
            int n;
            while ((n = ts.Pull(buf)) > 0) for (int i = 0; i < n; i++) all.Add(buf[i]);
        }
        return all.ToArray();
    }

    static double MaxJump(float[] s, int from)
    {
        double m = 0;
        for (int i = Math.Max(1, from); i < s.Length; i++) m = Math.Max(m, Math.Abs(s[i] - s[i - 1]));
        return m;
    }

    /// <summary>Single-bin DFT magnitude (Goertzel) at hz.</summary>
    static double Goertzel(float[] s, int from, int to, double hz)
    {
        double w = 2 * Math.PI * hz / Rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
        for (int i = from; i < to; i++) { double x = s[i] + c * s1 - s2; s2 = s1; s1 = x; }
        return Math.Sqrt(s1 * s1 + s2 * s2 - c * s1 * s2) / (to - from) * 2;
    }

    public static int Run(string[] a)
    {
        foreach (var (name, input, jumpLimit) in new[]
        {
            ("sine440", Sine(440, 8), 0.0),
            ("nes-square440", Square(440, 8), 0.0),
        })
        {
            double inJump = MaxJump(input, 1);
            foreach (double tempo in new[] { 0.5, 2.0, 3.0, 4.0 })
            {
                var o = Stretch(input, tempo);
                double expect = input.Length / tempo;
                double lenErr = Math.Abs(o.Length - expect) / expect;
                int from = Rate / 4, to = o.Length - Rate / 20;
                double f = AudioTools.EstimateFreq(o, Rate, from, to);
                double fErr = Math.Abs(f - 440) / 440;
                // discontinuities: the output must not have steps larger than the input's own steepest step (x1.25 headroom) after the fade-in
                double j = MaxJump(o, 800);
                double limit = inJump * 1.25 + 0.005;
                Check($"{name} tempo {tempo}: length", lenErr <= 0.02, $"out={o.Length} expected={expect:F0} err={lenErr * 100:F2}%");
                Check($"{name} tempo {tempo}: pitch", fErr <= 0.01, $"measured {f:F2} Hz (zero crossings)  goertzel440={Goertzel(o, from, to, 440):F3} goertzel490={Goertzel(o, from, to, 490):F3}");
                Check($"{name} tempo {tempo}: no clicks", j <= limit, $"max step {j:F4} (input {inJump:F4}, limit {limit:F4})");
            }
        }

        // tempo 1 is the identity (delayed)
        {
            var input = Sine(440, 2);
            var o = Stretch(input, 1.0);
            double worst = 0; int lag = -1;
            for (int d = 0; d < 3000 && lag < 0; d++)
            {
                double w = 0;
                for (int i = 5000; i < 20000; i++) w = Math.Max(w, Math.Abs(o[i] - input[i + d]));
                if (w < 1e-4) { lag = d; worst = w; }
            }
            Check("tempo 1 identity", lag >= 0, $"output == input advanced by {lag} samples (worst diff {worst:E1})");
        }

        // bounded queue: push a lot without pulling
        {
            var ts = new TimeStretch(Rate) { Tempo = 0.25 };
            var input = Sine(440, 30);
            ts.Push(input);
            Check("bounded output queue", ts.Available <= ts.MaxQueued, $"available={ts.Available} max={ts.MaxQueued} after 30 s at tempo 0.25 without pulling");
        }

        // speed transitions through SpeedAudio: 1x -> 3x -> 1x -> 0.5x -> 1x, per-frame chunks
        {
            var input = Sine(440, 12);
            var sa = new SpeedAudio(Rate);
            var all = new List<float>();
            var chunk = new float[735];
            double[] plan = { 1, 3, 1, 0.5, 1, 8, 1 };
            for (int p = 0, f = 0; p + 735 <= input.Length; p += 735, f++)
            {
                double speed = plan[Math.Min(plan.Length - 1, f / 50)];
                Array.Copy(input, p, chunk, 0, 735);
                var o = sa.Process(chunk, 735, speed, out int n);
                for (int i = 0; i < n; i++) all.Add(o[i]);
            }
            var arr = all.ToArray();
            double j = MaxJump(arr, 0);
            bool nan = arr.Any(float.IsNaN);
            double inJump = MaxJump(input, 1);
            Check("speed transitions (1,3,1,.5,1,8,1)", !nan && j <= inJump * 1.5 + 0.005, $"samples={arr.Length} max step {j:F4} (input {inJump:F4})");
            // muted mode produces nothing at non-1x
            var sm = new SpeedAudio(Rate) { PitchCorrect = false };
            sm.Process(chunk, 735, 2.0, out int mn);
            Check("PitchCorrect off mutes non-1x", mn == 0, $"samples={mn}");
        }

        RomRender(a);
        Console.WriteLine(_fail == 0 ? "stretchtest: ALL PASS" : $"stretchtest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void RomRender(string[] a)
    {
        string? rom = a.Length > 1 ? a[1] : null;
        if (rom == null)
            foreach (var c in new[] { @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Super Mario Bros. 1.zip", "testroms/other/nestest.nes" })
                if (File.Exists(c)) { rom = c; break; }
        string dir = a.Length > 2 ? a[2] : Path.GetTempPath();
        if (rom == null) { Console.WriteLine("SKIP rom render: no ROM found"); return; }
        Directory.CreateDirectory(dir);
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        double fps = nes.Region != Region.Ntsc ? 50.0070 : 60.0988;
        int frames = (int)(20 * fps);
        // per-frame chunks, like the hosts: remember them so every speed gets identical input
        var chunks = new List<float[]>();
        var buf = new float[8192];
        for (int f = 0; f < frames; f++)
        {
            byte b = 0;
            if (f >= 90 && f < 100) b |= 0x08;                  // Start
            if (f > 200) { b |= 0x80; if ((f / 30) % 3 == 0) b |= 0x01; } // run right, jump now and then (Mario)
            nes.Pads[0].Buttons = b;
            nes.RunFrame();
            int n = nes.Apu.ReadSamples(buf);
            chunks.Add(buf.AsSpan(0, n).ToArray());
        }
        foreach (var (speed, tag) in new[] { (1.0, "1x"), (2.0, "2x"), (0.5, "0.5x"), (4.0, "4x") })
        {
            var sa = new SpeedAudio(nes.Apu.SampleRate);
            var all = new List<float>();
            foreach (var c in chunks)
            {
                var o = sa.Process(c, c.Length, speed, out int n);
                for (int i = 0; i < n; i++) all.Add(o[i]);
            }
            var arr = all.ToArray();
            string path = Path.Combine(dir, $"stretch_{Path.GetFileNameWithoutExtension(rom)}_{tag}.wav");
            AudioTools.WriteWav(path, arr, nes.Apu.SampleRate);
            Console.WriteLine($"wrote {path}: {arr.Length} samples ({arr.Length / (double)nes.Apu.SampleRate:F2} s) {AudioTools.Stats(arr)}");
        }
    }
}
