namespace NesCore.MemoryCards;

/// <summary>The kinds of save memory the memory card manager reads: each is one image of bytes in one documented layout.</summary>
public enum BackupKind
{
    /// <summary>A PlayStation memory card (128 KB, psx-spx "Memory Card Data Format").</summary>
    Ps1Card,
    /// <summary>The Sega CD's internal backup RAM (8 KB).</summary>
    SegaCdInternal,
    /// <summary>The Sega CD RAM cartridge (8 KB to 512 KB).</summary>
    SegaCdCartridge,
    /// <summary>The PC Engine's backup RAM (2 KB: the CD unit's, a Tennokoe Bank's or a backup booster's).</summary>
    PceBackup,
    /// <summary>The Saturn's internal backup memory (32 KB).</summary>
    SaturnInternal,
    /// <summary>A Saturn backup memory cartridge (512 KB).</summary>
    SaturnCartridge,
}

/// <summary>One save as the manager lists it. <see cref="Id"/> names it for the medium's operations (a PlayStation save's first
/// block, a file's directory entry); it is valid until the medium changes.</summary>
public sealed record BackupEntry(int Id, string Name, string Title, int Blocks, string Detail, bool Deleted)
{
    /// <summary>The save's icon: 1 to 3 frames of 16x16 ARGB pixels (PlayStation), or empty.</summary>
    public IReadOnlyList<uint[]> Icon { get; init; } = [];
    /// <summary>The product code (PlayStation: "SLUS-00067"), or "".</summary>
    public string Product { get; init; } = "";
    /// <summary>Whether <see cref="BackupMedium.Undelete"/> can bring this deleted save back.</summary>
    public bool CanUndelete { get; init; }
}

/// <summary>A save taken out of one medium to be written into another of the same family (<see cref="BackupMedium.Family"/>).</summary>
public sealed class BackupPayload
{
    /// <summary>The family it can be written to ("ps1", "segacd", "pce", "saturn").</summary>
    public required string Family { get; init; }
    /// <summary>The save's name as the medium's directory keeps it (for the duplicate check).</summary>
    public required string Name { get; init; }
    /// <summary>The family's own bytes: a PlayStation save's directory frame and blocks, a Sega CD file's blocks, a PC Engine file's
    /// header and data, a Saturn save's data.</summary>
    public required byte[] Data { get; init; }
    /// <summary>The Sega CD file's protected mode; the Saturn save's comment, language and date.</summary>
    public bool Protected { get; init; }
    public byte[] Comment { get; init; } = [];
    public byte Language { get; init; }
    public uint Date { get; init; }
}

/// <summary>
/// A save memory in one layout, edited in place on <see cref="Image"/>: parse, list, check, copy in and out, delete, undelete
/// and format. Every edit leaves the layout valid (its checksums and links rewritten) or throws
/// <see cref="InvalidOperationException"/> with a message for the user and changes nothing.
/// </summary>
public abstract class BackupMedium
{
    protected BackupMedium(byte[] image) => Image = image;

    /// <summary>The medium's bytes (the card, the RAM), changed by the edits.</summary>
    public byte[] Image { get; }
    public abstract BackupKind Kind { get; }
    /// <summary>Media of one family can trade saves.</summary>
    public abstract string Family { get; }
    /// <summary>What the space is counted in ("blocks", "bytes").</summary>
    public virtual string Unit => "blocks";
    /// <summary>The layout is recognised (a blank or unformatted medium is not).</summary>
    public abstract bool Formatted { get; }
    /// <summary>The saves (deleted ones too, where the layout keeps them).</summary>
    public abstract IReadOnlyList<BackupEntry> Entries { get; }
    /// <summary>Space for saves in all, and free.</summary>
    public abstract int TotalUnits { get; }
    public abstract int FreeUnits { get; }
    /// <summary>A line saying what the medium holds, for the pane's footer.</summary>
    public virtual string Summary => !Formatted ? "Not formatted." : $"{Entries.Count(e => !e.Deleted)} saves, {FreeUnits} of {TotalUnits} {Unit} free.";

    /// <summary>What is damaged, one line each; empty when the medium checks out.</summary>
    public abstract IReadOnlyList<string> Check();

    /// <summary>Erases everything and writes an empty layout.</summary>
    public abstract void Format();
    public abstract void Delete(int id);
    public virtual void Undelete(int id) => throw new InvalidOperationException("This memory cannot bring back deleted saves.");
    /// <summary>A copy of a save, to be written into another medium of the family.</summary>
    public abstract BackupPayload Extract(int id);
    /// <summary>Writes a save into free space (refused when the name is taken or there is no room).</summary>
    public abstract void Add(BackupPayload save);

    /// <summary>The entry with the id, or an error a user can read.</summary>
    protected BackupEntry Find(int id) => Entries.FirstOrDefault(e => e.Id == id) ?? throw new InvalidOperationException("That save is no longer on this card.");

    /// <summary>Refuses a payload of another family.</summary>
    protected void CheckFamily(BackupPayload save)
    {
        if (save.Family != Family) throw new InvalidOperationException("That save is for another console's memory.");
    }

    /// <summary>A medium for an image of a kind (throws <see cref="InvalidDataException"/> when the size is wrong).</summary>
    public static BackupMedium Open(BackupKind kind, byte[] image) => kind switch
    {
        BackupKind.Ps1Card => new Ps1MemoryCard(image),
        BackupKind.SegaCdInternal or BackupKind.SegaCdCartridge => new SegaCdBackupRam(image, kind == BackupKind.SegaCdCartridge),
        BackupKind.PceBackup => new PceBackupRam(image),
        BackupKind.SaturnInternal or BackupKind.SaturnCartridge => new SaturnBackupMemory(image, kind == BackupKind.SaturnCartridge),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>The family of a kind.</summary>
    public static string FamilyOf(BackupKind kind) => kind switch
    {
        BackupKind.Ps1Card => "ps1",
        BackupKind.SegaCdInternal or BackupKind.SegaCdCartridge => "segacd",
        BackupKind.PceBackup => "pce",
        _ => "saturn",
    };
}
