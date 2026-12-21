using NesCore.Media;

namespace CommodoreCore;

/// <summary>What a <see cref="GcrDisk"/> was made from (and where the drive's writes go back to).</summary>
public enum GcrSource : byte
{
    /// <summary>A D64 sector image: tracks are made from its sectors; writes are decoded back into sectors.</summary>
    D64,
    /// <summary>A G64 track image: the tracks themselves; writes go back into the track data.</summary>
    G64,
    /// <summary>An nibtools "MNIB-1541-RAW" dump: one revolution of each track is cut from the raw read; writes go back into
    /// the track's slot.</summary>
    Nib,
}

/// <summary>
/// A 1541 disk as the drive's head sees it: one GCR bit stream per half track (track 1.0 is half track 2, track 1.5 half track
/// 3, up to 42.5 = 85, the G64 numbering), each one revolution long, with the speed zone it was written in. Made from a D64
/// (<see cref="FromD64"/>: the 1541's own format layout), a G64 (<see cref="FromG64"/>) or a NIB raw dump (<see cref="FromNib"/>),
/// and turned back into sectors (<see cref="DecodeTrack"/>, <see cref="ToD64"/>) for the drive's writes to a D64 and for the
/// virtual drive reading a track image. Formats: docs/cleanroom/COMMODORE-DRIVE.md.
/// </summary>
public sealed class GcrDisk
{
    /// <summary>Half tracks held: 2 (track 1) to 85 (track 42.5).</summary>
    public const int FirstHalfTrack = 2, LastHalfTrack = 85, Count = LastHalfTrack - FirstHalfTrack + 1;

    readonly byte[]?[] _tracks = new byte[Count][];
    readonly byte[] _zones = new byte[Count];
    // where each half track lives in the source file (G64: the track's length word; NIB: its 8 KB slot), -1 = nowhere
    readonly int[] _fileOffset = new int[Count];

    GcrDisk(GcrSource source)
    {
        Source = source;
        Array.Fill(_fileOffset, -1);
    }

    /// <summary>The format the disk came from.</summary>
    public GcrSource Source { get; }

    /// <summary>The D64's track count (35, 40 or 42) when made from a D64; 0 otherwise.</summary>
    public int D64Tracks { get; private set; }

    /// <summary>The GCR bytes of a half track (one revolution), or null when nothing was written there (no flux).</summary>
    public byte[]? Track(int halfTrack) => (uint)(halfTrack - FirstHalfTrack) < Count ? _tracks[halfTrack - FirstHalfTrack] : null;

    /// <summary>The speed zone (0-3) a half track was written in.</summary>
    public int Zone(int halfTrack) => (uint)(halfTrack - FirstHalfTrack) < Count ? _zones[halfTrack - FirstHalfTrack] : 0;

    /// <summary>Puts a track (the drive wrote a half track that held nothing).</summary>
    public void SetTrack(int halfTrack, byte[] gcr, int zone)
    {
        ArgumentNullException.ThrowIfNull(gcr);
        if ((uint)(halfTrack - FirstHalfTrack) >= Count) return;
        _tracks[halfTrack - FirstHalfTrack] = gcr;
        _zones[halfTrack - FirstHalfTrack] = (byte)(zone & 3);
    }

    /// <summary>Whole tracks that hold data.</summary>
    public int TrackCount
    {
        get
        {
            int n = 0;
            for (int h = FirstHalfTrack; h <= LastHalfTrack; h += 2) if (Track(h) != null) n++;
            return n;
        }
    }

    /// <summary>Reads a disk image by its content (G64 and NIB by their signatures, D64 by its size).</summary>
    public static GcrDisk Load(ReadOnlySpan<byte> data)
    {
        if (IsG64(data)) return FromG64(data);
        if (IsNib(data)) return FromNib(data);
        return FromD64(data);
    }

    /// <summary>The image starts with the G64 signature.</summary>
    public static bool IsG64(ReadOnlySpan<byte> data) => data.StartsWith("GCR-1541"u8);

