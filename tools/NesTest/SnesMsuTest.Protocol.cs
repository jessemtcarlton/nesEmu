using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using NesCore;
using NesCore.Media;
using SnesCore;

// The MSU-1 checks of the register protocol, the zip files and the playback limits (part of msutest; see SnesMsuTest.cs).
static partial class SnesMsuTest
{
    /// <summary>The page's rules: a track select stops the playing track; a control write while the audio-busy bit is set is ignored; a
    /// repeat change keeps the position on the track (the position is taken before the setting changes).</summary>
    static void Protocol(SnesMsuMedia media)
    {
        var m = Chip(media);
        Select(m, 1);
        m.Write(7, 0x03);
        Check(m.PlayBit, "control: the play bit is set by a control write");
        m.Write(4, 2); m.Write(5, 0);
        Check(!m.PlayBit && (m.StatusByte & 0x40) != 0, "track select: the playing track is stopped and the audio-busy bit is set");
        Run32k(m, SnesMsu1.AudioBusySamples);
        m.Write(7, 0x03);
        Check(m.PlayBit && m.SelectedTrack == 2, "control: a write once the track has opened plays it");
        m.Write(4, 1); m.Write(5, 0);
        m.Write(7, 0x01); // while the track is opening
        Check(!m.PlayBit && (m.StatusByte & 0x40) != 0, "control: a write while the audio-busy bit is set is ignored");
        Run32k(m, SnesMsu1.AudioBusySamples);
        m.Dispose();

        // a repeat change: the track has looped, and clearing the repeat bit keeps the place it had
        m = Chip(media);
        Select(m, 1);
        m.Write(7, 0x03);
        Run32k(m, 3000); // well past the end of the 2000-frame track: it has looped to its loop point
        long p = m.PlayPosition;
        Check(p >= (long)TrackLoop * SnesMsu1.DspRate && p < (long)TrackFrames * SnesMsu1.DspRate, $"repeat: after the end the position is in the loop (position {p})");
        m.Write(7, 0x01);
        Check(m.PlayPosition == p, "repeat change: clearing the repeat bit keeps the position in the loop (it is not moved to the end)");
        Run32k(m, 10);
        Check(m.PlayBit && m.PlayPosition == p + 10L * SnesMsu1.PcmRate, "repeat change: playback goes on from that place");
        m.Dispose();
    }

    /// <summary>A loop point at or past the track's end: the track loops from its start (the loop is then 0), and the position stays on
    /// the track.</summary>
    static void LoopGuard(string dir)
    {
        const string b = "guard";
        File.WriteAllBytes(Path.Combine(dir, b + ".msu"), new byte[16]);
        File.WriteAllBytes(Path.Combine(dir, b + "-1.pcm"), PcmBytes(1000, 5000, 9000, 50));
        var m = Chip(SnesMsuMedia.ForFile(Path.Combine(dir, b + ".sfc")));
        Select(m, 1);
        m.Write(7, 0x03);
        Run32k(m, 1000 * SnesMsu1.DspRate / SnesMsu1.PcmRate + 300);
        long p = m.PlayPosition;
        Check(m.TrackOpen && m.PlayBit && p >= 0 && p < 1000L * SnesMsu1.DspRate, $"loop past the end: the track loops from its start, not from a point past it (position {p})");
        m.Dispose();
    }

