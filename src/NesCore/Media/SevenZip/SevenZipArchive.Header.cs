using System.Text;

namespace NesCore.Media;

/// <summary>
/// The 7z header, as 7zFormat.txt (the format description that comes with 7-Zip, public domain) lays it out: property IDs, each
/// followed by its data; numbers in the 7z variable-length form (the count of leading one bits of the first byte gives the count
/// of bytes that follow); the pack info (where the compressed streams are and their sizes), the coders info (the folders: each a
/// chain of coders and the sizes of their outputs), the substreams info (how a folder's output splits into files, and their
/// CRCs) and the files info (names, empty streams, empty files). A header may itself be packed ("encoded header"): its streams
/// info says where, and the unpacked bytes are the real header. Everything read here comes from the file and is checked before
/// it is used: counts against the bytes left in the header and against fixed limits, offsets and sizes against the file.
/// </summary>
public sealed partial class SevenZipArchive
{
    const byte IdEnd = 0x00, IdHeader = 0x01, IdArchiveProperties = 0x02, IdAdditionalStreams = 0x03, IdMainStreams = 0x04,
        IdFiles = 0x05, IdPackInfo = 0x06, IdUnpackInfo = 0x07, IdSubStreams = 0x08, IdSize = 0x09, IdCrc = 0x0A, IdFolder = 0x0B,
        IdCodersUnpackSize = 0x0C, IdNumUnpackStream = 0x0D, IdEmptyStream = 0x0E, IdEmptyFile = 0x0F, IdName = 0x11,
        IdEncodedHeader = 0x17;

    /// <summary>Most files an archive may list.</summary>
    public const int MaxFiles = 1 << 20;
    /// <summary>Largest header (packed or unpacked) read.</summary>
    public const int MaxHeaderBytes = 64 << 20;
    const int MaxCoders = 8, MaxFolders = 1 << 20;
    /// <summary>Largest size or offset taken from a header (1 TiB): sums of a million of them still fit a long.</summary>
    const long MaxSize = 1L << 40;

    internal sealed class Coder
    {
        public required byte[] Id;
        public int InStreams, OutStreams;
        public byte[] Props = [];
    }

    internal sealed class FolderInfo
    {
        public required Coder[] Coders;
        public required (long In, long Out)[] Bind;
        public required long[] Packed;   // the folder's in-stream indexes fed by pack streams, in pack-stream order
        public long[] UnpackSizes = [];  // one per out stream of the coders, in order
        public uint? Crc;
        public int FirstPack;            // this folder's first pack stream in the archive's list
        public int MainOut;              // the out stream not bound to another coder: the folder's output
        public long UnpackSize => UnpackSizes[MainOut];
    }

    sealed class Streams
    {
        public long PackPos;
        public long[] PackSizes = [];
        public FolderInfo[] Folders = [];
        public int[] SubCount = [];
        public long[] SubSizes = [];
        public uint?[] SubCrcs = [];
    }

    sealed class Reader(byte[] data, int length)
    {
        int _p;
        public int Left => length - _p;

        public byte Byte() => _p < length ? data[_p++] : throw Bad();

        public ulong Number()
        {
            byte first = Byte();
            int mask = 0x80;
            ulong value = 0;
            for (int i = 0; i < 8; i++)
            {
                if ((first & mask) == 0) return value | (ulong)(first & (mask - 1)) << (8 * i);
                value |= (ulong)Byte() << (8 * i);
                mask >>= 1;
            }
            return value;
        }

        /// <summary>A size or offset: at most <paramref name="max"/>.</summary>
        public long Long(long max = MaxSize)
        {
            ulong v = Number();
            return v <= (ulong)max ? (long)v : throw Bad();
        }

        /// <summary>A count of items that each take at least <paramref name="bytesEach"/> bytes of what is left (0: bits).</summary>
        public int Count(int max, int bytesEach = 1)
        {
            long v = Long(max);
            if (bytesEach > 0 && v * bytesEach > Left) throw Bad();
            if (bytesEach == 0 && (v + 7) / 8 > Left) throw Bad();
            return (int)v;
        }

