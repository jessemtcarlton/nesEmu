using NesCore.Media;

namespace CommodoreCore;

/// <summary>
/// The CBM DOS file system of a 1541, 1571 or 1581 disk, over its sector image (.d64, .d71, .d81; <see cref="CbmGeometry"/>)
/// held in a <see cref="MediaImage"/> (every change goes through <see cref="MediaImage.Write(int, ReadOnlySpan{byte})"/>, so it
/// lands in the image's overlay and the user's file is never written). The directory track (18, or 40 on the 1581) holds the
/// header (disk name and ID), the BAM (block availability map: per track a free count and a bit per sector, 1 = free) and the
/// directory entries, eight per sector. A file is a chain of sectors, each starting with the track and sector of the next
/// (track 0: the last, the second byte then the index of its last byte), 254 bytes of data each. Layout and rules from "Inside
/// Commodore DOS", the 1541 user's manual and the 1571 / 1581 user's guides (docs/cleanroom/COMMODORE-DRIVE.md). Commands and
/// the listing are in CbmDisk.Commands.cs.
/// </summary>
public sealed partial class CbmDisk
{
    /// <summary>Sector steps the 1541's DOS uses between the blocks of a file and of the directory (the other drives':
    /// <see cref="CbmGeometry.FileInterleave"/>).</summary>
    public const int FileInterleave = 10, DirInterleave = 3;

    readonly MediaImage _image;
    readonly CbmGeometry _g;
    int DirTrack => _g.DirTrack;

    /// <summary>A file system over a D64 (35, 40 or 42 tracks), D71 or D81 image, with or without error bytes.</summary>
    public CbmDisk(MediaImage image)
    {
        _image = image ?? throw new ArgumentNullException(nameof(image));
        _g = CbmGeometry.Of(image.Length, out _)
            ?? throw new InvalidDataException($"Not a D64, D71 or D81 disk image ({image.Length} bytes; a D64 has 174848 bytes for 35 tracks, a D71 349696, a D81 819200)");
    }

    /// <summary>The image.</summary>
    public MediaImage Image => _image;
    /// <summary>The drive the disk is for, its tracks and sectors.</summary>
    public CbmGeometry Geometry => _g;
    /// <summary>Tracks of the image.</summary>
    public int Tracks => _g.Tracks;
    /// <summary>Writes are refused with 26, WRITE PROTECT ON (the drive's write-protect switch or a read-only image).</summary>
    public bool WriteProtected { get; set; }

    // ---------------------------------------------------------------- sectors

    /// <summary>A sector's bytes (read only; empty when the track or sector does not exist).</summary>
    public ReadOnlySpan<byte> Sector(int track, int sector)
    {
        int o = _g.Offset(track, sector);
        return o < 0 ? default : _image.Data.AsSpan(o, D64Format.SectorSize);
    }

    /// <summary>Byte offset of a sector in the image, or -1.</summary>
    public int Offset(int track, int sector) => _g.Offset(track, sector);

    void Put(int track, int sector, ReadOnlySpan<byte> data)
    {
        int o = _g.Offset(track, sector);
        if (o >= 0) _image.Write(o, data);
    }

    bool Valid(int track, int sector) => _g.Offset(track, sector) >= 0;

    // ---------------------------------------------------------------- header and BAM

    /// <summary>The disk name from the header (16 bytes, A0h padded).</summary>
    public ReadOnlySpan<byte> DiskName => Sector(DirTrack, 0).Slice(_g.NameOffset, 16);
    /// <summary>The disk ID (2 bytes).</summary>
    public ReadOnlySpan<byte> DiskId => Sector(DirTrack, 0).Slice(_g.IdOffset, 2);

    /// <summary>A working copy of the BAM sectors: changes are made to it, then <see cref="Save"/> puts them on the disk.</summary>
    sealed class Bam
    {
        readonly CbmGeometry _g;
        public readonly (int Track, int Sector, byte[] Data)[] Sectors;

        public Bam(CbmGeometry g, (int, int, byte[])[] sectors) { _g = g; Sectors = sectors; }

        /// <summary>The highest track the BAM covers (the 1541's covers tracks 1-35 only, also on a 40-track copy).</summary>
        public int Tracks => _g.Kind == CbmGeometry.DriveKind.D1541 ? 35 : _g.Tracks;

