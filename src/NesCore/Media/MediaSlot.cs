namespace NesCore.Media;

/// <summary>
/// One place a core takes media: a disk drive, a cassette deck, a CD-ROM drive, a hard disk, a second cartridge port. A core
/// declares its slots (<see cref="MediaBay"/>); the apps build the Media menu from them and the library opens a file into the
/// first slot whose <see cref="Extensions"/> take it.
/// </summary>
/// <param name="Id">Stable id ("drive8", "tape", "cd"): settings and messages; never shown.</param>
/// <param name="Name">For menus ("Disk drive 8", "Datasette").</param>
/// <param name="Kind">The medium.</param>
/// <param name="Extensions">File extensions the slot reads (lower case, with the dot).</param>
public sealed record MediaSlot(string Id, string Name, MediaKind Kind, IReadOnlyList<string> Extensions)
{
    /// <summary>The emulated machine can write to media in this slot (a disk drive, a hard disk). Writes go to the image's overlay,
    /// never to the user's file.</summary>
    public bool Writable { get; init; }

    /// <summary>The slot can be empty (an eject is allowed). A hard disk usually cannot.</summary>
    public bool Removable { get; init; } = true;

    /// <summary>The slot takes this file name's extension.</summary>
    public bool Takes(string fileName) => Extensions.Contains(Path.GetExtension(fileName).ToLowerInvariant());
}
