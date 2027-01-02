using System.Buffers.Binary;
using System.Text;

namespace NesCore.Media;

/// <summary>
/// A read-only CD image: a cue sheet with its track files (.cue + .bin, one file or one per track), a CloneCD control file with
/// its image (.ccd + .img, <see cref="CloneCdSheet"/>), a plain .iso (one mode 1 track of 2048- or 2352-byte sectors), or a CHD
/// (chdman's compressed format, <see cref="ChdFile"/>; CdImage.Chd.cs). The sectors stay in their files and are read when the drive reaches them; the image
/// holds the table of contents, the open files and a few recently read sectors. Reads give the 2352-byte sector as the drive's
/// decoder sees it (sync, header and data; a 2048-byte image's sectors get their sync and header made up, without EDC / ECC),
/// the 2048-byte user data of a data sector, the subchannel Q of any position and the 16-bit samples of a CD-DA sector.
/// <see cref="Id"/> identifies the disc (netplay, states, the library): a CRC32 over the table of contents, the first sixteen data
/// sectors and samples spread over the disc. Shared by every disc-based core (docs/MEDIA.md, "CDs").
/// </summary>
public sealed partial class CdImage : IDisposable
{
    /// <summary>Bytes of a raw sector.</summary>
    public const int RawSectorSize = 2352;
    /// <summary>Bytes of a data sector's user data.</summary>
    public const int UserDataSize = 2048;
    /// <summary>Sectors a disc can hold (99:59:74 minus the lead-in gap).</summary>
    public const int MaxSectors = 99 * 60 * 75 + 59 * 75 + 74 - Msf.LeadInOffset;
    /// <summary>Tracks a disc can have: the table of contents numbers them 01 to 99 (the identity writes the count in a byte).</summary>
    public const int MaxTracks = 99;

    readonly CdTrack[] _tracks;
    readonly Func<int, Stream> _open;
    readonly Stream?[] _streams;
    readonly long[] _fileLength;
    readonly string[] _fileNames;

    // a small cache of raw sectors (run-ahead and rollback read the same sectors again)
    const int CacheSize = 16;
    readonly int[] _cacheLba = new int[CacheSize];
    readonly byte[] _cache = new byte[CacheSize * RawSectorSize];
    int _cacheNext;
    byte[]? _identity;

    CdImage(string name, CdTrack[] tracks, int leadOut, string[] fileNames, long[] lengths, Func<int, Stream> open, Stream?[] streams)
    {
        Name = name; _tracks = tracks; LeadOut = leadOut; _fileNames = fileNames; _fileLength = lengths; _open = open; _streams = streams;
        Array.Fill(_cacheLba, int.MinValue);
    }

    /// <summary>The image's file name (the .cue, .iso or .chd).</summary>
    public string Name { get; }
    /// <summary>The tracks in order.</summary>
    public IReadOnlyList<CdTrack> Tracks => _tracks;
    /// <summary>LBA of the lead-out (the disc's end).</summary>
    public int LeadOut { get; }
    /// <summary>The track files the image reads (the .bin files of a cue sheet, the .iso itself).</summary>
    public IReadOnlyList<string> Files => _fileNames;

    /// <summary>The extensions of CD images this reader opens.</summary>
    public static readonly string[] Extensions = [".cue", ".ccd", ".iso", ".chd", ".pbp"];

