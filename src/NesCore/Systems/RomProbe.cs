using System.Buffers.Binary;
using System.IO.Compression;

namespace NesCore.Systems;

/// <summary>
/// What the first bytes of a game file say, for the library scan: the system and, for an iNES image, the mapper. A zip is read
/// from the start as a stream (local file headers, PKWARE APPNOTE 4.3.7), so it works on streams that cannot seek (Android
/// content uris) and costs a few hundred bytes per file instead of the central directory at the end. The entry's name decides
/// first; its first 0x150 bytes refine it (a Game Boy header's CGB flag 0x0143 says Color or not, Pan Docs "The Cartridge
/// Header") or decide when the name says nothing (iNES / FDS / NSF / UNIF magic, the Game Boy logo at 0x0104, a Game &amp; Watch
/// program's size and page layout: <see cref="RomFiles.IsGameAndWatchProgram"/>). A .bin is listed only as a Game &amp; Watch
/// program (by its content, or inside the set's folder: <see cref="RomFiles.InGameAndWatchFolder"/>).
/// </summary>
public readonly record struct RomProbe(ConsoleSystem? System, int Mapper)
{
    /// <summary>Bytes of an entry looked at: the Game Boy header ends at 0x014F.</summary>
    static int HeadBytes => Math.Max(0x150, Platforms.ProbeBytesNeeded); // plugin platforms may ask for more (Platforms.MaxProbeBytes)
    /// <summary>Compressed bytes read to inflate <see cref="HeadBytes"/> (a stored or deflated header is far smaller).</summary>
    const int MaxCompressedHead = 8 << 10;
    /// <summary>At most this much of a solid 7z is decoded to reach the first bytes of the file that is probed.</summary>
    const long MaxSevenZipSkip = 4 << 20;
    /// <summary>Entries looked at before giving up, and the largest entry skipped to reach the next one.</summary>
    const int MaxEntries = 16, MaxSkip = 1 << 20;

    /// <summary>Not a game this app runs: a zip of archives (a whole ROM set zipped up), or a zip with nothing of ours in it (no
    /// entry named or shaped like an NES / Famicom Disk / Game Boy image: a Sega, Atari or Super Nintendo game, a damaged zip).</summary>
    public static readonly RomProbe NotAGame = new(null, -1);

    /// <summary>Probes a file on disk. Never throws for a damaged or unreadable file: the name decides then (an unreadable zip is
    /// <see cref="NotAGame"/>).</summary>
    public static RomProbe OfFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096);
            return OfStream(fs, path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return ByName(path);
        }
    }

    /// <summary>The bytes whose header names a music rip's chips: a VGZ's header is inside its gzip, so its first 256 bytes are
    /// inflated from the head (the rest of the file is not read); the raw bytes when they do not inflate, or for any other file.</summary>
    static ReadOnlySpan<byte> VgmHead(string fileName, ReadOnlySpan<byte> head)
    {
        if (!fileName.EndsWith(".vgz", StringComparison.OrdinalIgnoreCase) || head.Length < 2 || head[0] != 0x1F || head[1] != 0x8B) return head;
        try
        {
            using var z = new GZipStream(new MemoryStream(head.ToArray()), CompressionMode.Decompress);
            var buf = new byte[0x100];
            return buf.AsSpan(0, z.ReadAtLeast(buf, buf.Length, false));
        }
        catch (InvalidDataException) { return head; } // a damaged gzip: the name decides
        catch (IOException) { return head; }
    }

    /// <summary>When the content cannot be read: a loose file by its extension (the NES loader reads odd-named images by content),
    /// a zip is not listed.</summary>
    static RomProbe ByName(string name) =>
        RomFiles.SystemOfName(name) is { } s ? new(s, -1)
        : Music.MusicFormats.SystemOfName(name) is { } m ? new(m, -1)
        : name.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase) ? NotAGame : RomFiles.InGameAndWatchFolder(name) ? new(ConsoleSystem.GameAndWatch, -1)
        : IsArchiveName(name) || RomFiles.IsBinName(name) ? NotAGame : new(ConsoleSystem.Nes, -1);

    /// <summary>Probes an open stream positioned at the start of the file; <paramref name="fileName"/> gives the extension (a path
    /// also its folders), <paramref name="size"/> the file's size when the stream cannot say it (-1: unknown). Reads only from the
    /// start (no seeking). Never throws for bad content.</summary>
    public static RomProbe OfStream(Stream s, string fileName, long size = -1)
    {
        ArgumentNullException.ThrowIfNull(s);
        try
        {
            if (s.CanSeek) size = s.Length - s.Position;
            var head = new byte[HeadBytes];
            int n = s.ReadAtLeast(head, 4, false);
            if (n >= 4 && RomFiles.IsZip(head))
            {
                int more = s.ReadAtLeast(head.AsSpan(n), head.Length - n, false);
                using var zip = new PrefixStream(head, n + more, s); // disposing it leaves the caller's stream open
                var z = OfZip(zip);
                return z.System == null && RomFiles.InGameAndWatchFolder(fileName) ? new(ConsoleSystem.GameAndWatch, -1) : z;
            }
            n += s.ReadAtLeast(head.AsSpan(n), head.Length - n, false);
            if (Media.SevenZipArchive.IsSevenZip(head.AsSpan(0, n))) return OfSevenZip(s, fileName);
            // music: a rip under the console its header names (a VGM's chips), a playlist of music under "Music"
            if (Music.MusicFormats.IsMusicName(fileName))
                return new(Music.MusicFormats.SystemOfContent(fileName, VgmHead(fileName, head.AsSpan(0, n))) ?? ConsoleSystem.Music, -1);
            if (fileName.EndsWith(".m3u", StringComparison.OrdinalIgnoreCase))
            {
                if (size > Music.MusicLimits.MaxPlaylistBytes) return NotAGame;
                var all = new byte[Math.Max(size, n)]; // the list's own size (checked above to be at most the playlist cap), not the cap: probing a library probes many
                head.AsSpan(0, n).CopyTo(all);
                int got = n + s.ReadAtLeast(all.AsSpan(n), all.Length - n, false);
                return Music.MusicPlaylist.IsMusicText(Music.MusicPlaylist.Decode(all[..got])) ? new(ConsoleSystem.Music, -1) : NotAGame;
            }
            var p = Classify(fileName, head.AsSpan(0, n), size);
            return p.System == null ? ByName(fileName) : p; // unknown content: by the name (the NES loader reads headerless images)
        }
        catch (Exception e) when (e is IOException or InvalidDataException or NotSupportedException)
        {
            return ByName(fileName);
        }
    }

    /// <summary>The system of a file called <paramref name="name"/> starting with <paramref name="head"/>; null system when neither
    /// says anything.</summary>
    static RomProbe Classify(string name, ReadOnlySpan<byte> head, long size)
    {
        var byName = RomFiles.SystemOfName(name);
        if (head.Length >= 16 && head[0] == 'N' && head[1] == 'E' && head[2] == 'S' && head[3] == 0x1A)
        {
            int m = (head[6] >> 4) | (head[7] & 0xF0);
            if ((head[7] & 0x0C) == 0x08) m |= (head[8] & 0x0F) << 8; // NES 2.0 mapper bits 8-11
            return new(ConsoleSystem.Nes, m);
        }
        if (head.Length >= 0x144 && head[0x104] == 0xCE && head[0x105] == 0xED && head[0x106] == 0x66 && head[0x107] == 0x66)
            return new((head[0x143] & 0x80) != 0 ? ConsoleSystem.GameBoyColor : ConsoleSystem.GameBoy, -1);
        if (byName == ConsoleSystem.Commodore64) return new(RomFiles.RefineCommodore(name, head), -1);
        if (RomFiles.IsAtariCas(name, head)) return new(ConsoleSystem.Atari8Bit, -1);
        if (RomFiles.HeaderOverRomName(name, head, size) is { } byHeader) return new(byHeader, -1);
        if (byName != null) return new(byName, -1);
        // Mega Drive: "SEGA" at 100h (a .bin is one only by this)
        if (RomFiles.IsMegaDriveContent(head, head.Length)) return new(RomFiles.Is32XContent(head) ? ConsoleSystem.Sega32X : ConsoleSystem.MegaDrive, -1);
        if (StartsWith(head, "FDS\x1A"u8) || StartsWith(head, "\x01*NINTENDO-HVC*"u8) || StartsWith(head, "NESM\x1A"u8)
            || StartsWith(head, "NSFE"u8) || StartsWith(head, "UNIF"u8))
            return new(ConsoleSystem.Nes, -1);
        if (RomFiles.IsGameAndWatchProgram(head, size)) return new(ConsoleSystem.GameAndWatch, -1);
        return Platforms.Probe(head, name, size) is { } plugin ? new(plugin, -1) : new(null, -1);
    }

    static bool StartsWith(ReadOnlySpan<byte> s, ReadOnlySpan<byte> magic) => s.Length >= magic.Length && s[..magic.Length].SequenceEqual(magic);

    static bool IsArchiveName(string name) =>
        name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)
        || name.EndsWith(".rar", StringComparison.OrdinalIgnoreCase);

    /// <summary>A 7z: its file list is at its end, so a stream that can seek is opened as an archive and its first file with a
    /// known name decides (a disc image: the disc console its folder names, else the Sega CD as for a zipped disc, which the library
    /// then refines by folder). That file's first bytes are read as a zip entry's are (an iNES header's mapper) when reaching them
    /// decodes at most <see cref="MaxSevenZipSkip"/> bytes before it, else its name alone decides. A stream that cannot seek (an
    /// Android document) goes by its library set folder, else is <see cref="NotAGame"/>.</summary>
    static RomProbe OfSevenZip(Stream s, string fileName)
    {
        if (!s.CanSeek) return FolderSystem(fileName) is { } byFolder ? new(byFolder, -1) : NotAGame;
        try
        {
            s.Position = 0;
            using var arc = Media.SevenZipArchive.Open(s, leaveOpen: true);
            if (Media.CdImage.SevenZipDiscEntry(arc) != null) return new(RomFiles.CdFolderOf(fileName) ?? ConsoleSystem.SegaCd, -1);
            foreach (var e in arc.Entries)
                if (!e.IsDirectory && !RomPatcher.IsPatchName(e.Name) && RomFiles.SystemOfName(e.Name) is { } sys)
                {
                    if (Media.SevenZipArchive.BytesBefore(e) > MaxSevenZipSkip) return new(sys, -1);
                    try
                    {
                        var p = Classify(e.Name, arc.ReadHead(e, HeadBytes), e.Size);
                        return p.System != null ? p : new(sys, -1);
                    }
                    catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or IOException) { return new(sys, -1); } // a coder it refuses, damaged data
                }
            return NotAGame;
        }
        catch (Exception e) when (e is InvalidDataException or IOException) { return NotAGame; }
    }

    /// <summary>The console a library set folder of the path names ("Sony - Playstation", <see cref="Library.RomIndex.FolderHint"/>).</summary>
    static ConsoleSystem? FolderSystem(string path)
    {
        var parts = path.Split('/', '\\');
        for (int i = parts.Length - 2; i >= 0; i--)
            if (Library.RomIndex.FolderHint(parts[i]).System is { } sys) return sys;
        return null;
    }

    /// <summary>Walks the zip's local headers: the first entry that is a game decides. A zip with nothing recognisable (archives,
    /// another system's games) is <see cref="NotAGame"/>, never NES by default.</summary>
    static RomProbe OfZip(Stream s)
    {
        Span<byte> lh = stackalloc byte[30];
        for (int k = 0; k < MaxEntries; k++)
        {
            if (s.ReadAtLeast(lh, 30, false) < 30 || BinaryPrimitives.ReadUInt32LittleEndian(lh) != 0x04034B50) break;
            int flags = BinaryPrimitives.ReadUInt16LittleEndian(lh[6..]);
            int method = BinaryPrimitives.ReadUInt16LittleEndian(lh[8..]);
            long csize = BinaryPrimitives.ReadUInt32LittleEndian(lh[18..]);
            long usize = BinaryPrimitives.ReadUInt32LittleEndian(lh[22..]);
            int nameLen = BinaryPrimitives.ReadUInt16LittleEndian(lh[26..]), extraLen = BinaryPrimitives.ReadUInt16LittleEndian(lh[28..]);
            var nameBytes = new byte[nameLen];
            if (s.ReadAtLeast(nameBytes, nameLen, false) < nameLen) break;
            if (!Skip(s, extraLen)) break;
            string name = global::System.Text.Encoding.UTF8.GetString(nameBytes);
            bool sizeKnown = (flags & 8) == 0;
            bool encrypted = (flags & 1) != 0;
            bool isDir = name.EndsWith('/') || name.EndsWith('\\');
            if (!isDir && !encrypted && !RomPatcher.IsPatchName(name) && !IsArchiveName(name) && (method is 0 or 8))
            {
                long take = sizeKnown ? Math.Min(csize, MaxCompressedHead) : MaxCompressedHead;
                byte[] head;
                if (sizeKnown)
                {
                    var comp = new byte[take];
                    int got = s.ReadAtLeast(comp, (int)take, false);
                    head = Inflate(new MemoryStream(comp, 0, got), method);
                    csize -= got;
                }
                else head = Inflate(s, method); // the entry's end is unknown: this is the last entry looked at
                var p = Classify(name, head, sizeKnown ? usize : -1);
                if (p.System != null) return p;
                if (!sizeKnown) break;
            }
            else if (!sizeKnown) break;
            if (csize > MaxSkip || !Skip(s, csize)) break;
        }
        return NotAGame;
    }

    static byte[] Inflate(Stream comp, int method)
    {
        var head = new byte[HeadBytes];
        int n;
        if (method == 0) n = comp.ReadAtLeast(head, head.Length, false);
        else
        {
            using var d = new DeflateStream(comp, CompressionMode.Decompress, leaveOpen: true);
            n = d.ReadAtLeast(head, head.Length, false);
        }
        return n == head.Length ? head : head[..n];
    }

    static bool Skip(Stream s, long count)
    {
        if (count <= 0) return true;
        if (s.CanSeek) { s.Seek(count, SeekOrigin.Current); return true; }
        var buf = new byte[(int)Math.Min(count, 81920)];
        while (count > 0)
        {
            int r = s.Read(buf, 0, (int)Math.Min(count, buf.Length));
            if (r <= 0) return false;
            count -= r;
        }
        return true;
    }

    /// <summary>The bytes already read to look for a zip signature, followed by the rest of the stream (read only, forward only).</summary>
    sealed class PrefixStream(byte[] prefix, int length, Stream rest) : Stream
    {
        int _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            if (_pos < length)
            {
                int n = Math.Min(buffer.Length, length - _pos);
                prefix.AsSpan(_pos, n).CopyTo(buffer);
                _pos += n;
                return n;
            }
            return rest.Read(buffer);
        }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