        public uint UInt32()
        {
            uint v = 0;
            for (int i = 0; i < 4; i++) v |= (uint)Byte() << (8 * i);
            return v;
        }

        public byte[] Bytes(long n)
        {
            if (n < 0 || n > Left) throw Bad();
            var b = data.AsSpan(_p, (int)n).ToArray();
            _p += (int)n;
            return b;
        }

        public void Skip(long n)
        {
            if (n < 0 || n > Left) throw Bad();
            _p += (int)n;
        }

        public bool[] Bits(int n)
        {
            if ((n + 7L) / 8 > Left) throw Bad();
            var bits = new bool[n];
            int b = 0, mask = 0;
            for (int i = 0; i < n; i++)
            {
                if (mask == 0) { b = Byte(); mask = 0x80; }
                bits[i] = (b & mask) != 0;
                mask >>= 1;
            }
            return bits;
        }

        public bool[] AllOrBits(int n)
        {
            if (Byte() == 0) return Bits(n);
            var all = new bool[n];
            Array.Fill(all, true);
            return all;
        }

        public uint?[] Digests(int n)
        {
            var defined = AllOrBits(n);
            var crcs = new uint?[n];
            for (int i = 0; i < n; i++) if (defined[i]) crcs[i] = UInt32();
            return crcs;
        }

        public void Expect(byte id) { if (Byte() != id) throw Bad(); }
    }

    static InvalidDataException Bad() => new("The archive's header is damaged.");

    static Streams ReadStreams(Reader r)
    {
        var s = new Streams();
        byte id = r.Byte();
        if (id == IdPackInfo)
        {
            s.PackPos = r.Long();
            int n = r.Count(MaxFolders * 4);
            s.PackSizes = new long[n];
            id = r.Byte();
            if (id == IdSize) { for (int i = 0; i < n; i++) s.PackSizes[i] = r.Long(); id = r.Byte(); }
            if (id == IdCrc) { r.Digests(n); id = r.Byte(); }
            if (id != IdEnd) throw Bad();
            id = r.Byte();
        }
        if (id == IdUnpackInfo)
        {
            r.Expect(IdFolder);
            int n = r.Count(MaxFolders, 2);
            if (r.Byte() != 0) throw new InvalidDataException("The archive keeps its folder list in another stream, which BeamRacer does not read.");
            s.Folders = new FolderInfo[n];
            int pack = 0;
            for (int i = 0; i < n; i++)
            {
                s.Folders[i] = ReadFolder(r);
                s.Folders[i].FirstPack = pack;
                pack += s.Folders[i].Packed.Length;
                if (pack > s.PackSizes.Length) throw Bad();
            }
            r.Expect(IdCodersUnpackSize);
            foreach (var f in s.Folders)
            {
                int outs = f.Coders.Sum(c => c.OutStreams);
                f.UnpackSizes = new long[outs];
                for (int k = 0; k < outs; k++) f.UnpackSizes[k] = r.Long();
            }
            id = r.Byte();
            if (id == IdCrc)
            {
                var crcs = r.Digests(n);
                for (int i = 0; i < n; i++) s.Folders[i].Crc = crcs[i];
                id = r.Byte();
            }
            if (id != IdEnd) throw Bad();
            id = r.Byte();
        }
        s.SubCount = new int[s.Folders.Length];
        Array.Fill(s.SubCount, 1);
        if (id == IdSubStreams)
        {
            id = r.Byte();
            if (id == IdNumUnpackStream)
            {
                for (int i = 0; i < s.Folders.Length; i++) s.SubCount[i] = r.Count(MaxFiles, 0);
                id = r.Byte();
            }
            long total = s.SubCount.Sum(c => (long)c);
            // every file but a folder's last has its size in the header: a count the header's bytes cannot back is damage
            if (total > MaxFiles || total > r.Left + s.Folders.Length) throw Bad();
            s.SubSizes = new long[total];
            int k = 0;
            bool sizes = id == IdSize;
            for (int i = 0; i < s.Folders.Length; i++)
            {
                if (s.SubCount[i] == 0) continue;
                long sum = 0;
                for (int j = 1; j < s.SubCount[i]; j++)
                {
                    long v = sizes ? r.Long() : throw Bad();
                    sum += v;
                    if (sum > s.Folders[i].UnpackSize || sum < 0) throw Bad();
                    s.SubSizes[k++] = v;
                }
                s.SubSizes[k++] = s.Folders[i].UnpackSize - sum;
            }
            if (sizes) id = r.Byte();
            s.SubCrcs = new uint?[total];
            int unknown = 0;
            for (int i = 0; i < s.Folders.Length; i++)
                if (!(s.SubCount[i] == 1 && s.Folders[i].Crc != null)) unknown += s.SubCount[i];
            while (id != IdEnd)
            {
                if (id == IdCrc)
                {
                    var crcs = r.Digests(unknown);
                    int u = 0;
                    k = 0;
                    for (int i = 0; i < s.Folders.Length; i++)
                    {
                        if (s.SubCount[i] == 1 && s.Folders[i].Crc != null) { s.SubCrcs[k++] = s.Folders[i].Crc; continue; }
                        for (int j = 0; j < s.SubCount[i]; j++) s.SubCrcs[k++] = crcs[u++];
                    }
                }
                else r.Skip(r.Long(r.Left));
                id = r.Byte();
            }
            id = r.Byte(); // the substreams info ends, then the streams info
        }
        else
        {
            s.SubSizes = s.Folders.Select(f => f.UnpackSize).ToArray();
            s.SubCrcs = s.Folders.Select(f => f.Crc).ToArray();
        }
        if (s.SubCrcs.Length != s.SubSizes.Length)
        {
            // no CRC list: the folders' own CRCs stand for their single files
            s.SubCrcs = new uint?[s.SubSizes.Length];
            int k = 0;
            for (int i = 0; i < s.Folders.Length; i++)
                for (int j = 0; j < s.SubCount[i]; j++) s.SubCrcs[k++] = s.SubCount[i] == 1 ? s.Folders[i].Crc : null;
        }
        if (id != IdEnd) throw Bad();
        return s;
    }

