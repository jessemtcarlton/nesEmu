using System.Buffers.Binary;
using System.Text;

namespace NesCore.MemoryCards;

/// <summary>
/// The PC Engine's backup RAM (2 KB: the CD-ROM² unit's, a Tennokoe Bank's or a backup booster's), in the layout the BIOS
/// manual's BM_ functions keep (the layout public BRAM tools and HuC's library describe; docs/cleanroom/PCECD.md): "HUBM", the end
/// of the RAM (8800h) and the first free byte as addresses in the 8000h window, eight zeros; then the files, each a 16-byte
/// header (its size with the header, little-endian; a checksum, the negated sum of the name and data bytes; a 12-byte name: two
/// id bytes and ten characters) and its data; two zero bytes end the list. Sizes count in bytes.
/// </summary>
public sealed class PceBackupRam : BackupMedium
{
    public const int Size = 0x800, Base = 0x8000, Header = 16;
    IReadOnlyList<BackupEntry>? _entries;

    public PceBackupRam(byte[] image) : base(image)
    {
        if (image.Length != Size) throw new InvalidDataException("The PC Engine's backup RAM is 2 KB.");
    }

    public override BackupKind Kind => BackupKind.PceBackup;
    public override string Family => "pce";
    public override string Unit => "bytes";
    public override bool Formatted => Image.AsSpan(0, 4).SequenceEqual("HUBM"u8);
    int End => BinaryPrimitives.ReadUInt16LittleEndian(Image.AsSpan(4)) - Base;
    int FreeAt => BinaryPrimitives.ReadUInt16LittleEndian(Image.AsSpan(6)) - Base;
    /// <summary>The bytes a new file's data can use, as BM_FREE counts them: the end less the first free byte, its header and the
    /// end mark.</summary>
    public override int FreeUnits => Formatted ? Math.Max(0, End - FreeAt - Header - 2) : 0;
    public override int TotalUnits => Formatted ? Math.Max(0, Size - 0x10 - Header - 2) : 0;