    /// <summary>True when <paramref name="fileName"/> names an image this reader opens.</summary>
    public static bool IsCdName(string fileName) =>
        fileName != null && Extensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());

    /// <summary>
    /// Opens a .cue, .ccd, .iso or .chd file, a PSP eboot (.pbp) of a PlayStation game, or a .zip or .7z holding an image with its track files. <paramref name="resolve"/> opens a file the cue sheet names (by its name as written; seekable, read
    /// only); without it the files are opened next to the cue sheet. Throws <see cref="InvalidDataException"/> with a message for the
    /// user when the image cannot be used (a missing track file, an unknown track type, a file too short for its tracks).
    /// </summary>
    public static CdImage Open(string path, Func<string, Stream>? resolve = null) => Open(path, resolve, null);

    /// <summary><see cref="Open(string, Func{string, Stream}?)"/>, with the names of the files beside the sheet in the archive it
    /// came from (<paramref name="archiveFiles"/>; null for a file on disk).</summary>
    static CdImage Open(string path, Func<string, Stream>? resolve, IReadOnlyCollection<string>? archiveFiles)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (IsZipName(path)) return OpenZip(path, resolve); // a disc kept in a zip, read in place (CdImage.Zip.cs)
        if (IsSevenZipName(path)) return OpenSevenZip(path, resolve); // a disc kept in a 7z, unpacked as it opens (CdImage.SevenZip.cs)
        if (IsPbpName(path))
        {
            // a PSP eboot of a PlayStation game: its first disc (OpenPbp opens them all; CdImage.Pbp.cs)
            string pbpName = Path.GetFileName(path);
#pragma warning disable CA2000 // FromPbp owns the stream: the image closes it, or FromPbp does when it refuses the disc
            return FromPbp(pbpName, resolve != null ? resolve(pbpName)
                : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess));
