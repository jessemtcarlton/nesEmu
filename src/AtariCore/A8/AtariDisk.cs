using System.Buffers.Binary;
using NesCore.Media;

namespace AtariCore;

/// <summary>What a sector read gives: the bytes (zero-filled when the sector has none), and the floppy controller's status
/// bits (0 = good; 08h CRC error, 10h record not found, 04h lost data, 20h deleted mark), as the drive reports them inverted in its
/// status command; <paramref name="Wait"/>: CPU cycles from the read's start until the sector has passed the head (the seek and
/// the turn of the disk; 0 where the image does not say where its sectors are).</summary>
public readonly record struct SectorRead(bool Ok, byte Fdc, int Wait = 0);

/// <summary>
/// A disk in an Atari SIO drive, over the bytes of a <see cref="MediaImage"/>: plain sector images (.atr) and track images
/// (.atx). The machine reads and writes sectors by number (1-based); writes go through <see cref="MediaImage.Write(int, byte)"/> (the write
/// overlay, never the user's file).
/// <para>.atr (the "SIO2PC" format): a 16-byte header (0296h, size in 16-byte paragraphs, the sector size, the size's high
/// word), then the sectors in order. On a 256-byte-sector disk the first three sectors are 128 bytes (the boot sectors, which
/// the drive always sends single), unless the file's length says all sectors are stored full.</para>
/// <para>.atx (the A8 preservation format, the "AT8X" header): track records, each with a sector list (number, controller
/// status, angular position, where its 128 bytes are) and the data. A track may hold a sector number twice (the copy under the
/// head is read: <see cref="AtxDisk"/> rotates through them) or not at all (record not found), and a sector may be weak (some
/// bytes read differently each time). Copy-protected games check exactly these.</para>
/// </summary>
public abstract class AtariDisk
{
    public abstract int SectorCount { get; }
    /// <summary>Bytes per sector after the boot sectors (128 or 256).</summary>
    public abstract int SectorSize { get; }
    public int SizeOf(int sector) => sector <= 3 ? 128 : SectorSize;
    public abstract bool Writable { get; }
    /// <summary>Reads a sector into <paramref name="into"/> (its length = the sector's size).</summary>
    public abstract SectorRead Read(int sector, Span<byte> into, long cycle);
    public abstract bool Write(int sector, ReadOnlySpan<byte> data);

    /// <summary>The disk the image holds, or null when it is not one (an unknown format).</summary>
    public static AtariDisk? Open(MediaImage image)
    {
        ArgumentNullException.ThrowIfNull(image);
        var d = image.Data;
        if (d.Length >= 16 && d[0] == 0x96 && d[1] == 0x02) return new AtrDisk(image);
        if (d.Length >= 48 && d[0] == 'A' && d[1] == 'T' && d[2] == '8' && d[3] == 'X') return AtxDisk.Parse(image);
        return null;
    }
}

/// <summary>A plain sector image (.atr).</summary>
public sealed class AtrDisk : AtariDisk
{
    readonly MediaImage _image;
    readonly int _size, _count;
    readonly bool _fullBoot;

    public AtrDisk(MediaImage image)
    {
        _image = image;
        var d = image.Data;
        int sz = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(4));
        _size = sz is 256 or 512 ? sz : 128;
        int bytes = d.Length - 16;
        if (_size == 128) _count = bytes / 128;
        else
        {
            _fullBoot = (bytes - 384) % _size != 0 && bytes % _size == 0;
            _count = _fullBoot ? bytes / _size : (bytes - 384) / _size + 3;
        }
        _count = Math.Max(0, _count);
    }

    public override int SectorCount => _count;
    public override int SectorSize => _size;
    public override bool Writable => true;

    int Offset(int sector)
    {
        if (_size == 128 || _fullBoot) return 16 + (sector - 1) * _size;
        return sector <= 3 ? 16 + (sector - 1) * 128 : 16 + 384 + (sector - 4) * _size;
    }

    public override SectorRead Read(int sector, Span<byte> into, long cycle)
    {
        into.Clear();
        if (sector < 1 || sector > _count) return new(false, 0x10);
        int o = Offset(sector), n = Math.Min(into.Length, Math.Max(0, _image.Data.Length - o));
        if (n > 0) _image.Data.AsSpan(o, n).CopyTo(into);
        return new(true, 0);
    }

    public override bool Write(int sector, ReadOnlySpan<byte> data)
    {
        if (sector < 1 || sector > _count) return false;
        int o = Offset(sector);
        for (int i = 0; i < data.Length && o + i < _image.Data.Length; i++) _image.Write(o + i, data[i]);
        return true;
    }
}