    /// <summary>The image starts with the nibtools raw signature.</summary>
    public static bool IsNib(ReadOnlySpan<byte> data) => data.StartsWith("MNIB-1541-RAW"u8);

    // ---------------------------------------------------------------- D64

    /// <summary>Formats a D64's sectors onto GCR tracks the way the 1541 lays them out (sectors in order, 5-byte syncs, a
    /// 9-byte header gap and the rest of the track spread as gaps after the data blocks), the disk ID taken from the BAM (track
    /// 18 sector 0, bytes A2h-A3h), and the error bytes, when present, turned into the damage they describe.</summary>
    public static GcrDisk FromD64(ReadOnlySpan<byte> d64)
    {
        int tracks = D64Format.CheckedTracks(d64.Length, out bool errors);
        var disk = new GcrDisk(GcrSource.D64) { D64Tracks = tracks };
        int bam = D64Format.Offset(18, 0);
        byte id1 = d64[bam + 0xA2], id2 = d64[bam + 0xA3];
        int errBase = D64Format.SectorCount(tracks) * D64Format.SectorSize;
        for (int t = 1; t <= tracks; t++)
        {
            int zone = Gcr.Zone(t);
            disk.SetTrack(t * 2, EncodeTrack(t, d64, errors ? d64[errBase..] : default, id1, id2), zone);
        }
        return disk;
    }

    /// <summary>One track in the 1541's layout (see <see cref="FromD64"/>); <paramref name="errorBytes"/> is the image's error
    /// table (one byte per sector of the disk) or empty.</summary>
    public static byte[] EncodeTrack(int track, ReadOnlySpan<byte> d64, ReadOnlySpan<byte> errorBytes, byte id1, byte id2)
    {
        int n = D64Format.SectorsPerTrack(track), cap = Gcr.TrackCapacity[Gcr.Zone(track)];
        const int sectorBytes = 2 * Gcr.SyncBytes + Gcr.HeaderGcrBytes + Gcr.HeaderGap + Gcr.DataGcrBytes;
        int gap = (cap - n * sectorBytes) / n;
        var gcr = new byte[cap];
        Array.Fill(gcr, (byte)0x55);
        Span<byte> header = stackalloc byte[8];
        Span<byte> data = stackalloc byte[260];
        int first = D64Format.FirstSector(track), pos = 0;
        for (int s = 0; s < n; s++)
        {
            int err = errorBytes.Length > first + s ? errorBytes[first + s] : 1;
            byte sync = err == 3 ? (byte)0x55 : (byte)0xFF; // 21: no sync mark on the track
            gcr.AsSpan(pos, Gcr.SyncBytes).Fill(sync);
            pos += Gcr.SyncBytes;
            Gcr.HeaderBlock(header, track, s, err == 0x0B ? (byte)~id1 : id1, id2);
            if (err == 2) header[0] = 0; // 20: header block not found
            if (err == 9) header[1] ^= 0xFF; // 27: header checksum
            Gcr.Encode(header, gcr.AsSpan(pos, Gcr.HeaderGcrBytes));
            pos += Gcr.HeaderGcrBytes + Gcr.HeaderGap;
            gcr.AsSpan(pos, Gcr.SyncBytes).Fill(sync);
            pos += Gcr.SyncBytes;
            Gcr.DataBlock(data, d64.Slice((first + s) * D64Format.SectorSize, D64Format.SectorSize));
            if (err == 4) data[0] = 0; // 22: data block not found
            if (err == 5) data[257] ^= 0xFF; // 23: data checksum
            Gcr.Encode(data, gcr.AsSpan(pos, Gcr.DataGcrBytes));
            pos += Gcr.DataGcrBytes + gap;
        }
        return gcr;
    }

