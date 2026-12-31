using System.Buffers.Binary;
using System.Text;

namespace NesCore.MemoryCards;

/// <summary>
/// The Sega CD's backup RAM (the internal 8 KB, or a RAM cartridge of 8 KB to 512 KB; one byte a word, as the save file keeps
/// it). Two layouts are read:
/// <list type="bullet">
/// <item>BeamRacer's built-in BIOS layout (docs/cleanroom/SEGACD.md, "BeamRacer's own designs"): blocks of 64 bytes; the last
/// block holds the signature "BEAMRACER-BRAM02" and, in the byte after it, the directory's size in blocks (two at least); the
/// directory's 16-byte entries (an 11-byte name, the mode 00h / FFh for protected, the first block and the block count, big-endian)
/// fill the block below it and then further down, four a block; the files' data is packed from block 0 up. Here the cartridge is
/// given the same layout, scaled to its size (the built-in BIOS does not use the cartridge yet).</item>
/// <item>Sega's layout (an original BIOS's): only its last 64 bytes are known (watched as a black box, SEGACD.md "Backup RAM under
/// Sega's BIOS": the free block count and the file count, each four times, "SEGA_CD_ROM", "RAM_CARTRIDGE___"). Its directory is
/// not in the public documents, so its files are counted but not listed, copied or deleted one by one.</item>
/// </list>
/// </summary>
public sealed class SegaCdBackupRam : BackupMedium
{
    public const int InternalSize = 0x2000, Block = 64, DirMin = 2;
    static readonly byte[] Signature = "BEAMRACER-BRAM02"u8.ToArray();
    static readonly byte[] SignatureV1 = "BEAMRACER-BRAM01"u8.ToArray();
    readonly bool _cartridge;
    IReadOnlyList<BackupEntry>? _entries;

    public SegaCdBackupRam(byte[] image, bool cartridge) : base(image)
    {
        _cartridge = cartridge;
        bool ok = cartridge ? image.Length is >= 0x2000 and <= 0x80000 && (image.Length & (image.Length - 1)) == 0 : image.Length == InternalSize;
        if (!ok) throw new InvalidDataException(cartridge ? "A Sega CD RAM cartridge is 8 KB to 512 KB (a power of two)." : "The Sega CD's internal backup RAM is 8 KB.");
    }

    public override BackupKind Kind => _cartridge ? BackupKind.SegaCdCartridge : BackupKind.SegaCdInternal;
    public override string Family => "segacd";
    int Blocks => Image.Length / Block;
    int Tail => (Blocks - 1) * Block;

    /// <summary>In BeamRacer's layout (the current signature; the first one is read too).</summary>
    public bool BeamRacerLayout => Image.AsSpan(Tail, 16).SequenceEqual(Signature);
    bool OldLayout => !_cartridge && Image.AsSpan(Tail, 16).SequenceEqual(SignatureV1);
    /// <summary>In Sega's layout: the last 16 bytes "RAM_CARTRIDGE___", the string Sega's BRMINIT looks for.</summary>
    public bool SegaLayout => Image.AsSpan(Image.Length - 16).SequenceEqual("RAM_CARTRIDGE___"u8);
    public override bool Formatted => BeamRacerLayout || OldLayout || SegaLayout;

    /// <summary>The layout's name, for the pane.</summary>
    public string LayoutName => BeamRacerLayout || OldLayout ? "BeamRacer's built-in BIOS" : SegaLayout ? "Sega's BIOS" : "none";

    int DirBlocks => OldLayout ? 7 : Math.Clamp((int)Image[Tail + 16], DirMin, Blocks - 2);
    int EntryCount => OldLayout ? 28 : DirBlocks * 4;
    int DataBlocks => OldLayout ? 120 : Blocks - 1 - DirBlocks;
    int EntryAt(int i) => OldLayout ? 120 * Block + i * 16 : (Blocks - 2 - i / 4) * Block + i % 4 * 16;
    bool Used(int i) => Image[EntryAt(i)] != 0;
    int Start(int i) => BinaryPrimitives.ReadUInt16BigEndian(Image.AsSpan(EntryAt(i) + 12));
    int Count(int i) => BinaryPrimitives.ReadUInt16BigEndian(Image.AsSpan(EntryAt(i) + 14));
    bool Protected(int i) => Image[EntryAt(i) + 11] == 0xFF;
    string NameOf(int i) => Encoding.ASCII.GetString(Image, EntryAt(i), 11).TrimEnd('\0', ' ');

    /// <summary>Sega's layout's counts (each kept four times; the first copy is read).</summary>
    int SegaFree => BinaryPrimitives.ReadUInt16BigEndian(Image.AsSpan(Image.Length - 0x30));
    int SegaFiles => BinaryPrimitives.ReadUInt16BigEndian(Image.AsSpan(Image.Length - 0x28));

