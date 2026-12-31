using MusicCore;
using NesCore.Audio;
using SnesCore;

static partial class MusicTest
{
    /// <summary>
    /// A synthetic SPC: voice 0 plays a looping 16-sample BRR square (+7 / -7) at pitch 1000h (2 kHz), keyed on by the snapshot's KON;
    /// the SPC700 spins at 0400h. <paramref name="textTag"/>: a text ID666 tag (else binary) with 120 s and a 5000 ms fade.
    /// </summary>
    internal static byte[] TestSpc(bool textTag = true, int pitch = 0x1000)
    {
        var d = new byte[0x10200];
        "SNES-SPC700 Sound File Data v0.30"u8.CopyTo(d);
        d[0x21] = 26; d[0x22] = 26; d[0x23] = 26; d[0x24] = 30;
        d[0x25] = 0x00; d[0x26] = 0x04; d[0x2A] = 0x02; d[0x2B] = 0xEF; // PC 0400h, PSW, SP
        "SPC Test"u8.CopyTo(d.AsSpan(0x2E)); "Test Game"u8.CopyTo(d.AsSpan(0x4E)); "NesTest"u8.CopyTo(d.AsSpan(0x6E));
        if (textTag)
        {
            "01/02/2026"u8.CopyTo(d.AsSpan(0x9E)); "120"u8.CopyTo(d.AsSpan(0xA9)); "5000"u8.CopyTo(d.AsSpan(0xAC)); "Composer"u8.CopyTo(d.AsSpan(0xB1));
        }
        else
        {
            d[0x9E] = 1; d[0x9F] = 2; d[0xA0] = 0xEA; d[0xA1] = 0x07; // a binary date
            d[0xA9] = 120; d[0xAC] = 0x88; d[0xAD] = 0x13; "Composer"u8.CopyTo(d.AsSpan(0xB0));
        }
        var ram = d.AsSpan(0x100, 0x10000);
        ram[0x0200] = 0x00; ram[0x0201] = 0x03; ram[0x0202] = 0x00; ram[0x0203] = 0x03; // directory: sample 0 at 0300h, loop 0300h
        ram[0x0300] = 0xC3; // shift 12, filter 0, loop + end
        for (int i = 0; i < 4; i++) { ram[0x0301 + i] = 0x77; ram[0x0305 + i] = 0x99; }
        ram[0x0400] = 0x2F; ram[0x0401] = 0xFE; // BRA $ (spin)
        ram[0xF1] = 0x80; // IPL ROM mapped (as after the boot program)
        var dsp = d.AsSpan(0x10100, 128);
        dsp[0x00] = 0x7F; dsp[0x01] = 0x7F; dsp[0x02] = (byte)pitch; dsp[0x03] = (byte)(pitch >> 8); dsp[0x04] = 0;
        dsp[0x05] = 0x8F; dsp[0x06] = 0xE0; // ADSR: instant attack, full sustain
        dsp[0x0C] = 0x7F; dsp[0x1C] = 0x7F; dsp[0x5D] = 0x02; dsp[0x6C] = 0x20; dsp[0x4C] = 0x01;
        return d;
    }

    static int Crossings(float[] s)
    {
        int n = 0;
        for (int i = 2; i < s.Length; i += 2) if ((s[i] >= 0) != (s[i - 2] >= 0)) n++;
        return n;
    }

    static void SpcChecks()
    {
        var e = MusicEngines.Open(TestSpc(), "test.spc");
        var t = e.Track(0);
        Check("SPC: text ID666 tag", e.TrackCount == 1 && e.Tags.Title == "SPC Test" && e.Tags.Game == "Test Game" && e.Tags.Ripper == "NesTest"
            && e.Tags.Artist == "Composer" && t.LengthMs == 120_000 && t.FadeMs == 5000, $"({e.Tags.Artist}, {t.LengthMs}, {t.FadeMs})");
        var b = MusicEngines.Open(TestSpc(textTag: false), "bin.spc");
        var tb = b.Track(0);
        Check("SPC: binary ID666 tag", b.Tags.Artist == "Composer" && tb.LengthMs == 120_000 && tb.FadeMs == 5000, $"({b.Tags.Artist}, {tb.LengthMs}, {tb.FadeMs})");
        var a = Play(e, 0, 1000);
        int x = Crossings(a);
        Check("SPC: the keyed voice plays its sample at its pitch (2 kHz: about 4000 crossings)", Peak(a) > 0.05f && x is > 3800 and < 4200, $"(peak {Peak(a):0.00}, {x})");
        var hi = Play(MusicEngines.Open(TestSpc(pitch: 0x2000), "hi.spc"), 0, 1000);
        Check("SPC: pitch 2000h is an octave up", Crossings(hi) is > 7600 and < 8400, $"({Crossings(hi)})");
        Check("SPC: restart repeats", Hash(Play(e, 0, 1000)) == Hash(a));
        // the Super NES setting's output-only interpolation (SnesDsp.DefaultInterpolation) is the player's too; Gaussian as before
        var before = SnesDsp.DefaultInterpolation;
        try
        {
            SnesDsp.DefaultInterpolation = SampleInterpolation.Sinc;
            var sinc = Play(MusicEngines.Open(TestSpc(), "sinc.spc"), 0, 1000);
            SnesDsp.DefaultInterpolation = SampleInterpolation.Gaussian;
            var gauss = Play(MusicEngines.Open(TestSpc(), "gauss.spc"), 0, 1000);
            Check("SPC: the Super NES sound interpolation plays in the player (sinc another sound, Gaussian the same as before, same pitch)",
                Hash(sinc) != Hash(a) && Hash(gauss) == Hash(a) && Math.Abs(Crossings(sinc) - x) < 100, $"({Crossings(sinc)} crossings)");
        }
        finally { SnesDsp.DefaultInterpolation = before; }
        var cut = TestSpc().AsSpan(0, 0x10000).ToArray();
        bool refused; try { MusicEngines.Open(cut, "cut.spc"); refused = false; } catch (InvalidDataException) { refused = true; }
        Check("SPC: a file cut short refused", refused);
        HostileSamples.Add(("SPC", TestSpc(), ".spc"));
    }
}