        // where a track's free count and bitmap are: (sector index, count offset, bitmap offset)
        (byte[] CountIn, int Count, byte[] MapIn, int Map) Where(int track) => _g.Kind switch
        {
            CbmGeometry.DriveKind.D1581 => track <= 40
                ? (Sectors[0].Data, 0x10 + (track - 1) * 6, Sectors[0].Data, 0x11 + (track - 1) * 6)
                : (Sectors[1].Data, 0x10 + (track - 41) * 6, Sectors[1].Data, 0x11 + (track - 41) * 6),
            CbmGeometry.DriveKind.D1571 when track > 35 => (Sectors[0].Data, 0xDD + track - 36, Sectors[1].Data, (track - 36) * 3),
            _ => (Sectors[0].Data, track * 4, Sectors[0].Data, track * 4 + 1),
        };

        public bool Covers(int track) => track >= 1 && track <= Tracks;

        public int Count(int track) => Covers(track) ? Where(track) is var w ? w.CountIn[w.Count] : 0 : 0;

        public bool Free(int track, int sector)
        {
            if (!Covers(track) || sector < 0 || sector >= _g.SectorsPerTrack(track)) return false;
            var w = Where(track);
            return (w.MapIn[w.Map + (sector >> 3)] >> (sector & 7) & 1) != 0;
        }

        public void Set(int track, int sector, bool free)
        {
            if (!Covers(track) || sector < 0 || sector >= _g.SectorsPerTrack(track)) return;
            var w = Where(track);
            int i = w.Map + (sector >> 3);
            byte bit = (byte)(1 << (sector & 7));
            bool was = (w.MapIn[i] & bit) != 0;
            if (was == free) return;
            if (free) { w.MapIn[i] |= bit; w.CountIn[w.Count]++; }
            else { w.MapIn[i] &= (byte)~bit; w.CountIn[w.Count]--; }
        }

        /// <summary>Free blocks as the listing counts them (tracks that hold no files left out).</summary>
        public int BlocksFree
        {
            get
            {
                int n = 0;
                for (int t = 1; t <= Tracks; t++) if (!_g.Reserved(t)) n += Count(t);
                return n;
            }
        }
    }

    /// <summary>Where the BAM is: 18/0 (and 53/0 on the 1571), 40/1 and 40/2 on the 1581.</summary>
    (int, int)[] BamSectors => _g.Kind switch
    {
        CbmGeometry.DriveKind.D1571 => [(18, 0), (53, 0)],
        CbmGeometry.DriveKind.D1581 => [(40, 1), (40, 2)],
        _ => [(18, 0)],
    };

    Bam ReadBam() => new(_g, [.. BamSectors.Select(p => (p.Item1, p.Item2, Sector(p.Item1, p.Item2).ToArray()))]);

    void Save(Bam bam)
    {
        foreach (var (t, s, d) in bam.Sectors) Put(t, s, d);
    }

    /// <summary>Free blocks as the listing counts them.</summary>
    public int BlocksFree => ReadBam().BlocksFree;

    // ---------------------------------------------------------------- directory

    /// <summary>The directory sectors in chain order (stops at a bad link or a loop).</summary>
    List<(int Track, int Sector)> DirSectors()
    {
        var list = new List<(int, int)>();
        int t = DirTrack, s = _g.FirstDirSector;
        var seen = new bool[_g.SectorsPerTrack(DirTrack)];
        while (t == DirTrack && (uint)s < (uint)seen.Length && !seen[s])
        {
            seen[s] = true;
            list.Add((t, s));
            var sec = Sector(t, s);
            t = sec[0]; s = sec[1];
        }
        return list;
    }

    /// <summary>The files of the directory, in order (scratched entries left out).</summary>
    public List<CbmDirEntry> Directory()
    {
        var files = new List<CbmDirEntry>();
        foreach (var (t, s) in DirSectors())
        {
            var sec = Sector(t, s);
            for (int slot = 0; slot < 8; slot++)
            {
                var raw = sec.Slice(slot * 32, 32);
                if (raw[2] != 0) files.Add(new CbmDirEntry(t, s, slot, raw));
            }
        }
        return files;
    }

    /// <summary>Strips a drive prefix ("0:", ":") from a name or pattern.</summary>
    public static ReadOnlySpan<byte> StripDrive(ReadOnlySpan<byte> name)
    {
        int colon = name.IndexOf((byte)':');
        return colon is >= 0 and <= 1 ? name[(colon + 1)..] : name;
    }