    public override int TotalUnits => BeamRacerLayout || OldLayout ? DataBlocks : SegaLayout ? Blocks - 3 : 0;
    public override int FreeUnits => BeamRacerLayout || OldLayout ? DataBlocks - Enumerable.Range(0, EntryCount).Where(Used).Sum(Count) : SegaLayout ? SegaFree : 0;

    public override string Summary => SegaLayout && !BeamRacerLayout
        ? $"Sega's layout: {SegaFiles} files, {SegaFree} blocks free. Its files are not listed: their directory is not in the public documents."
        : base.Summary + (Formatted ? $" Layout: {LayoutName}." : "");

    public override IReadOnlyList<BackupEntry> Entries => _entries ??= Parse();

    List<BackupEntry> Parse()
    {
        var list = new List<BackupEntry>();
        if (!(BeamRacerLayout || OldLayout)) return list;
        for (int i = 0; i < EntryCount; i++)
        {
            if (!Used(i)) continue;
            int n = Count(i);
            list.Add(new BackupEntry(i, NameOf(i), NameOf(i), n, $"{n} block{(n == 1 ? "" : "s")}" + (Protected(i) ? ", protected" : ""), false));
        }
        return list;
    }

    public override IReadOnlyList<string> Check()
    {
        var p = new List<string>();
        if (!Formatted)
        {
            p.Add(Image.AsSpan().ContainsAnyExcept((byte)0) ? "Not formatted: neither BeamRacer's nor Sega's layout." : "Empty: not formatted yet (a game or the BIOS formats it).");
            return p;
        }
        if (SegaLayout && !BeamRacerLayout)
        {
            var t = Image.AsSpan(Image.Length - 0x30);
            for (int k = 1; k < 4; k++)
            {
                if (t[k * 2] != t[0] || t[k * 2 + 1] != t[1]) { p.Add("Sega's layout: the four copies of the free block count differ."); break; }
            }
            for (int k = 1; k < 4; k++)
            {
                if (t[8 + k * 2] != t[8] || t[8 + k * 2 + 1] != t[9]) { p.Add("Sega's layout: the four copies of the file count differ."); break; }
            }
            if (SegaFree > Blocks - 3) p.Add($"Sega's layout: {SegaFree} blocks free is more than the RAM holds.");
            return p;
        }
        var owner = new int[Blocks];
        Array.Fill(owner, -1);
        var names = new HashSet<string>();
        for (int i = 0; i < EntryCount; i++)
        {
            if (!Used(i)) continue;
            string name = NameOf(i);
            if (!names.Add(name)) p.Add($"Two files are named {name}.");
            if (Image[EntryAt(i) + 11] is not (0 or 0xFF)) p.Add($"{name}: unknown mode {Image[EntryAt(i) + 11]:X2}h.");
            if (Count(i) == 0 || Start(i) + Count(i) > DataBlocks) { p.Add($"{name}: its blocks ({Start(i)}, {Count(i)}) run past the data area."); continue; }
            for (int b = Start(i); b < Start(i) + Count(i); b++)
            {
                if (owner[b] >= 0) { p.Add($"{name}: block {b} also belongs to {NameOf(owner[b])}."); break; }
                owner[b] = i;
            }
        }
        return p;
    }

    void Changed() => _entries = null;

    /// <summary>Formats the RAM in BeamRacer's layout (the one the built-in BIOS uses).</summary>
    public override void Format()
    {
        Array.Clear(Image);
        Signature.CopyTo(Image, Tail);
        Image[Tail + 16] = DirMin;
        Changed();
    }

    /// <summary>The last 64 bytes of Sega's empty internal RAM (SEGACD.md, as Sega's BIOS's own format wrote them; the same bytes
    /// as MdCore's MegaCd.SegaBramEmpty).</summary>
    static readonly byte[] SegaEmpty =
    [
        0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x5F, 0x00, 0x00, 0x00, 0x00, 0x40,
        0x00, 0x7D, 0x00, 0x7D, 0x00, 0x7D, 0x00, 0x7D, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,
        .. "SEGA_CD_ROM"u8, 0x00, 0x01, 0x00, 0x00, 0x00,
        .. "RAM_CARTRIDGE___"u8,
    ];

    /// <summary>Formats the internal RAM in Sega's empty layout, as Sega's BIOS formats it. Only the internal 8 KB: how Sega's BIOS
    /// formats a cartridge was not watched.</summary>
    public void FormatSega()
    {
        if (_cartridge) throw new InvalidOperationException("Sega's layout of a RAM cartridge is not known: format it in Sega's BIOS (its control panel).");
        Array.Clear(Image);
        SegaEmpty.CopyTo(Image, Image.Length - SegaEmpty.Length);
        Changed();
    }

