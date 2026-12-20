using System.Diagnostics;
using System.Reflection;
using MdCore;
using NesCore;

// ym2612test: the Mega Drive's FM chip alone: pitch of a sine against the documented formula, output scale, DAC, timers A
// and B, busy flag, key-off release, seeded register spam, a state round trip, state validation and a speed benchmark.
static class Ym2612Test
{
    const double SampleRate = 53693175.0 / 7 / 144;   // NTSC: 68000 clock / 144

    static int _failed;

    static void Check(bool ok, string what)
    {
        Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
        if (!ok) _failed++;
    }

    static void W(Ym2612 y, int part, int reg, int v)
    {
        y.WriteAddress(part, (byte)reg);
        y.WriteData(part, (byte)v);
    }

    /// <summary>Channel 1, algorithm 7, only operator 1 audible: a pure sine at fnum / block.</summary>
    static void SinePatch(Ym2612 y, int fnum, int block)
    {
        W(y, 0, 0xB0, 0x07);
        W(y, 0, 0xB4, 0xC0);
        for (int s = 0; s < 4; s++)
        {
            int o = s * 4;
            W(y, 0, 0x30 + o, 0x01);
            W(y, 0, 0x40 + o, s == 0 ? 0 : 0x7F);
            W(y, 0, 0x50 + o, 0x1F);
            W(y, 0, 0x60 + o, 0);
            W(y, 0, 0x70 + o, 0);
            W(y, 0, 0x80 + o, 0x0F);
            W(y, 0, 0x90 + o, 0);
        }
        W(y, 0, 0xA4, block << 3 | fnum >> 8);
        W(y, 0, 0xA0, fnum & 0xFF);
        W(y, 0, 0x28, 0x10);
    }

    public static int Run(string[] args)
    {
        _failed = 0;
        Pitch(1000, 4);
        Pitch(653, 3);
        Pitch(1500, 6);
        Scale();
        Dac();
        Timers();
        Busy();
        Release();
        Spam();
        RoundTrip();
        Consistency();
        Bench();
        Console.WriteLine($"ym2612test: {_failed} failed");
        return _failed == 0 ? 0 : 1;
    }

    static void Pitch(int fnum, int block)
    {
        var y = new Ym2612 { Ladder = false };
        SinePatch(y, fnum, block);
        int n = (int)SampleRate * 2, crossings = 0, prev = 0;
        for (int i = 0; i < n; i++)
        {
            y.Clock();
            if (prev < 0 && y.Left >= 0) crossings++;
            prev = y.Left;
        }
        // documented: F = fnum * 2^(block-1) * fs / 2^20 with multiple 1, detune 0
        double expect = fnum * Math.Pow(2, block - 1) * SampleRate / (1 << 20);
        double got = crossings / 2.0;
        Check(Math.Abs(got - expect) / expect < 0.005, $"pitch fnum {fnum} block {block}: {got:F1} Hz, formula {expect:F1} Hz");
    }

    static void Scale()
    {
        var y = new Ym2612 { Ladder = false };
        SinePatch(y, 1000, 4);
        int max = 0, min = 0;
        for (int i = 0; i < 20000; i++) { y.Clock(); max = Math.Max(max, y.Left); min = Math.Min(min, y.Left); }
        Check(max is >= 8000 and <= 8192 && min is <= -8000 and >= -8192 && y.Left == y.Right, $"one channel full scale: {min}..{max}");
        y.Ladder = true;
        int lmax = 0;
        for (int i = 0; i < 20000; i++) { y.Clock(); lmax = Math.Max(lmax, y.Left); }
        // the ladder step: 4 DAC units on the sounding channel and on each of the five silent ones
        Check(lmax == max + 6 * 4 * 32, $"ladder adds 4 DAC steps per channel: peak {lmax}");
    }

    static void Dac()
    {
        var y = new Ym2612 { Ladder = false };
        W(y, 0, 0x2B, 0x80);
        W(y, 0, 0x2A, 0xC0);
        y.Clock();
        Check(y.Left == 64 * 2 * 32 && y.Right == y.Left, $"DAC C0h -> {y.Left}");
        W(y, 0, 0x2A, 0x40);
        y.Clock();
        Check(y.Left == -64 * 2 * 32, $"DAC 40h -> {y.Left}");
        W(y, 1, 0xB6, 0x80);   // channel 6 left only
        y.Clock();
        Check(y.Left == -4096 && y.Right == 0, $"DAC panned left: {y.Left} / {y.Right}");
        W(y, 0, 0x2B, 0x00);
        y.Clock();
        Check(y.Left == 0, "DAC off: channel 6 silent");
    }

    static void Timers()
    {
        var y = new Ym2612();
        W(y, 0, 0x24, 1000 >> 2);
        W(y, 0, 0x25, 1000 & 3);
        W(y, 0, 0x27, 0x05);
        int at = -1;
        for (int i = 1; i <= 100 && at < 0; i++) { y.Clock(); if ((y.ReadStatus() & 1) != 0) at = i; }
        Check(at == 24, $"timer A N=1000 overflows after {at} samples (1024 - N = 24)");
        W(y, 0, 0x27, 0x15);
        Check((y.ReadStatus() & 1) == 0, "timer A flag reset");
        var z = new Ym2612();
        W(z, 0, 0x26, 250);
        W(z, 0, 0x27, 0x0A);
        at = -1;
        for (int i = 1; i <= 1000 && at < 0; i++) { z.Clock(); if ((z.ReadStatus() & 2) != 0) at = i; }
        Check(at == 96, $"timer B N=250 overflows after {at} samples (16 x (256 - N) = 96)");
        W(z, 0, 0x27, 0x22);
        Check((z.ReadStatus() & 2) == 0, "timer B flag reset");
        var u = new Ym2612();
        W(u, 0, 0x24, 0xFF);
        W(u, 0, 0x25, 3);
        W(u, 0, 0x27, 0x01);   // running, flag not enabled
        for (int i = 0; i < 10; i++) u.Clock();
        Check((u.ReadStatus() & 3) == 0, "timer without its enable bit sets no flag");
    }

