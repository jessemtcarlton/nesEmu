namespace CommodoreCore;

/// <summary>
/// The sector images of the three CBM DOS drives a C64 uses, each 256-byte sectors one track after the other from track 1
/// sector 0, and where their DOS keeps its header, BAM and directory:
/// <list type="bullet">
/// <item>1541 (.d64): 35 tracks (40 / 42 on copies), 21 / 19 / 18 / 17 sectors by zone; header and BAM in 18/0, the directory from
/// 18/1.</item>
/// <item>1571 (.d71): both sides of the disk, 70 tracks, side 2's tracks 36-70 zoned as tracks 1-35; 18/0 holds side 1's BAM and
/// the free counts of tracks 36-70 (from DDh), their bitmaps are in 53/0 (3 bytes a track), the double-sided flag is 18/0's byte
/// 3 (80h); track 53 is not used for files.</item>
/// <item>1581 (.d81): 80 tracks of 40 sectors; the header in 40/0 (name at 04h, ID at 16h, DOS type at 19h), the BAM in 40/1
/// (tracks 1-40) and 40/2 (41-80), 6 bytes a track from 10h (the free count and a 40-bit map), the directory from 40/3.</item>
/// </list>
/// Each may end with one error byte per sector. From "Inside Commodore DOS", the 1571 and 1581 user's guides (their DOS chapters:
/// the BAM and directory layouts) and the common descriptions of the image files (docs/cleanroom/COMMODORE-DRIVE.md); 1581
/// partitions and subdirectories are not read.
/// </summary>
public sealed class CbmGeometry
{
    public enum DriveKind { D1541, D1571, D1581 }

    public DriveKind Kind { get; }
    public int Tracks { get; }
    /// <summary>The directory track; its header sector is 0.</summary>
    public int DirTrack { get; }
    public int FirstDirSector { get; }
    /// <summary>Sector steps between the blocks of a file and of the directory (the DOS's own: 10 / 3 on the 1541, 6 / 3 on the
    /// 1571, 1 / 1 on the 1581).</summary>
    public int FileInterleave { get; }
    public int DirInterleave { get; }
    /// <summary>The disk name and the ID (with the DOS type three bytes after it) in the header sector.</summary>
    public int NameOffset { get; }
    public int IdOffset { get; }
    readonly int[] _first; // first sector index of each track (1-based, one past the last)

    CbmGeometry(DriveKind kind, int tracks)
    {
        Kind = kind;
        Tracks = tracks;
        DirTrack = kind == DriveKind.D1581 ? 40 : 18;
        FirstDirSector = kind == DriveKind.D1581 ? 3 : 1;
        FileInterleave = kind switch { DriveKind.D1541 => 10, DriveKind.D1571 => 6, _ => 1 };
        DirInterleave = kind == DriveKind.D1581 ? 1 : 3;
        NameOffset = kind == DriveKind.D1581 ? 0x04 : 0x90;
        IdOffset = kind == DriveKind.D1581 ? 0x16 : 0xA2;
        _first = new int[tracks + 2];
        for (int t = 1; t <= tracks + 1; t++) _first[t] = _first[t - 1] + (t == 1 ? 0 : SectorsPerTrack(t - 1));
    }

    /// <summary>Sectors on a track; 0 outside the disk.</summary>
    public int SectorsPerTrack(int track)
    {
        if (track < 1 || track > Tracks) return 0;
        if (Kind == DriveKind.D1581) return 40;
        if (Kind == DriveKind.D1571 && track > 35) track -= 35;
        return D64Format.SectorsPerTrack(track);
    }

    public int SectorCount => _first[Tracks + 1];

    /// <summary>Byte offset of a sector, or -1 when it does not exist.</summary>
    public int Offset(int track, int sector) =>
        track < 1 || track > Tracks || sector < 0 || sector >= SectorsPerTrack(track) ? -1 : (_first[track] + sector) * D64Format.SectorSize;

    /// <summary>A track that holds no files (the directory track; the 1571's second BAM track).</summary>
    public bool Reserved(int track) => track == DirTrack || Kind == DriveKind.D1571 && track == 53;

    public static readonly CbmGeometry D64 = new(DriveKind.D1541, 35), D64x40 = new(DriveKind.D1541, 40), D64x42 = new(DriveKind.D1541, 42),
        D71 = new(DriveKind.D1571, 70), D81 = new(DriveKind.D1581, 80);

    /// <summary>The image of this size (and whether it has error bytes), or null when the size is none of them.</summary>
    public static CbmGeometry? Of(int length, out bool errorInfo)
    {
        foreach (var g in (CbmGeometry[])[D64, D64x40, D64x42, D71, D81])
        {
            if (length == g.SectorCount * D64Format.SectorSize) { errorInfo = false; return g; }
            if (length == g.SectorCount * (D64Format.SectorSize + 1)) { errorInfo = true; return g; }
        }
        errorInfo = false;
        return null;
    }
}
