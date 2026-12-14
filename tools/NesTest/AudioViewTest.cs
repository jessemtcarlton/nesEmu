using NesCore;

/// <summary>Checks the APU debug tap / channel info / mute mask (audio viewer back end).</summary>
static class AudioViewTest
{
    const double Cpu = 1789773.0;

    static Nes Make(int enable, int muteMask, AudioTap? tap)
    {
        var nes = AudioTools.MakeChipNes(0);
        var a = nes.Apu;
        a.Tap = tap; a.MuteMask = muteMask;
        a.WriteRegister(0x4015, (byte)enable);
        a.WriteRegister(0x4000, 0xBF); a.WriteRegister(0x4002, 100); a.WriteRegister(0x4003, 0xF8);   // pulse1 P=100, halt, const vol 15
        a.WriteRegister(0x4004, 0x7F); a.WriteRegister(0x4006, 60); a.WriteRegister(0x4007, 0xF8);    // pulse2 P=60
        a.WriteRegister(0x4008, 0xFF); a.WriteRegister(0x400A, 200); a.WriteRegister(0x400B, 0xF8);   // triangle P=200
        a.WriteRegister(0x400C, 0x3F); a.WriteRegister(0x400E, 0x04); a.WriteRegister(0x400F, 0xF8);  // noise
        return nes;
    }

    static float[] Run(Nes nes, int frames) => AudioTools.RenderAudio(nes, frames);

    public static int Run()
    {
        int fail = 0;
        void Report(string name, bool ok, string extra = "")
        {
            if (!ok) fail++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {extra}");
        }

        // 1. tap + mute mask 0 leave the output bit-identical
        var plain = Run(Make(0x0F, 0, null), 30);
        var tap = new AudioTap();
        var tapped = Run(Make(0x0F, 0, tap), 30);
        Report("tap enabled: output bit-identical", plain.AsSpan().SequenceEqual(tapped), $"({plain.Length} samples)");
        Report("tap recorded samples", tap.Written >= tapped.Length - 2, $"written={tap.Written}");

        // 2. reported frequencies
        var nes = Make(0x07, 0, tap = new AudioTap());
        Run(nes, 30);
        var info = nes.Apu.GetChannelInfo();
        var ring = new float[AudioTap.Size];
        void Freq(string name, int ch, double expected)
        {
            double rep = info[ch].Hz;
            tap.Copy(ch, ring);
            double meas = AudioTools.EstimateFreq(ring, 44100, 0, ring.Length);
            bool ok = Math.Abs(rep - expected) / expected < 0.01 && Math.Abs(meas - expected) / expected < 0.01;
            Report($"{name} freq", ok, $"expected {expected:F2} reported {rep:F2} ({info[ch].Note}) measured-from-tap {meas:F2}");
        }
        Freq("pulse1", 0, Cpu / (16 * 101));
        Freq("pulse2", 1, Cpu / (16 * 61));
        Freq("triangle", 2, Cpu / (32 * 201));

        // 3. mute removes the channel's contribution
        var mute = Run(Make(0x01, 1, null), 30);
        double peak = 0; for (int i = 4410; i < mute.Length; i++) peak = Math.Max(peak, Math.Abs(mute[i]));
        var unmuted = Run(Make(0x01, 0, null), 30);
        double peak0 = 0; for (int i = 4410; i < unmuted.Length; i++) peak0 = Math.Max(peak0, Math.Abs(unmuted[i]));
        Report("mute pulse1 silences pulse-only output", peak < 1e-6 && peak0 > 0.05, $"muted peak {peak:G3}, unmuted peak {peak0:F3}");
        var triOnly = Run(Make(0x04, 0, null), 30);
        var triMuteP = Run(Make(0x07, 3, null), 30);
        Report("mute pulses == triangle-only output", triOnly.AsSpan().SequenceEqual(triMuteP));
        var tm = Run(Make(0x07, 4, null), 30);
        Report("mute triangle changes output", !tm.AsSpan().SequenceEqual(Run(Make(0x07, 0, null), 30)));

        Console.WriteLine(fail == 0 ? "audioviewtest: all passed" : $"audioviewtest: {fail} FAILED");
        return fail == 0 ? 0 : 1;
    }
}
