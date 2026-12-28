using System.IO.Compression;
using System.Buffers.Binary;
using System.Text;

namespace NesCore.Media;

/// <summary>
/// A file inside a .zip, opened for seeking and read a piece at a time, so a big entry is never loaded whole. A stored entry is
/// read in place at its data offset, so a seek costs nothing. A deflated entry is inflated as it is read: reading on is cheap,
/// but a seek back starts the inflation again from the first byte and a seek forward inflates the bytes it skips, so a deflated
/// entry should be read in order. Each stream opens the zip file for its own window, so the archive is not held open by a caller.
/// </summary>
public sealed class ZipEntryStream : Stream
{
    /// <summary>Largest central directory read (a zip with more is refused).</summary>
    const int MaxDirectory = 8 << 20;

    readonly Func<Stream> _openZip;
    readonly long _dataOffset, _size, _compressedSize;
    readonly bool _deflate;
    Stream? _raw;          // stored: the zip file positioned in the entry; deflated: the compressed bytes
    DeflateStream? _inflate;
    long _pos;
    byte[]? _skip;         // the buffer a forward seek of a deflated entry reads through (allocated once, not per seek)

    /// <summary>The entry is deflated (inflated as it is read), not stored.</summary>
    public bool Deflated => _deflate;

    ZipEntryStream(Func<Stream> openZip, long dataOffset, long compressedSize, long size, bool deflate)
    {
        _openZip = openZip; _dataOffset = dataOffset; _size = size; _deflate = deflate; _compressedSize = compressedSize;
        _raw = Window(compressedSize);
        if (deflate) _inflate = new DeflateStream(_raw, CompressionMode.Decompress, leaveOpen: true);
    }