    /// <summary>A stored and a deflated copy of the same file read in the same order (a seek back, a seek forward) give the same bytes.</summary>
    static void ZipPairs(string dir)
    {
        string zip = Path.Combine(dir, "pairs.zip");
        var pcm = PcmBytes(3000, 0, 9000, 50);
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var s = z.CreateEntry("stored.bin", CompressionLevel.NoCompression).Open()) s.Write(pcm);
            using (var s = z.CreateEntry("deflated.bin", CompressionLevel.Optimal).Open()) s.Write(pcm);
        }
        using var a = ZipEntryStream.Open(() => File.OpenRead(zip), "stored.bin") ?? throw new InvalidOperationException("no stored entry");
        using var b = ZipEntryStream.Open(() => File.OpenRead(zip), "deflated.bin") ?? throw new InvalidOperationException("no deflated entry");
        Check(!a.Deflated && b.Deflated, "zip: the stored entry is stored and the other deflated");
        var x = new byte[1000];
        var y = new byte[1000];
        bool same = true;
        foreach (long at in new long[] { 0, 9000, 4000, 100, 2000, 0, 7000 })
        {
            int len = (int)Math.Min(1000, pcm.Length - at);
            a.Position = at; b.Position = at;
            a.ReadExactly(x, 0, len); b.ReadExactly(y, 0, len);
            same &= x.AsSpan(0, len).SequenceEqual(y.AsSpan(0, len)) && x.AsSpan(0, len).SequenceEqual(pcm.AsSpan((int)at, len));
        }
        Check(same, "zip: a deflated entry read in any order (a seek back starts it again) gives the stored entry's bytes");
    }

    /// <summary>A 6 MB deflated track (under the size cap) played to its end: the last second costs about what the first did, and the
    /// playback allocates no more than a few KB a second (see the check). A stored copy is played the same way, for comparison.</summary>
    static void BigDeflatedTrack(string dir)
    {
        const int frames = 1_500_000; // 6 MB of PCM, about 34 s
        string zip = Path.Combine(dir, "big.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            z.CreateEntry("big.sfc", CompressionLevel.NoCompression).Open().Dispose();
            using (var s = z.CreateEntry("big.msu", CompressionLevel.NoCompression).Open()) s.Write(new byte[16]);
            using (var s = z.CreateEntry("big-1.pcm", CompressionLevel.Optimal).Open()) s.Write(NoisePcmBytes(frames, 0, 1));
            using (var s = z.CreateEntry("big-2.pcm", CompressionLevel.NoCompression).Open()) s.Write(NoisePcmBytes(frames, 0, 2));
            // a repeating track whose loop point is 2000 frames before its end: a repeat is reached after about 34 s
            using (var s = z.CreateEntry("big-3.pcm", CompressionLevel.Optimal).Open()) s.Write(NoisePcmBytes(frames, frames - 2000, 3));
        }
        var media = SnesMsuMedia.ForZip(zip) ?? throw new InvalidOperationException("no Super NES ROM in the zip");
        var (secDeflated, allocDeflated, playedDeflated) = PlayAll(media, 1);
        var (secStored, allocStored, playedStored) = PlayAll(media, 2);
        Console.WriteLine($"      big track: deflated {secDeflated[1] * 1000:F1} ms first second, {secDeflated[^2] * 1000:F1} ms last; " +
                          $"stored {secStored[1] * 1000:F1} ms first, {secStored[^2] * 1000:F1} ms last; " +
                          $"allocated a second at most: deflated {allocDeflated} B, stored {allocStored} B");
        Check(playedDeflated && playedStored, $"big deflated track: played to its end ({secDeflated.Count} seconds of sound)");
        double first = secDeflated[1], last = secDeflated[^2];
        Check(last <= 2 * first + 0.002, $"big deflated track: the last second costs about the first ({first * 1000:F1} ms, last {last * 1000:F1} ms)");
        // not zero: the worst second allocates a few KB (measured: the stored copy's own worst second is about 0.6 KB; the rest is
        // not traced here, and it is not per sample: the mixing itself allocates nothing). The bound is 8 KB a second.
        Check(allocDeflated <= 8192, $"big deflated track: the worst second allocates at most 8 KB ({allocDeflated} bytes; the stored copy {allocStored})");
        LoopAndRewind(media);
    }

    /// <summary>A deflated track is inflated once, when it opens: a repeat loop and a rewind (a state saved earlier in the same track,
    /// loaded back) are then seeks in memory. Each run is timed five times over and each step takes its least time: a one-off pause of
    /// the machine is not the file's cost (the old inflate cost 15-18 ms a step, on top of about 4 ms of play). The loop second and the
    /// rewind steps must cost at most twice the median second of play, plus 2 ms.</summary>
    static void LoopAndRewind(SnesMsuMedia media)
    {
        var loopMin = Enumerable.Repeat(double.MaxValue, 36).ToArray();
        long loopAlloc = 0;
        bool playedOn = true;
        for (int run = 0; run < 5; run++)
        {
            var rep = Chip(media);
            Select(rep, 3);
            rep.Write(7, 0x03); // play and repeat
            for (int sec = 0; sec < 36; sec++) // past the end of the 34 s track: the loop back runs inside this
            {
                var (s, a) = PlayOne(rep);
                loopMin[sec] = Math.Min(loopMin[sec], s);
                if (sec >= 2) loopAlloc = Math.Max(loopAlloc, a);
            }
            playedOn &= rep.PlayBit && rep.TrackOpen && (rep.StatusByte & 0x08) == 0;
            rep.Dispose();
        }
        Check(playedOn, "big deflated track: a repeat plays on past the end of the track (still playing, no error)");

        var rewindMin = Enumerable.Repeat(double.MaxValue, 4).ToArray();
        long rewindAlloc = 0;
        for (int run = 0; run < 5; run++)
        {
            var rw = Chip(media);
            Select(rw, 3);
            rw.Write(7, 0x03);
            for (int sec = 0; sec < 30; sec++) PlayOne(rw);
            var mark = new MemoryStream();
            StateSnapshot.Save(rw, mark, Array.Empty<Array>());
            byte[] saved = mark.ToArray();
            for (int sec = 0; sec < 3; sec++) PlayOne(rw);
            for (int k = 0; k < 4; k++)
            {
                long a0 = GC.GetAllocatedBytesForCurrentThread();
                var sw = Stopwatch.StartNew();
                StateSnapshot.Load(rw, saved, Array.Empty<Array>(), null);
                rw.AfterStateLoad();
                PlayOne(rw);
                rewindMin[k] = Math.Min(rewindMin[k], sw.Elapsed.TotalSeconds);
                rewindAlloc = Math.Max(rewindAlloc, GC.GetAllocatedBytesForCurrentThread() - a0);
            }
            rw.Dispose();
        }

        double normal = Median(loopMin.Skip(2).Take(28)); // seconds 2 to 29: before the loop
        double loopWorst = Math.Max(loopMin[34], loopMin[35]); // the second that starts at the loop back, and the one after it
        double rewindWorst = rewindMin.Max();
        Console.WriteLine($"      big track, repeat and rewind: normal second {normal * 1000:F1} ms, loop second {loopWorst * 1000:F1} ms (least of 5 runs), " +
                          $"rewind step {rewindWorst * 1000:F1} ms; allocated worst: repeat {loopAlloc} B, rewind {rewindAlloc} B");
        Check(loopWorst <= 2 * normal + 0.002, $"big deflated track: the repeat's loop second costs about a normal second ({loopWorst * 1000:F1} ms, normal {normal * 1000:F1} ms)");
        Check(rewindWorst <= 2 * normal + 0.002, $"big deflated track: a rewind to a state in the same track is a seek, not an open ({rewindWorst * 1000:F1} ms, normal {normal * 1000:F1} ms)");
        Check(loopAlloc <= 8192 && rewindAlloc <= 8192, $"big deflated track: a repeat or a rewind allocates at most 8 KB a step (repeat {loopAlloc} B, rewind {rewindAlloc} B)");
    }

    static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        return sorted[sorted.Length / 2];
    }

    /// <summary>Plays one second of a chip (advance and mix at both host sample phases); the time and the bytes allocated.</summary>
    static (double Seconds, long Alloc) PlayOne(SnesMsu1 m)
    {
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < SnesMsu1.DspRate; i++)
        {
            m.Advance();
            float l = 0, r = 0;
            m.Mix(0.5, ref l, ref r);
            m.Mix(1.0, ref l, ref r);
        }
        return (sw.Elapsed.TotalSeconds, GC.GetAllocatedBytesForCurrentThread() - a0);
    }

    /// <summary>Noise-like stereo PCM (an xorshift sequence, not a tone): its deflate is nearly as large as the file, so the deflated copy
    /// is not a trivially small one to inflate.</summary>
    static byte[] NoisePcmBytes(int frames, int loop, uint seed)
    {
        var bytes = new byte[8 + frames * 4];
        "MSU1"u8.CopyTo(bytes);
        BitConverter.TryWriteBytes(bytes.AsSpan(4), loop);
        uint x = seed * 2654435761u + 1;
        for (int i = 8; i < bytes.Length; i += 2)
        {
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            bytes[i] = (byte)x; bytes[i + 1] = (byte)(x >> 8);
        }
        return bytes;
    }

    /// <summary>Plays one track of the media to its end; the time and allocation of each second of sound.</summary>
    static (List<double> Seconds, long MaxAlloc, bool Played) PlayAll(SnesMsuMedia media, int track)
    {
        var m = Chip(media);
        Select(m, track);
        m.Write(7, 0x01);
        var seconds = new List<double>();
        var allocs = new List<long>();
        for (int sec = 0; sec < 40 && m.PlayBit; sec++) // 34 s of track: the loop stops when the track ends
        {
            long a0 = GC.GetAllocatedBytesForCurrentThread();
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < SnesMsu1.DspRate; i++)
            {
                m.Advance();
                float l = 0, r = 0;
                m.Mix(0.5, ref l, ref r);
                m.Mix(1.0, ref l, ref r);
            }
            seconds.Add(sw.Elapsed.TotalSeconds);
            allocs.Add(GC.GetAllocatedBytesForCurrentThread() - a0);
        }
        bool played = !m.PlayBit && seconds.Count >= 33;
        long max = allocs.Skip(2).Max();
        m.Dispose();
        return (seconds, max, played);
    }

    /// <summary>A deflated track over the 8 MiB cap is refused (its error bit, and the reason in the media), a stored one of the same
    /// size plays.</summary>
    static void DeflateCap(string dir)
    {
        const int frames = 2_200_000; // 8.8 MB of PCM
        string zip = Path.Combine(dir, "cap.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            z.CreateEntry("cap.sfc", CompressionLevel.NoCompression).Open().Dispose();
            using (var s = z.CreateEntry("cap.msu", CompressionLevel.NoCompression).Open()) s.Write(new byte[16]);
            using (var s = z.CreateEntry("cap-1.pcm", CompressionLevel.Optimal).Open()) s.Write(PcmBytes(frames, 0, 9000, 50));
            using (var s = z.CreateEntry("cap-2.pcm", CompressionLevel.NoCompression).Open()) s.Write(PcmBytes(frames, 0, 9000, 50));
        }
        var media = SnesMsuMedia.ForZip(zip) ?? throw new InvalidOperationException("no Super NES ROM in the zip");
        var m = Chip(media);
        Select(m, 1);
        Check((m.StatusByte & 0x08) != 0 && !m.TrackOpen, "deflate cap: a deflated track over 8 MiB is refused (the error bit is set)");
        Check(media.Refusal != null && media.Refusal.Contains("store the tracks uncompressed in the zip", StringComparison.Ordinal),
            $"deflate cap: the refusal says to store the tracks uncompressed ({media.Refusal ?? "no reason"})");
        Select(m, 2);
        Check(m.TrackOpen && (m.StatusByte & 0x08) == 0, "deflate cap: a stored track of the same size plays");
        m.Dispose();
    }

    /// <summary>Rewrites a stored zip entry's method to deflate (8): the entry's bytes are then raw deflate data the test wrote.</summary>
    static void MarkDeflated(string zipPath, string entry)
    {
        byte[] z = File.ReadAllBytes(zipPath);
        int hits = 0;
        for (int i = 0; i + 46 <= z.Length; i++)
        {
            if (BitConverter.ToUInt32(z, i) == 0x04034B50) // local header
            {
                int n = BitConverter.ToUInt16(z, i + 26);
                if (Encoding.ASCII.GetString(z, i + 30, n) == entry) { z[i + 8] = 8; hits++; }
            }
            else if (BitConverter.ToUInt32(z, i) == 0x02014B50) // central directory entry
            {
                int n = BitConverter.ToUInt16(z, i + 28);
                if (Encoding.ASCII.GetString(z, i + 46, n) == entry) { z[i + 10] = 8; hits++; }
            }
        }
        if (hits != 2) throw new InvalidOperationException("entry not found in the zip: " + entry);
        File.WriteAllBytes(zipPath, z);
    }

    /// <summary>A deflated track that breaks off mid-file (a valid stored block, then an invalid block type) sets the error bit and
    /// stops; it does not throw out of the frame that reads it.</summary>
    static void DamagedTrack(string dir)
    {
        byte[] pcm = PcmBytes(1000, 0, 9000, 50);
        var raw = new List<byte> { 0x00, 0xA0, 0x0F, 0x5F, 0xF0 }; // a stored block (not the last): LEN 4000, NLEN ~4000
        raw.AddRange(pcm[..4000]);
        raw.Add(0x07); // BFINAL 1, BTYPE 11: an invalid block type, after the stored data
        string zip = Path.Combine(dir, "dmg.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using (var s = z.CreateEntry("dmg.sfc", CompressionLevel.NoCompression).Open()) s.Write(MakeRom());
            using (var s = z.CreateEntry("dmg.msu", CompressionLevel.NoCompression).Open()) s.Write(new byte[16]);
            using (var s = z.CreateEntry("dmg-1.pcm", CompressionLevel.NoCompression).Open()) s.Write(raw.ToArray());
        }
        MarkDeflated(zip, "dmg-1.pcm");
        var snes = new Snes { MsuMedia = SnesMsuMedia.ForZip(zip) };
        snes.Load(MakeRom());
        Check(snes.Msu != null, "damaged track: the game has its chip");
        snes.Msu!.Write(4, 1); snes.Msu.Write(5, 0);
        for (int i = 0; i < 4; i++) snes.RunFrame(); // the track opens
        snes.Msu.Write(7, 0x01);
        bool threw = false;
        string? what = null;
        try { for (int i = 0; i < 60; i++) snes.RunFrame(); }
        catch (Exception e) { threw = true; what = e.GetType().Name + ": " + e.Message; }
        Check(!threw && (snes.Msu.StatusByte & 0x08) != 0 && !snes.Msu.TrackOpen,
            $"damaged track: breaks off, sets the error bit, closes, and RunFrame does not throw ({what ?? "no exception"})");
        snes.Msu.Dispose();
    }
}
