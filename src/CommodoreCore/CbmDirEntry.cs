namespace CommodoreCore;

/// <summary>
/// One directory entry of a CBM DOS disk (32 bytes in a directory sector on track 18): type byte (bit 7 = closed, bit 6 =
/// locked, bits 0-2 = <see cref="CbmFileType"/>), the first track and sector of the file's chain, a 16-byte name padded with A0h,
/// and the size in blocks as the DOS counted it.
/// </summary>
public sealed class CbmDirEntry
{
    internal CbmDirEntry(int dirTrack, int dirSector, int slot, ReadOnlySpan<byte> raw)
    {
        DirTrack = dirTrack; DirSector = dirSector; Slot = slot;
        TypeByte = raw[2]; Track = raw[3]; Sector = raw[4];
        Name = raw.Slice(5, 16).ToArray();
        Blocks = raw[30] | raw[31] << 8;
    }

    /// <summary>Where the entry is: directory sector and slot (0-7).</summary>
    public int DirTrack { get; }
    public int DirSector { get; }
    public int Slot { get; }
    /// <summary>The raw type byte.</summary>
    public byte TypeByte { get; }
    public CbmFileType Type => (CbmFileType)(TypeByte & 7);
    /// <summary>The file was closed properly (an unclosed one shows as "*PRG" in the listing).</summary>
    public bool Closed => (TypeByte & 0x80) != 0;
    /// <summary>Locked: scratch leaves it alone ("PRG&lt;" in the listing).</summary>
    public bool Locked => (TypeByte & 0x40) != 0;
    /// <summary>First track and sector of the file.</summary>
    public int Track { get; }
    public int Sector { get; }
    /// <summary>The name, 16 bytes padded with A0h (PETSCII).</summary>
    public byte[] Name { get; }
    /// <summary>The size in blocks from the entry.</summary>
    public int Blocks { get; }

    /// <summary>The name up to its padding.</summary>
    public ReadOnlySpan<byte> TrimmedName
    {
        get
        {
            int n = Array.IndexOf(Name, (byte)0xA0);
            return Name.AsSpan(0, n < 0 ? 16 : n);
        }
    }

    /// <summary>The name as text (PETSCII letters and digits are ASCII; other bytes as they are).</summary>
    public string NameText => CbmDisk.Text(TrimmedName);

    public override string ToString() => $"\"{NameText}\" {Type} {Blocks}";
}