    /// <summary>CBM DOS name matching: "?" matches any one character, "*" matches the rest of the name (anything after it is
    /// ignored); otherwise the name must match to its end.</summary>
    public static bool Match(ReadOnlySpan<byte> name16, ReadOnlySpan<byte> pattern)
    {
        int i = 0;
        for (; i < pattern.Length; i++)
        {
            byte c = pattern[i];
            if (c == '*') return true;
            if (i >= name16.Length || name16[i] == 0xA0) return false;
            if (c != '?' && c != name16[i]) return false;
        }
        return i >= name16.Length || name16[i] == 0xA0;
    }

    /// <summary>The first closed file matching <paramref name="pattern"/> (and <paramref name="type"/> when given).</summary>
    public CbmDirEntry? Find(ReadOnlySpan<byte> pattern, CbmFileType? type = null)
    {
        pattern = StripDrive(pattern);
        foreach (var e in Directory())
        {
            if (!e.Closed || e.Type == CbmFileType.Del) continue;
            if (type is { } want && e.Type != want) continue;
            if (Match(e.Name, pattern)) return e;
        }
        return null;
    }

    /// <summary>The first closed file matching a text pattern.</summary>
    public CbmDirEntry? Find(string pattern, CbmFileType? type = null) => Find(Petscii(pattern), type);