    /// <summary>Decodes the sectors of one revolution of a track: every header block (08h, good checksum, this track, sector in
    /// range) followed by a data block (07h, good checksum) gives a sector. <paramref name="sectors"/> holds 256 bytes per sector
    /// of the track; <paramref name="found"/> is set for each sector decoded (sectors already marked found are kept). Returns how
    /// many sectors were found by this call. The stream is read twice round so blocks that cross the end of the buffer count.</summary>
    public static int DecodeTrack(ReadOnlySpan<byte> gcr, int track, Span<byte> sectors, Span<bool> found)
    {
        long bits = (long)gcr.Length * 8;
        int n = D64Format.SectorsPerTrack(track);
        if (bits == 0 || n == 0) return 0;
        Span<byte> raw = stackalloc byte[Gcr.DataGcrBytes];
        Span<byte> plain = stackalloc byte[260];
        int ones = 0, pending = -1, got = 0;
        for (long i = 0; i < bits * 2; i++)
        {
            long p = i % bits;
            if ((gcr[(int)(p >> 3)] >> (7 - (int)(p & 7)) & 1) != 0) { ones++; continue; }
            bool syncEnd = ones >= 10;
            ones = 0;
            if (!syncEnd) continue;
            ReadBits(gcr, p, raw[..5]);
            Gcr.DecodeGroup(raw[..5], plain[..4]);
            if (plain[0] == 0x08)
            {
                pending = -1;
                ReadBits(gcr, p, raw[..Gcr.HeaderGcrBytes]);
                if (!Gcr.Decode(raw[..Gcr.HeaderGcrBytes], plain[..8])) continue;
                if ((plain[1] ^ plain[2] ^ plain[3] ^ plain[4] ^ plain[5]) != 0 || plain[3] != track || plain[2] >= n) continue;
                pending = plain[2];
            }
            else if (plain[0] == 0x07 && pending >= 0)
            {
                int s = pending;
                pending = -1;
                if (found[s]) continue;
                ReadBits(gcr, p, raw);
                if (!Gcr.Decode(raw, plain)) continue;
                byte sum = 0;
                for (int k = 1; k <= 256; k++) sum ^= plain[k];
                if (sum != plain[257]) continue;
                plain.Slice(1, 256).CopyTo(sectors.Slice(s * 256, 256));
                found[s] = true;
                got++;
            }
            else pending = -1;
        }
        return got;
    }

    /// <summary>Reads whole bytes from a circular bit stream starting at bit <paramref name="bit"/>.</summary>
    static void ReadBits(ReadOnlySpan<byte> gcr, long bit, Span<byte> dest)
    {
        long bits = (long)gcr.Length * 8;
        for (int b = 0; b < dest.Length; b++)
        {
            int v = 0;
            for (int k = 0; k < 8; k++)
            {
                long p = (bit + b * 8 + k) % bits;
                v = v << 1 | (gcr[(int)(p >> 3)] >> (7 - (int)(p & 7)) & 1);
            }
            dest[b] = (byte)v;
        }
    }

    /// <summary>The disk's sectors as a D64 of <paramref name="tracks"/> tracks (sectors that do not decode are left zero);
    /// <paramref name="sectorsFound"/> counts those that did.</summary>
    public byte[] ToD64(int tracks, out int sectorsFound)
    {
        var d64 = new byte[D64Format.SectorCount(tracks) * D64Format.SectorSize];
        var found = new bool[21];
        sectorsFound = 0;
        for (int t = 1; t <= tracks; t++)
        {
            if (Track(t * 2) is not { } gcr) continue;
            int n = D64Format.SectorsPerTrack(t);
            Array.Clear(found);
            sectorsFound += DecodeTrack(gcr, t, d64.AsSpan(D64Format.FirstSector(t) * 256, n * 256), found);
        }
        return d64;
    }

    // ---------------------------------------------------------------- G64