#pragma warning restore CA2000
        }
        string dir = Path.GetDirectoryName(Path.GetFullPath(path)) ?? ".";
        bool byPath = resolve == null;
        resolve ??= name => OpenBeside(dir, name);
        if (Path.GetExtension(path).Equals(".chd", StringComparison.OrdinalIgnoreCase))
        {
            string fileName = Path.GetFileName(path);
            return FromChd(fileName, resolve(fileName));
        }
        if (Path.GetExtension(path).Equals(".iso", StringComparison.OrdinalIgnoreCase))
        {
            string fileName = Path.GetFileName(path);
            return FromIso(fileName, resolve(fileName));
        }
        string text;
        using (var s = resolve(Path.GetFileName(path)))
        {
            if (s.Length > CueSheet.MaxBytes) throw new InvalidDataException($"{Path.GetFileName(path)} is too large for a cue sheet.");
            using var rd = new StreamReader(s, Encoding.Latin1);
            text = rd.ReadToEnd();
        }
        string sheetName = Path.GetFileName(path);
        var sheet = Path.GetExtension(path).Equals(".ccd", StringComparison.OrdinalIgnoreCase)
            ? CloneCdSheet.Parse(text, CloneCdSheet.ImageName(sheetName)) : CueSheet.Parse(text);
        // a one-file sheet naming a track file that is not there, beside a file renamed after the sheet (RenamedTrack)
        IReadOnlyCollection<string>? beside = archiveFiles;
        if (beside == null && byPath)
        {
            try { beside = Directory.EnumerateFiles(dir).Select(f => Path.GetFileName(f)).ToArray(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { beside = null; }
        }
        if (beside != null)
        {
            if (RenamedTrack(sheetName, sheet, beside, archiveFiles != null) is { } renamed)
            {
                Func<string, Stream> inner = resolve;
                string only = Path.GetFileName(sheet.Files[0].Name.Replace('\\', '/'));
                resolve = n => Path.GetFileName(n.Replace('\\', '/')).Equals(only, StringComparison.OrdinalIgnoreCase) ? inner(renamed) : inner(n);
            }
        }
        return FromCue(sheetName, sheet, resolve);
    }

    static Stream OpenBeside(string dir, string name)
    {
        string p = Path.Combine(dir, Path.GetFileName(name.Replace('\\', '/')));
        if (!File.Exists(p))
        {
            // the cue sheet's name in another case (a sheet written on Windows, the files on a case-sensitive file system)
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                    if (string.Equals(Path.GetFileName(f), Path.GetFileName(p), StringComparison.OrdinalIgnoreCase)) { p = f; break; }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        if (!File.Exists(p))
            throw new InvalidDataException(File.Exists(p + ".ecm") ? EcmMessage(Path.GetFileName(p))
                : $"The CD's track file {Path.GetFileName(name)} was not found next to its cue sheet.");
        return new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess);
    }

    /// <summary>A plain image: one data track of 2048-byte sectors, or of raw 2352-byte sectors (sync pattern at 0; mode 1 or mode
    /// 2 by the first sector's mode byte; a short last sector, as some rips end, is left out).</summary>
    public static CdImage FromIso(string name, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        long len = stream.Length;
        int size = 2048;
        var type = CdTrackType.Mode1;
        if (len >= RawSectorSize && (len % RawSectorSize == 0 || len % 2048 != 0))
        {
            Span<byte> head = stackalloc byte[16];
            stream.Position = 0;
            stream.ReadExactly(head);
            if (IsSync(head[..12]))
            {
                size = RawSectorSize;
                if (head[15] == 2) type = CdTrackType.Mode2;
            }
        }
        long sectors = len / size;
        if (sectors <= 0 || sectors > MaxSectors) { stream.Dispose(); throw new InvalidDataException($"{name} is not a CD image ({len} bytes)."); }
        var track = new CdTrack { Number = 1, Type = type, Control = 4, Start = 0, Length = (int)sectors, SectorSize = size, File = 0 };
        return new CdImage(name, [track], (int)sectors, [name], [len], _ => throw new InvalidDataException(name + " was closed"), [stream]);
    }

    /// <summary>Lays the cue sheet's tracks out on the disc and opens their files (kept open until <see cref="Dispose"/>).</summary>
    public static CdImage FromCue(string name, CueSheet cue, Func<string, Stream> resolve)
    {
        ArgumentNullException.ThrowIfNull(cue);
        ArgumentNullException.ThrowIfNull(resolve);
        var streams = new Stream?[cue.Files.Count];
        var lengths = new long[cue.Files.Count];
        var names = cue.Files.Select(f => f.Name).ToArray();
        try
        {
            for (int i = 0; i < streams.Length; i++)
            {
                if (!cue.Tracks.Any(t => t.File == i)) continue;
                streams[i] = resolve(cue.Files[i].Name);
                if (!streams[i]!.CanSeek) throw new InvalidDataException($"{cue.Files[i].Name} cannot be read in place.");
                lengths[i] = streams[i]!.Length;
            }
            var tracks = Layout(cue, lengths, out int leadOut);
            return new CdImage(name, tracks, leadOut, names, lengths, f => resolve(names[f]), streams);
        }
        catch
        {
            foreach (var s in streams) s?.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The tracks' disc positions. Each file's sectors follow the previous file's; a PREGAP adds sectors that are in no file before
    /// its track's INDEX 00 / 01; a POSTGAP adds them after its track. LBA 0 is the first track's INDEX 01. Times in a file count
    /// sectors, each of its own track's size: a file of a MODE1/2048 track and AUDIO tracks (as chdman's extractcd writes one) has
    /// 2048-byte sectors up to the second track's INDEX 00 and 2352-byte sectors after it.
    /// </summary>
    static CdTrack[] Layout(CueSheet cue, long[] lengths, out int leadOut)
    {
        int n = cue.Tracks.Count;
        // "virtual" positions: frames counted from the first file's first sector, inserted gaps included
        long vFileBase = 0, inserted = 0, fileFrames = 0;
        // within the current file: the sector (frameBase) at which the current track's sectors start and its byte offset
        long frameBase = 0, byteBase = 0;
        int file = -1, prevSize = 0;
        var fileOffset = new long[n];
        var vStart = new long[n];
        var vPregapStart = new long[n];
        var vInFileEnd = new long[n];
        long vDiscEnd = 0;
        // a track's INDEX 00, or its INDEX 01 when it has none or when the INDEX 00 lies before the previous track's INDEX 01 in
        // the same file (a damaged sheet: a mistyped time; the gap is then left in the previous track)
        long Start0(int k)
        {
            var tk = cue.Tracks[k];
            long one = tk.Index1!.Value;
            if (tk.Index0 is not { } zero) return one;
            if (k > 0 && cue.Tracks[k - 1].File == tk.File && zero < cue.Tracks[k - 1].Index1!.Value) return one;
            return zero;
        }
        for (int i = 0; i < n; i++)
        {
            var t = cue.Tracks[i];
            if (t.File != file)
            {
                if (file >= 0) vFileBase += inserted + fileFrames;
                file = t.File;
                inserted = 0;
                frameBase = 0; byteBase = 0; prevSize = t.SectorSize;
            }
            inserted += t.Pregap;
            long idx1 = t.Index1!.Value;
            long idx0 = Start0(i);
            if (idx0 > idx1) throw new InvalidDataException($"Track {t.Number}'s INDEX 00 comes after its INDEX 01.");
            if (idx0 < frameBase) throw new InvalidDataException($"Track {t.Number} of the cue sheet starts before the track before it.");
            byteBase += (idx0 - frameBase) * prevSize;
            frameBase = idx0;
            prevSize = t.SectorSize;
            if (byteBase > lengths[file]) throw new InvalidDataException($"Track {t.Number} starts past the end of {cue.Files[file].Name}.");
            fileFrames = frameBase + (lengths[file] - byteBase) / t.SectorSize;
            fileOffset[i] = byteBase + (idx1 - idx0) * t.SectorSize;
            if (idx1 > fileFrames) throw new InvalidDataException($"Track {t.Number} starts past the end of {cue.Files[file].Name}.");
            vStart[i] = vFileBase + inserted + idx1;
            vPregapStart[i] = vFileBase + inserted + idx0 - t.Pregap;
            // this track's sectors in its file end where the next track's begin (its INDEX 00), else at the file's end
            bool lastInFile = i + 1 == n || cue.Tracks[i + 1].File != file;
            long fileEnd = lastInFile ? fileFrames : Start0(i + 1);
            if (fileEnd < idx1) throw new InvalidDataException($"Track {cue.Tracks[i + 1].Number} of the cue sheet starts before track {t.Number}.");
            vInFileEnd[i] = vStart[i] + (fileEnd - idx1);
            inserted += t.Postgap;
            vDiscEnd = vInFileEnd[i] + t.Postgap;
        }
        long origin = vStart[0];
        var list = new CdTrack[n];
        for (int i = 0; i < n; i++)
        {
            var t = cue.Tracks[i];
            long start = vStart[i] - origin;
            long end = (i + 1 < n ? vPregapStart[i + 1] : vDiscEnd) - origin;
            if (end < start) end = start;
            if (end > MaxSectors) throw new InvalidDataException("The cue sheet's tracks are longer than a CD.");
            long idx1 = t.Index1!.Value, idx0 = Start0(i);
            int control = (t.Type != CdTrackType.Audio ? 4 : 0) | (t.PreEmphasis ? 1 : 0) | (t.CopyPermitted ? 2 : 0) | (t.FourChannel ? 8 : 0);
            list[i] = new CdTrack
            {
                Number = t.Number, Type = t.Type, Control = control, Start = (int)start, Length = (int)(end - start),
                Pregap = (int)(vStart[i] - vPregapStart[i]), File = t.File, SectorSize = t.SectorSize,
                FileOffset = fileOffset[i], FileLba = (int)(start - (idx1 - idx0)), FileEndLba = (int)(vInFileEnd[i] - origin),
                SwapSamples = cue.Files[t.File].BigEndian && t.Type == CdTrackType.Audio,
            };
        }
        leadOut = list[^1].End;
        return list;
    }

    /// <summary>The track a sector belongs to (its pregap included), or null in the lead-out.</summary>
    public CdTrack? TrackAt(int lba)
    {
        if (lba >= LeadOut) return null;
        for (int i = _tracks.Length - 1; i > 0; i--)
            if (lba >= _tracks[i].Start - _tracks[i].Pregap) return _tracks[i];
        return _tracks[0]; // the first track, its pregap and the 2 seconds before LBA 0
    }

    /// <summary>The track with this number, or null.</summary>
    public CdTrack? Track(int number)
    {
        foreach (var t in _tracks) if (t.Number == number) return t;
        return null;
    }

    /// <summary>The first data track, or null for a music CD.</summary>
    public CdTrack? FirstDataTrack => _tracks.FirstOrDefault(t => t.IsData);

    /// <summary>
    /// Reads the 2352-byte sector at <paramref name="lba"/> as the drive delivers it: a data sector with its sync and header (made up
    /// for 2048- and 2336-byte images), a CD-DA sector's samples (little-endian), zeros in a gap that is in no file and in the lead-out
    /// (a data track's gap gets a header). False when the position is off the disc or the file cannot be read.
    /// </summary>
    public bool ReadRaw(int lba, Span<byte> dest)
    {
        if (dest.Length < RawSectorSize) throw new ArgumentException("A raw sector needs 2352 bytes", nameof(dest));
        var d = dest[..RawSectorSize];
        int slot = Array.IndexOf(_cacheLba, lba);
        if (slot >= 0) { _cache.AsSpan(slot * RawSectorSize, RawSectorSize).CopyTo(d); return true; }
        if (lba < -Msf.LeadInOffset || lba >= MaxSectors) return false;
        var t = TrackAt(lba);
        d.Clear();
        bool ok = true;
        if (t != null && lba < LeadOut)
        {
            long frame = lba - t.Start; // sectors from INDEX 01 (negative in the pregap)
            long pos = t.FileOffset + frame * (t.Stride > 0 ? t.Stride : t.SectorSize);
            bool inFile = lba >= t.FileLba && lba < t.FileEndLba && pos >= 0 && pos + t.SectorSize <= _fileLength[t.File];
            if (t.Type == CdTrackType.Audio)
            {
                if (inFile) ok = ReadFile(t.File, pos, d);
                if (ok && t.SwapSamples) for (int i = 0; i < RawSectorSize; i += 2) (d[i], d[i + 1]) = (d[i + 1], d[i]);
            }
            else if (t.SectorSize == RawSectorSize && inFile) ok = ReadFile(t.File, pos, d);
            else
            {
                MakeHeader(d, lba, t.Type == CdTrackType.Mode1 ? 1 : 2);
                if (inFile) ok = ReadFile(t.File, pos, d.Slice(t.SectorSize == 2336 ? 16 : t.Type == CdTrackType.Mode2 ? 24 : 16, t.SectorSize));
            }
        }
        if (!ok) return false;
        _cacheLba[_cacheNext] = lba;
        d.CopyTo(_cache.AsSpan(_cacheNext * RawSectorSize, RawSectorSize));
        _cacheNext = (_cacheNext + 1) % CacheSize;
        return true;
    }

    /// <summary>Reads a data sector's 2048 bytes of user data (mode 1 at 16, mode 2 form 1 at 24). False outside data tracks.</summary>
    public bool ReadUser(int lba, Span<byte> dest)
    {
        if (TrackAt(lba) is not { IsData: true } t) return false;
        Span<byte> raw = stackalloc byte[RawSectorSize];
        if (!ReadRaw(lba, raw)) return false;
        raw.Slice(t.Type == CdTrackType.Mode2 ? 24 : 16, UserDataSize).CopyTo(dest);
        return true;
    }

    /// <summary>The sync pattern and header (BCD MSF of the sector and the mode) of a data sector.</summary>
    public static void MakeHeader(Span<byte> sector, int lba, int mode)
    {
        sector[0] = 0;
        sector[1..11].Fill(0xFF);
        sector[11] = 0;
        var (m, s, f) = Msf.FromLba(lba);
        sector[12] = Msf.ToBcd(m); sector[13] = Msf.ToBcd(s); sector[14] = Msf.ToBcd(f); sector[15] = (byte)mode;
    }

    static bool IsSync(ReadOnlySpan<byte> d) => d[0] == 0 && d[11] == 0 && !d[1..11].ContainsAnyExcept((byte)0xFF);

    bool ReadFile(int file, long pos, Span<byte> dest)
    {
        try
        {
            var s = _streams[file] ??= _open(file);
            s.Position = pos;
            s.ReadExactly(dest);
            return true;
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException or InvalidDataException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The subchannel Q of the sector at <paramref name="lba"/> (12 bytes, mode 1 "current position"): control and ADR 1, the track
    /// and index (0 in a pregap, AAh in the lead-out), the time within the track (counting down to INDEX 01 in the pregap), a zero,
    /// the absolute time, and the CRC-16 (CCITT, inverted, big-endian) over the first ten bytes.
    /// </summary>
    public void SubQ(int lba, Span<byte> q)
    {
        var t = TrackAt(lba);
        bool leadOut = lba >= LeadOut || t == null;
        int control = leadOut ? (_tracks[^1].Control) : t!.Control;
        q[0] = (byte)(control << 4 | 1);
        int rel;
        if (leadOut) { q[1] = 0xAA; q[2] = 1; rel = lba - LeadOut; }
        else { q[1] = Msf.ToBcd(t!.Number); q[2] = (byte)(lba < t.Start ? 0 : 1); rel = Math.Abs(lba - t.Start); }
        int rf = rel; // the relative time is a plain frame count (no 2-second offset)
        q[3] = Msf.ToBcd(rf / 4500); q[4] = Msf.ToBcd(rf / 75 % 60); q[5] = Msf.ToBcd(rf % 75);
        q[6] = 0;
        var (m, s, f) = Msf.FromLba(lba);
        q[7] = Msf.ToBcd(m); q[8] = Msf.ToBcd(s); q[9] = Msf.ToBcd(f);
        ushort crc = (ushort)~Crc16(q[..10]);
        q[10] = (byte)(crc >> 8); q[11] = (byte)crc;
    }

    /// <summary>CRC-16/CCITT (polynomial 1021h, initial 0), the subchannel Q check.</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0;
        foreach (byte b in data)
        {
            crc ^= (ushort)(b << 8);
            for (int k = 0; k < 8; k++) crc = (ushort)((crc & 0x8000) != 0 ? crc << 1 ^ 0x1021 : crc << 1);
        }
        return crc;
    }

    /// <summary>
    /// The disc's identity: "BRCD", a version byte, the track count, per track its number, type, control, start, pregap and length,
    /// the lead-out, the first 16 sectors of user data of the first data track (the boot header, whose first 512 bytes
    /// RetroAchievements hashes) and the CRC32s of 32 raw sectors spread over the disc. What the hosts treat as the game's "image"
    /// (content hash, netplay matching, achievements); a few tens of kilobytes whatever the disc's size.
    /// </summary>
    public byte[] Identity()
    {
        if (_identity != null) return _identity;
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write("BRCD"u8); w.Write((byte)1); w.Write((byte)_tracks.Length);
        foreach (var t in _tracks)
        {
            w.Write((byte)t.Number); w.Write((byte)t.Type); w.Write((byte)t.Control);
            w.Write(t.Start); w.Write(t.Pregap); w.Write(t.Length);
        }
        w.Write(LeadOut);
        var user = new byte[UserDataSize];
        var data = FirstDataTrack;
        for (int i = 0; i < 16; i++)
        {
            Array.Clear(user);
            if (data != null && i < data.Length) ReadUser(data.Start + i, user);
            w.Write(user);
        }
        var raw = new byte[RawSectorSize];
        for (int i = 0; i < 32; i++)
        {
            int lba = (int)((long)LeadOut * (2 * i + 1) / 64);
            Array.Clear(raw);
            ReadRaw(lba, raw);
            w.Write(RomPatcher.Crc32(raw));
        }
        w.Flush();
        return _identity = ms.ToArray();
    }

    /// <summary>CRC32 of <see cref="Identity"/>.</summary>
    public uint Id => RomPatcher.Crc32(Identity());

    /// <summary>Offset of the first data track's user data in <see cref="Identity"/>.</summary>
    public static int IdentityHeaderOffset(ReadOnlySpan<byte> identity) =>
        identity.Length >= 6 && identity[..4].SequenceEqual("BRCD"u8) ? 6 + identity[5] * 15 + 4 : -1;

    /// <summary>The first data sector's user data inside an <see cref="Identity"/> blob (empty when it is not one).</summary>
    public static ReadOnlySpan<byte> BootSector(ReadOnlySpan<byte> identity)
    {
        int o = IdentityHeaderOffset(identity);
        return o < 0 || o + UserDataSize > identity.Length ? [] : identity.Slice(o, UserDataSize);
    }

    /// <summary>True when the bytes are an <see cref="Identity"/> blob (a disc's stand-in for a ROM image).</summary>
    public static bool IsIdentity(ReadOnlySpan<byte> data) => IdentityHeaderOffset(data) > 0 && BootSector(data).Length == UserDataSize;

    /// <summary>Reads 16-bit little-endian stereo samples of a CD-DA sector (588 frames) into <paramref name="dest"/> (1176 shorts).</summary>
    public static void Samples(ReadOnlySpan<byte> raw, Span<short> dest)
    {
        for (int i = 0; i < 1176; i++) dest[i] = BinaryPrimitives.ReadInt16LittleEndian(raw[(i * 2)..]);
    }

    /// <summary>Closes the track files.</summary>
    public void Dispose()
    {
        for (int i = 0; i < _streams.Length; i++) { _streams[i]?.Dispose(); _streams[i] = null; }
    }
}