    static FolderInfo ReadFolder(Reader r)
    {
        int n = r.Count(MaxCoders, 2);
        if (n == 0) throw Bad();
        var coders = new Coder[n];
        long ins = 0, outs = 0;
        for (int i = 0; i < n; i++)
        {
            byte flags = r.Byte();
            if ((flags & 0x80) != 0) throw new InvalidDataException("The archive uses alternative coder methods, which BeamRacer does not read.");
            var c = new Coder { Id = r.Bytes(flags & 0x0F), InStreams = 1, OutStreams = 1 };
            if ((flags & 0x10) != 0) { c.InStreams = r.Count(4); c.OutStreams = r.Count(4); }
            if ((flags & 0x20) != 0) c.Props = r.Bytes(r.Count(1 << 16));
            ins += c.InStreams; outs += c.OutStreams;
            coders[i] = c;
        }
        if (outs == 0) throw Bad();
        var bind = new (long, long)[outs - 1];
        for (int i = 0; i < bind.Length; i++)
        {
            long a = r.Long(ins - 1), b = r.Long(outs - 1);
            bind[i] = (a, b);
        }
        long packedCount = ins - bind.Length;
        if (packedCount < 1) throw Bad();
        var packed = new long[packedCount];
        if (packedCount == 1)
        {
            for (long i = 0; i < ins; i++)
                if (!bind.Any(p => p.Item1 == i)) { packed[0] = i; break; }
        }
        else for (int i = 0; i < packedCount; i++) packed[i] = r.Long(ins - 1);
        int main = -1;
        for (int o = 0; o < outs; o++)
            if (!bind.Any(p => p.Item2 == o)) { main = o; break; }
        if (main < 0) throw Bad();
        return new FolderInfo { Coders = coders, Bind = bind, Packed = packed, MainOut = main };
    }

