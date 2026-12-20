namespace NesCore.Media;

/// <summary>What sort of removable (or swappable) medium a <see cref="MediaSlot"/> takes. Hosts pick icons and words by it.</summary>
public enum MediaKind : byte
{
    Floppy,
    Tape,
    Cartridge,
    CdRom,
    HardDisk,
}