    void NeedOwnLayout()
    {
        if (OldLayout) Upgrade();
        if (!BeamRacerLayout)
            throw new InvalidOperationException(SegaLayout ? "This RAM is in Sega's layout: its files can be copied only as the whole RAM (export and import)."
                : "The RAM is not formatted.");
    }

    /// <summary>The first layout (28 entries in blocks 120-126) to the current one, as the built-in BIOS converts it.</summary>
    void Upgrade()
    {
        var entries = new List<byte[]>();
        for (int i = 0; i < 28; i++)
            if (Image[120 * Block + i * 16] != 0) entries.Add(Image.AsSpan(120 * Block + i * 16, 16).ToArray());
        Array.Clear(Image, 120 * Block, 8 * Block);
        Signature.CopyTo(Image, Tail);
        Image[Tail + 16] = (byte)Math.Max(DirMin, (entries.Count + 3) / 4);
        for (int i = 0; i < entries.Count; i++) entries[i].CopyTo(Image, EntryAt(i));
        Changed();
    }

    public override void Delete(int id)
    {
        NeedOwnLayout();
        Find(id);
        Array.Clear(Image, EntryAt(id), 16);
        // a block of four free entries at the bottom of the directory goes back to the data, as the built-in BIOS's BRMDEL does
        while (DirBlocks > DirMin)
        {
            int first = EntryCount - 4;
            if (Used(first) || Used(first + 1) || Used(first + 2) || Used(first + 3)) break;
            Array.Clear(Image, (Blocks - 1 - DirBlocks) * Block, Block);
            Image[Tail + 16] = (byte)(DirBlocks - 1);
        }
        Changed();
    }

    public override BackupPayload Extract(int id)
    {
        NeedOwnLayout();
        Find(id);
        var data = Image.AsSpan(Start(id) * Block, Count(id) * Block).ToArray();
        return new BackupPayload { Family = Family, Name = NameOf(id), Data = data, Protected = Protected(id) };
    }

    public override void Add(BackupPayload save)
    {
        CheckFamily(save);
        NeedOwnLayout();
        int n = save.Data.Length / Block;
        if (n == 0 || save.Data.Length % Block != 0) throw new InvalidOperationException("That file is not a whole number of 64-byte blocks.");
        var nameBytes = new byte[11];
        Encoding.ASCII.GetBytes(save.Name.Length > 11 ? save.Name[..11] : save.Name).CopyTo(nameBytes, 0);
        if (Entries.Any(e => e.Name == save.Name.TrimEnd('\0', ' '))) throw new InvalidOperationException($"A file named {save.Name} is already in this RAM.");
        int slot = Enumerable.Range(0, EntryCount).FirstOrDefault(i => !Used(i), -1);
        int need = n + (slot < 0 ? 1 : 0); // no free entry: the directory takes one more block from the top of the data
        if (need > FreeUnits) throw new InvalidOperationException($"Not enough room: the file needs {need} blocks and the RAM has {FreeUnits} free.");
        Compact();
        if (slot < 0)
        {
            slot = EntryCount;
            Array.Clear(Image, (Blocks - 2 - DirBlocks) * Block, Block);
            Image[Tail + 16] = (byte)(DirBlocks + 1);
        }
        int end = Enumerable.Range(0, EntryCount).Where(Used).Select(i => Start(i) + Count(i)).DefaultIfEmpty(0).Max();
        save.Data.CopyTo(Image, end * Block);
        int e = EntryAt(slot);
        nameBytes.CopyTo(Image, e);
        Image[e + 11] = (byte)(save.Protected ? 0xFF : 0);
        BinaryPrimitives.WriteUInt16BigEndian(Image.AsSpan(e + 12), (ushort)end);
        BinaryPrimitives.WriteUInt16BigEndian(Image.AsSpan(e + 14), (ushort)n);
        Changed();
    }

    /// <summary>Moves the files down so that the free blocks are together at the top of the data.</summary>
    void Compact()
    {
        int next = 0;
        foreach (int i in Enumerable.Range(0, EntryCount).Where(Used).OrderBy(Start).ToList())
        {
            int s = Start(i), n = Count(i);
            if (s != next) Array.Copy(Image, s * Block, Image, next * Block, n * Block);
            BinaryPrimitives.WriteUInt16BigEndian(Image.AsSpan(EntryAt(i) + 12), (ushort)next);
            next += n;
        }
        Array.Clear(Image, next * Block, (DataBlocks - next) * Block);
    }
}
