using System.Buffers.Binary;
using System.Text;

namespace NesCore.MemoryCards;

/// <summary>
/// The Saturn's backup memory: the internal 32 KB (64-byte blocks) or a 512 KB cartridge (512-byte blocks), as bytes (the odd
/// bytes of the bus, as SaturnCore keeps them). The layout follows a public description (unverified on hardware): block 0 holds
/// "BackUpRam Format" repeated, block 1 is reserved; a save's first block starts with the tag 80000000h, then an 11-character
/// name and a zero at 04h, a 10-byte comment at 10h (Shift-JIS), the language at 1Ah, the date (minutes since 1980) at 1Bh, the
/// data's size at 1Eh (big-endian), then from 22h the list of the save's other blocks (16-bit numbers, ended by 0) and the data.
/// The other blocks start with the tag 00000000h and carry the list and the data on from byte 4.
/// </summary>
public sealed class SaturnBackupMemory : BackupMedium
{
    public const int InternalSize = 32 * 1024, CartridgeSize = 512 * 1024, Reserved = 2;
    const int DataAt = 0x22;
    static readonly byte[] Magic = "BackUpRam Format"u8.ToArray();
    readonly bool _cartridge;
    IReadOnlyList<BackupEntry>? _entries;

    public SaturnBackupMemory(byte[] image, bool cartridge) : base(image)
    {
        _cartridge = cartridge;
        if (image.Length != (cartridge ? CartridgeSize : InternalSize))
            throw new InvalidDataException(cartridge ? "A Saturn backup cartridge here is 512 KB." : "The Saturn's internal backup memory is 32 KB.");
    }

    public override BackupKind Kind => _cartridge ? BackupKind.SaturnCartridge : BackupKind.SaturnInternal;
    public override string Family => "saturn";
    public int BlockSize => _cartridge ? 512 : 64;
    int Blocks => Image.Length / BlockSize;
    public override bool Formatted => Image.AsSpan(0, 16).SequenceEqual(Magic);
    public override int TotalUnits => Blocks - Reserved;
    public override int FreeUnits => Formatted ? TotalUnits - Used().Count : 0;

    bool IsHead(int b) => BinaryPrimitives.ReadUInt32BigEndian(Image.AsSpan(b * BlockSize)) == 0x80000000;

    /// <summary>The bytes of a save's stream from its first block on: what follows 22h in the first block, then byte 4 on of each
    /// listed block. Reading the list needs the stream as it goes, so this walks it a byte at a time.</summary>
    sealed class Stream(SaturnBackupMemory m, int head)
    {
        readonly List<int> _blocks = [head];
        int _block, _pos = DataAt;
        public bool Bad;

        public IReadOnlyList<int> Blocks => _blocks;

        public void Follow(int b) => _blocks.Add(b);

        public int ReadByte()
        {
            if (_pos >= m.BlockSize)
            {
                _block++;
                if (_block >= _blocks.Count) { Bad = true; return 0; }
                _pos = 4;
            }
            return m.Image[_blocks[_block] * m.BlockSize + _pos++];
        }

        public int ReadWord() => ReadByte() << 8 | ReadByte();
    }