    /// <summary>Reads a G64: "GCR-1541", version 0, the number of half-track entries, the largest track size (u16), then a
    /// 32-bit file offset per half track (0 = none) and a 32-bit speed per half track (0-3, or the offset of a per-byte speed
    /// map, of which the first byte's zone is used). Each track is a u16 length and that many GCR bytes.</summary>
    public static GcrDisk FromG64(ReadOnlySpan<byte> g64)
    {
        if (!IsG64(g64) || g64.Length < 12) throw new InvalidDataException("Not a G64 disk image (no GCR-1541 signature)");
        int entries = g64[9];
        if (12L + entries * 8L > g64.Length) throw new InvalidDataException("G64 image is cut short (track table)");
        var disk = new GcrDisk(GcrSource.G64);
        for (int i = 0; i < entries && i < Count; i++)
        {
            long off = BitConverter.ToUInt32(g64.Slice(12 + i * 4, 4));
            long speed = BitConverter.ToUInt32(g64.Slice(12 + entries * 4 + i * 4, 4));
            if (off == 0) continue;
            if (off + 2 > g64.Length) throw new InvalidDataException($"G64 image: half track {i + 2} lies outside the file");
            int len = g64[(int)off] | g64[(int)off + 1] << 8;
            if (len == 0) continue;
            if (len > Gcr.MaxTrackBytes || off + 2 + len > g64.Length) throw new InvalidDataException($"G64 image: half track {i + 2} is damaged ({len} bytes)");
            int zone = speed <= 3 ? (int)speed : speed < g64.Length ? g64[(int)speed] >> 6 & 3 : Gcr.Zone(i / 2 + 1);
            disk.SetTrack(i + FirstHalfTrack, g64.Slice((int)off + 2, len).ToArray(), zone);
            disk._fileOffset[i] = (int)off;
        }
        return disk;
    }

    /// <summary>Writes the disk as a G64 (84 half-track entries, tracks padded to 7928 bytes or the longest track).</summary>
    public byte[] ToG64()
    {
        const int entries = 84;
        int max = 7928;
        foreach (var t in _tracks) if (t != null) max = Math.Max(max, t.Length);
        int present = 0;
        for (int i = 0; i < entries; i++) if (_tracks[i] != null) present++;
        int header = 12 + entries * 8;
        var g = new byte[header + present * (max + 2)];
        "GCR-1541"u8.CopyTo(g);
        g[8] = 0; g[9] = entries; g[10] = (byte)max; g[11] = (byte)(max >> 8);
        int pos = header;
        for (int i = 0; i < entries; i++)
        {
            BitConverter.TryWriteBytes(g.AsSpan(12 + entries * 4 + i * 4, 4), (uint)_zones[i]);
            if (_tracks[i] is not { } t) continue;
            BitConverter.TryWriteBytes(g.AsSpan(12 + i * 4, 4), (uint)pos);
            g[pos] = (byte)t.Length; g[pos + 1] = (byte)(t.Length >> 8);
            t.CopyTo(g, pos + 2);
            pos += max + 2;
        }
        return g;
    }

    // ---------------------------------------------------------------- NIB

    const int NibHeader = 0x100, NibTrack = 0x2000;

    /// <summary>Reads an nibtools raw dump: "MNIB-1541-RAW", a version byte, then from 10h pairs of (half track, density and
    /// flags) ending at a zero half track, and from 100h one 8 KB raw read per entry. The drive's hardware re-aligns its bytes
    /// at every sync mark, so a read is byte-aligned after each sync; each read holds more than one revolution, so one revolution
    /// is cut out: from the first sector header after a sync to where the same bytes come round again (<see cref="FindRevolution"/>).</summary>
    public static GcrDisk FromNib(ReadOnlySpan<byte> nib)
    {
        if (!IsNib(nib) || nib.Length < NibHeader) throw new InvalidDataException("Not a NIB disk dump (no MNIB-1541-RAW signature)");
        var disk = new GcrDisk(GcrSource.Nib);
        for (int e = 0; 0x10 + e * 2 + 1 < NibHeader; e++)
        {
            int half = nib[0x10 + e * 2], density = nib[0x11 + e * 2] & 3;
            if (half == 0) break;
            long off = NibHeader + (long)e * NibTrack;
            if (off + NibTrack > nib.Length) throw new InvalidDataException($"NIB dump is cut short (track entry {e + 1})");
            if (half < FirstHalfTrack || half > LastHalfTrack) continue;
            var raw = nib.Slice((int)off, NibTrack);
            disk.SetTrack(half, FindRevolution(raw, density), density);
            disk._fileOffset[half - FirstHalfTrack] = (int)off;
        }
        return disk;
    }

