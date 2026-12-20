using System.Text;
using NesCore;

/// <summary>Audio inspection helpers: WAV rendering and register-poking checks for the expansion-audio chips.</summary>
static class AudioTools
{
    public static float[] RenderAudio(Nes nes, int frames, Action<int>? perFrame = null)
    {
        var all = new List<float>(frames * 740);
        var buf = new float[4096];
        for (int f = 0; f < frames; f++)
        {
            perFrame?.Invoke(f);
            nes.RunFrame();
            int n;
            while ((n = nes.Apu.ReadSamples(buf)) > 0) for (int i = 0; i < n; i++) all.Add(buf[i]);
        }
        return all.ToArray();
    }

    internal static void WriteWav(string path, float[] s, int rate)
    {
        using var fs = File.Create(path);
        using var w = new BinaryWriter(fs);
        int bytes = s.Length * 2;
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
        foreach (var f in s) w.Write((short)Math.Clamp((int)Math.Round(f * 32767.0), -32768, 32767));
    }

    internal static string Stats(float[] s)
    {
        double sum = 0, sq = 0, peak = 0;
        foreach (var f in s) { sum += f; sq += f * f; peak = Math.Max(peak, Math.Abs(f)); }
        int n = Math.Max(1, s.Length);
        return $"peak={peak:F3} rms={Math.Sqrt(sq / n):F3} mean={sum / n:F4}";
    }

    /// <summary>wav &lt;rom&gt; &lt;seconds&gt; &lt;out.wav&gt; [--rate &lt;hz&gt;] [--press &lt;buttonsHex&gt;@&lt;from&gt;-&lt;to&gt;]...</summary>
    public static int Wav(string[] a)
    {
        if (a.Length < 4) { Console.WriteLine("usage: wav <rom> <seconds> <out.wav> [--rate <hz>] [--press <buttonsHex>@<from>-<to>]..."); return 2; }
        var nes = new Nes();
        for (int i = 4; i < a.Length; i++) if (a[i] == "--rate") nes.Apu.SampleRate = int.Parse(a[i + 1]);
        nes.LoadCartridge(Cartridge.Load(nes, a[1]));
        double secs = double.Parse(a[2], System.Globalization.CultureInfo.InvariantCulture);
        double fps = nes.Region != Region.Ntsc ? 50.0070 : 60.0988;
        int frames = (int)Math.Ceiling(secs * fps);
        var presses = new List<(byte b, int from, int to)>();
        for (int i = 4; i < a.Length; i++)
            if (a[i] == "--rate") i++;
            else if (a[i] == "--press")
            {
                var parts = a[++i].Split('@'); var r = parts[1].Split('-');
                presses.Add((Convert.ToByte(parts[0], 16), int.Parse(r[0]), int.Parse(r[1])));
            }
        var samples = RenderAudio(nes, frames, f =>
        {
            byte b = 0;
            foreach (var p in presses) if (f >= p.from && f <= p.to) b |= p.b;
            nes.Pads[0].Buttons = b;
        });
        WriteWav(a[3], samples, nes.Apu.SampleRate);
        Console.WriteLine($"wrote {a[3]}: samples={samples.Length} {Stats(samples)} mapper={nes.Mapper.Name} expansionAudio={nes.Mapper.HasExpansionAudio}");
        return 0;
    }

    /// <summary>nsfwav &lt;file.nsf&gt; &lt;track (1-based)&gt; &lt;seconds&gt; &lt;out.wav&gt; [--rate &lt;hz&gt;]: renders one NSF track
    /// headlessly through <see cref="NesCore.Nsf.NsfPlayer.Render"/> (stops early at the track's end or silence).</summary>
    public static int NsfWav(string[] a)
    {
        if (a.Length < 5) { Console.WriteLine("usage: nsfwav <file.nsf> <track (1-based)> <seconds> <out.wav> [--rate <hz>]"); return 2; }
        int rate = 48000;
        for (int i = 5; i < a.Length; i++) if (a[i] == "--rate") rate = int.Parse(a[++i]);
        double secs = double.Parse(a[3], System.Globalization.CultureInfo.InvariantCulture);
        var samples = NesCore.Nsf.NsfPlayer.Render(File.ReadAllBytes(a[1]), int.Parse(a[2]) - 1, rate, (int)Math.Ceiling(secs * 1000));
        int max = (int)Math.Min(samples.Length, Math.Round(secs * rate));
        if (max < samples.Length) samples = samples[..max];
        WriteWav(a[4], samples, rate);
        Console.WriteLine($"wrote {a[4]}: samples={samples.Length} ({samples.Length / (double)rate:F2} s) {Stats(samples)}");
        return 0;
    }

