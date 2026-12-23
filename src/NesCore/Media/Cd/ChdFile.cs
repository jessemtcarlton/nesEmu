using System.Buffers.Binary;
using System.Security.Cryptography;

namespace NesCore.Media;

/// <summary>
/// A CHD ("Compressed Hunks of Data", the format MAME's chdman writes), version 5, read-only: the header, the metadata chain, the
/// hunk map (compressed or not), and the hunks, decoded on demand into a small cache with each one's CRC-16 checked. The
/// layout was learned from chdman's output on inputs designed for it, not from any program's source (docs/cleanroom/CHD.md).
/// Codecs: zlib (raw deflate, .NET's), LZMA and FLAC (BeamRacer's own decoders), and the CD forms of the three, which split a
/// hunk's frames into sector data and subcode and leave out sync and parity that can be made again. Parent CHDs, older versions
/// and the other codecs are refused with a message. Every size and offset in the file is checked before it is used.
/// </summary>
public sealed partial class ChdFile : IDisposable
{
    /// <summary>Header size of a version 5 CHD.</summary>
    public const int HeaderSize = 124;
    /// <summary>Largest hunk this reader takes (chdman's CD hunks are 19 584 bytes).</summary>
    public const int MaxHunkBytes = 1 << 20;
    /// <summary>Hunks kept decoded (a sequential reader needs one; run-ahead and rollback go back a little).</summary>
    public const int CacheHunks = 8;

    readonly Stream _s;
    readonly long _fileLength, _maxLogicalBytes;
    readonly uint[] _codecs = new uint[4];
    long _mapOffset, _metaOffset;

    // the decoded cache: hunk numbers and their bytes, the oldest replaced first
    readonly int[] _cacheHunk = new int[CacheHunks];
    readonly byte[][] _cache = new byte[CacheHunks][];
    int _cacheNext;

    ChdFile(Stream s, long maxLogicalBytes)
    {
        _s = s;
        _fileLength = s.Length;
        _maxLogicalBytes = maxLogicalBytes;
        Array.Fill(_cacheHunk, -1);
    }

    /// <summary>Bytes of the data the CHD holds.</summary>
    public long LogicalBytes { get; private set; }
    /// <summary>Bytes of a hunk (the unit of compression).</summary>
    public int HunkBytes { get; private set; }
    /// <summary>Bytes of a unit (a CD's 2448-byte frame: 2352 of sector and 96 of subcode).</summary>
    public int UnitBytes { get; private set; }
    /// <summary>Number of hunks.</summary>
    public int HunkCount { get; private set; }
    /// <summary>SHA-1 of the data (all hunks, <see cref="LogicalBytes"/> of them).</summary>
    public byte[] DataSha1 { get; } = new byte[20];
    /// <summary>SHA-1 of the data and the metadata marked for it.</summary>
    public byte[] Sha1 { get; } = new byte[20];
    /// <summary>SHA-1 of the parent CHD (zeros when there is none).</summary>
    public byte[] ParentSha1 { get; } = new byte[20];
    /// <summary>The metadata entries in file order.</summary>
    public IReadOnlyList<ChdMetadata> Metadata { get; private set; } = [];
    /// <summary>The codecs' four-character names, in the header's order (empty for an uncompressed CHD).</summary>
    public IReadOnlyList<string> Codecs => [.. _codecs.Where(c => c != 0).Select(FourCc)];
    /// <summary>True when the CHD has a parent it takes hunks from.</summary>
    public bool HasParent => ParentSha1.AsSpan().ContainsAnyExcept((byte)0);
    /// <summary>The CHD file's size in bytes.</summary>
    public long FileLength => _fileLength;

