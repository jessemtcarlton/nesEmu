using System.Buffers.Binary;
using System.Text;

namespace NesCore.MemoryCards;

/// <summary>
/// A PlayStation memory card image (128 KB), as psx-spx's "Memory Card Data Format" describes it: 16 blocks of 8 KB, each 64
/// frames of 128 bytes. Block 0 is the directory: frame 0 the header ("MC", an XOR checksum in byte 7Fh), frames 1-15 one entry
/// for each of blocks 1-15 (allocation state 51h first / 52h middle / 53h last block, A0h free, A1h-A3h the same deleted; the
/// size in bytes and the name in the first block's entry; the next block's number minus one, FFFFh for the last; byte 7Fh the
/// XOR of the others), frames 16-35 the broken sector list, 36-55 their replacements, 63 a copy of the header. A save's first
/// block starts with its title frame ("SC", the icon's frame count 11h-13h, a Shift-JIS title of 64 bytes, a 16-colour CLUT at
/// 60h) and one to three 16x16 4-bit icon frames.
/// </summary>
public sealed class Ps1MemoryCard : BackupMedium
{
    public const int Size = 128 * 1024, BlockSize = 8192, FrameSize = 128, Blocks = 16;
    /// <summary>Allocation states (byte 0 of a directory frame).</summary>
    public const byte First = 0x51, Middle = 0x52, Last = 0x53, Free = 0xA0, DeletedFirst = 0xA1, DeletedMiddle = 0xA2, DeletedLast = 0xA3;

    IReadOnlyList<BackupEntry>? _entries;

    public Ps1MemoryCard(byte[] image) : base(image)
    {
        if (image.Length != Size) throw new InvalidDataException($"A PlayStation memory card is {Size / 1024} KB; this one is {image.Length} bytes.");
    }

    /// <summary>An empty, formatted card.</summary>
    public static Ps1MemoryCard Blank()
    {
        var c = new Ps1MemoryCard(new byte[Size]);
        c.Format();
        return c;
    }

    public override BackupKind Kind => BackupKind.Ps1Card;
    public override string Family => "ps1";
    public override bool Formatted => Image[0] == 'M' && Image[1] == 'C';
    public override int TotalUnits => Blocks - 1;
    public override int FreeUnits => Formatted ? Enumerable.Range(1, 15).Count(b => (State(b) & 0xF0) == 0xA0) : 0;

    /// <summary>The offset of frame <paramref name="frame"/> of block 0 (frame n describes block n).</summary>
    static int Dir(int frame) => frame * FrameSize;
    /// <summary>A directory entry's allocation state (its first byte; the next three are zero).</summary>
    public byte State(int block) => Image[Dir(block)];
    int Next(int block) => BinaryPrimitives.ReadUInt16LittleEndian(Image.AsSpan(Dir(block) + 8));
    int FileSize(int block) => (int)Math.Min(int.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(Image.AsSpan(Dir(block) + 4)));

    /// <summary>The XOR of a frame's first 127 bytes (its checksum belongs in byte 127).</summary>
    public static byte FrameXor(ReadOnlySpan<byte> frame)
    {
        byte x = 0;
        for (int i = 0; i < FrameSize - 1; i++) x ^= frame[i];
        return x;
    }

    void Seal(int frame)
    {
        var f = Image.AsSpan(frame * FrameSize, FrameSize);
        f[FrameSize - 1] = FrameXor(f);
    }

    bool FrameGood(int frame) => FrameXor(Image.AsSpan(frame * FrameSize, FrameSize)) == Image[frame * FrameSize + FrameSize - 1];

    /// <summary>The file name of a first-block entry (0Ah-1Eh, zero-terminated ASCII).</summary>
    string NameAt(int block)
    {
        var s = Image.AsSpan(Dir(block) + 0x0A, 21);
        int z = s.IndexOf((byte)0);
        if (z >= 0) s = s[..z];
        var sb = new StringBuilder(s.Length);
        foreach (byte b in s) sb.Append(b is >= 0x20 and < 0x7F ? (char)b : '?');
        return sb.ToString();
    }