    /// <summary>The files' offsets in the RAM, in order; stops at the end mark or at the first entry that does not fit.</summary>
    List<int> Offsets(out string? broken)
    {
        broken = null;
        var list = new List<int>();
        int at = 0x10, limit = Math.Clamp(FreeAt, 0x10, Size);
        while (at + 2 <= Size)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(Image.AsSpan(at));
            if (size == 0) break;
            if (size < Header || at + size > limit) { broken = $"The file at {at + Base:X4}h has a size ({size}) that runs past the used space."; break; }
            list.Add(at);
            at += size;
        }
        return list;
    }

    int SizeAt(int at) => BinaryPrimitives.ReadUInt16LittleEndian(Image.AsSpan(at));

    /// <summary>A file's name: the two id bytes in hex, then the ten characters (ASCII, half-width katakana by Shift-JIS).</summary>
    string NameAt(int at)
    {
        var raw = Image.AsSpan(at + 6, 10);
        int z = raw.IndexOf((byte)0);
        if (z >= 0) raw = raw[..z];
        string text;
        try { text = Ps1MemoryCard.ShiftJis.GetString(raw); }
        catch (DecoderFallbackException) { text = Encoding.ASCII.GetString(raw); }
        return text.TrimEnd();
    }

    string IdAt(int at) => $"{Image[at + 4]:X2}{Image[at + 5]:X2}";

    /// <summary>The checksum a file should have: the negated sum of its bytes from the name to its end.</summary>
    ushort Sum(int at)
    {
        int s = 0;
        int size = SizeAt(at);
        for (int i = 4; i < size; i++) s += Image[at + i];
        return (ushort)-s;
    }

    public override IReadOnlyList<BackupEntry> Entries => _entries ??= Parse();

    List<BackupEntry> Parse()
    {
        var list = new List<BackupEntry>();
        if (!Formatted) return list;
        foreach (int at in Offsets(out _))
        {
            int data = SizeAt(at) - Header;
            bool good = Sum(at) == BinaryPrimitives.ReadUInt16LittleEndian(Image.AsSpan(at + 2));
            list.Add(new BackupEntry(at, IdAt(at) + " " + NameAt(at), NameAt(at), data, $"{data} bytes, id {IdAt(at)}" + (good ? "" : ", checksum wrong"), false));
        }
        return list;
    }

    public override IReadOnlyList<string> Check()
    {
        var p = new List<string>();
        if (!Formatted)
        {
            p.Add(Image.AsSpan().ContainsAnyExcept((byte)0) ? "Not formatted: no \"HUBM\" at the start." : "Empty: not formatted yet (the BIOS or a game formats it).");
            return p;
        }
        if (End != Size) p.Add($"The end of the RAM is given as {End + Base:X4}h (8800h expected).");
        if (FreeAt < 0x10 || FreeAt + 2 > Size) { p.Add($"The first free byte is given as {FreeAt + Base:X4}h, outside the RAM."); return p; }
        var offs = Offsets(out string? broken);
        if (broken != null) p.Add(broken);
        int at = offs.Count == 0 ? 0x10 : offs[^1] + SizeAt(offs[^1]);
        if (broken == null && at != FreeAt) p.Add($"The files end at {at + Base:X4}h but the first free byte is given as {FreeAt + Base:X4}h.");
        else if (broken == null && SizeAt(at) != 0) p.Add("The two zero bytes after the last file are missing.");
        foreach (int o in offs)
            if (Sum(o) != BinaryPrimitives.ReadUInt16LittleEndian(Image.AsSpan(o + 2))) p.Add($"{IdAt(o)} {NameAt(o)}: the checksum is wrong.");
        return p;
    }

    void Changed() => _entries = null;

    /// <summary>Formats the RAM as BM_FORMAT does (the header, every file gone).</summary>
    public override void Format()
    {
        Array.Clear(Image);
        "HUBM"u8.CopyTo(Image);
        BinaryPrimitives.WriteUInt16LittleEndian(Image.AsSpan(4), Base + Size);
        BinaryPrimitives.WriteUInt16LittleEndian(Image.AsSpan(6), Base + 0x10);
        Changed();
    }

    void NeedFormatted()
    {
        if (!Formatted) throw new InvalidOperationException("The backup RAM is not formatted.");
        Offsets(out string? broken);
        if (broken != null || FreeAt < 0x10 || FreeAt + 2 > Size || End != Size) throw new InvalidOperationException("The backup RAM's file list is damaged: " + (broken ?? "its pointers are out of range."));
    }

    public override void Delete(int id)
    {
        NeedFormatted();
        Find(id);
        int size = SizeAt(id), free = FreeAt;
        Array.Copy(Image, id + size, Image, id, free - (id + size));
        Array.Clear(Image, free - size, Size - (free - size));
        BinaryPrimitives.WriteUInt16LittleEndian(Image.AsSpan(6), (ushort)(Base + free - size));
        Changed();
    }

    public override BackupPayload Extract(int id)
    {
        NeedFormatted();
        Find(id);
        return new BackupPayload { Family = Family, Name = NameKey(Image.AsSpan(id + 4, 12)), Data = Image.AsSpan(id, SizeAt(id)).ToArray() };
    }

    static string NameKey(ReadOnlySpan<byte> name) => Convert.ToHexString(name);

    public override void Add(BackupPayload save)
    {
        CheckFamily(save);
        NeedFormatted();
        var d = save.Data;
        if (d.Length < Header || BinaryPrimitives.ReadUInt16LittleEndian(d) != d.Length) throw new InvalidOperationException("That file's size does not match its header.");
        foreach (int o in Offsets(out _))
            if (Image.AsSpan(o + 4, 12).SequenceEqual(d.AsSpan(4, 12))) throw new InvalidOperationException("A file with that name is already in this RAM.");
        int free = FreeAt;
        if (free + d.Length + 2 > End) throw new InvalidOperationException($"Not enough room: the file needs {d.Length - Header} bytes and the RAM has {FreeUnits} free.");
        d.CopyTo(Image, free);
        // copied as it is, checksum included: a damaged file stays recognisably damaged
        Image[free + d.Length] = Image[free + d.Length + 1] = 0;
        BinaryPrimitives.WriteUInt16LittleEndian(Image.AsSpan(6), (ushort)(Base + free + d.Length));
        Changed();
    }
}