    static void Busy()
    {
        var y = new Ym2612();
        W(y, 0, 0x30, 0);
        bool b0 = (y.ReadStatus() & 0x80) != 0;
        y.Clock();
        bool b1 = (y.ReadStatus() & 0x80) != 0;
        y.Clock();
        bool b2 = (y.ReadStatus() & 0x80) != 0;
        Check(b0 && b1 && !b2, "busy after a data write, clear two samples later");
    }

    static void Release()
    {
        var y = new Ym2612 { Ladder = false };
        SinePatch(y, 1000, 4);
        for (int i = 0; i < 2000; i++) y.Clock();
        W(y, 0, 0x28, 0x00);
        int last = 0;
        for (int i = 0; i < 20000; i++) { y.Clock(); if (y.Left != 0) last = i; }
        Check(last < 19000, $"key off (RR 15) releases to silence (last sound {last} samples after)");
        y.Ladder = true;
        y.Clock();
        Check(y.Left == 6 * 4 * 32, $"silent chip with the ladder: {y.Left} (the DC step of six channels)");
    }

    static void Spam()
    {
        var rng = new Random(12345);
        var y = new Ym2612();
        bool ok = true;
        long sum = 0;
        for (int i = 0; i < 400_000; i++)
        {
            if (rng.Next(4) == 0)
            {
                int part = rng.Next(2);
                y.WriteAddress(part, (byte)rng.Next(0x20, 0xB8));
                y.WriteData(part, (byte)rng.Next(256));
            }
            y.Clock();
            if (Math.Abs(y.Left) > 6 * 260 * 32 || Math.Abs(y.Right) > 6 * 260 * 32) ok = false;
            sum += Math.Abs(y.Left);
        }
        Check(ok && y.IsConsistent() && sum > 0, "seeded register spam: output in range, state consistent, not silent");
    }

    static Ym2612 Busy6()
    {
        var y = new Ym2612();
        W(y, 0, 0x22, 0x0B);
        for (int ch = 0; ch < 6; ch++)
        {
            int part = ch / 3, c = ch % 3;
            W(y, part, 0xB0 + c, 0x3C | (ch % 8 & 7));
            W(y, part, 0xB4 + c, 0xC0 | 0x33);
            for (int s = 0; s < 4; s++)
            {
                int o = s * 4 + c;
                W(y, part, 0x30 + o, 0x10 * (s & 3) | (s + 1));
                W(y, part, 0x40 + o, 0x10 + s * 6);
                W(y, part, 0x50 + o, 0x5A);
                W(y, part, 0x60 + o, 0x88);
                W(y, part, 0x70 + o, 0x05);
                W(y, part, 0x80 + o, 0x47);
                W(y, part, 0x90 + o, s == 1 ? 0x0A : 0);
            }
            W(y, part, 0xA4 + c, 0x20 | ch % 3);
            W(y, part, 0xA0 + c, 0x40 + ch * 20);
            W(y, 0, 0x28, 0xF0 | (part * 4 + c));
        }
        return y;
    }

    static void RoundTrip()
    {
        var y = Busy6();
        for (int i = 0; i < 5000; i++) y.Clock();
        using var ms = new MemoryStream();
        StateSnapshot.Save(y, ms, []);
        var a = new int[4000];
        for (int i = 0; i < a.Length; i++) { y.Clock(); a[i] = y.Left * 31 + y.Right; }
        var z = new Ym2612();
        StateSnapshot.Load(z, ms.ToArray(), []);
        bool same = z.IsConsistent();
        for (int i = 0; i < a.Length; i++) { z.Clock(); same &= a[i] == z.Left * 31 + z.Right; }
        Check(same, "state round trip replays the same samples");
    }

    static void Consistency()
    {
        Check(new Ym2612().IsConsistent() && Busy6().IsConsistent(), "fresh and playing chips are consistent");
        var t = typeof(Ym2612);
        (string Field, object Value)[] bad = [("_lfoCounter", 500), ("_timerA", 5000), ("_egDiv", 7), ("_busy", -1)];
        foreach (var (f, v) in bad)
        {
            var y = new Ym2612();
            t.GetField(f, BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(y, v);
            Check(!y.IsConsistent(), $"IsConsistent rejects {f} = {v}");
        }
        var k = new Ym2612();
        ((byte[])t.GetField("_kc", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(k)!)[3] = 40;
        Check(!k.IsConsistent(), "IsConsistent rejects a key code of 40");
        var r = new Ym2612();
        ((byte[])t.GetField("_egState", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(r)!)[0] = 9;
        Check(!r.IsConsistent(), "IsConsistent rejects envelope state 9");
    }

    static void Bench()
    {
        var y = Busy6();
        int n = (int)(SampleRate * 20);
        for (int i = 0; i < 10000; i++) y.Clock();
        var sw = Stopwatch.StartNew();
        long s = 0;
        for (int i = 0; i < n; i++) { y.Clock(); s += y.Left; }
        sw.Stop();
        double perFrame = sw.Elapsed.TotalMilliseconds / (20 * 60.0);
        Console.WriteLine($"speed: six channels with LFO, {perFrame:F3} ms per 1/60 s of sound (checksum {s & 0xFFFF})");
    }
}