    /// <summary>
    /// Reads a CHD's header, metadata and map from a seekable stream, which the ChdFile owns from then on (also when this throws).
    /// <paramref name="maxLogicalBytes"/> is the most data the caller can use (a CD's sectors): a larger CHD is refused before
    /// anything sized by its hunk count is allocated.
    /// Throws <see cref="InvalidDataException"/> with a message for the user when the file is not a CHD this reader takes.
    /// </summary>
    public static ChdFile Open(Stream stream, long maxLogicalBytes = long.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek) { stream.Dispose(); throw new InvalidDataException("The CHD cannot be read in place."); }
        var chd = new ChdFile(stream, maxLogicalBytes);
        try
        {
            chd.ReadHeader();
            chd.ReadMetadata();
            chd.ReadMap();
            return chd;
        }
        catch (Exception e) when (e is IOException or EndOfStreamException)
        {
            stream.Dispose();
            throw new InvalidDataException("The CHD is damaged or cut short (" + e.Message + ").", e);
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>True when the bytes start with the CHD tag "MComprHD".</summary>
    public static bool IsChd(ReadOnlySpan<byte> head) => head.Length >= 8 && head[..8].SequenceEqual("MComprHD"u8);

    void ReadHeader()
    {
        var h = new byte[HeaderSize];
        _s.Position = 0;
        if (_s.ReadAtLeast(h.AsSpan(0, 16), 16, false) < 16 || !IsChd(h)) throw new InvalidDataException("Not a CHD file.");
        uint length = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(8)), version = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(12));
        if (version < 5)
            throw new InvalidDataException($"This CHD is version {version}; BeamRacer reads version 5. Update it with \"chdman copy\".");
        if (version > 5 || length != HeaderSize) throw new InvalidDataException($"CHD version {version} is not supported.");
        _s.ReadExactly(h, 16, HeaderSize - 16);
        for (int i = 0; i < 4; i++) _codecs[i] = BinaryPrimitives.ReadUInt32BigEndian(h.AsSpan(16 + 4 * i));
        LogicalBytes = BinaryPrimitives.ReadInt64BigEndian(h.AsSpan(32));
        _mapOffset = BinaryPrimitives.ReadInt64BigEndian(h.AsSpan(40));
        _metaOffset = BinaryPrimitives.ReadInt64BigEndian(h.AsSpan(48));
        HunkBytes = BinaryPrimitives.ReadInt32BigEndian(h.AsSpan(56));
        UnitBytes = BinaryPrimitives.ReadInt32BigEndian(h.AsSpan(60));
        h.AsSpan(64, 20).CopyTo(DataSha1);
        h.AsSpan(84, 20).CopyTo(Sha1);
        h.AsSpan(104, 20).CopyTo(ParentSha1);
        if (HunkBytes <= 0 || HunkBytes > MaxHunkBytes || UnitBytes <= 0 || HunkBytes % UnitBytes != 0)
            throw new InvalidDataException($"The CHD's hunk size ({HunkBytes}) or unit size ({UnitBytes}) is not usable.");
        if (LogicalBytes > _maxLogicalBytes)
            throw new InvalidDataException($"The CHD holds {LogicalBytes} bytes, more than the disc can have ({_maxLogicalBytes}).");
        long hunks = LogicalBytes <= 0 ? -1 : (LogicalBytes + HunkBytes - 1) / HunkBytes;
        if (hunks <= 0 || hunks > 1 << 24) throw new InvalidDataException("The CHD's size is not usable.");
        HunkCount = (int)hunks;
        if (_mapOffset < HeaderSize || _mapOffset >= _fileLength || _metaOffset < 0 || _metaOffset >= _fileLength)
            throw new InvalidDataException("The CHD's map or metadata lies outside the file.");
        if (HasParent)
            throw new InvalidDataException("This CHD needs its parent CHD; parent CHDs are not supported. Make a stand-alone CHD with \"chdman copy\".");
        foreach (uint c in _codecs)
            if (c != 0 && !IsKnownCodec(c))
                throw new InvalidDataException($"This CHD uses the {FourCc(c)} codec, which BeamRacer does not read (it reads cdlz, cdzl, cdfl, zlib and lzma).");
    }

    void ReadMetadata()
    {
        var list = new List<ChdMetadata>();
        long at = _metaOffset, total = 0;
        var head = new byte[16];
        while (at != 0)
        {
            if (list.Count >= 4096 || at < HeaderSize || at + 16 > _fileLength) throw new InvalidDataException("The CHD's metadata is damaged.");
            _s.Position = at;
            _s.ReadExactly(head);
            int len = head[5] << 16 | head[6] << 8 | head[7];
            long next = BinaryPrimitives.ReadInt64BigEndian(head.AsSpan(8));
            total += len;
            if (at + 16 + len > _fileLength || total > 16 << 20) throw new InvalidDataException("The CHD's metadata is damaged.");
            var data = new byte[len];
            _s.ReadExactly(data);
            list.Add(new ChdMetadata(FourCc(BinaryPrimitives.ReadUInt32BigEndian(head)), head[4], data));
            at = next;
        }
        Metadata = list;
    }

    /// <summary>
    /// The hunk's bytes (<see cref="HunkBytes"/>), from the cache or decoded, its CRC-16 checked; valid until the next call.
    /// Throws <see cref="InvalidDataException"/> when the hunk cannot be decoded or its CRC does not match.
    /// </summary>
    public ReadOnlySpan<byte> Hunk(int index) => HunkBuffer(index);

    byte[] HunkBuffer(int index)
    {
        if ((uint)index >= (uint)HunkCount) throw new ArgumentOutOfRangeException(nameof(index));
        int slot = Array.IndexOf(_cacheHunk, index);
        if (slot >= 0) return _cache[slot];
        slot = _cacheNext;
        _cacheNext = (_cacheNext + 1) % CacheHunks;
        _cacheHunk[slot] = -1;
        var buf = _cache[slot] ??= new byte[HunkBytes];
        try { Decode(index, buf); }
        catch (Exception e) when (e is IOException or EndOfStreamException)
        {
            throw new InvalidDataException($"Hunk {index} of the CHD cannot be read ({e.Message}).", e);
        }
        _cacheHunk[slot] = index;
        return buf;
    }

    /// <summary>Reads <paramref name="dest"/>.Length bytes of the data from <paramref name="offset"/> (zeros past its end).</summary>
    public void Read(long offset, Span<byte> dest)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        while (!dest.IsEmpty)
        {
            if (offset >= (long)HunkCount * HunkBytes) { dest.Clear(); return; }
            int hunk = (int)(offset / HunkBytes), inHunk = (int)(offset % HunkBytes);
            int n = Math.Min(dest.Length, HunkBytes - inHunk);
            Hunk(hunk).Slice(inHunk, n).CopyTo(dest);
            dest = dest[n..];
            offset += n;
        }
    }

    /// <summary>
    /// Decodes every hunk (checking each one's CRC-16), then the data's SHA-1 and the overall SHA-1 against the header's.
    /// <paramref name="progress"/> hears the hunks done. Returns null when everything matches, else what did not.
    /// </summary>
    public string? Verify(Action<int>? progress = null)
    {
        using var data = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        for (int i = 0; i < HunkCount; i++)
        {
            ReadOnlySpan<byte> h;
            try { h = Hunk(i); }
            catch (InvalidDataException e) { return e.Message; }
            long left = LogicalBytes - (long)i * HunkBytes;
            data.AppendData(h[..(int)Math.Min(left, HunkBytes)]);
            if ((i & 1023) == 1023) progress?.Invoke(i + 1);
        }
        progress?.Invoke(HunkCount);
        var dataSha = data.GetHashAndReset();
        // an uncompressed CHD written by chdman leaves both hashes zero
        if (!DataSha1.AsSpan().ContainsAnyExcept((byte)0)) return null;
        if (!dataSha.AsSpan().SequenceEqual(DataSha1)) return "The data's SHA-1 does not match the CHD's header.";
        if (!OverallSha1(dataSha).AsSpan().SequenceEqual(Sha1)) return "The overall SHA-1 (data and metadata) does not match the CHD's header.";
        return null;
    }

    /// <summary>
    /// The overall SHA-1: of the data's SHA-1 followed by, for each metadata entry marked for it (flag bit 0), its tag and the
    /// SHA-1 of its data, those 24-byte records in ascending byte order.
    /// </summary>
    public byte[] OverallSha1(ReadOnlySpan<byte> dataSha1)
    {
        var records = new List<byte[]>();
        foreach (var m in Metadata)
        {
            if ((m.Flags & 1) == 0) continue;
            var r = new byte[24];
            for (int i = 0; i < 4; i++) r[i] = (byte)(i < m.Tag.Length ? m.Tag[i] : ' ');
            SHA1.HashData(m.Data, r.AsSpan(4));
            records.Add(r);
        }
        records.Sort((a, b) => a.AsSpan().SequenceCompareTo(b));
        using var all = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        all.AppendData(dataSha1);
        foreach (var r in records) all.AppendData(r);
        return all.GetHashAndReset();
    }

    /// <summary>CRC-16 as the map and hunks use it: polynomial 1021h, most significant bit first, initial FFFFh.</summary>
    public static ushort Crc16(ReadOnlySpan<byte> data)
    {
        uint c = 0xFFFF;
        foreach (byte b in data) c = (c << 8 ^ Crc16Table[(c >> 8 ^ b) & 0xFF]) & 0xFFFF;
        return (ushort)c;
    }

    static readonly ushort[] Crc16Table = BuildCrc16();
    static ushort[] BuildCrc16()
    {
        var t = new ushort[256];
        for (int i = 0; i < 256; i++)
        {
            int c = i << 8;
            for (int k = 0; k < 8; k++) c = (c & 0x8000) != 0 ? c << 1 ^ 0x1021 : c << 1;
            t[i] = (ushort)c;
        }
        return t;
    }

    static string FourCc(uint v) => new([(char)(v >> 24), (char)(v >> 16 & 0xFF), (char)(v >> 8 & 0xFF), (char)(v & 0xFF)]);

    /// <summary>Closes the file.</summary>
    public void Dispose() => _s.Dispose();
}
