using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using CommodoreCore;
using NesCore;

// sidtest
//   The SID (MOS 6581 / 8580) alone, against the data sheet and the documented behaviour: voice pitch, ADSR timings against
//   the data sheet's table, the ADSR delay bug, sync and ring modulation, noise lock-up and the test bit, OSC3 / ENV3, the
//   filter, volume-register samples on the 6581, the data bus left by writes, batch-size independence, determinism and cost.
static class SidTest
{
    const double Pal = 985248;
    static int _failed;

    static readonly double[] AttackMs = [2, 8, 16, 24, 38, 56, 68, 80, 100, 250, 500, 800, 1000, 3000, 5000, 8000];
    static readonly double[] DecayMs = [6, 24, 48, 72, 114, 168, 204, 240, 300, 750, 1500, 2400, 3000, 9000, 15000, 24000];

    public static int Run(string[] a)
    {
        _ = a;
        _failed = 0;
        Frequency();
        AdsrTimes();
        AdsrBug();
        SyncAndRing();
        Noise();
        Readback();
        Filter();
        Digi();
        Bus();
        Batches();
        Cost();
        Console.WriteLine(_failed == 0 ? "sidtest: all passed" : $"sidtest: {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok   " : "FAIL ") + what);
        if (!ok) _failed++;
    }

    static string F(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    static float[] Collect(Sid s, int cycles, int batch, Action<int>? each = null)
    {
        var all = new List<float>();
        var buf = new float[4096];
        for (int done = 0; done < cycles; done += batch)
        {
            each?.Invoke(done);
            s.Clock(Math.Min(batch, cycles - done));
            int n;
            while ((n = s.ReadSamples(buf)) > 0) all.AddRange(buf.AsSpan(0, n).ToArray());
        }
        return [.. all];
    }

    static double Rms(float[] x, int from)
    {
        double sum = 0;
        for (int i = from; i < x.Length; i++) sum += x[i] * (double)x[i];
        return Math.Sqrt(sum / Math.Max(1, x.Length - from));
    }

    static void Frequency()
    {
        foreach (var model in new[] { SidModel.Mos6581, SidModel.Mos8580 })
        {
            var s = new Sid(model) { ClockRate = Pal, SampleRate = 48000 };
            int fr = 7382; // A4 in the Programmer's Reference Guide's PAL table
            s.Write(0, (byte)fr); s.Write(1, (byte)(fr >> 8));
            s.Write(5, 0x00); s.Write(6, 0xF0); s.Write(0x18, 0x0F);
            s.Write(4, 0x11);
            float[] x = Collect(s, (int)(Pal * 1.5), 64);
            int from = 12000, crossings = 0;
            for (int i = from + 1; i < from + 48000; i++) if (x[i - 1] < 0 && x[i] >= 0) crossings++;
            double expect = fr * Pal / 16777216.0;
            Check(Math.Abs(crossings - expect) <= expect * 0.01 + 1, $"{model} voice pitch: {crossings} Hz, expected {F(expect)}");
        }
    }

    static int CyclesUntil(Sid s, Func<bool> done, int max)
    {
        for (int c = 0; c < max; c++) { if (done()) return c; s.Clock(1); }
        return -1;
    }

    static void AdsrTimes()
    {
        bool all = true;
        for (int r = 0; r < 16; r++)
        {
            // Clock rate does not matter for the counts: the data sheet's table is for a 1.0 MHz clock, so cycles / 1000 = ms.
            var s = new Sid(SidModel.Mos6581) { DiscardOutput = true };
            s.Write(0x13, (byte)(r << 4 | r)); s.Write(0x14, 0x00);
            s.Write(0x12, 0x01);
            int atk = CyclesUntil(s, () => s.Peek(0x1C) == 0xFF, 20_000_000);
            int dec = CyclesUntil(s, () => s.Peek(0x1C) == 0x00, 60_000_000);
            var s2 = new Sid(SidModel.Mos6581) { DiscardOutput = true };
            s2.Write(0x13, 0x00); s2.Write(0x14, (byte)(0xF0 | r));
            s2.Write(0x12, 0x01);
            CyclesUntil(s2, () => s2.Peek(0x1C) == 0xFF, 100000);
            s2.Write(0x12, 0x00);
            int rel = CyclesUntil(s2, () => s2.Peek(0x1C) == 0x00, 60_000_000);
            double ea = atk / 1000.0 / AttackMs[r] - 1, ed = dec / 1000.0 / DecayMs[r] - 1, er = rel / 1000.0 / DecayMs[r] - 1;
            bool ok = Math.Abs(ea) < 0.2 && Math.Abs(ed) < 0.2 && Math.Abs(er) < 0.2;
            all &= ok;
            Console.WriteLine($"     rate {r,2}: attack {F(atk / 1000.0),8} ms (sheet {AttackMs[r]}), decay {F(dec / 1000.0),8} ms, " +
                              $"release {F(rel / 1000.0),8} ms (sheet {DecayMs[r]}){(ok ? "" : "  <-- off")}");
        }
        Check(all, "ADSR attack / decay / release times within 20% of the data sheet table");
    }

    static void AdsrBug()
    {
        // In release at the slow rate 10 (period 1954), let the rate counter reach 1500, then gate with attack rate 0 (period 9):
        // the counter is already past 9 and must wrap round 32768 before the first step.
        var s = new Sid(SidModel.Mos6581) { DiscardOutput = true };
        s.Write(0x14, 0x0A);
        s.Clock(1500);
        s.Write(0x13, 0x00);
        s.Write(0x12, 0x01);
        int late = CyclesUntil(s, () => s.Peek(0x1C) != 0, 100000);
        var t = new Sid(SidModel.Mos6581) { DiscardOutput = true };
        t.Write(0x13, 0x00);
        t.Write(0x12, 0x01);
        int prompt = CyclesUntil(t, () => t.Peek(0x1C) != 0, 100000);
        Check(late > 30000 && late < 33000 && prompt <= 9, $"ADSR delay bug: first attack step after {late} cycles (counter wrapped), {prompt} from rest");
    }

    static int CountWraps(Sid s, int cycles)
    {
        int wraps = 0, prev = s.Peek(0x1B);
        for (int i = 0; i < cycles; i++)
        {
            s.Clock(1);
            int o = s.Peek(0x1B);
            if (o < prev) wraps++;
            prev = o;
        }
        return wraps;
    }

    static void SyncAndRing()
    {
        int f2 = 0x2000, f3 = 0x0C00, n = 400000;
        var plain = new Sid(SidModel.Mos6581) { DiscardOutput = true };
        plain.Write(7, (byte)f2); plain.Write(8, (byte)(f2 >> 8)); plain.Write(14, (byte)f3); plain.Write(15, (byte)(f3 >> 8));
        plain.Write(0x12, 0x20);
        int w0 = CountWraps(plain, n);
        var sync = new Sid(SidModel.Mos6581) { DiscardOutput = true };
        sync.Write(7, (byte)f2); sync.Write(8, (byte)(f2 >> 8)); sync.Write(14, (byte)f3); sync.Write(15, (byte)(f3 >> 8));
        sync.Write(0x12, 0x22);
        int w1 = CountWraps(sync, n);
        double e0 = (double)n * f3 / 16777216, e1 = (double)n * f2 / 16777216;
        Check(Math.Abs(w0 - e0) <= 1.5 && Math.Abs(w1 - e1) <= 1.5,
            $"hard sync: voice 3 restarts {w0} times alone (expected {F(e0)}), {w1} times synced to voice 2 (expected {F(e1)})");

        // ring modulation: voice 3's triangle is folded by voice 2's MSB too, so it is the plain triangle mirrored half the time
        var tri = new Sid(SidModel.Mos6581) { DiscardOutput = true };
        var ring = new Sid(SidModel.Mos6581) { DiscardOutput = true };
        foreach (var s in new[] { tri, ring })
        {
            s.Write(7, 0x00); s.Write(8, 0x30); s.Write(14, 0x00); s.Write(15, 0x10);
        }
        tri.Write(0x12, 0x10);
        ring.Write(0x12, 0x14);
        int same = 0, mirrored = 0, other = 0;
        for (int i = 0; i < 100000; i++)
        {
            tri.Clock(1); ring.Clock(1);
            int p = tri.Peek(0x1B), q = ring.Peek(0x1B);
            if (p == q) same++;
            else if (q == 255 - p) mirrored++;
            else other++;
        }
        Check(other == 0 && mirrored > 30000 && same > 30000, $"ring modulation: {same} samples as plain, {mirrored} mirrored, {other} other");
    }

    static int Distinct(Sid s, int cycles)
    {
        var seen = new HashSet<int>();
        for (int i = 0; i < cycles; i += 16) { s.Clock(16); seen.Add(s.Peek(0x1B)); }
        return seen.Count;
    }

    static void Noise()
    {
        var s = new Sid(SidModel.Mos6581) { DiscardOutput = true };
        s.Write(14, 0x00); s.Write(15, 0x80);
        s.Write(0x12, 0x80);
        int d0 = Distinct(s, 50000);
        s.Write(16, 0xFF); s.Write(17, 0x0F); // pulse width 4095: the pulse is low nearly all the time
        s.Write(0x12, 0xC0);                   // noise + pulse: the zeros are written back into the shift register
        s.Clock(200000);
        s.Write(0x12, 0x80);
        int d1 = Distinct(s, 50000);
        s.Write(0x12, 0x88);                   // test bit: refills the shift register
        s.Clock(10);
        s.Write(0x12, 0x80);
        int d2 = Distinct(s, 50000);
        Check(d0 > 100 && d1 == 1 && d2 > 100, $"noise: {d0} distinct OSC3 values, {d1} after noise+pulse lock-up, {d2} after the test bit");
    }

    static void Readback()
    {
        var s = new Sid(SidModel.Mos8580) { DiscardOutput = true };
        s.Write(14, 0x00); s.Write(15, 0x10);
        s.Write(0x13, 0x20);
        s.Write(0x12, 0x21);
        bool ok = true;
        for (int n = 1; n <= 5000; n++)
        {
            s.Clock(1);
            int expectOsc = (int)(((long)n * 0x1000 & 0xFFFFFF) >> 16);
            if (s.Read(0x1B) != expectOsc) ok = false;
        }
        // attack rate 2 steps every 63 cycles
        int env = s.Read(0x1C), expectEnv = 5000 / 63;
        Check(ok && env == expectEnv, $"OSC3 follows voice 3's sawtooth; ENV3 = {env} after 5000 cycles (expected {expectEnv})");
    }

    static double Tone(SidModel model, int freqReg, bool filtered, int cutoffHi)
    {
        var s = new Sid(model) { ClockRate = Pal };
        s.Write(0, (byte)freqReg); s.Write(1, (byte)(freqReg >> 8));
        s.Write(2, 0x00); s.Write(3, 0x08);
        s.Write(5, 0x00); s.Write(6, 0xF0);
        s.Write(0x16, (byte)cutoffHi);
        s.Write(0x17, (byte)(filtered ? 0x01 : 0x00));
        s.Write(0x18, 0x1F);
        s.Write(4, 0x41);
        return Rms(Collect(s, (int)(Pal / 2), 100), 4800);
    }

    static void Filter()
    {
        foreach (var model in new[] { SidModel.Mos6581, SidModel.Mos8580 })
        {
            int hi = (int)(3000 * 16777216.0 / Pal), lo = (int)(100 * 16777216.0 / Pal);
            double hd = Tone(model, hi, false, 0x10), hf = Tone(model, hi, true, 0x10);
            double ld = Tone(model, lo, false, 0xFF), lf = Tone(model, lo, true, 0xFF);
            Check(hf < hd * 0.2 && lf > ld * 0.5,
                $"{model} low-pass: 3 kHz pulse at low cutoff {F(hf / hd)} of unfiltered, 100 Hz pulse at high cutoff {F(lf / ld)}");
        }
    }

    static double DigiRms(SidModel model, bool toggle)
    {
        var s = new Sid(model) { ClockRate = Pal };
        s.Write(0x18, 0x0F);
        Collect(s, 200000, 123);
        int k = 0;
        return Rms(Collect(s, (int)Pal, 123, _ => { if (toggle) s.Write(0x18, (byte)((k++ & 1) != 0 ? 0x0F : 0x00)); }), 0);
    }

    static void Digi()
    {
        double a = DigiRms(SidModel.Mos6581, true), b = DigiRms(SidModel.Mos8580, true);
        double qa = DigiRms(SidModel.Mos6581, false), qb = DigiRms(SidModel.Mos8580, false);
        Check(a > 0.05 && b < a / 5 && qa < 0.001 && qb < 0.001,
            $"volume-register samples: RMS {F(a)} on the 6581, {F(b)} on the 8580, {F(qa)} / {F(qb)} with the volume held");
    }

    static void Bus()
    {
        var s = new Sid(SidModel.Mos6581) { DiscardOutput = true };
        s.Write(0x05, 0x5A);
        int r0 = s.Read(0x00);
        s.Clock(100);
        int r1 = s.Read(0x12);
        s.Clock(10000);
        int r2 = s.Read(0x00);
        Check(r0 == 0x5A && r1 == 0x5A && r2 == 0, $"write-only registers read the bus: {r0:X2}, {r1:X2} after 100 cycles, {r2:X2} after 10100");
    }

    /// <summary>A register script that exercises everything: 4000 writes at irregular intervals.</summary>
    static List<(int Gap, int Reg, byte Value)> Script()
    {
        var list = new List<(int, int, byte)>();
        uint x = 0x12345678;
        uint Next() { x ^= x << 13; x ^= x >> 17; x ^= x << 5; return x; }
        for (int i = 0; i < 4000; i++)
        {
            int reg = (int)(Next() % 25);
            byte v = (byte)Next();
            if (reg == 0x18) v |= 0x0F;
            list.Add(((int)(Next() % 900) + 1, reg, v));
        }
        return list;
    }

    static (float[] Samples, List<int> Reads, Sid Chip) Play(SidModel model, Func<int, int[]> split, bool discard = false)
    {
        var s = new Sid(model) { ClockRate = Pal, DiscardOutput = discard };
        var samples = new List<float>();
        var reads = new List<int>();
        var buf = new float[8192];
        foreach (var (gap, reg, v) in Script())
        {
            foreach (int c in split(gap)) s.Clock(c);
            int n;
            while ((n = s.ReadSamples(buf)) > 0) samples.AddRange(buf.AsSpan(0, n).ToArray());
            reads.Add(s.Read(0x1B) << 8 | s.Read(0x1C));
            s.Write(reg, v);
        }
        return ([.. samples], reads, s);
    }

    static string StateOf(Sid s)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var f in typeof(Sid).GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (f.IsDefined(typeof(NonStateAttribute), false)) continue;
            object? v = f.GetValue(s);
            sb.Append(f.Name).Append('=');
            if (v is Array arr) foreach (object? e in arr) sb.Append(e).Append(',');
            else sb.Append(v);
            sb.Append(';');
        }
        return sb.ToString();
    }

    static void Batches()
    {
        foreach (var model in new[] { SidModel.Mos6581, SidModel.Mos8580 })
        {
            var ones = Play(model, g => Enumerable.Repeat(1, g).ToArray());
            var whole = Play(model, g => [g]);
            var mixed = Play(model, g => g > 7 ? [3, g - 10 > 0 ? g - 10 : 1, Math.Max(0, g - 3 - Math.Max(1, g - 10))] : [g]);
            var again = Play(model, g => [g]);
            var discard = Play(model, g => [g], true);
            bool same = ones.Samples.AsSpan().SequenceEqual(whole.Samples) && mixed.Samples.AsSpan().SequenceEqual(whole.Samples)
                && ones.Reads.SequenceEqual(whole.Reads) && mixed.Reads.SequenceEqual(whole.Reads)
                && StateOf(ones.Chip) == StateOf(whole.Chip) && StateOf(mixed.Chip) == StateOf(whole.Chip);
            Check(same && whole.Samples.Length > 50000, $"{model} batch size: Clock(1) x N, Clock(N) and mixed batches give identical samples ({whole.Samples.Length}), reads and state");
            Check(again.Samples.AsSpan().SequenceEqual(whole.Samples) && again.Reads.SequenceEqual(whole.Reads),
                $"{model} determinism: two runs identical");
            Check(discard.Samples.Length == 0 && discard.Reads.SequenceEqual(whole.Reads) && StateOf(discard.Chip) == StateOf(whole.Chip),
                $"{model} DiscardOutput: no samples, same OSC3 / ENV3 and state");
        }
    }

    static void Cost()
    {
        foreach (bool discard in new[] { false, true })
        {
            var s = new Sid(SidModel.Mos6581) { ClockRate = Pal, DiscardOutput = discard };
            // three voices sounding (pulse, saw, noise), voice 1 through the band-pass filter
            byte[] init = [0x00, 0x10, 0x00, 0x08, 0x41, 0x22, 0xA8, 0x00, 0x08, 0, 0, 0x21, 0x22, 0xA8, 0x00, 0x40, 0, 0, 0x81, 0x22, 0xA8,
                0x00, 0x60, 0x71, 0x2F];
            for (int i = 0; i < init.Length; i++) s.Write(i, init[i]);
            var buf = new float[4096];
            var sw = Stopwatch.StartNew();
            int seconds = 10;
            for (int f = 0; f < seconds * 50; f++)
            {
                for (int line = 0; line < 312; line++) s.Clock(63);
                s.ReadSamples(buf);
            }
            double ms = sw.Elapsed.TotalMilliseconds * Pal / (seconds * 50.0 * 312 * 63);
            Console.WriteLine($"     cost{(discard ? " (DiscardOutput)" : "")}: {F(ms)} ms per emulated second");
        }
    }
}
