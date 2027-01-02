using System.IO.Compression;

namespace NesCore.Media;

/// <summary>
/// A .7z archive, read from a seekable stream: its file list from the header (SevenZipArchive.Header.cs), and the files' bytes
/// decoded as they are read, a folder (a compressed block; a solid archive keeps many files in one) at a time, so a disc of
/// hundreds of megabytes streams to its destination without being held in memory. Coders read: Copy, LZMA, LZMA2
/// (<see cref="LzmaStream"/>), Deflate (.NET's own inflater) and Delta. Refused with an <see cref="InvalidDataException"/> the
/// user can read: an encrypted archive (AES), other coders (PPMd, BZip2, Deflate64, the BCJ / BCJ2 executable filters, ARM and the
/// others), and damage (a bad header, a CRC that does not match, data that ends early). Written from 7zFormat.txt and the LZMA
/// specification (docs/cleanroom/ARCHIVES.md).
/// </summary>
public sealed partial class SevenZipArchive : IDisposable
{
    /// <summary>The six bytes a 7z archive starts with.</summary>
    public static ReadOnlySpan<byte> Signature => [(byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C];

    readonly Stream _file;
    readonly bool _own;
    Streams _streams = new();
    List<SevenZipEntry> _entries = [];

    SevenZipArchive(Stream file, bool own) { _file = file; _own = own; }

    /// <summary>The files and folders, in the archive's order.</summary>
    public IReadOnlyList<SevenZipEntry> Entries => _entries;

    /// <summary>True when <paramref name="data"/> starts with the 7z signature.</summary>
    public static bool IsSevenZip(ReadOnlySpan<byte> data) => data.Length >= 6 && data[..6].SequenceEqual(Signature);

    /// <summary>True for a ".7z" name.</summary>
    public static bool IsSevenZipName(string fileName) =>
        fileName != null && Path.GetExtension(fileName).Equals(".7z", StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens the archive in <paramref name="stream"/> (seekable; disposed with the archive unless
    /// <paramref name="leaveOpen"/>). Throws <see cref="InvalidDataException"/> when it is not a 7z archive or its header is
    /// damaged, encrypted or in a form BeamRacer does not read.</summary>
    public static SevenZipArchive Open(Stream stream, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanSeek) throw new ArgumentException("A 7z archive is read from a seekable stream.", nameof(stream));
        var a = new SevenZipArchive(stream, !leaveOpen);
        try
        {
            a.ReadSignatureHeader();
            return a;
        }
        catch (Exception e) when (e is EndOfStreamException or OverflowException or ArgumentOutOfRangeException)
        {
            a.Dispose();
            throw Bad();
        }
        catch
        {
            a.Dispose();
            throw;
        }
    }

    /// <summary>Opens the archive at <paramref name="path"/>.</summary>
    public static SevenZipArchive Open(string path) =>
        Open(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan));

    void ReadSignatureHeader()
    {
        Span<byte> h = stackalloc byte[32];
        _file.Position = 0;
        if (_file.ReadAtLeast(h, 32, throwOnEndOfStream: false) < 32 || !IsSevenZip(h)) throw new InvalidDataException("This is not a 7z archive.");
        if (h[6] != 0) throw new InvalidDataException($"This 7z archive is of format version {h[6]}.{h[7]}, which BeamRacer does not read.");
        if (Crc32(h[12..32]) != BitConverter.ToUInt32(h[8..12])) throw Bad();
        ulong nextOffset = BitConverter.ToUInt64(h[12..20]), nextSize = BitConverter.ToUInt64(h[20..28]);
        uint nextCrc = BitConverter.ToUInt32(h[28..32]);
        if (nextSize == 0) return; // an empty archive
        if (nextSize > MaxHeaderBytes || nextOffset > (ulong)_file.Length || 32 + nextOffset + nextSize > (ulong)_file.Length)
            throw new InvalidDataException("The 7z archive is cut short or its header is damaged.");
        var header = new byte[nextSize];
        _file.Position = 32 + (long)nextOffset;
        _file.ReadExactly(header);
        if (Crc32(header) != nextCrc) throw Bad();
        ReadHeader(header, header.Length, 0);
    }

    /// <summary>The unpacked output of folder <paramref name="folder"/> of <paramref name="s"/>, decoded as it is read.</summary>
    Stream FolderStream(Streams s, int folder)
    {
        var f = s.Folders[folder];
        // where each of the folder's pack streams starts in the file
        var packStart = new long[f.Packed.Length];
        long pos = 32 + s.PackPos;
        // every size is below 2^40 (the header's limit), so the sums cannot overflow
        for (int i = 0; i < f.FirstPack; i++) pos += s.PackSizes[i];
        for (int i = 0; i < f.Packed.Length; i++)
        {
            packStart[i] = pos;
            pos += s.PackSizes[f.FirstPack + i];
        }
        if (pos > _file.Length) throw new InvalidDataException("The 7z archive is cut short.");
        foreach (var c in f.Coders)
            if (c.InStreams != 1 || c.OutStreams != 1) throw Unsupported(c);
        return OutStream(s, f, packStart, f.MainOut, 0);
    }

    Stream OutStream(Streams s, FolderInfo f, long[] packStart, int outIndex, int depth)
    {
        if (depth > f.Coders.Length) throw Bad();
        // every coder has one in and one out stream here, so coder i owns out stream i and in stream i
        var coder = f.Coders[outIndex];
        long size = f.UnpackSizes[outIndex];
#pragma warning disable CA2000 // each coder's input passes to the decoder reading it, which closes it (the catch below closes it when the decoder is refused)
        Stream input;
        int bound = Array.FindIndex(f.Bind, p => p.In == outIndex);
        if (bound >= 0) input = OutStream(s, f, packStart, (int)f.Bind[bound].Out, depth + 1);
        else
        {
            int p = Array.IndexOf(f.Packed, (long)outIndex);
            if (p < 0) throw Bad();
            input = new WindowStream(_file, packStart[p], s.PackSizes[f.FirstPack + p]);
        }
        try { return Decoder(coder, input, size); }
        catch { input.Dispose(); throw; }
#pragma warning restore CA2000
    }

    // each decoder owns its input stream and closes it
#pragma warning disable CA2000 // the returned stream owns the ones made here
    static Stream Decoder(Coder c, Stream input, long size)
    {
        var id = c.Id;
        if (id is [0x00]) return new WindowStream(input, 0, size);
        if (id is [0x03, 0x01, 0x01]) return new LzmaStream(input, c.Props, false, size);
        if (id is [0x21]) return new LzmaStream(input, c.Props, true, size);
        if (id is [0x04, 0x01, 0x08]) return new WindowStream(new DeflateStream(input, CompressionMode.Decompress), 0, size);
        if (id is [0x03])
        {
            if (c.Props.Length != 1) throw Bad();
            return new DeltaStream(new WindowStream(input, 0, size), c.Props[0] + 1);
        }
        throw Unsupported(c);
    }
#pragma warning restore CA2000

    static InvalidDataException Unsupported(Coder c)
    {
        var id = c.Id;
        string what = id switch
        {
            [0x06, 0xF1, 0x07, 0x01] => "is encrypted (password-protected)",
            [0x03, 0x04, 0x01] => "uses PPMd compression",
            [0x04, 0x02, 0x02] => "uses BZip2 compression",
            [0x04, 0x01, 0x09] => "uses Deflate64 compression",
            [0x03, 0x03, 0x01, 0x03] or [0x04] => "uses the x86 executable filter (BCJ)",
            [0x03, 0x03, 0x01, 0x1B] => "uses the x86 executable filter BCJ2",
            [0x03, 0x03, ..] or [0x05] or [0x06] or [0x07] or [0x08] or [0x09] or [0x0A] => "uses an executable filter",
            _ => $"uses a coder ({Convert.ToHexString(id)})",
        };
        return new InvalidDataException(id is [0x06, 0xF1, 0x07, 0x01]
            ? "The 7z archive is encrypted (password-protected); BeamRacer does not read encrypted archives."
            : $"The 7z archive {what} that BeamRacer does not read. Repack it with LZMA or LZMA2 (7-Zip's default).");
    }

    static InvalidDataException Damaged() => new("The 7z archive's data is damaged (a CRC does not match or the data ends early).");

    /// <summary>
    /// Streams the files in <paramref name="wanted"/> to the streams <paramref name="sink"/> gives for them (null: the file is
    /// decoded and checked but not kept), each folder decoded once from its start to its last wanted file. Each file's CRC is
    /// checked after its last byte: a mismatch throws <see cref="InvalidDataException"/> (the sink has then had damaged bytes;
    /// the caller throws them away). <paramref name="maxBytes"/> caps the sum of the wanted files' sizes.
    /// </summary>
    public void Extract(IEnumerable<SevenZipEntry> wanted, Func<SevenZipEntry, Stream?> sink, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        ArgumentNullException.ThrowIfNull(sink);
        var all = wanted.ToList();
        var want = all.Where(e => e.Folder >= 0 && e.Size > 0).Distinct().ToList();
        if (want.Sum(e => e.Size) > maxBytes) throw new InvalidDataException($"The files in the 7z archive are too large (over {maxBytes >> 20} MB).");
        foreach (var empty in all.Where(x => !x.IsDirectory && x.Size == 0)) sink(empty)?.Flush(); // empty files: nothing to decode
        var buf = new byte[1 << 16];
        foreach (var group in want.GroupBy(e => e.Folder).OrderBy(g => g.Key))
        {
            var inFolder = _entries.Where(e => e.Folder == group.Key).OrderBy(e => e.FolderOffset).ToList();
            long last = group.Max(e => e.FolderOffset);
            var set = group.ToHashSet();
#pragma warning disable CA2000 // a using declaration: closed when the folder is done
            using var fs = FolderStream(_streams, group.Key);
#pragma warning restore CA2000
            foreach (var e in inFolder)
            {
                if (e.FolderOffset > last) break;
                var dest = set.Contains(e) ? sink(e) : null;
                uint crc = 0xFFFFFFFF;
                long left = e.Size;
                while (left > 0)
                {
                    int n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left));
                    if (n <= 0) throw Damaged();
                    crc = Crc32Update(crc, buf.AsSpan(0, n));
                    dest?.Write(buf, 0, n);
                    left -= n;
                }
                if (e.Crc is { } want2 && ~crc != want2) throw Damaged();
            }
        }
    }

    /// <summary>A whole file's bytes (at most <paramref name="max"/>, else <see cref="InvalidDataException"/>).</summary>
    public byte[] ReadEntry(SevenZipEntry entry, long max)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.Size > max || entry.Size > Array.MaxLength) throw new InvalidDataException($"{entry.FileName}: too large ({entry.Size >> 20} MB)");
        var ms = new MemoryStream((int)entry.Size);
        Extract([entry], _ => ms, max);
        return ms.Length == ms.Capacity ? ms.GetBuffer() : ms.ToArray();
    }

    /// <summary>The first <paramref name="count"/> bytes of a file (fewer when it is shorter), decoded no further than that; its
    /// CRC is not checked (the file is not read to its end).</summary>
    public byte[] ReadHead(SevenZipEntry entry, int count)
    {
        ArgumentNullException.ThrowIfNull(entry);
        int n = (int)Math.Min(count, entry.Size);
        var head = new byte[n];
        if (n == 0) return head;
        using var fs = FolderStream(_streams, entry.Folder);
        var buf = new byte[1 << 16];
        long skip = entry.FolderOffset;
        while (skip > 0)
        {
            int r = fs.Read(buf, 0, (int)Math.Min(buf.Length, skip));
            if (r <= 0) throw Damaged();
            skip -= r;
        }
        if (fs.ReadAtLeast(head, n, throwOnEndOfStream: false) != n) throw Damaged();
        return head;
    }

    /// <summary>The bytes of the folder decoded before <paramref name="entry"/>'s first byte (what reaching it costs).</summary>
    public static long BytesBefore(SevenZipEntry entry) => entry?.FolderOffset ?? 0;

    /// <summary>Closes the archive's stream (unless it was opened to stay open).</summary>
    public void Dispose()
    {
        if (_own) _file.Dispose();
    }

    /// <summary>
    /// The archive in <paramref name="data"/> as a zip of stored entries with the same names (folders left out), for the loaders
    /// that look into zips: a game kept in a .7z then opens everywhere a zipped one does. Throws
    /// <see cref="InvalidDataException"/> when the files hold more than <paramref name="maxBytes"/> together or the archive is
    /// refused.
    /// </summary>
    public static byte[] ToZip(byte[] data, long maxBytes)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var a = Open(new MemoryStream(data, false));
        var files = a.Entries.Where(e => !e.IsDirectory).ToList();
        if (files.Sum(e => e.Size) > maxBytes) throw new InvalidDataException($"The files in the 7z archive are too large (over {maxBytes >> 20} MB).");
        var output = new MemoryStream();
        using (var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            var open = new Dictionary<SevenZipEntry, Stream>();
            try
            {
                a.Extract(files, e =>
                {
                    // the entry before this one is complete: a zip takes one open entry at a time
                    foreach (var o in open.Values) o.Dispose();
                    open.Clear();
                    var s = zip.CreateEntry(e.Name, CompressionLevel.NoCompression).Open();
                    open[e] = s;
                    return s;
                }, maxBytes);
            }
            finally
            {
                foreach (var o in open.Values) o.Dispose();
            }
        }
        return output.ToArray();
    }

    static uint[]? _crcTable;

    /// <summary>CRC32 (the zip / 7z polynomial EDB88320h).</summary>
    public static uint Crc32(ReadOnlySpan<byte> data) => ~Crc32Update(0xFFFFFFFF, data);

    static uint Crc32Update(uint crc, ReadOnlySpan<byte> data)
    {
        var t = _crcTable;
        if (t == null)
        {
            t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ c >> 1 : c >> 1;
                t[i] = c;
            }
            _crcTable = t;
        }
        foreach (byte b in data) crc = t[(crc ^ b) & 0xFF] ^ crc >> 8;
        return crc;
    }

    /// <summary>A window of another stream: <paramref name="length"/> bytes from <paramref name="start"/> (a seekable base is
    /// positioned before every read, so windows of one file can be read in turn; a stream that cannot seek is read on).</summary>
    sealed class WindowStream(Stream inner, long start, long length) : Stream
    {
        long _pos;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            long left = length - _pos;
            if (left <= 0) return 0;
            if (buffer.Length > left) buffer = buffer[..(int)left];
            if (inner.CanSeek) inner.Position = start + _pos;
            int n = inner.Read(buffer);
            _pos += n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        // the archive's file is shared by every window and closed by the archive; a decoder's stream is this window's own
        protected override void Dispose(bool disposing)
        {
            if (disposing && !inner.CanSeek) inner.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>The Delta filter: each byte is the sum of the stored byte and the byte <c>distance</c> before it.</summary>
    sealed class DeltaStream(Stream inner, int distance) : Stream
    {
        readonly byte[] _hist = new byte[256];
        int _h;
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = inner.Read(buffer);
            for (int i = 0; i < n; i++)
            {
                byte b = (byte)(buffer[i] + _hist[(_h - distance) & 0xFF]);
                buffer[i] = b;
                _hist[_h] = b;
                _h = (_h + 1) & 0xFF;
            }
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) inner.Dispose();
            base.Dispose(disposing);
        }
    }
}