    /// <summary>A save's blocks and data; null when its block list leaves the memory or runs out before the data does.</summary>
    (List<int> Blocks, byte[] Data)? Read(int head)
    {
        int size = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(Image.AsSpan(head * BlockSize + 0x1E)), (uint)Image.Length);
        var s = new Stream(this, head);
        while (true)
        {
            int b = s.ReadWord();
            if (s.Bad) return null;
            if (b == 0) break;
            if (b < Reserved || b >= Blocks || s.Blocks.Contains(b)) return null;
            s.Follow(b);
        }
        var data = new byte[size];
        for (int i = 0; i < size; i++)
        {
            data[i] = (byte)s.ReadByte();
            if (s.Bad) return null;
        }
        return ([.. s.Blocks], data);
    }

    HashSet<int> Used()
    {
        var used = new HashSet<int>();
        for (int b = Reserved; b < Blocks; b++)
            if (IsHead(b))
            {
                used.Add(b);
                if (Read(b) is { } r) foreach (int x in r.Blocks) used.Add(x);
            }
        return used;
    }

    string NameAt(int b) => Encoding.ASCII.GetString(Image, b * BlockSize + 4, 11).TrimEnd('\0', ' ');

    public override IReadOnlyList<BackupEntry> Entries => _entries ??= Parse();

    List<BackupEntry> Parse()
    {
        var list = new List<BackupEntry>();
        if (!Formatted) return list;
        for (int b = Reserved; b < Blocks; b++)
        {
            if (!IsHead(b)) continue;
            int o = b * BlockSize;
            string comment = Ps1MemoryCard.DecodeTitle(Image.AsSpan(o + 0x10, 10));
            uint minutes = (uint)(Image[o + 0x1B] << 16 | Image[o + 0x1C] << 8 | Image[o + 0x1D]);
            var date = new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Unspecified).AddMinutes(minutes);
            var r = Read(b);
            int n = r?.Blocks.Count ?? 1;
            list.Add(new BackupEntry(b, NameAt(b), comment.Length > 0 ? comment : NameAt(b), n,
                $"{n} block{(n == 1 ? "" : "s")}, {date:yyyy-MM-dd HH:mm}" + (r == null ? ", damaged" : ""), false));
        }
        return list;
    }

    public override IReadOnlyList<string> Check()
    {
        var p = new List<string>();
        if (!Formatted)
        {
            p.Add(Image.AsSpan().ContainsAnyExcept((byte)0) ? "Not formatted: no \"BackUpRam Format\" at the start." : "Empty: not formatted yet (the BIOS formats it).");
            return p;
        }
        var owner = new Dictionary<int, int>();
        var names = new HashSet<string>();
        for (int b = Reserved; b < Blocks; b++)
        {
            if (!IsHead(b)) continue;
            if (!names.Add(NameAt(b))) p.Add($"Two saves are named {NameAt(b)}.");
            if (Read(b) is not { } r) { p.Add($"{NameAt(b)}: its block list is broken (a block outside the memory, repeated, or too few for the data)."); continue; }
            foreach (int x in r.Blocks)
            {
                if (owner.TryGetValue(x, out int o) && o != b) p.Add($"{NameAt(b)}: block {x} also belongs to {NameAt(o)}.");
                owner[x] = b;
                if (x != b && BinaryPrimitives.ReadUInt32BigEndian(Image.AsSpan(x * BlockSize)) != 0) p.Add($"{NameAt(b)}: block {x} does not start with the tag 0.");
            }
        }
        return p;
    }

    void Changed() => _entries = null;

    /// <summary>Formats the memory: block 0 "BackUpRam Format" repeated, the rest zero.</summary>
    public override void Format()
    {
        Array.Clear(Image);
        for (int i = 0; i < BlockSize; i++) Image[i] = Magic[i % 16];
        Changed();
    }

    void NeedFormatted()
    {
        if (!Formatted) throw new InvalidOperationException("The backup memory is not formatted.");
    }

    public override void Delete(int id)
    {
        NeedFormatted();
        Find(id);
        var blocks = Read(id)?.Blocks ?? [id];
        foreach (int b in blocks) Array.Clear(Image, b * BlockSize, BlockSize);
        Changed();
    }

    public override BackupPayload Extract(int id)
    {
        NeedFormatted();
        Find(id);
        var r = Read(id) ?? throw new InvalidOperationException($"{NameAt(id)} is damaged: its block list is broken.");
        int o = id * BlockSize;
        return new BackupPayload
        {
            Family = Family, Name = NameAt(id), Data = r.Data, Comment = Image.AsSpan(o + 0x10, 10).ToArray(), Language = Image[o + 0x1A],
            Date = (uint)(Image[o + 0x1B] << 16 | Image[o + 0x1C] << 8 | Image[o + 0x1D]),
        };
    }

    /// <summary>The blocks a save of <paramref name="size"/> bytes takes here: the first, and as many more as the list and the
    /// data need (each list entry is two bytes, the list ends with a zero).</summary>
    public int BlocksFor(int size)
    {
        for (int extra = 0; ; extra++)
        {
            long room = BlockSize - DataAt + (long)extra * (BlockSize - 4);
            if (room >= 2L * (extra + 1) + size) return extra + 1;
        }
    }

    public override void Add(BackupPayload save)
    {
        CheckFamily(save);
        NeedFormatted();
        if (Entries.Any(e => e.Name == save.Name)) throw new InvalidOperationException($"A save named {save.Name} is already in this memory.");
        int n = BlocksFor(save.Data.Length);
        var used = Used();
        var room = Enumerable.Range(Reserved, Blocks - Reserved).Where(b => !used.Contains(b)).Take(n).ToList();
        if (room.Count < n) throw new InvalidOperationException($"Not enough room: the save needs {n} blocks and the memory has {FreeUnits} free.");
        foreach (int b in room) Array.Clear(Image, b * BlockSize, BlockSize);
        int head = room[0], o = head * BlockSize;
        BinaryPrimitives.WriteUInt32BigEndian(Image.AsSpan(o), 0x80000000);
        Encoding.ASCII.GetBytes(save.Name.Length > 11 ? save.Name[..11] : save.Name).CopyTo(Image, o + 4);
        save.Comment.AsSpan(0, Math.Min(10, save.Comment.Length)).CopyTo(Image.AsSpan(o + 0x10));
        Image[o + 0x1A] = save.Language;
        Image[o + 0x1B] = (byte)(save.Date >> 16); Image[o + 0x1C] = (byte)(save.Date >> 8); Image[o + 0x1D] = (byte)save.Date;
        BinaryPrimitives.WriteUInt32BigEndian(Image.AsSpan(o + 0x1E), (uint)save.Data.Length);
        var stream = new List<byte>(2 * n + save.Data.Length);
        for (int i = 1; i < n; i++) { stream.Add((byte)(room[i] >> 8)); stream.Add((byte)room[i]); }
        stream.Add(0); stream.Add(0);
        stream.AddRange(save.Data);
        int blk = 0, pos = DataAt;
        foreach (byte v in stream)
        {
            if (pos >= BlockSize) { blk++; pos = 4; }
            Image[room[blk] * BlockSize + pos++] = v;
        }
        Changed();
    }
}
