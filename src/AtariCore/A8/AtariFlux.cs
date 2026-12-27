using System.Buffers.Binary;
using NesCore.Media;

namespace AtariCore;

/// <summary>
/// An Atari 810-format disk from its KryoFlux flux dump: each track's flux transitions decoded as FM (single density: a clock
/// pulse at the start of each bit cell, a second pulse in the middle for a 1), the WD1771's address marks found by their missing
/// clock bits (ID mark FEh with clock C7h, data marks FBh / F8h deleted with clock C7h), the ID fields (track, side, sector, size,
/// CRC-16) and the 128-byte sectors checked with the CCITT CRC (FFFFh start, the mark included), as the FD1771 data sheet gives
/// the format. The 810 and 1050 put the complement of each data byte on the disk (their controller's data bus is inverted; a
/// dump's boot sector reads as one only complemented), so the sectors' bytes are complemented back. The result is a track image (.atx) in memory, so the drive reads the disk as it reads any track image: each sector
/// at its angle on the track, a sector that fails its CRC on every turn of the dump as a CRC error, one whose bytes differ from
/// turn to turn as weak, an ID without data as missing data, a deleted data mark as such.
/// <para>A dump from a 96 tpi drive has every 40-track disk track twice (and the half tracks between): each disk track is
/// taken from the dump track whose IDs name it most often.</para>
/// </summary>
public static class AtariFlux
{
    const int Tracks = 40, SectorBytes = 128, PositionsPerTurn = 26042;
    const byte StatusCrc = 0x08, StatusMissing = 0x10, StatusDeleted = 0x20;

    readonly record struct Found(int Number, int Position, byte Status, byte[] Data, int WeakFrom = -1);

    /// <summary>Several dump tracks name the disk track: a zip (or folder) of "NN.S.raw" files is one disk.</summary>
    public static bool LooksLikeDump(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Count(n => KryoFluxStream.IsTrackName(n, out _, out int side) && side == 0) >= 20;
    }

    /// <summary>The .atx image of a dump: (dump track number, side, file bytes) for each track file; null when no track holds
    /// an FM sector (not an 810-format disk).</summary>
    public static byte[]? ToAtx(IEnumerable<(int Track, int Side, byte[] Data)> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        // each disk track: the sectors of the dump track whose IDs name it most often
        var best = new List<Found>?[Tracks];
        var bestCount = new int[Tracks];
        foreach (var (_, side, data) in files)
        {
            if (side != 0) continue; // the 810 reads one side
            var stream = KryoFluxStream.Parse(data);
            var (sectors, track) = DecodeTrack(stream);
            if (track < 0 || track >= Tracks) continue;
            int good = sectors.Count(s => (s.Status & (StatusCrc | StatusMissing)) == 0);
            if (good > bestCount[track] || best[track] == null) { best[track] = sectors; bestCount[track] = good; }
        }
        if (best.All(t => t == null)) return null;
        return WriteAtx(best);
    }