    /// <summary>Frequency from positive-going zero crossings (DC removed, hysteresis), sub-sample interpolated.</summary>
    internal static double EstimateFreq(float[] s, int rate, int from, int to)
    {
        double mean = 0; for (int i = from; i < to; i++) mean += s[i]; mean /= (to - from);
        double peak = 0; for (int i = from; i < to; i++) peak = Math.Max(peak, Math.Abs(s[i] - mean));
        double hyst = peak * 0.2;
        bool below = false; int count = 0;
        double firstPos = 0, lastPos = 0;
        for (int i = from + 1; i < to; i++)
        {
            double v = s[i] - mean;
            if (v < -hyst) below = true;
            else if (below && v >= 0)
            {
                below = false;
                double p = s[i - 1] - mean;
                double pos = i - v / (v - p);
                if (count == 0) firstPos = pos;
                lastPos = pos; count++;
            }
        }
        if (count < 3) return 0;
        return (count - 1) * rate / (lastPos - firstPos);
    }

    internal static Nes MakeChipNes(int mapper)
    {
        var rom = new byte[16 + 0x8000 + 0x2000];
        rom[0] = (byte)'N'; rom[1] = (byte)'E'; rom[2] = (byte)'S'; rom[3] = 0x1A; rom[4] = 2; rom[5] = 1;
        rom[6] = (byte)((mapper & 0xF) << 4); rom[7] = (byte)(mapper & 0xF0);
        // last 8 KB bank: JMP $E000 loop; all vectors point at $E000
        int bank = 16 + 0x6000;
        rom[bank] = 0x4C; rom[bank + 1] = 0x00; rom[bank + 2] = 0xE0;
        for (int v = 0x1FFA; v <= 0x1FFF; v += 2) { rom[bank + v] = 0x00; rom[bank + v + 1] = 0xE0; }
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, rom));
        return nes;
    }

    public static int AudioTest()
    {
        int fail = 0;
        const double Cpu = 1789773.0;
        void Check(string name, double expected, double got, float[] s)
        {
            bool ok = Math.Abs(got - expected) / expected < 0.01;
            if (!ok) fail++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name,-38} expected {expected,9:F2} Hz  measured {got,9:F2} Hz  | {Stats(s)}");
        }
        double Measure(float[] s) => EstimateFreq(s, 44100, 4410, s.Length - 1);
        float[] Tail(float[] s) => s.AsSpan(4410).ToArray();

        // ---- VRC6 (mapper 24, and 26 with swapped address lines)
        foreach (int m in new[] { 24, 26 })
        {
            var nes = MakeChipNes(m);
            var mp = nes.Mapper;
            ushort R(int hi, int reg) => (ushort)(hi | (m == 26 ? ((reg & 1) << 1) | (reg >> 1) : reg));
            mp.CpuWrite(R(0x9000, 0), 0x4F); mp.CpuWrite(R(0x9000, 1), 100); mp.CpuWrite(R(0x9000, 2), 0x80);
            var s = RenderAudio(nes, 30);
            Check($"VRC6 pulse P=100 (mapper {m})", Cpu / (16 * 101), Measure(s), s);
            mp.CpuWrite(R(0x9000, 2), 0x00); // pulse off
            mp.CpuWrite(R(0xB000, 0), 0x20); mp.CpuWrite(R(0xB000, 1), 100); mp.CpuWrite(R(0xB000, 2), 0x80);
            s = RenderAudio(nes, 30);
            Check($"VRC6 saw P=100 rate=32 (mapper {m})", Cpu / (14 * 101), Measure(s), s);
            mp.CpuWrite(R(0x9000, 3), 0x02); mp.CpuWrite(R(0xB000, 1), 0xFF); mp.CpuWrite(R(0xB000, 2), 0x87); // P=0x7FF, >>4 = 127
            s = RenderAudio(nes, 30);
            Check($"VRC6 saw P=0x7FF freq x16 (mapper {m})", Cpu / (14 * 128), Measure(s), s);
            mp.CpuWrite(R(0x9000, 3), 0x01); // halt
            s = RenderAudio(nes, 10);
            Console.WriteLine($"      VRC6 halted (output held, HP filters decay it to 0): {Stats(Tail(s))}");
        }

        // ---- MMC5
        {
            var nes = MakeChipNes(5);
            var mp = nes.Mapper;
            mp.CpuWrite(0x5015, 3);
            mp.CpuWrite(0x5000, 0xBF); mp.CpuWrite(0x5002, 100); mp.CpuWrite(0x5003, 0xF8);
            var s = RenderAudio(nes, 30);
            Check("MMC5 pulse1 P=100", Cpu / (16 * 101), Measure(s), s);
            // length counter without halt: index 7 (= 6 ticks of 240 Hz = 25 ms) must silence the channel
            mp.CpuWrite(0x5000, 0x9F); mp.CpuWrite(0x5003, 0x38);
            s = RenderAudio(nes, 12);
            double tail = 0; for (int i = s.Length - 2000; i < s.Length; i++) tail += s[i] * s[i];
            tail = Math.Sqrt(tail / 2000);
            int st = mp.CpuRead(0x5015);
            bool lenOk = tail < 0.001 && (st & 1) == 0;
            if (!lenOk) fail++;
            Console.WriteLine($"{(lenOk ? "PASS" : "FAIL")}  MMC5 length counter expires (tail rms {tail:F5}, $5015={st:X2})");
            // PCM write mode: a 440 Hz-ish square via $5011 written from the harness once per frame is too coarse; check step level
            mp.CpuWrite(0x5010, 0);
            var pcm = RenderAudio(nes, 20, f => mp.CpuWrite(0x5011, (byte)((f & 1) != 0 ? 0xC0 : 0x40)));
            Console.WriteLine($"      MMC5 PCM write mode, +-0x40 toggled per frame (30 Hz): {Stats(pcm)}");
        }

        // ---- Namco 163: 32-sample sine, f = CPU * F / (15 * N * length * 2^16)
        foreach (int nch in new[] { 1, 4 })
        {
            var nes = MakeChipNes(19);
            var mp = nes.Mapper;
            mp.CpuWrite(0xF800, 0x80); // address 0, auto-increment
            for (int i = 0; i < 16; i++)
            {
                int lo = (int)Math.Round(7.5 + 7.5 * Math.Sin(2 * Math.PI * (2 * i) / 32));
                int hi = (int)Math.Round(7.5 + 7.5 * Math.Sin(2 * Math.PI * (2 * i + 1) / 32));
                mp.CpuWrite(0x4800, (byte)((lo & 0xF) | ((hi & 0xF) << 4)));
            }
            mp.CpuWrite(0xF800, 0x80 | 0x78); // channel 7 register block, auto-increment
            int F = 0x4000;
            foreach (byte b in new byte[] { (byte)F, 0, (byte)(F >> 8), 0, (byte)(0xE0 | (F >> 16)), 0, 0, (byte)(((nch - 1) << 4) | 0xF) })
                mp.CpuWrite(0x4800, b);
            var s = RenderAudio(nes, 40);
            Check($"N163 {nch} ch, 32-sample wave, F=0x4000", Cpu * F / (15.0 * nch * 32 * 65536), Measure(s), s);
            if (nch == 1)
            {
                // read back through the port: wave RAM shared with $4800
                mp.CpuWrite(0xF800, 0x80 | 0x05);
                Console.WriteLine($"      N163 RAM[5..7] via $4800 = {mp.CpuRead(0x4800):X2} {mp.CpuRead(0x4800):X2} {mp.CpuRead(0x4800):X2}");
            }
        }

        // ---- Sunsoft 5B
        {
            var nes = MakeChipNes(69);
            var mp = nes.Mapper;
            void W(int r, int v) { mp.CpuWrite(0xC000, (byte)r); mp.CpuWrite(0xE000, (byte)v); }
            W(0, 127); W(1, 0); W(7, 0x3E); W(8, 0x0F); // tone A only, volume 15
            var s = RenderAudio(nes, 30);
            Check("5B tone A P=127 (A4)", Cpu / (32.0 * 127), Measure(s), s);
            W(8, 0x10); W(11, 40); W(12, 0); W(13, 0x0C); // envelope volume, shape 1100 (rising sawtooth, repeating)
            s = RenderAudio(nes, 30);
            Console.WriteLine($"      5B tone with envelope shape C, EP=40: {Stats(Tail(s))}");
            W(7, 0x07); W(8, 0x0F); W(6, 8); // noise only
            s = RenderAudio(nes, 30);
            Console.WriteLine($"      5B noise N=8: {Stats(Tail(s))}");
        }

        // ---- VRC7
        {
            var nes = MakeChipNes(85);
            var mp = nes.Mapper;
            void W(int r, int v) { mp.CpuWrite(0x9010, (byte)r); mp.CpuWrite(0x9030, (byte)v); }
            // custom patch: sine carrier at multiplier 1, modulator silenced (TL=63)
            byte[] patch = { 0x01, 0x21, 0x3F, 0x00, 0xF0, 0xF0, 0x00, 0x0F };
            for (int i = 0; i < 8; i++) W(i, patch[i]);
            int fnum = 0x120, block = 4;
            W(0x10, fnum & 0xFF); W(0x30, 0x00); W(0x20, 0x10 | (block << 1) | (fnum >> 8));
            var s = RenderAudio(nes, 30);
            Check("VRC7 custom sine fnum=0x120 blk=4", 49716.0 * fnum * (1 << block) / (1 << 19), Measure(s), s);
            W(0x20, 0); W(0x01, 0x22); W(0x20, 0x10 | (block << 1) | (fnum >> 8)); // carrier multiplier 2
            s = RenderAudio(nes, 30);
            Check("VRC7 custom sine, carrier mult=2", 2 * 49716.0 * fnum * (1 << block) / (1 << 19), Measure(s), s);
            for (int inst = 1; inst <= 15; inst++)
            {
                W(0x20, 0); W(0x30, inst << 4); W(0x20, 0x10 | (block << 1) | (fnum >> 8));
                s = RenderAudio(nes, 30);
                Console.WriteLine($"      VRC7 built-in patch {inst,2}: {Stats(Tail(s))} f~{EstimateFreq(s, 44100, 4410, s.Length - 1):F1} Hz");
            }
        }
        // ---- output filter: a $4011 DAC step through the NES output path (NESdev wiki "APU Mixer": one first-order high-pass
        // at 90 Hz, low-pass at 14 kHz) decays exponentially with tau = 1/(2 pi 90 Hz) = 1.77 ms and never undershoots;
        // a second high-pass stage (the old 440 Hz one) would decay ~6x faster and swing below zero.
        {
            var nes = MakeChipNes(0);
            nes.Apu.WriteRegister(0x4011, 0);
            RenderAudio(nes, 20);
            nes.Apu.WriteRegister(0x4011, 0x7F);
            var s = RenderAudio(nes, 6);
            int pk = 0; for (int i = 1; i < s.Length; i++) if (s[i] > s[pk]) pk = i;
            int e = pk; while (e < s.Length - 1 && s[e] > s[pk] / Math.E) e++;
            double tauMs = (e - pk) * 1000.0 / nes.Apu.SampleRate, min = s.Skip(pk).Min() / s[pk];
            bool ok = s[pk] > 0.1 && Math.Abs(tauMs - 1.77) < 0.25 && min > -0.02;
            if (!ok) fail++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {"output filter: $4011 step decay",-38} expected tau 1.77 ms, no undershoot  measured tau {tauMs:F2} ms, peak {s[pk]:F3}, min {min:P1} of peak");
        }

        fail += StereoTest.Run("chain"); fail += StereoTest.Run("bench"); // Game Boy hard left through the hosts' chain, Super NES pan / echo
        Console.WriteLine(fail == 0 ? "audiotest: all passed" : $"audiotest: {fail} FAILED");
        return fail == 0 ? 0 : 1;
    }
}