    /// <summary>The blocks a save takes, from its first block along the next-block numbers. <paramref name="deleted"/> follows the
    /// deleted states (A1h-A3h) instead. Null when the chain is broken: a state out of order, a number out of range, a loop.</summary>
    List<int>? Chain(int first, bool deleted)
    {
        byte mid = deleted ? DeletedMiddle : Middle, last = deleted ? DeletedLast : Last;
        var blocks = new List<int> { first };
        int b = first;
        while (true)
        {
            int n = Next(b);
            if (n == 0xFFFF) return b == first || State(b) == last ? blocks : null;
            if (n > 14) return null;
            int nb = n + 1;
            if (blocks.Contains(nb)) return null;
            byte st = State(nb);
            if (st != mid && st != last) return null;
            blocks.Add(nb);
            b = nb;
            if (blocks.Count > 15) return null;
        }
    }

    public override IReadOnlyList<BackupEntry> Entries => _entries ??= Parse();

    List<BackupEntry> Parse()
    {
        var list = new List<BackupEntry>();
        if (!Formatted) return list;
        for (int b = 1; b <= 15; b++)
            if (State(b) == First && Chain(b, false) is { } chain) list.Add(Describe(b, chain, false, false));
        // a deleted save comes back only while its chain still runs through deleted blocks (Chain: a block a newer save took
        // has that save's state) and no block of it is in another deleted save's chain (the newer save wrote over it)
        var deleted = Enumerable.Range(1, 15).Where(b => State(b) == DeletedFirst).Select(b => (First: b, Blocks: Chain(b, true))).ToList();
        var twice = deleted.Where(d => d.Blocks != null).SelectMany(d => d.Blocks!).GroupBy(b => b).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var (b, chain) in deleted)
        {
            bool whole = chain != null && !chain.Any(twice.Contains);
            list.Add(Describe(b, chain ?? [b], true, whole && FileSize(b) == chain!.Count * BlockSize));
        }
        return list;
    }

    BackupEntry Describe(int first, List<int> chain, bool deleted, bool canUndelete)
    {
        string name = NameAt(first);
        int t = first * BlockSize;
        string title = "";
        IReadOnlyList<uint[]> icon = [];
        if (Image[t] == 'S' && Image[t + 1] == 'C')
        {
            title = DecodeTitle(Image.AsSpan(t + 4, 64));
            int frames = Image[t + 2] is >= 0x11 and <= 0x13 ? Image[t + 2] - 0x10 : 1;
            icon = Icon(Image.AsSpan(t, BlockSize), frames);
        }
        string product = name.Length >= 12 ? name[2..12] : "";
        string region = name.Length >= 2 ? name[..2] switch { "BA" => "America", "BE" => "Europe", "BI" => "Japan", _ => "" } : "";
        string detail = (region.Length > 0 ? region + ", " : "") + $"{chain.Count} block{(chain.Count == 1 ? "" : "s")}" + (deleted ? ", deleted" : "");
        return new BackupEntry(first, name, title.Length > 0 ? title : name, chain.Count, detail, deleted)
        {
            Icon = icon, Product = product, CanUndelete = canUndelete,
        };
    }

    /// <summary>A save title: Shift-JIS up to the first zero, the full-width letters and digits most titles use shown as ASCII.</summary>
    public static string DecodeTitle(ReadOnlySpan<byte> raw)
    {
        int z = raw.IndexOf((byte)0);
        if (z >= 0) raw = raw[..z];
        string s;
        try { s = ShiftJis.GetString(raw); }
        catch (DecoderFallbackException) { s = Encoding.ASCII.GetString(raw); }
        var sb = new StringBuilder(s.Length);
        foreach (char c in s)
        {
            if (c is >= '\uFF01' and <= '\uFF5E') sb.Append((char)(c - 0xFEE0)); // full-width ASCII
            else if (c == '\u3000') sb.Append(' ');
            else if (!char.IsControl(c)) sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    static Encoding? _sjis;
    /// <summary>Shift-JIS (code page 932), from the code pages .NET carries.</summary>
    public static Encoding ShiftJis
    {
        get
        {
            if (_sjis != null) return _sjis;
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return _sjis = Encoding.GetEncoding(932, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
        }
    }

    /// <summary>The icon frames of a save's first block: frame 1-3 of the block, 16x16 pixels of 4 bits (the low nibble on the
    /// left, as the GPU's 4-bit textures), coloured by the CLUT at 60h (bits 0-4 red, 5-9 green, 10-14 blue; 0000h transparent).</summary>
    public static IReadOnlyList<uint[]> Icon(ReadOnlySpan<byte> block, int frames)
    {
        Span<uint> clut = stackalloc uint[16];
        for (int i = 0; i < 16; i++)
        {
            int c = BinaryPrimitives.ReadUInt16LittleEndian(block[(0x60 + i * 2)..]);
            static uint X(int v) => (uint)(v << 3 | v >> 2);
            clut[i] = c == 0 ? 0u : 0xFF000000u | X(c & 31) << 16 | X(c >> 5 & 31) << 8 | X(c >> 10 & 31);
        }
        var list = new List<uint[]>(frames);
        for (int f = 1; f <= frames; f++)
        {
            var px = new uint[256];
            var src = block.Slice(f * FrameSize, FrameSize);
            for (int i = 0; i < 128; i++)
            {
                px[i * 2] = clut[src[i] & 15];
                px[i * 2 + 1] = clut[src[i] >> 4];
            }
            list.Add(px);
        }
        return list;
    }

    void Changed() => _entries = null;

    // ---------------------------------------------------------------- checks

    public override IReadOnlyList<string> Check()
    {
        var p = new List<string>();
        if (!Formatted) { p.Add("Not formatted: the header frame does not start with \"MC\"."); return p; }
        if (!FrameGood(0)) p.Add("The header frame's checksum is wrong.");
        var owner = new int[16];
        for (int b = 1; b <= 15; b++)
        {
            byte st = State(b);
            if (!FrameGood(b)) p.Add($"Block {b}: its directory frame's checksum is wrong.");
            if (st is not (First or Middle or Last or Free or DeletedFirst or DeletedMiddle or DeletedLast))
                p.Add($"Block {b}: unknown allocation state {st:X2}h.");
            if (Image[Dir(b) + 1] != 0 || Image[Dir(b) + 2] != 0 || Image[Dir(b) + 3] != 0) p.Add($"Block {b}: the allocation state's upper bytes are not zero.");
        }
        for (int b = 1; b <= 15; b++)
        {
            if (State(b) != First) continue;
            var chain = Chain(b, false);
            if (chain == null) { p.Add($"Block {b} ({NameAt(b)}): the chain of blocks is broken (a link out of range, a loop, or a block not marked as part of a save)."); continue; }
            if (FileSize(b) != chain.Count * BlockSize) p.Add($"Block {b} ({NameAt(b)}): the size says {FileSize(b)} bytes but the save has {chain.Count} blocks.");
            if (NameAt(b).Length == 0) p.Add($"Block {b}: the save has no file name.");
            if (Image[b * BlockSize] != 'S' || Image[b * BlockSize + 1] != 'C') p.Add($"Block {b} ({NameAt(b)}): no title frame (\"SC\").");
            foreach (int c in chain)
            {
                if (owner[c] != 0) p.Add($"Block {c} belongs to two saves (blocks {owner[c]} and {b}).");
                owner[c] = b;
            }
        }
        for (int b = 1; b <= 15; b++)
            if (State(b) is Middle or Last && owner[b] == 0) p.Add($"Block {b}: marked as part of a save, but no save leads to it.");
        for (int f = 16; f <= 35; f++)
        {
            if (!FrameGood(f)) p.Add($"Broken sector list entry {f - 16}: the checksum is wrong.");
            uint sector = BinaryPrimitives.ReadUInt32LittleEndian(Image.AsSpan(f * FrameSize));
            if (sector != 0xFFFFFFFF && sector != 0) p.Add($"Broken sector list entry {f - 16}: sector {sector} is marked as broken and replaced.");
        }
        return p;
    }

    // ---------------------------------------------------------------- edits

    public override void Format()
    {
        Array.Clear(Image);
        Image[0] = (byte)'M'; Image[1] = (byte)'C';
        Seal(0);
        for (int b = 1; b <= 15; b++)
        {
            Image[Dir(b)] = Free;
            Image[Dir(b) + 8] = Image[Dir(b) + 9] = 0xFF;
            Seal(b);
        }
        for (int f = 16; f <= 35; f++)
        {
            Image.AsSpan(f * FrameSize, 4).Fill(0xFF);
            Image[f * FrameSize + 8] = Image[f * FrameSize + 9] = 0xFF;
            Seal(f);
        }
        Image.AsSpan(56 * FrameSize, 7 * FrameSize).Fill(0xFF);
        Image.AsSpan(0, FrameSize).CopyTo(Image.AsSpan(63 * FrameSize)); // the write test frame: a copy of the header
        Changed();
    }

    void NeedFormatted()
    {
        if (!Formatted) throw new InvalidOperationException("The card is not formatted.");
    }

    List<int> LiveChain(int id)
    {
        NeedFormatted();
        var e = Find(id);
        if (e.Deleted) throw new InvalidOperationException("That save is deleted.");
        return Chain(id, false)!;
    }

    public override void Delete(int id)
    {
        foreach (int b in LiveChain(id))
        {
            Image[Dir(b)] = (byte)(0xA0 | (State(b) & 0x0F)); // 51h-53h to A1h-A3h: the links and data stay
            Seal(b);
        }
        Changed();
    }

    public override void Undelete(int id)
    {
        NeedFormatted();
        var e = Find(id);
        if (!e.Deleted) throw new InvalidOperationException("That save is not deleted.");
        if (!e.CanUndelete) throw new InvalidOperationException("That save cannot be brought back: some of its blocks were used again, or its links are gone.");
        if (Entries.Any(o => !o.Deleted && o.Name == e.Name)) throw new InvalidOperationException($"A save named {e.Name} is already on the card.");
        foreach (int b in Chain(id, true)!)
        {
            Image[Dir(b)] = (byte)(0x50 | (State(b) & 0x0F));
            Seal(b);
        }
        Changed();
    }

    public override BackupPayload Extract(int id)
    {
        var chain = LiveChain(id);
        var data = new byte[FrameSize + chain.Count * BlockSize];
        Image.AsSpan(Dir(id), FrameSize).CopyTo(data);
        for (int i = 0; i < chain.Count; i++) Image.AsSpan(chain[i] * BlockSize, BlockSize).CopyTo(data.AsSpan(FrameSize + i * BlockSize));
        return new BackupPayload { Family = Family, Name = NameAt(id), Data = data };
    }

    public override void Add(BackupPayload save)
    {
        CheckFamily(save);
        NeedFormatted();
        if (save.Data.Length < FrameSize + BlockSize || (save.Data.Length - FrameSize) % BlockSize != 0)
            throw new InvalidOperationException("That save is not a whole number of 8 KB blocks.");
        int n = (save.Data.Length - FrameSize) / BlockSize;
        if (n > 15) throw new InvalidOperationException("That save is larger than a memory card.");
        if (Entries.Any(e => !e.Deleted && e.Name == save.Name)) throw new InvalidOperationException($"A save named {save.Name} is already on this card.");
        // free blocks first, deleted ones after them, so that deleted saves can be brought back as long as possible
        var room = Enumerable.Range(1, 15).Where(b => State(b) == Free)
            .Concat(Enumerable.Range(1, 15).Where(b => State(b) is DeletedFirst or DeletedMiddle or DeletedLast)).Take(n).OrderBy(b => b).ToList();
        if (room.Count < n) throw new InvalidOperationException($"Not enough room: the save needs {n} blocks and the card has {FreeUnits} free.");
        for (int i = 0; i < n; i++)
        {
            int b = room[i];
            var d = Image.AsSpan(Dir(b), FrameSize);
            d.Clear();
            if (i == 0)
            {
                save.Data.AsSpan(0x0A, 0x16).CopyTo(d[0x0A..]); // the name (0Ah-1Fh)
                BinaryPrimitives.WriteUInt32LittleEndian(d[4..], (uint)(n * BlockSize));
            }
            d[0] = i == 0 ? First : i == n - 1 ? Last : Middle;
            BinaryPrimitives.WriteUInt16LittleEndian(d[8..], i == n - 1 ? (ushort)0xFFFF : (ushort)(room[i + 1] - 1));
            Seal(b);
            save.Data.AsSpan(FrameSize + i * BlockSize, BlockSize).CopyTo(Image.AsSpan(b * BlockSize));
        }
        Changed();
    }

    // ---------------------------------------------------------------- single saves (.mcs)

    /// <summary>A save as a .mcs file (psx-spx "Memory Card Images": the save's first directory frame, then its blocks in order).
    /// The frame is written as a single save's: first block, no next block, its checksum again.</summary>
    public byte[] ExportMcs(int id)
    {
        var data = Extract(id).Data;
        data[0] = First;
        data[8] = data[9] = 0xFF;
        data[FrameSize - 1] = FrameXor(data);
        return data;
    }

    /// <summary>Reads a .mcs file (also the same layout named .psx by some tools) into a payload for <see cref="BackupMedium.Add"/>.</summary>
    public static BackupPayload ReadMcs(ReadOnlySpan<byte> file)
    {
        if (file.Length < FrameSize + BlockSize || (file.Length - FrameSize) % BlockSize != 0 || file.Length > FrameSize + 15 * BlockSize)
            throw new InvalidDataException("Not a .mcs save: it must be a 128-byte directory frame and 1 to 15 blocks of 8 KB.");
        if (file[0] != First && file[0] != DeletedFirst) throw new InvalidDataException("Not a .mcs save: its directory frame is not a save's first block.");
        var name = file.Slice(0x0A, 21);
        int z = name.IndexOf((byte)0);
        string n = Encoding.ASCII.GetString(z >= 0 ? name[..z] : name);
        if (n.Length == 0) throw new InvalidDataException("Not a .mcs save: the save has no file name.");
        return new BackupPayload { Family = "ps1", Name = n, Data = file.ToArray() };
    }

    // ---------------------------------------------------------------- whole cards

    /// <summary>The header of a DexDrive .gme card (psx-spx "Memory Card Images"): 0F40h bytes before the card.</summary>
    public const int GmeHeader = 0xF40;

    /// <summary>Reads a whole card file: raw (.mcr, .mcd, .mc, .ddf, .ps, .psm: 128 KB), a DexDrive .gme ("123-456-STD", a
    /// 0F40h-byte header) or a Connectix .mem ("VgsM", a 64-byte header). PSV files are refused: no public description of them.</summary>
    public static byte[] ReadCardFile(ReadOnlySpan<byte> file, string fileName)
    {
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".psv") throw new InvalidDataException(PsvRefusal);
        if (file.Length >= 11 && file[..11].SequenceEqual("123-456-STD"u8))
        {
            if (file.Length < GmeHeader + Size) throw new InvalidDataException("The .gme file is shorter than a whole card.");
            return file.Slice(GmeHeader, Size).ToArray();
        }
        if (file.Length >= 4 && file[..4].SequenceEqual("VgsM"u8))
        {
            if (file.Length < 64 + Size) throw new InvalidDataException("The .mem file is shorter than a whole card.");
            return file.Slice(64, Size).ToArray();
        }
        if (file.Length == Size) return file.ToArray();
        if (file.Length == 2 * Size) return file[..Size].ToArray(); // a BeamRacer save with both slots: slot 1's card
        throw new InvalidDataException($"Not a PlayStation memory card: a raw card is {Size / 1024} KB (.mcr, .mcd, .mc), a DexDrive card a .gme; this file is {file.Length} bytes.");
    }

    /// <summary>Why .psv saves are not read or written.</summary>
    public const string PsvRefusal = "PSV saves (PlayStation 3) are not supported: their layout has no public description BeamRacer can follow.";

    /// <summary>The card as a DexDrive .gme file: the header (psx-spx "Memory Card Images": "123-456-STD", 00 00 01 00 01 at 10h,
    /// a copy of the directory frames' byte 0 at 15h and byte 8 at 25h, fifteen empty comments at 40h), then the card.</summary>
    public byte[] ToGme()
    {
        var g = new byte[GmeHeader + Size];
        "123-456-STD"u8.CopyTo(g);
        g[0x12] = 1; g[0x14] = 1;
        g[0x15] = (byte)'M';
        for (int b = 1; b <= 15; b++)
        {
            g[0x15 + b] = Image[Dir(b)];
            g[0x25 + b] = Image[Dir(b) + 8];
        }
        Image.CopyTo(g, GmeHeader);
        return g;
    }
}