    /// <summary>The sectors of one dump track and the disk track their IDs name (-1: none).</summary>
    static (List<Found>, int) DecodeTrack(KryoFluxStream s)
    {
        var flux = s.Flux;
        if (flux.Length < 1000) return ([], -1);
        // the bits as half cells (a 1 where a flux transition is), the half cell followed as the disk's speed drifts
        var bits = new List<byte>(flux.Length * 2);
        var fluxAt = new int[flux.Length + 1];
        double half = HalfCell(flux), nominal = half;
        for (int i = 0; i < flux.Length; i++)
        {
            fluxAt[i] = bits.Count;
            double x = flux[i];
            int n = (int)Math.Round(x / half);
            if (n < 1) n = 1;
            if (n > 8) n = 8;
            for (int k = 1; k < n; k++) bits.Add(0);
            bits.Add(1);
            if (n <= 2) half = Math.Clamp(half + (x / n - half) * 0.01, nominal * 0.9, nominal * 1.1);
        }
        fluxAt[flux.Length] = bits.Count;
        var idx = s.Index.Select(i => fluxAt[i]).Distinct().OrderBy(v => v).ToArray();
        int turn = idx.Length >= 2 ? (idx[^1] - idx[0]) / (idx.Length - 1) : bits.Count;
        int Position(int bit)
        {
            if (idx.Length == 0 || turn <= 0) return 0;
            long rel = ((long)bit - idx[0]) % turn;
            if (rel < 0) rel += turn;
            return (int)(rel * PositionsPerTurn / turn);
        }

        // the marks: 16 half cells of clock and data bits
        ushort idMark = Pattern(0xC7, 0xFE);
        var dataMarks = new Dictionary<ushort, byte> { [Pattern(0xC7, 0xFB)] = 0xFB, [Pattern(0xC7, 0xF8)] = 0xF8, [Pattern(0xC7, 0xFA)] = 0xFA, [Pattern(0xC7, 0xF9)] = 0xF9 };
        byte ByteAt(int p)
        {
            int v = 0;
            for (int k = 0; k < 8; k++) v = v << 1 | bits[p + 2 * k + 1];
            return (byte)v;
        }
        // each ID with the data that follows it within the gap the 1771 allows (about 30 bytes)
        var reads = new List<(int Number, int Track, int Position, byte Mark, bool Ok, byte[]? Data)>();
        int pendingId = -1, pendingTrack = 0, pendingNumber = 0;
        uint v16 = 0;
        int L = bits.Count;
        for (int i = 0; i < L; i++)
        {
            v16 = (v16 << 1 | bits[i]) & 0xFFFF;
            if (v16 == idMark && i + 1 + 16 * 6 <= L)
            {
                int p = i + 1;
                Span<byte> h = stackalloc byte[7];
                h[0] = 0xFE;
                for (int k = 0; k < 6; k++) h[k + 1] = ByteAt(p + 16 * k);
                if (Crc(h[..5]) == (h[5] << 8 | h[6]))
                {
                    if (pendingId >= 0) reads.Add((pendingNumber, pendingTrack, Position(pendingId), 0, false, null));
                    pendingId = i; pendingTrack = h[1]; pendingNumber = h[3];
                }
                i += 16 * 6;
            }
            else if (pendingId >= 0 && dataMarks.TryGetValue((ushort)v16, out byte mark) && i + 1 + 16 * (SectorBytes + 2) <= L)
            {
                if (i - pendingId > 16 * 48) { reads.Add((pendingNumber, pendingTrack, Position(pendingId), 0, false, null)); pendingId = -1; continue; }
                int p = i + 1;
                var sec = new byte[SectorBytes + 3];
                sec[0] = mark;
                for (int k = 0; k < SectorBytes + 2; k++) sec[k + 1] = ByteAt(p + 16 * k);
                bool ok = Crc(sec.AsSpan(0, SectorBytes + 1)) == (sec[SectorBytes + 1] << 8 | sec[SectorBytes + 2]);
                // the drive's data lines are inverted: the disk holds each byte's complement (the ID fields are not)
                var bytes = sec.AsSpan(1, SectorBytes).ToArray();
                for (int k = 0; k < bytes.Length; k++) bytes[k] = (byte)~bytes[k];
                reads.Add((pendingNumber, pendingTrack, Position(pendingId), mark, ok, bytes));
                pendingId = -1;
                i += 16 * (SectorBytes + 2);
            }
        }
        if (pendingId >= 0) reads.Add((pendingNumber, pendingTrack, Position(pendingId), 0, false, null));
        if (reads.Count == 0) return ([], -1);
        int track = reads.GroupBy(r => r.Track).OrderByDescending(g => g.Count()).First().Key;

        // the turns of the dump read the same sectors again: one sector per number and angle
        var found = new List<Found>();
        foreach (var g in reads.Where(r => r.Track == track).GroupBy(r => r.Number))
        {
            var copies = new List<List<(int Number, int Track, int Position, byte Mark, bool Ok, byte[]? Data)>>();
            foreach (var r in g.OrderBy(r => r.Position))
            {
                var near = copies.FirstOrDefault(c => Distance(c[0].Position, r.Position) < 400);
                if (near != null) near.Add(r); else copies.Add([r]);
            }
            foreach (var c in copies)
            {
                int pos = c[0].Position;
                var good = c.FirstOrDefault(r => r.Ok);
                if (good.Data != null) { found.Add(new Found(g.Key, pos, good.Mark == 0xF8 ? StatusDeleted : (byte)0, good.Data)); continue; }
                var bad = c.Where(r => r.Data != null).ToList();
                if (bad.Count == 0) { found.Add(new Found(g.Key, pos, StatusMissing, new byte[SectorBytes])); continue; }
                found.Add(new Found(g.Key, pos, StatusCrc, bad[0].Data!));
                // weak: the turns read different bytes (kept as the position of the first that differs)
                int from = SectorBytes;
                foreach (var o in bad.Skip(1))
                    for (int k = 0; k < SectorBytes; k++)
                        if (o.Data![k] != bad[0].Data![k]) { from = Math.Min(from, k); break; }
                if (from < SectorBytes) found[^1] = found[^1] with { WeakFrom = from };
            }
        }
        found.Sort((a, b) => a.Position.CompareTo(b.Position));
        return (found, track);
    }