    /// <summary>A file's bytes (all of its chain); null with <paramref name="status"/> 66 when a link leaves the disk or
    /// loops.</summary>
    public byte[]? ReadFile(CbmDirEntry entry, out CbmStatus status)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var data = new List<byte>();
        int t = entry.Track, s = entry.Sector;
        int max = _g.SectorCount;
        for (int n = 0; ; n++)
        {
            if (!Valid(t, s) || n >= max) { status = new CbmStatus(66, t, s); return null; }
            var sec = Sector(t, s);
            if (sec[0] == 0)
            {
                int last = sec[1];
                for (int i = 2; i <= last; i++) data.Add(sec[i]);
                break;
            }
            for (int i = 2; i < 256; i++) data.Add(sec[i]);
            t = sec[0]; s = sec[1];
        }
        status = CbmStatus.Ok;
        return [.. data];
    }

    /// <summary>The blocks of a file's chain (for freeing it); stops at a bad link or a loop.</summary>
    List<(int Track, int Sector)> Chain(int t, int s)
    {
        var list = new List<(int, int)>();
        var seen = new HashSet<int>();
        while (Valid(t, s) && seen.Add(t * 64 + s))
        {
            list.Add((t, s));
            var sec = Sector(t, s);
            if (sec[0] == 0) break;
            t = sec[0]; s = sec[1];
        }
        return list;
    }

    // ---------------------------------------------------------------- writing a file

    /// <summary>Writes a new closed file: the blocks are allocated the 1541's way (the first on the free track nearest the
    /// directory, the next ones <see cref="FileInterleave"/> sectors apart on the same track, then on the next track further out),
    /// then the directory entry (first free slot, or a new directory sector <see cref="DirInterleave"/> sectors on) and the BAM.
    /// <paramref name="replace"/> ("@0:name") scratches an existing file of that name first.</summary>
    public CbmStatus WriteFile(ReadOnlySpan<byte> name, CbmFileType type, ReadOnlySpan<byte> data, bool replace = false)
    {
        name = StripDrive(name);
        if (name.IsEmpty || name.Length > 16 || name.IndexOfAny((byte)'*', (byte)'?', (byte)',') >= 0) return new CbmStatus(33);
        if (WriteProtected) return new CbmStatus(26);
        if (Find(name) is not null)
        {
            if (!replace) return new CbmStatus(63);
            Scratch(name, out _);
        }
        var bam = ReadBam();
        int blocks = Math.Max(1, (data.Length + 253) / 254);
        if (blocks > bam.BlocksFree) return new CbmStatus(72);
        // directory slot first, so a full directory leaves the BAM untouched
        if (!FindDirSlot(bam, out int dt, out int ds, out int slot)) return new CbmStatus(72);
        var chain = new (int T, int S)[blocks];
        int ct = 0, cs = 0;
        for (int b = 0; b < blocks; b++)
        {
            if (!(b == 0 ? AllocateFirst(bam, out ct, out cs) : AllocateNext(bam, ref ct, ref cs))) return new CbmStatus(72);
            chain[b] = (ct, cs);
        }
        var sec = new byte[256];
        for (int b = 0; b < blocks; b++)
        {
            Array.Clear(sec);
            int from = b * 254, len = Math.Min(254, data.Length - from);
            if (len > 0) data.Slice(from, len).CopyTo(sec.AsSpan(2));
            if (b + 1 < blocks) { sec[0] = (byte)chain[b + 1].T; sec[1] = (byte)chain[b + 1].S; }
            else { sec[0] = 0; sec[1] = (byte)(Math.Max(len, 0) + 1); }
            Put(chain[b].T, chain[b].S, sec);
        }
        var dir = Sector(dt, ds).ToArray();
        var e = dir.AsSpan(slot * 32, 32);
        e[2..].Clear();
        e[2] = (byte)(0x80 | (int)type);
        e[3] = (byte)chain[0].T; e[4] = (byte)chain[0].S;
        e.Slice(5, 16).Fill(0xA0);
        name.CopyTo(e[5..]);
        e[30] = (byte)blocks; e[31] = (byte)(blocks >> 8);
        Put(dt, ds, dir);
        Save(bam);
        return CbmStatus.Ok;
    }

    /// <summary>A free directory slot: the first scratched entry, or slot 0 of a new directory sector linked to the last one.</summary>
    bool FindDirSlot(Bam bam, out int dt, out int ds, out int slot)
    {
        var sectors = DirSectors();
        foreach (var (t, s) in sectors)
        {
            var sec = Sector(t, s);
            for (int k = 0; k < 8; k++)
            {
                if (sec[k * 32 + 2] != 0) continue;
                dt = t; ds = s; slot = k;
                return true;
            }
        }
        dt = DirTrack; ds = 0; slot = 0;
        var (lt, ls) = sectors.Count > 0 ? sectors[^1] : (DirTrack, 0);
        int n = _g.SectorsPerTrack(DirTrack);
        for (int k = 0; k < n; k++)
        {
            int s = (ls + _g.DirInterleave + k) % n;
            if (!bam.Free(DirTrack, s)) continue;
            bam.Set(DirTrack, s, false);
            var fresh = new byte[256];
            fresh[1] = 0xFF;
            Put(DirTrack, s, fresh);
            var last = Sector(lt, ls).ToArray();
            last[0] = (byte)DirTrack; last[1] = (byte)s;
            Put(lt, ls, last);
            ds = s;
            return true;
        }
        return false;
    }

    /// <summary>The first block of a file: the free track nearest the directory track (below it first: 17, 19, 16, 20, ... on
    /// the 1541), the lowest free sector there.</summary>
    bool AllocateFirst(Bam bam, out int track, out int sector)
    {
        for (int d = 1; d < bam.Tracks; d++)
        {
            foreach (int t in (int[])[DirTrack - d, DirTrack + d])
            {
                if (!bam.Covers(t) || _g.Reserved(t) || bam.Count(t) == 0) continue;
                for (int s = 0; s < _g.SectorsPerTrack(t); s++)
                {
                    if (!bam.Free(t, s)) continue;
                    bam.Set(t, s, false);
                    track = t; sector = s;
                    return true;
                }
            }
        }
        track = sector = 0;
        return false;
    }

    /// <summary>The next block: the drive's interleave on from the last one on the same track (then the next free one after it),
    /// else the next track away from the directory, else the other half of the disk.</summary>
    bool AllocateNext(Bam bam, ref int track, ref int sector)
    {
        int dir = track < DirTrack ? -1 : 1;
        int t = track;
        for (int tries = 0; tries < bam.Tracks * 2; tries++)
        {
            if (bam.Covers(t) && !_g.Reserved(t) && bam.Count(t) > 0)
            {
                int n = _g.SectorsPerTrack(t);
                int start = t == track ? (sector + _g.FileInterleave) % n : 0;
                for (int k = 0; k < n; k++)
                {
                    int s = (start + k) % n;
                    if (!bam.Free(t, s)) continue;
                    bam.Set(t, s, false);
                    track = t; sector = s;
                    return true;
                }
            }
            t += dir;
            if (!bam.Covers(t)) { dir = -dir; t = DirTrack + dir; }
        }
        return false;
    }

    // ---------------------------------------------------------------- text

    /// <summary>Text to PETSCII bytes for names (ASCII letters to upper case, which is PETSCII's unshifted letters).</summary>
    public static byte[] Petscii(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var b = new byte[text.Length];
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            b[i] = c is >= 'a' and <= 'z' ? (byte)(c - 32) : c < 256 ? (byte)c : (byte)'?';
        }
        return b;
    }

    /// <summary>PETSCII bytes to text (printable ASCII as it is, others as their Latin-1 character).</summary>
    public static string Text(ReadOnlySpan<byte> petscii)
    {
        var c = new char[petscii.Length];
        for (int i = 0; i < c.Length; i++) c[i] = (char)petscii[i];
        return new string(c);
    }
}