/// <summary>A track image (.atx): read-only here (writing protected disks would need the track layout rewritten).</summary>
public sealed class AtxDisk : AtariDisk
{
    readonly record struct Sector(int Number, byte Status, int Position, int Offset, int WeakFrom);

    // the image, not its array: the image makes its working copy at the first write (a hold on the array would not see it)
    readonly MediaImage _image;
    readonly List<Sector>[] _tracks;
    readonly int _size, _spt;
    /// <summary>A disk turns 4.8 times a second: a 288 rpm drive makes one turn in about 372,870 CPU cycles; positions are in
    /// 8 µs units (26,042 a turn), so the copy of a sector that comes under the head first is read.</summary>
    const double CyclesPerTurn = 1789773.0 * 60 / 288;
    const int PositionsPerTurn = 26042;
    /// <summary>The 810's timing as the Altirra Hardware Reference Manual gives it (chapter 10, "Ideal 810 sector read timing"
    /// and the 810's seek): the command frame, the acknowledgement and the firmware take 6.44 ms before the controller looks for
    /// the sector; reading it takes 9.66 ms; a seek 5.3 ms a track and 10 ms to settle (CPU cycles at 1.79 MHz).</summary>
    public const int ToControllerCycles = 11526, ReadSectorCycles = 17289, StepCycles = 9486, SettleCycles = 17898;

    /// <summary>The track the head is over (machine state: the caller saves it with its own).</summary>
    public int HeadTrack;

    AtxDisk(MediaImage image, List<Sector>[] tracks, int size, int spt)
    {
        _image = image;
        _tracks = tracks;
        _size = size;
        _spt = spt;
    }

    public static AtxDisk? Parse(MediaImage image)
    {
        var d = image.Data;
        int density = d[18];
        int size = density == 2 ? 256 : 128;
        int perTrack = density switch { 1 => 26, 2 => 18, _ => 18 };
        var tracks = new List<Sector>[40];
        for (int i = 0; i < tracks.Length; i++) tracks[i] = [];
        long p = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(28));
        if (p < 48) p = 48;
        int guard = 0;
        while (p + 8 <= d.Length && ++guard < 4096)
        {
            uint len = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan((int)p));
            ushort type = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan((int)p + 4));
            if (len < 8 || p + len > d.Length) break;
            if (type == 0 && len >= 32)
            {
                int rec = (int)p;
                int track = d[rec + 8];
                int count = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(rec + 10));
                long q = rec + BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(rec + 20));
                var list = new List<Sector>();
                var weak = new Dictionary<int, int>();
                int cguard = 0;
                while (q + 8 <= rec + len && ++cguard < 1024)
                {
                    uint clen = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan((int)q));
                    if (clen == 0 || q + clen > rec + len) break;
                    byte ctype = d[(int)q + 4];
                    int index = d[(int)q + 5];
                    int hdata = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan((int)q + 6));
                    if (ctype == 1)
                        for (int i = 0; i < count && q + 8 + i * 8 + 8 <= q + clen; i++)
                        {
                            int e = (int)q + 8 + i * 8;
                            // the offset is a 32-bit field from the file: summed in long, a sector whose bytes are not
                            // all in the file is a record not found (a crafted field must not reach the slice in Read)
                            long off = rec + (long)BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(e + 4));
                            byte status = d[e + 1];
                            if (off < 0 || off + size > d.Length) { status |= 0x10; off = 0; }
                            list.Add(new Sector(d[e], status, BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(e + 2)),
                                (int)off, -1));
                        }
                    else if (ctype == 0x10) weak[index] = hdata;
                    q += clen;
                }
                foreach (var (i, from) in weak)
                    if (i < list.Count) list[i] = list[i] with { WeakFrom = from };
                if (track < tracks.Length) tracks[track] = list;
            }
            p += len;
        }
        return new AtxDisk(image, tracks, size, perTrack);
    }

    public override int SectorCount => 40 * _spt;
    public override int SectorSize => _size;
    public override bool Writable => false;

    public override SectorRead Read(int sector, Span<byte> into, long cycle)
    {
        into.Clear();
        int spt = _spt;
        if (sector < 1 || sector > SectorCount) return new(false, 0x10);
        int track = (sector - 1) / spt, number = (sector - 1) % spt + 1;
        int seek = track == HeadTrack ? 0 : Math.Abs(track - HeadTrack) * StepCycles + SettleCycles;
        HeadTrack = track;
        // the copy that comes under the head first from where the disk is once the head is there (the first of equals, as the
        // list order gives; loops, not LINQ: a read runs many times a frame and the allocations showed in consolebench)
        long start = cycle + ToControllerCycles + seek;
        int now = (int)(start % (long)CyclesPerTurn * PositionsPerTurn / (long)CyclesPerTurn);
        Sector? best = null;
        int bestAhead = 0;
        foreach (var c in _tracks[track])
        {
            if (c.Number != number) continue;
            int ahead = (c.Position - now + PositionsPerTurn) % PositionsPerTurn;
            if (best == null || ahead < bestAhead) { best = c; bestAhead = ahead; }
        }
        // not there: the controller gives up after looking for it for two turns
        if (best == null) return new(false, 0x10, ToControllerCycles + seek + (int)(2 * CyclesPerTurn));
        var s = best.Value;
        int wait = ToControllerCycles + seek + (int)((long)((s.Position - now + PositionsPerTurn) % PositionsPerTurn) * (long)CyclesPerTurn / PositionsPerTurn) + ReadSectorCycles;
        var data = _image.Data;
        if ((s.Status & 0x10) != 0 || s.Offset < 0 || s.Offset > data.Length) return new(false, (byte)(s.Status | 0x10), wait);
        int n = Math.Min(into.Length, Math.Max(0, data.Length - s.Offset));
        if (n > 0) data.AsSpan(s.Offset, n).CopyTo(into);
        if (s.WeakFrom >= 0)
        {
            // weak bytes read differently each time: made from the time of the read, so a replay reads the same
            uint seed = (uint)cycle ^ (uint)(cycle >> 32) ^ 0x9E3779B9u;
            for (int i = s.WeakFrom; i < into.Length; i++)
            {
                seed = seed * 1103515245 + 12345;
                into[i] = (byte)(seed >> 16);
            }
        }
        return new((s.Status & 0x1C) == 0, s.Status, wait);
    }

    public override bool Write(int sector, ReadOnlySpan<byte> data) => false;
}

