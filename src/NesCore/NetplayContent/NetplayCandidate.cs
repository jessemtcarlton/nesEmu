namespace NesCore.NetplayContent;

/// <summary>A file a netplay joiner might have the host's game in: a recent file or a library entry. The front end supplies how
/// to open it (a path on the desktop, a document uri on Android) and whatever it already knows (size, the index's content CRC).</summary>
public sealed class NetplayCandidate
{
    /// <summary>File name (its extension says what it can be; a zip is looked into).</summary>
    public required string Name { get; init; }
    /// <summary>Full path or uri: identity, and the last tie-break between equal matches (ordinal order).</summary>
    public required string Key { get; init; }
    /// <summary>File size in bytes, -1 = unknown (it is read to find out, within the matcher's limits).</summary>
    public long Size { get; init; } = -1;
    /// <summary>The content CRC32 a library index gives (index.csv crc32_no_header), or null: a different one rules the file out unread.</summary>
    public uint? ContentCrc { get; init; }
    /// <summary>0 = recently opened, 1 = library: recent files are preferred between equal matches.</summary>
    public int Tier { get; init; }
    public required Func<Stream> Open { get; init; }
    /// <summary>Opens a CD image (a .cue with its track files, an .iso, a .chd) for a disc console's game, whose content is the disc's
    /// identity (<see cref="Media.CdImage.Identity"/>), not the file's bytes; null where the front end cannot (the file is skipped).</summary>
    public Func<Media.CdImage>? OpenDisc { get; init; }
}