    static int Distance(int a, int b)
    {
        int d = Math.Abs(a - b) % PositionsPerTurn;
        return Math.Min(d, PositionsPerTurn - d);
    }

    /// <summary>The half cell: the mean of the short intervals (data 1s and clocks), the shortest group of the track's
    /// intervals.</summary>
    static double HalfCell(int[] flux)
    {
        int n = Math.Min(flux.Length, 20000);
        var sample = flux.AsSpan(0, n).ToArray();
        Array.Sort(sample);
        double p10 = sample[n / 10], p90 = sample[n * 9 / 10];
        if (p90 < p10 * 1.6) return sample.Average(); // one length only (a track of 1s)
        double sum = 0; int count = 0;
        foreach (int x in sample) if (x < p10 * 1.5) { sum += x; count++; }
        return count > 0 ? sum / count : p10;
    }

    static ushort Pattern(byte clock, byte data)
    {
        int v = 0;
        for (int i = 7; i >= 0; i--) v = v << 2 | (clock >> i & 1) << 1 | (data >> i & 1);
        return (ushort)v;
    }

    static int Crc(ReadOnlySpan<byte> bytes)
    {
        int crc = 0xFFFF;
        foreach (byte b in bytes)
        {
            crc ^= b << 8;
            for (int k = 0; k < 8; k++) crc = (crc & 0x8000) != 0 ? (crc << 1 ^ 0x1021) & 0xFFFF : crc << 1 & 0xFFFF;
        }
        return crc;
    }

    /// <summary>The track image: the header, then per track a record of its sector list, its sectors' bytes and any weak
    /// sectors (the layout <see cref="AtxDisk"/> reads).</summary>
    static byte[] WriteAtx(List<Found>?[] tracks)
    {
        var ms = new MemoryStream();
        var header = new byte[48];
        "AT8X"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(4), 1); // version
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(6), 1);
        header[18] = 0; // single density
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(28), 48);
        ms.Write(header);
        for (int t = 0; t < Tracks; t++)
        {
            var list = tracks[t] ?? [];
            var weak = list.Select((s, i) => (s, i)).Where(p => p.s.WeakFrom >= 0).ToList();
            int listLen = 8 + 8 * list.Count, dataLen = 8 + SectorBytes * list.Count, weakLen = 8 * weak.Count;
            int recLen = 32 + listLen + dataLen + weakLen + 8;
            var rec = new byte[recLen];
            BinaryPrimitives.WriteUInt32LittleEndian(rec, (uint)recLen);
            rec[8] = (byte)t;
            BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(10), (ushort)list.Count);
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(20), 32);
            int q = 32;
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(q), (uint)listLen);
            rec[q + 4] = 1; // sector list
            int dataAt = q + listLen;
            for (int i = 0; i < list.Count; i++)
            {
                int e = q + 8 + i * 8;
                rec[e] = (byte)list[i].Number;
                rec[e + 1] = list[i].Status;
                BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(e + 2), (ushort)list[i].Position);
                BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(e + 4), (uint)(dataAt + 8 + i * SectorBytes));
            }
            BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(dataAt), (uint)dataLen);
            rec[dataAt + 4] = 0; // sector data
            for (int i = 0; i < list.Count; i++) list[i].Data.CopyTo(rec, dataAt + 8 + i * SectorBytes);
            int w = dataAt + dataLen;
            foreach (var (s, i) in weak)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(rec.AsSpan(w), 8);
                rec[w + 4] = 0x10;
                rec[w + 5] = (byte)i;
                BinaryPrimitives.WriteUInt16LittleEndian(rec.AsSpan(w + 6), (ushort)s.WeakFrom);
                w += 8;
            }
            // the terminating chunk (length 0) is already zero
            ms.Write(rec);
        }
        var atx = ms.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(atx.AsSpan(32), (uint)atx.Length);
        return atx;
    }
}
