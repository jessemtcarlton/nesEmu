using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace NesCore.Media;

/// <summary>
/// A PlayStation disc kept in a PSP eboot (EBOOT.PBP, the PSP's package for PlayStation games): the PBP header's eight section
/// offsets (PARAM.SFO, ICON0.PNG, ICON1.PMF, PIC0.PNG, PIC1.PNG, SND0.AT3, DATA.PSP, DATA.PSAR), and in DATA.PSAR one disc
/// ("PSISOIMG0000") or a table of up to five ("PSTITLEIMG000000", their offsets at 200h). A disc's header holds its ID at 400h
/// ("_SLUS_00594"), its table of contents at 800h (10-byte entries in the lead-in's subchannel Q form: control / ADR, track 0,
/// point, the time, 0, the point's minute / second / frame in BCD; points A0h / A1h / A2h give the first and last track and the
/// lead-out) and the index of its blocks at 4000h (32 bytes each: the block's offset from the disc's data at 100000h and its
/// length). A block is 16 raw sectors (9300h bytes), raw-deflate compressed, or stored when its length is 9300h. Sources: the
/// public PSP / PS3 developer wiki pages on PBP and PSISOIMG0000 as remembered, checked against eboots made from discs (black
/// box: the sectors read back with their sync, headers and ISO 9660 volume descriptor); see docs/cleanroom/PS1.md. An eboot
/// sold on the PlayStation Store is encrypted (its disc header and index): refused with a message.
/// </summary>
public sealed partial class CdImage
{
    const int PbpBlockBytes = 16 * RawSectorSize, PbpMaxBlocks = 32256, PbpDataStart = 0x100000;

    /// <summary>True for a ".pbp" name (a PSP eboot of a PlayStation game).</summary>
    public static bool IsPbpName(string fileName) =>
        fileName != null && Path.GetExtension(fileName).Equals(".pbp", StringComparison.OrdinalIgnoreCase);

    /// <summary>The offsets of the discs in an eboot's DATA.PSAR (one, or up to five for a multi-disc game). Throws
    /// <see cref="InvalidDataException"/> for a file that is not an eboot of a PlayStation game.</summary>
    static long[] PbpDiscs(Stream s, string name)
    {
        Span<byte> h = stackalloc byte[0x28];
        s.Position = 0;
        if (s.ReadAtLeast(h, h.Length, throwOnEndOfStream: false) < h.Length || !h[..4].SequenceEqual("\0PBP"u8))
            throw new InvalidDataException($"{name} is not a PSP eboot (PBP file).");
        long psar = BinaryPrimitives.ReadUInt32LittleEndian(h[0x24..]);
        if (psar < 0x28 || psar + 16 > s.Length) throw new InvalidDataException($"{name} is damaged (its DATA.PSAR is outside the file).");
        Span<byte> p = stackalloc byte[16];
        s.Position = psar;
        s.ReadExactly(p);
        if (p[..12].SequenceEqual("PSISOIMG0000"u8)) return [psar];
        if (p.SequenceEqual("PSTITLEIMG000000"u8))
        {
            Span<byte> t = stackalloc byte[20];
            s.Position = psar + 0x200;
            s.ReadExactly(t);
            var list = new List<long>();
            for (int i = 0; i < 5; i++)
            {
                uint o = BinaryPrimitives.ReadUInt32LittleEndian(t[(i * 4)..]);
                if (o == 0) break;
                if (psar + o + PbpDataStart > s.Length) throw new InvalidDataException($"{name} is encrypted (a PlayStation Store download) or damaged: its disc list points outside the file.");
                list.Add(psar + o);
            }
            if (list.Count == 0) throw new InvalidDataException($"{name} lists no discs.");
            return [.. list];
        }
        if (p[..8].SequenceEqual("NPUMDIMG"u8)) throw new InvalidDataException($"{name} is a PSP game, not a PlayStation one.");
        throw new InvalidDataException($"{name} holds no PlayStation disc (no PSISOIMG in its DATA.PSAR), or it is encrypted.");
    }