/// <summary>An Atari binary load file (.xex, DOS 2's "binary file"): segments of FFFFh (optional after the first), start,
/// end, bytes. Writing 2E2h-2E3h (INITAD) asks for a call after the segment; 2E0h-2E1h (RUNAD) is where the program starts.</summary>
public static class AtariXex
{
    public readonly record struct Segment(int Start, int End, int Offset);

    public static bool LooksLike(ReadOnlySpan<byte> d) => d.Length >= 7 && d[0] == 0xFF && d[1] == 0xFF;

    /// <summary>The segments, in order; a damaged tail is ignored (as DOS stops at it).</summary>
    public static List<Segment> Segments(byte[] d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var list = new List<Segment>();
        int p = 0;
        while (p + 4 <= d.Length)
        {
            int a = d[p] | d[p + 1] << 8;
            if (a == 0xFFFF) { p += 2; if (p + 4 > d.Length) break; a = d[p] | d[p + 1] << 8; }
            int e = d[p + 2] | d[p + 3] << 8;
            p += 4;
            if (e < a) break;
            int n = e - a + 1;
            if (p + n > d.Length) n = d.Length - p;
            if (n <= 0) break;
            list.Add(new Segment(a, a + n - 1, p));
            p += n;
        }
        return list;
    }
}

/// <summary>A cassette image (.cas): "FUJI" header chunk, then "baud" and "data" chunks (4-byte name, 2-byte length, 2-byte
/// aux: the gap before the record in ms), each data chunk one tape record: 55h 55h, the control byte (FCh full, FAh partial: the
/// count in the last data byte, FEh end of file), 128 data bytes and the checksum.</summary>
public static class AtariCas
{
    public static bool LooksLike(ReadOnlySpan<byte> d) => d.Length >= 8 && d[0] == 'F' && d[1] == 'U' && d[2] == 'J' && d[3] == 'I';

    /// <summary>The records' bytes (each as on tape, sync bytes and checksum included).</summary>
    public static List<byte[]> Records(byte[] d)
    {
        ArgumentNullException.ThrowIfNull(d);
        var list = new List<byte[]>();
        int p = 0;
        while (p + 8 <= d.Length)
        {
            int len = d[p + 4] | d[p + 5] << 8;
            bool data = d[p] == 'd' && d[p + 1] == 'a' && d[p + 2] == 't' && d[p + 3] == 'a';
            if (p + 8 + len > d.Length) break;
            if (data && len > 0) list.Add(d.AsSpan(p + 8, len).ToArray());
            p += 8 + len;
        }
        return list;
    }
}