    /// <summary>One revolution out of a raw read longer than a revolution: starting after the first sync mark that is followed by
    /// a sector header (or any block when there is none), the shortest distance within ±8 % of the zone's nominal length at which
    /// the next 64 bytes repeat. A read with no sync (an unformatted or "killer" track) gives the nominal length from the start.</summary>
    public static byte[] FindRevolution(ReadOnlySpan<byte> raw, int density)
    {
        int nominal = Gcr.TrackCapacity[density & 3];
        int lo = nominal * 92 / 100, hi = Math.Min(raw.Length, nominal * 108 / 100);
        const int window = 64;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i + lo + window <= raw.Length; i++)
            {
                // a block right at the start counts too (a track this class wrote back starts at its first header)
                bool afterSync = i < 2 ? i == 0 && pass == 0 : raw[i - 1] == 0xFF && raw[i - 2] == 0xFF;
                if (!afterSync || raw[i] == 0xFF) continue;
                if (pass == 0 && raw[i] != 0x52) continue; // GCR of a header block starts 52h (0 = 01010, 8 = 01001)
                int len = MatchLength(raw, i, lo, hi, window);
                if (len > 0) return raw.Slice(i, len).ToArray();
            }
        }
        return raw[..Math.Min(raw.Length, nominal)].ToArray();
    }

    static int MatchLength(ReadOnlySpan<byte> raw, int at, int lo, int hi, int window)
    {
        var w = raw.Slice(at, window);
        int best = 0, bestDistance = int.MaxValue, mid = (lo + hi) / 2;
        for (int len = lo; len <= hi && at + len + window <= raw.Length; len++)
        {
            if (!raw.Slice(at + len, window).SequenceEqual(w)) continue;
            int d = Math.Abs(len - mid);
            if (d < bestDistance) { best = len; bestDistance = d; }
        }
        return best;
    }

    // ---------------------------------------------------------------- writing back

    /// <summary>Puts a half track the drive wrote back into the image through <see cref="MediaImage.Write(int, byte)"/> (so it
    /// lands in the overlay): a D64 gets the sectors that decode cleanly; a G64 the track bytes in place (when the image had that
    /// track; a track the image did not have is kept only in memory); a NIB the track repeated through its 8 KB slot. The
    /// in-memory track is replaced by <paramref name="gcr"/> as well. Returns the sectors (D64) or bytes written.</summary>
    public int WriteBack(int halfTrack, ReadOnlySpan<byte> gcr, MediaImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        int i = halfTrack - FirstHalfTrack;
        if ((uint)i >= Count || gcr.IsEmpty) return 0;
        if (_tracks[i] is { } cur && cur.Length == gcr.Length) gcr.CopyTo(cur);
        else _tracks[i] = gcr.ToArray();
        switch (Source)
        {
            case GcrSource.D64:
            {
                if ((halfTrack & 1) != 0) return 0;
                int track = halfTrack / 2;
                if (track > D64Tracks) return 0;
                int n = D64Format.SectorsPerTrack(track);
                Span<byte> sectors = stackalloc byte[21 * 256];
                Span<bool> found = stackalloc bool[21];
                found.Clear();
                DecodeTrack(gcr, track, sectors, found);
                int written = 0, first = D64Format.FirstSector(track) * 256;
                for (int s = 0; s < n; s++)
                {
                    if (!found[s]) continue;
                    image.Write(first + s * 256, sectors.Slice(s * 256, 256));
                    written++;
                }
                return written;
            }
            case GcrSource.G64:
            {
                int off = _fileOffset[i];
                if (off < 0 || off + 2 > image.Length) return 0;
                int len = image.Data[off] | image.Data[off + 1] << 8;
                int n = Math.Min(len, gcr.Length);
                if (off + 2 + n > image.Length) return 0;
                image.Write(off + 2, gcr[..n]);
                return n;
            }
            default:
            {
                int off = _fileOffset[i];
                if (off < 0 || off + NibTrack > image.Length) return 0;
                for (int k = 0; k < NibTrack; k += gcr.Length) image.Write(off + k, gcr[..Math.Min(gcr.Length, NibTrack - k)]);
                return NibTrack;
            }
        }
    }
}