    /// <summary>The number of discs in the eboot at <paramref name="path"/> (0 when it is not one).</summary>
    public static int PbpDiscCount(string path)
    {
        try
        {
            using var s = File.OpenRead(path);
            return PbpDiscs(s, Path.GetFileName(path)).Length;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Opens disc <paramref name="disc"/> (0 = the first) of the eboot in <paramref name="stream"/> (seekable; the image
    /// owns it). Throws <see cref="InvalidDataException"/> for an encrypted or damaged eboot.</summary>
    public static CdImage FromPbp(string name, Stream stream, int disc = 0)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try
        {
            var discs = PbpDiscs(stream, name);
            if ((uint)disc >= (uint)discs.Length) throw new InvalidDataException($"{name} has {discs.Length} disc(s), not {disc + 1}.");
            long b = discs[disc];
            var head = new byte[PbpDataStart];
            stream.Position = b;
            stream.ReadExactly(head);
            string label = discs.Length > 1 ? $"{name} (disc {disc + 1})" : name;
            if (!PbpTocLooksPlain(head))
                throw new InvalidDataException($"{label} is encrypted (a PlayStation Store download). BeamRacer reads eboots made from a disc, which are not encrypted.");
            // the block index: offset (from the disc's data) and length of each 16-sector block, up to the first empty one
            var offsets = new List<long>();
            var lengths = new List<int>();
            for (int i = 0; i < PbpMaxBlocks; i++)
            {
                int e = 0x4000 + i * 32;
                if (e + 32 > head.Length) break;
                uint off = BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(e));
                int len = BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(e + 4));
                if (len == 0) break;
                if (len > PbpBlockBytes || b + PbpDataStart + off + len > stream.Length)
                    throw new InvalidDataException($"{label} is damaged (block {i} is outside the file).");
                offsets.Add(b + PbpDataStart + off);
                lengths.Add(len);
            }
            if (offsets.Count == 0) throw new InvalidDataException($"{label} holds no disc data.");
#pragma warning disable CA2000 // the view passes to the image, which closes it (a failure before that closes the stream below)
            var view = new PbpDiscStream(stream, [.. offsets], [.. lengths]);
#pragma warning restore CA2000
            var tracks = PbpTracks(head, view, out int leadOut);
            return new CdImage(label, tracks, leadOut, [label], [view.Length], _ => throw new InvalidDataException(label + " was closed"), [view]);
        }
        catch (EndOfStreamException)
        {
            stream.Dispose();
            throw new InvalidDataException($"{name} is cut short (it ends inside its disc's header).");
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    /// <summary>Opens every disc of the eboot at <paramref name="path"/>.</summary>
    public static List<CdImage> OpenPbp(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        int count;
        using (var s = File.OpenRead(path)) count = PbpDiscs(s, Path.GetFileName(path)).Length;
        var list = new List<CdImage>();
        try
        {
            for (int i = 0; i < count; i++)
#pragma warning disable CA2000 // FromPbp owns the stream: the image closes it, or FromPbp does when it refuses the disc
                list.Add(FromPbp(Path.GetFileName(path), new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, FileOptions.RandomAccess), i));
#pragma warning restore CA2000
        }
        catch { foreach (var d in list) d.Dispose(); throw; }
        return list;
    }

    /// <summary>A plain (not encrypted) disc header: its table of contents starts with points A0h, A1h and A2h (ADR 1).</summary>
    static bool PbpTocLooksPlain(byte[] head)
    {
        for (int i = 0; i < 3; i++)
        {
            int e = 0x800 + i * 10;
            if ((head[e] & 0x0F) != 1 || head[e + 2] != 0xA0 + i) return false;
        }
        return true;
    }

    static int Bcd(byte b) => (b >> 4) * 10 + (b & 0x0F);
    static bool IsBcd(byte b) => (b >> 4) < 10 && (b & 0x0F) < 10;

    /// <summary>The tracks from the disc header's table of contents; every track's sectors are in the one image, one after another.</summary>
    static CdTrack[] PbpTracks(byte[] head, PbpDiscStream view, out int leadOut)
    {
        var starts = new SortedDictionary<int, (int Start, int Control)>();
        int lead = -1;
        for (int i = 0; i < 102; i++)
        {
            int e = 0x800 + i * 10;
            byte point = head[e + 2];
            if (point == 0) break;
            if (!IsBcd(head[e + 7]) || !IsBcd(head[e + 8]) || !IsBcd(head[e + 9])) continue;
            int lba = (Bcd(head[e + 7]) * 60 + Bcd(head[e + 8])) * 75 + Bcd(head[e + 9]) - Msf.LeadInOffset;
            if (point == 0xA2) lead = lba;
            else if (IsBcd(point) && Bcd(point) is >= 1 and <= MaxTracks && lba >= 0) starts[Bcd(point)] = (lba, head[e] >> 4);
        }
        int sectors = (int)Math.Min(view.Length / RawSectorSize, MaxSectors);
        // the longer of the lead-out and the blocks: an eboot at hand gives a lead-out (27:19:22) far short of its disc, whose
        // blocks hold every sector of the disc as ripped (191,230 of them); blocks past the disc read as the zeros they hold
        if (lead <= 0 || lead > MaxSectors || lead < sectors) lead = sectors;
        if (starts.Count == 0 || !starts.ContainsKey(1)) starts[1] = (0, 4);
        var list = new List<CdTrack>();
        var keys = starts.Keys.ToList();
        Span<byte> sector = stackalloc byte[RawSectorSize];
        for (int k = 0; k < keys.Count; k++)
        {
            var (start, control) = starts[keys[k]];
            int end = k + 1 < keys.Count ? starts[keys[k + 1]].Start : lead;
            if (start >= lead || end <= start) continue;
            var type = CdTrackType.Audio;
            if ((control & 4) != 0)
            {
                // the data mode from the track's first sector
                type = CdTrackType.Mode2;
                view.Position = (long)start * RawSectorSize;
                if (view.ReadAtLeast(sector, RawSectorSize, throwOnEndOfStream: false) == RawSectorSize && sector[15] == 1) type = CdTrackType.Mode1;
            }
            list.Add(new CdTrack
            {
                Number = keys[k], Type = type, Control = control, Start = start, Length = end - start, File = 0, SectorSize = RawSectorSize,
                FileOffset = (long)start * RawSectorSize, FileLba = start, FileEndLba = end,
            });
        }
        if (list.Count == 0) throw new InvalidDataException("The eboot's table of contents is damaged.");
        leadOut = lead;
        return [.. list];
    }

    /// <summary>The title in an eboot's PARAM.SFO ("TITLE"), or null when it has none or the file is not an eboot.</summary>
    public static string? PbpTitle(string path)
    {
        try
        {
            using var s = File.OpenRead(path);
            Span<byte> h = stackalloc byte[0x28];
            if (s.ReadAtLeast(h, h.Length, throwOnEndOfStream: false) < h.Length || !h[..4].SequenceEqual("\0PBP"u8)) return null;
            long sfo = BinaryPrimitives.ReadUInt32LittleEndian(h[0x08..]), end = BinaryPrimitives.ReadUInt32LittleEndian(h[0x0C..]);
            if (end <= sfo || end - sfo > 64 << 10 || end > s.Length) return null;
            var d = new byte[end - sfo];
            s.Position = sfo;
            s.ReadExactly(d);
            return SfoValue(d, "TITLE");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>A text value of a PARAM.SFO ("\0PSF", the key and data tables, 16-byte index entries), or null.</summary>
    static string? SfoValue(byte[] d, string key)
    {
        if (d.Length < 20 || !d.AsSpan(0, 4).SequenceEqual("\0PSF"u8)) return null;
        int keys = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(8)), data = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(12));
        int count = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(16));
        if (count is < 0 or > 256 || 20 + count * 16 > d.Length || keys < 0 || data < 0 || keys > d.Length || data > d.Length) return null;
        for (int i = 0; i < count; i++)
        {
            int e = 20 + i * 16;
            int k = keys + BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(e));
            int len = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(e + 4)), off = data + BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(e + 12));
            if (k >= d.Length) continue;
            int kEnd = Array.IndexOf(d, (byte)0, k);
            if (kEnd < 0 || Encoding.ASCII.GetString(d, k, kEnd - k) != key) continue;
            if (len <= 0 || off < 0 || off > d.Length || len > d.Length - off) return null;
            return Encoding.UTF8.GetString(d, off, len).TrimEnd('\0').Trim();
        }
        return null;
    }

    /// <summary>A disc's raw sectors out of an eboot's blocks: seekable, one block inflated at a time (the last kept).</summary>
    sealed class PbpDiscStream(Stream file, long[] offsets, int[] lengths) : Stream
    {
        readonly byte[] _block = new byte[PbpBlockBytes];
        readonly byte[] _packed = new byte[PbpBlockBytes];
        int _cached = -1;
        long _pos;

        public override long Length => (long)offsets.Length * PbpBlockBytes;

        void Load(int block)
        {
            if (block == _cached) return;
            _cached = -1;
            int len = lengths[block];
            file.Position = offsets[block];
            file.ReadExactly(_packed, 0, len);
            if (len == PbpBlockBytes) Buffer.BlockCopy(_packed, 0, _block, 0, len);
            else
            {
                using var inflate = new DeflateStream(new MemoryStream(_packed, 0, len, false), CompressionMode.Decompress);
                int got = inflate.ReadAtLeast(_block, _block.Length, throwOnEndOfStream: false);
                Array.Clear(_block, got, _block.Length - got); // a short last block: the rest is empty
            }
            _cached = block;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            int n = 0;
            while (n < buffer.Length && _pos < Length)
            {
                int block = (int)(_pos / PbpBlockBytes), at = (int)(_pos % PbpBlockBytes);
                Load(block);
                int k = Math.Min(buffer.Length - n, PbpBlockBytes - at);
                _block.AsSpan(at, k).CopyTo(buffer[n..]);
                n += k;
                _pos += k;
            }
            return n;
        }

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Position { get => _pos; set => _pos = value >= 0 ? value : throw new ArgumentOutOfRangeException(nameof(value)); }
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _pos + offset,
            _ => Length + offset,
        };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing)
        {
            if (disposing) file.Dispose();
            base.Dispose(disposing);
        }
    }
}
