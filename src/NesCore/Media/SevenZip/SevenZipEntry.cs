namespace NesCore.Media;

/// <summary>A file or folder in a <see cref="SevenZipArchive"/>.</summary>
public sealed class SevenZipEntry
{
    /// <summary>The path inside the archive, '/' separated.</summary>
    public required string Name { get; init; }
    /// <summary>The unpacked size in bytes (0 for an empty file or a folder).</summary>
    public long Size { get; init; }
    /// <summary>A folder, not a file.</summary>
    public bool IsDirectory { get; init; }
    /// <summary>The CRC32 the archive stores for the file's bytes, or null when it stores none.</summary>
    public uint? Crc { get; init; }
    /// <summary>The position in the archive's file list.</summary>
    public int Index { get; init; }

    // where the bytes are: the 7z folder (a compressed block, several files in a solid one) and the offset in its unpacked data;
    // -1 for a file without data
    internal int Folder { get; init; } = -1;
    internal long FolderOffset { get; init; }

    /// <summary>The name without its folders.</summary>
    public string FileName => Name[(Name.LastIndexOf('/') + 1)..];
}
