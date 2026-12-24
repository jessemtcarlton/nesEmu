using System.IO.Compression;
using System.Text;
using MusicCore;

static partial class MusicTest
{
    /// <summary>A synthetic VGM 1.71 log: a header with the given chips' clocks, <paramref name="body"/> (commands), an optional
    /// loop at the body's start, and a GD3 tag.</summary>
    internal static byte[] TestVgm(Action<List<byte>> body, (int At, uint Clock)[] clocks, bool loop = false, uint total = 0)
    {
        var h = new byte[0x100];
        "Vgm "u8.CopyTo(h);
        BitConverter.GetBytes(0x171u).CopyTo(h, 0x08);
        foreach (var (at, c) in clocks) BitConverter.GetBytes(c).CopyTo(h, at);
        BitConverter.GetBytes(0x100u - 0x34).CopyTo(h, 0x34);
        BitConverter.GetBytes(44100u).CopyTo(h, 0x24);
        var d = new List<byte>();
        body(d);
        d.Add(0x66);
        if (loop) { BitConverter.GetBytes(0x100u - 0x1C).CopyTo(h, 0x1C); BitConverter.GetBytes(total).CopyTo(h, 0x20); }
        BitConverter.GetBytes(total).CopyTo(h, 0x18);
        var text = new List<byte>();
        foreach (var str in new[] { "VGM Test", "", "Synthetic Game", "", "Test System", "", "NesTest", "", "2026", "MusicTest", "public domain" })
        { text.AddRange(Encoding.Unicode.GetBytes(str)); text.Add(0); text.Add(0); }
        var gd3 = new List<byte>("Gd3 "u8.ToArray());
        gd3.AddRange(BitConverter.GetBytes(0x100u));
        gd3.AddRange(BitConverter.GetBytes((uint)text.Count));
        gd3.AddRange(text);
        BitConverter.GetBytes((uint)(0x100 + d.Count - 0x14)).CopyTo(h, 0x14);
        BitConverter.GetBytes((uint)(0x100 + d.Count + gd3.Count - 4)).CopyTo(h, 0x04);
        return [.. h, .. d, .. gd3];
    }

    internal static void Wait(List<byte> d, int samples)
    {
        while (samples > 0) { int n = Math.Min(samples, 65535); d.Add(0x61); d.Add((byte)n); d.Add((byte)(n >> 8)); samples -= n; }
    }

    /// <summary>A PSG tone (SN76489 channel 0 at <paramref name="period"/>, full volume) for one second, then silence.</summary>
    internal static byte[] PsgVgm(int period, bool loop = false) => TestVgm(d =>
    {
        d.AddRange([0x50, (byte)(0x80 | (period & 0x0F)), 0x50, (byte)(period >> 4), 0x50, 0x90]);
        Wait(d, 44100);
        d.AddRange([0x50, 0x9F]);
        Wait(d, 22050);
    }, [(0x0C, 3579545)], loop, 66150);

    static byte[] Gzip(byte[] raw)
    {
        using var o = new MemoryStream();
        using (var z = new GZipStream(o, CompressionLevel.Fastest, true)) z.Write(raw);
        return o.ToArray();
    }