    /// <summary>The entry named <paramref name="entryName"/> (a path inside the zip, '/' separated, compared without case), or
    /// null when the zip has no such entry, the entry is encrypted or in a method other than stored or deflate, or the archive
    /// is not a readable zip. <paramref name="openZip"/> opens the zip file (called again for each read window and inflation).</summary>
    public static ZipEntryStream? Open(Func<Stream> openZip, string entryName)
    {
        ArgumentNullException.ThrowIfNull(openZip);
        ArgumentNullException.ThrowIfNull(entryName);
        using var zip = openZip();
        var entry = FindEntry(zip, entryName);
        if (entry == null) return null;
        var (method, flags, compressed, size, localOffset) = entry.Value;
        if ((flags & 1) != 0) return null; // encrypted
        if (method is not (0 or 8)) return null;
        var local = new byte[30];
        zip.Seek(localOffset, SeekOrigin.Begin);
        if (zip.ReadAtLeast(local, 30, throwOnEndOfStream: false) < 30 || BinaryPrimitives.ReadUInt32LittleEndian(local) != 0x04034B50) return null;
        long data = localOffset + 30 + BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(26)) + BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(28));
        if (data + compressed > zip.Length) return null;
        return new ZipEntryStream(openZip, data, compressed, size, method == 8);
    }

    /// <summary>The entry named <paramref name="entryName"/>, opened for reading at random positions: a stored entry in place, a
    /// deflated one through <see cref="SeekableInflateStream"/> (a seek back inflates at most about 1 MiB, not the whole entry
    /// again). Null as for <see cref="Open"/>. A disc's track files in a zip are read this way.</summary>
    public static Stream? OpenSeekable(Func<Stream> openZip, string entryName)
    {
        var s = Open(openZip, entryName);
        if (s == null || !s._deflate) return s;
        var raw = s.Window(s._compressedSize);
        long size = s._size;
        s.Dispose();
        return new SeekableInflateStream(raw, size);
    }

    /// <summary>The names of the zip's entries (in directory order), or an empty list for a file that is not a readable zip.</summary>
    public static List<string> EntryNames(Func<Stream> openZip)
    {
        ArgumentNullException.ThrowIfNull(openZip);
        var names = new List<string>();
        using var zip = openZip();
        FindEntry(zip, null, names);
        return names;
    }

    static (ushort Method, ushort Flags, long Compressed, long Size, long LocalOffset)? FindEntry(Stream zip, string? entryName, List<string>? names = null)
    {
        long len = zip.Length;
        if (len < 22) return null;
        // the end-of-central-directory record is the last 22 bytes plus a comment of up to 64 KiB
        int tail = (int)Math.Min(len, 22 + 0xFFFF);
        var end = new byte[tail];
        zip.Seek(len - tail, SeekOrigin.Begin);
        zip.ReadExactly(end);
        int e = -1;
        for (int i = tail - 22; i >= 0; i--)
            if (BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(i)) == 0x06054B50) { e = i; break; }
        if (e < 0) return null;
        uint count = BinaryPrimitives.ReadUInt16LittleEndian(end.AsSpan(e + 10));
        uint dirSize = BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(e + 12));
        uint dirOffset = BinaryPrimitives.ReadUInt32LittleEndian(end.AsSpan(e + 16));
        if (count == 0xFFFF || dirSize == 0xFFFFFFFF || dirOffset == 0xFFFFFFFF) return null; // zip64: not read
        if (dirSize > MaxDirectory || (long)dirOffset + dirSize > len) return null;
        var dir = new byte[dirSize];
        zip.Seek(dirOffset, SeekOrigin.Begin);
        zip.ReadExactly(dir);
        int p = 0;
        for (uint n = 0; n < count && p + 46 <= dir.Length; n++)
        {
            var h = dir.AsSpan(p);
            if (BinaryPrimitives.ReadUInt32LittleEndian(h) != 0x02014B50) return null;
            int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(h[28..]), extra = BinaryPrimitives.ReadUInt16LittleEndian(h[30..]), comment = BinaryPrimitives.ReadUInt16LittleEndian(h[32..]);
            if (p + 46 + nameLen > dir.Length) return null;
            string name = Encoding.UTF8.GetString(dir, p + 46, nameLen);
            names?.Add(name);
            if (entryName != null && string.Equals(name, entryName, StringComparison.OrdinalIgnoreCase))
            {
                uint compressed = BinaryPrimitives.ReadUInt32LittleEndian(h[20..]), size = BinaryPrimitives.ReadUInt32LittleEndian(h[24..]);
                uint local = BinaryPrimitives.ReadUInt32LittleEndian(h[42..]);
                if (compressed == 0xFFFFFFFF || size == 0xFFFFFFFF || local == 0xFFFFFFFF) return null;
                return (BinaryPrimitives.ReadUInt16LittleEndian(h[10..]), BinaryPrimitives.ReadUInt16LittleEndian(h[8..]), compressed, size, local);
            }
            p += 46 + nameLen + extra + comment;
        }
        return null;
    }

    /// <summary>The raw bytes of the entry from its data offset, a window of <paramref name="length"/> bytes (the zip file stays open).</summary>
    Stream Window(long length)
    {
        var s = _openZip();
        return new SubRange(s, _dataOffset, length);
    }

    /// <summary>The raw window over the zip file (its own stream, closed with the entry).</summary>
    sealed class SubRange(Stream inner, long start, long length) : Stream
    {
        long _at;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _at; set => _at = Math.Clamp(value, 0, length); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            int want = (int)Math.Min(count, length - _at);
            if (want <= 0) return 0;
            if (inner.Position != start + _at) inner.Seek(start + _at, SeekOrigin.Begin);
            int n = inner.Read(buffer, offset, want);
            _at += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            Position = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _at + offset, _ => length + offset };
            return _at;
        }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => _size;
    public override long Position
    {
        get => _pos;
        set => Seek(value, SeekOrigin.Begin);
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        if (_pos >= _size) return 0;
        int want = (int)Math.Min(count, _size - _pos);
        int n = _deflate ? _inflate!.Read(buffer, offset, want) : _raw!.Read(buffer, offset, want);
        _pos += n;
        return n;
    }

    public override long Seek(long offset, SeekOrigin origin)
    {
        long target = origin switch { SeekOrigin.Begin => offset, SeekOrigin.Current => _pos + offset, _ => _size + offset };
        if (target < 0) throw new IOException("Seek before the start of the entry");
        target = Math.Min(target, _size);
        if (!_deflate)
        {
            _raw!.Seek(target, SeekOrigin.Begin);
            _pos = target;
            return _pos;
        }
        if (target == _pos) return _pos;
        if (target < _pos) Restart();
        _skip ??= new byte[65536];
        while (_pos < target)
        {
            int n = _inflate!.Read(_skip, 0, (int)Math.Min(_skip.Length, target - _pos));
            if (n <= 0) throw new IOException("The zip entry ends before the seek position");
            _pos += n;
        }
        return _pos;
    }

    /// <summary>Starts a deflated entry again from its first byte.</summary>
    void Restart()
    {
        _inflate?.Dispose();
        _raw?.Dispose();
        _raw = Window(_compressedSize);
        _inflate = new DeflateStream(_raw, CompressionMode.Decompress, leaveOpen: true);
        _pos = 0;
    }

    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inflate?.Dispose();
            _raw?.Dispose();
        }
        base.Dispose(disposing);
    }
}