    /// <summary>Reads the header at <paramref name="data"/>: a plain one, or the streams info of a packed one (unpacked here and
    /// read again).</summary>
    void ReadHeader(byte[] data, int length, int depth)
    {
        var r = new Reader(data, length);
        byte id = r.Byte();
        if (id == IdEncodedHeader)
        {
            if (depth > 3) throw Bad();
            var s = ReadStreams(r);
            if (s.Folders.Length == 0) throw Bad();
            var f = s.Folders[0];
            if (f.UnpackSize > MaxHeaderBytes) throw new InvalidDataException("The archive's header is too large.");
            // read as it comes out, not allocated at the size the header claims
            byte[] header;
            using (var fs = FolderStream(s, 0)) header = ZipLimits.ReadAll(fs, 0, MaxHeaderBytes, "The archive's header");
            if (header.Length != f.UnpackSize) throw Damaged();
            if (f.Crc is { } crc && Crc32(header) != crc) throw Damaged();
            ReadHeader(header, header.Length, depth + 1);
            return;
        }
        if (id != IdHeader) throw Bad();
        id = r.Byte();
        if (id == IdArchiveProperties)
        {
            while (r.Byte() != IdEnd) r.Skip(r.Long(r.Left));
            id = r.Byte();
        }
        if (id == IdAdditionalStreams) { ReadStreams(r); id = r.Byte(); }
        var main = new Streams();
        if (id == IdMainStreams) { main = ReadStreams(r); id = r.Byte(); }
        _streams = main;
        int files = 0;
        bool[]? emptyStream = null, emptyFile = null;
        string[]? names = null;
        if (id == IdFiles)
        {
            files = r.Count(MaxFiles, 0);
            while (true)
            {
                byte prop = (byte)r.Long(255);
                if (prop == IdEnd) break;
                long size = r.Long(r.Left);
                var pr = new Reader(r.Bytes(size), (int)size);
                switch (prop)
                {
                    case IdEmptyStream: emptyStream = pr.Bits(files); break;
                    case IdEmptyFile: emptyFile = pr.Bits(emptyStream?.Count(e => e) ?? 0); break;
                    case IdName:
                        if (pr.Byte() != 0) throw new InvalidDataException("The archive keeps its file names in another stream, which BeamRacer does not read.");
                        names = ReadNames(pr, files);
                        break;
                    default: break; // attributes, times, anti items, start positions, padding: not needed
                }
            }
            id = r.Byte();
        }
        if (id != IdEnd) throw Bad();
        // the files with data take the folders' substreams in order
        var list = new List<SevenZipEntry>(files);
        int sub = 0, folder = 0, inFolder = 0, empties = 0;
        long offset = 0;
        for (int i = 0; i < files; i++)
        {
            string name = names != null ? names[i] : $"file{i}";
            bool hasStream = emptyStream == null || !emptyStream[i];
            if (!hasStream)
            {
                bool isFile = emptyFile != null && empties < emptyFile.Length && emptyFile[empties];
                empties++;
                bool dir = !isFile; // an item without data that is not an empty file is a folder
                list.Add(new SevenZipEntry { Name = name, IsDirectory = dir, Index = i });
                continue;
            }
            while (folder < main.Folders.Length && inFolder >= main.SubCount[folder]) { folder++; inFolder = 0; offset = 0; }
            if (folder >= main.Folders.Length || sub >= main.SubSizes.Length) throw Bad();
            long size = main.SubSizes[sub];
            list.Add(new SevenZipEntry { Name = name, Size = size, Crc = main.SubCrcs[sub], Index = i, Folder = folder, FolderOffset = offset });
            offset += size;
            sub++; inFolder++;
        }
        _entries = list;
    }

    static string[] ReadNames(Reader r, int files)
    {
        var names = new string[files];
        var sb = new StringBuilder();
        for (int i = 0; i < files; i++)
        {
            sb.Clear();
            while (true)
            {
                int lo = r.Byte(), hi = r.Byte();
                char c = (char)(lo | hi << 8);
                if (c == 0) break;
                if (sb.Length >= 4096) throw Bad();
                sb.Append(c == '\\' ? '/' : c);
            }
            names[i] = sb.ToString();
        }
        return names;
    }
}