    static void VgmChecks()
    {
        var raw = PsgVgm(0x0FE);
        var e = MusicEngines.Open(raw, "test.vgm");
        Check("VGM: GD3 tags and chips", e.Tags.Title == "VGM Test" && e.Tags.Game == "Synthetic Game" && e.Tags.Artist == "NesTest"
            && e.Tags.Ripper == "MusicTest" && e.Tags.Chips.Contains("SN76489", StringComparison.Ordinal) && e.Tags.System == NesCore.Systems.ConsoleSystem.MasterSystem,
            $"({e.Tags.Title}/{e.Tags.Chips}/{e.Tags.System})");
        Check("VGM: length from the header", e.Track(0).LengthMs is >= 1490 and <= 1510, $"({e.Track(0).LengthMs})");
        var a = Play(e, 0, 1500);
        // 3579545 / 32 / 0xFE = 440 Hz: about 440 rising crossings in the first second, then silence
        int x = Rising(a.AsSpan(0, 2 * 48000));
        Check("VGM: SN76489 tone at 440 Hz", x is >= 430 and <= 450, $"({x})");
        Check("VGM: silence after the key-off", Peak(a.AsSpan(2 * 48000 + 2 * 4800)) < 0.02f, $"({Peak(a.AsSpan(2 * 48000 + 9600)):F3})");
        var z = MusicEngines.Open(Gzip(raw), "test.vgz");
        Check("VGZ: the gzipped log plays the same", Hash(Play(z, 0, 1500)) == Hash(a));
        var looped = MusicEngines.Open(PsgVgm(0x0FE, true), "loop.vgm");
        var la = Play(looped, 0, 3000);
        int lx = Rising(la.AsSpan(2 * 48000 * 3 / 2, 2 * 48000));
        Check("VGM: the loop point replays the log", looped.Track(0).FadeMs > 0 && lx > 200, $"({lx})");
        // YM2612: channel 1 key-on with algorithm 7 (all carriers), a fast attack
        var fm = TestVgm(d =>
        {
            void W(int port, int r, int v) { d.Add((byte)(0x52 + port)); d.Add((byte)r); d.Add((byte)v); }
            W(0, 0xB0, 0x07); W(0, 0xB4, 0xC0);
            foreach (int op in new[] { 0x30, 0x34, 0x38, 0x3C }) W(0, op, 0x01);
            foreach (int op in new[] { 0x40, 0x44, 0x48, 0x4C }) W(0, op, 0x10);
            foreach (int op in new[] { 0x50, 0x54, 0x58, 0x5C }) W(0, op, 0x1F);
            foreach (int op in new[] { 0x80, 0x84, 0x88, 0x8C }) W(0, op, 0x0F);
            W(0, 0xA4, 0x22); W(0, 0xA0, 0x69);
            W(0, 0x28, 0xF0);
            Wait(d, 22050);
        }, [(0x2C, 7670453)]);
        var fe = MusicEngines.Open(fm, "fm.vgm");
        var fa = Play(fe, 0, 500);
        Check("VGM: YM2612 sounds", Peak(fa) > 0.05f && fe.Tags.System == NesCore.Systems.ConsoleSystem.MegaDrive, $"({Peak(fa):F3})");
        // AY-3-8910 channel A tone, Game Boy pulse, NES pulse, POKEY, SCC, HuC6280: each chip makes a sound
        var ay = TestVgm(d => { d.AddRange([0xA0, 0, 0xFE, 0xA0, 1, 0, 0xA0, 7, 0x3E, 0xA0, 8, 0x0F]); Wait(d, 22050); }, [(0x74, 1789773)]);
        Check("VGM: AY-3-8910 sounds", Peak(Play(MusicEngines.Open(ay, "ay.vgm"), 0, 500)) > 0.05f);
        var gb = TestVgm(d =>
        {
            foreach (var (r, v) in new (int, int)[] { (0x16, 0x80), (0x14, 0x77), (0x15, 0xFF), (0x01, 0x80), (0x02, 0xF0), (0x03, 0x00), (0x04, 0x87) })
            { d.Add(0xB3); d.Add((byte)r); d.Add((byte)v); }
            Wait(d, 22050);
        }, [(0x80, 4194304)]);
        Check("VGM: Game Boy APU sounds", Peak(Play(MusicEngines.Open(gb, "gb.vgm"), 0, 500)) > 0.05f);
        var nes = TestVgm(d =>
        {
            foreach (var (r, v) in new (int, int)[] { (0x15, 0x01), (0x00, 0xBF), (0x02, 0xFD), (0x03, 0x00) }) { d.Add(0xB4); d.Add((byte)r); d.Add((byte)v); }
            Wait(d, 22050);
        }, [(0x84, 1789772)]);
        Check("VGM: NES APU sounds", Peak(Play(MusicEngines.Open(nes, "nes.vgm"), 0, 500)) > 0.05f);
        var pokey = TestVgm(d => { d.AddRange([0xBB, 0x00, 0x40, 0xBB, 0x01, 0xAF, 0xBB, 0x08, 0x00, 0xBB, 0x0F, 0x03]); Wait(d, 22050); }, [(0xB0, 1789772)]);
        Check("VGM: POKEY sounds", Peak(Play(MusicEngines.Open(pokey, "pokey.vgm"), 0, 500)) > 0.05f);
        var scc = TestVgm(d =>
        {
            for (int i = 0; i < 32; i++) d.AddRange([0xD2, 0x00, (byte)i, (byte)(i < 16 ? 0x70 : 0x90)]);
            d.AddRange([0xD2, 0x01, 0x00, 0xFE, 0xD2, 0x01, 0x01, 0x00, 0xD2, 0x02, 0x00, 0x0F, 0xD2, 0x03, 0x00, 0x01]);
            Wait(d, 22050);
        }, [(0x9C, 1789772)]);
        Check("VGM: K051649 (SCC) sounds", Peak(Play(MusicEngines.Open(scc, "scc.vgm"), 0, 500)) > 0.05f);
        var huc = TestVgm(d =>
        {
            d.AddRange([0xB9, 0x01, 0xFF, 0xB9, 0x00, 0x00, 0xB9, 0x04, 0x00]);
            for (int i = 0; i < 32; i++) d.AddRange([0xB9, 0x06, (byte)(i < 16 ? 0x1F : 0x00)]);
            d.AddRange([0xB9, 0x02, 0xFE, 0xB9, 0x03, 0x00, 0xB9, 0x05, 0xFF, 0xB9, 0x04, 0x9F]);
            Wait(d, 22050);
        }, [(0xA4, 3579545)]);
        Check("VGM: HuC6280 sounds", Peak(Play(MusicEngines.Open(huc, "huc.vgm"), 0, 500)) > 0.05f);
        // a chip BeamRacer lacks is named, and its writes skipped; an unknown command ends the log
        var opm = TestVgm(d => { d.AddRange([0x54, 0x08, 0x00]); d.AddRange([0x50, 0x90]); Wait(d, 4410); }, [(0x30, 3579545), (0x0C, 3579545)]);
        var oe = MusicEngines.Open(opm, "opm.vgm");
        Check("VGM: chips not played are listed", oe.Tags.Chips.Contains("not played: YM2151", StringComparison.Ordinal), $"({oe.Tags.Chips})");
        Play(oe, 0, 200);
        // the bomb has a header whose end covers it: without that the header's end (0) refused it for its data offset, and the
        // inflate cap was never reached
        var bomb = new byte[40 << 20];
        "Vgm "u8.CopyTo(bomb);
        BitConverter.GetBytes((uint)(bomb.Length - 4)).CopyTo(bomb, 4);
        bool refused; string bombMsg = "";
        try { MusicEngines.Open(Gzip(bomb), "bomb.vgz"); refused = false; } catch (InvalidDataException ex) { refused = true; bombMsg = ex.Message; }
        Check("VGZ: inflating past the limit refused by the inflate cap", refused && bombMsg.Contains("inflates past", StringComparison.Ordinal), $"({bombMsg})");

        // a PCM seek to the top of the range (E0 FF FF FF 7F) then two 80h reads: the position stopped at int.MaxValue wrapped to a
        // negative index and read _pcm[int.MinValue]
        var seekTop = TestVgm(d =>
        {
            d.AddRange([0x67, 0x66, 0x00, 0x10, 0x00, 0x00, 0x00]);
            d.AddRange(new byte[16]); // a type 0 data block (the PCM the 8xh commands read)
            d.AddRange([0xE0, 0xFF, 0xFF, 0xFF, 0x7F, 0x80, 0x80, 0x80]);
            Wait(d, 44100);
        }, [(0x2C, 7670453)]);
        bool seekOk; string seekMsg = "";
        try { Play(MusicEngines.Open(seekTop, "seek.vgm"), 0, 1000); seekOk = true; } catch (Exception ex) { seekOk = false; seekMsg = ex.GetType().Name; }
        Check("VGM: a PCM seek at the top of the range does not wrap", seekOk, seekMsg);

        // the clocks: a chip's clock past the most its chip runs at is refused before any chip is made; every chip at its limit
        // renders a second in bounded time (about 700 chip steps a sample)
        var huge = TestVgm(d => Wait(d, 44100), [(0x0C, 0x3FFFFFFF)]);
        bool hugeRefused; string hugeMsg = "";
        try { MusicEngines.Open(huge, "huge.vgm"); hugeRefused = false; } catch (InvalidDataException ex) { hugeRefused = true; hugeMsg = ex.Message; }
        Check("VGM: a clock past the chip's range is refused", hugeRefused && hugeMsg.Contains("SN76489 clock", StringComparison.Ordinal), $"({hugeMsg})");
        var allMax = TestVgm(d => Wait(d, 44100),
        [
            (0x0C, 8_000_000u), (0x10, 8_000_000u), (0x2C, 16_000_000u), (0x74, 4_000_000u), (0x80, 8_388_608u),
            (0x84, 4_000_000u), (0x9C, 8_000_000u), (0xA4, 14_318_180u), (0xB0, 4_000_000u),
        ]);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var am = MusicEngines.Open(allMax, "allmax.vgm");
        Play(am, 0, 1000);
        Check("VGM: every chip at its limit renders a second in bounded time", sw.Elapsed.TotalSeconds < 30, $"({sw.Elapsed.TotalSeconds:0.0} s)");

        // eight DAC streams at the 32-bit maximum (4 GHz; held to 1 MHz by the engine): a second of audio well under a second
        var dac = MusicEngines.Open(DacStreamVgm(), "dac.vgm");
        var dacWatch = System.Diagnostics.Stopwatch.StartNew();
        Play(dac, 0, 1000);
        dacWatch.Stop();
        Check("VGM: eight DAC streams at FFFFFFFFh render a second well under a second", dacWatch.ElapsedMilliseconds < 500, $"({dacWatch.ElapsedMilliseconds} ms)");

        // a DAC stream (90h-93h) at 22,050 Hz, step 1, over a 32-byte block sounds as the same bytes written by E0h and 8nh (a write
        // every two samples, the first on the stream's first step): the stream's steps are checked against the commands they stand for
        byte[] block = Enumerable.Range(0, 32).Select(i => (byte)(0x80 + i * 3)).ToArray();
        void Block(List<byte> d) { d.AddRange([0x67, 0x66, 0x00, 0x20, 0x00, 0x00, 0x00]); d.AddRange(block); }
        byte[] streamLog = TestVgm(d =>
        {
            d.AddRange([0x52, 0x2B, 0x80]);                                                  // YM2612 DAC on
            Block(d);
            d.AddRange([0x90, 0x00, 0x02, 0x00, 0x2A]);                                      // stream 0: YM2612 register 2Ah
            d.AddRange([0x92, 0x00, 0x22, 0x56, 0x00, 0x00]);                                // 22,050 Hz
            d.AddRange([0x91, 0x00, 0x00, 0x01, 0x00]);                                      // step 1, from 0
            d.AddRange([0x93, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x20, 0x00, 0x00, 0x00]); // the block, 32 bytes, once
            Wait(d, 2000);
        }, [(0x2C, 7670453)]);
        byte[] seekLog = TestVgm(d =>
        {
            d.AddRange([0x52, 0x2B, 0x80]);
            Block(d);
            d.AddRange([0xE0, 0x00, 0x00, 0x00, 0x00, 0x70]);                                // from 0; the first write on the first sample
            for (int i = 0; i < 31; i++) d.Add(0x82);                                        // write, wait 2
            d.Add(0x80);                                                                     // the last write
            Wait(d, 2000);
        }, [(0x2C, 7670453)]);
        var streamAudio = Play(MusicEngines.Open(streamLog, "stream.vgm"), 0, 1000);
        var seekAudio = Play(MusicEngines.Open(seekLog, "seek.vgm"), 0, 1000);
        float streamDiff = 0;
        for (int i = 0; i < streamAudio.Length; i++) streamDiff = Math.Max(streamDiff, Math.Abs(streamAudio[i] - seekAudio[i]));
        Check("VGM: a 22,050 Hz step-1 DAC stream sounds as the same bytes written by E0h and 8nh", streamDiff == 0 && Peak(streamAudio) > 0.001f,
            $"(largest difference {streamDiff}, peak {Peak(streamAudio):0.0000})");

        // a DAC stream at 2 MHz advances as one at 1 MHz: the engine holds a stream to its ceiling (1 MHz), so both sound the same
        byte[] Dac(uint hz) => TestVgm(d =>
        {
            d.AddRange([0x52, 0x2B, 0x80]);
            Block(d);
            d.AddRange([0x90, 0x00, 0x02, 0x00, 0x2A]);
            d.Add(0x92); d.Add(0x00); d.AddRange(BitConverter.GetBytes(hz));
            d.AddRange([0x91, 0x00, 0x00, 0x01, 0x00]);
            d.AddRange([0x93, 0x00, 0x00, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00, 0x00]); // from 0, forever
            Wait(d, 2000);
        }, [(0x2C, 7670453)]);
        var fastDac = Play(MusicEngines.Open(Dac(2_000_000), "fast.vgm"), 0, 1000);
        var cappedDac = Play(MusicEngines.Open(Dac(1_000_000), "capped.vgm"), 0, 1000);
        Check("VGM: a DAC stream at 2 MHz advances as one at 1 MHz (the ceiling)", fastDac.AsSpan().SequenceEqual(cappedDac) && Peak(cappedDac) > 0.001f);

        HostileSamples.Add(("VGM", raw, ".vgm"));
        HostileSamples.Add(("VGM FM", fm, ".vgm"));
        HostileSamples.Add(("VGZ", Gzip(raw), ".vgz"));
        // the commands that move through the PCM and the streams: a data block, seeks, reads, the DAC streams 90h-95h
        HostileSamples.Add(("VGM PCM and streams", TestVgm(d =>
        {
            d.AddRange([0x67, 0x66, 0x00, 0x20, 0x00, 0x00, 0x00]);
            for (int i = 0; i < 32; i++) d.Add((byte)(i * 8));
            d.AddRange([0x90, 0x00, 0x02, 0x00, 0x2A]);          // stream 0: YM2612 port 0, register 2Ah
            d.AddRange([0x92, 0x00, 0x40, 0x1F, 0x00, 0x00]);    // its frequency: 8000 Hz
            d.AddRange([0x91, 0x00, 0x00, 0x02, 0x00]);          // its step
            d.AddRange([0x93, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x10, 0x00, 0x00, 0x00]); // from 0, 16 bytes
            d.AddRange([0xE0, 0x0F, 0x00, 0x00, 0x00, 0x80, 0x80, 0x8F]); // seek 15 and read on
            d.AddRange([0x95, 0x00, 0x00, 0x00, 0x01]);          // block 0 on stream 0, looped
            d.AddRange([0x93, 0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0x03, 0xFF, 0xFF, 0xFF, 0x7F]); // no seek, infinite
            d.AddRange([0x94, 0x00, 0x94, 0xFF]);                // stop 0, then all
            Wait(d, 4410);
        }, [(0x2C, 7670453)]), ".vgm"));
    }

    /// <summary>Eight DAC streams at FFFFFFFFh (4 GHz, held to 1 MHz by the engine) over a 32-byte block, for a second: the work per
    /// sample must not grow with the frequency (a log that set 4 GHz made ~97000 steps a sample per stream).</summary>
    internal static byte[] DacStreamVgm() => TestVgm(d =>
    {
        d.AddRange([0x67, 0x66, 0x00, 0x20, 0x00, 0x00, 0x00]);
        for (int i = 0; i < 32; i++) d.Add((byte)(i * 8));
        for (byte id = 0; id < 8; id++)
        {
            d.AddRange([0x90, id, 0x02, 0x00, 0x2A]);                                    // stream id: YM2612 port 0, register 2Ah
            d.AddRange([0x92, id, 0xFF, 0xFF, 0xFF, 0xFF]);                               // its frequency: FFFFFFFFh
            d.AddRange([0x93, id, 0x00, 0x00, 0x00, 0x00, 0x03, 0x00, 0x00, 0x00, 0x00]); // from 0, forever
        }
        Wait(d, 44100);
    }, [(0x2C, 7670453)]);

    /// <summary>Rising zero crossings of the left channel.</summary>
    static int Rising(ReadOnlySpan<float> s)
    {
        int n = 0;
        for (int i = 2; i < s.Length; i += 2) if (s[i - 2] <= 0 && s[i] > 0) n++;
        return n;
    }
}
