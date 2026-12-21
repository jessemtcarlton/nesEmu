namespace CommodoreCore;

/// <summary>
/// The D64 sector image: every sector of a 1541 disk, 256 bytes each, track 1 sector 0 first, the tracks one after the other
/// (21 sectors on tracks 1-17, 19 on 18-24, 18 on 25-30, 17 on 31 and up). 35 tracks (683 sectors) is a normal disk; 40 and 42
/// tracks hold the extra tracks some drives and copiers used. A D64 may end with one error byte per sector (the code a copier saw
/// reading it: 1 = good, 2 = header not found (DOS error 20), 3 = no sync (21), 4 = data block not found (22), 5 = data checksum
/// (23), 9 = header checksum (27), 0Bh = disk ID mismatch (29), 0Fh = drive not ready (74)), which the GCR conversion turns back
/// into the damage the copy protection checks for. From the D64 format description (docs/cleanroom/COMMODORE-DRIVE.md).
/// </summary>
public static class D64Format
{
    public const int SectorSize = 256;

    /// <summary>Sectors on a track (1-42); 0 outside.</summary>
    public static int SectorsPerTrack(int track) => track switch
    {
        >= 1 and <= 17 => 21,
        >= 18 and <= 24 => 19,
        >= 25 and <= 30 => 18,
        >= 31 and <= 42 => 17,
        _ => 0,
    };

    /// <summary>Index of a track's first sector in the image.</summary>
    public static int FirstSector(int track)
    {
        int n = 0;
        for (int t = 1; t < track; t++) n += SectorsPerTrack(t);
        return n;
    }

    /// <summary>Sectors on a disk of <paramref name="tracks"/> tracks (683 for 35).</summary>
    public static int SectorCount(int tracks) => FirstSector(tracks + 1);

    /// <summary>Byte offset of a sector in an image of <paramref name="tracks"/> tracks, or -1 when it does not exist.</summary>
    public static int Offset(int track, int sector, int tracks = 42)
    {
        if (track < 1 || track > tracks || sector < 0 || sector >= SectorsPerTrack(track)) return -1;
        return (FirstSector(track) + sector) * SectorSize;
    }

    /// <summary>Tracks of an image of this size and whether it has error bytes; tracks is 0 when the size is not a D64's.</summary>
    public static int Tracks(int length, out bool errorInfo)
    {
        foreach (int t in (int[])[35, 40, 42])
        {
            int s = SectorCount(t);
            if (length == s * SectorSize) { errorInfo = false; return t; }
            if (length == s * (SectorSize + 1)) { errorInfo = true; return t; }
        }
        errorInfo = false;
        return 0;
    }

    /// <summary>Tracks of an image of this size; throws <see cref="InvalidDataException"/> when it is not a D64's.</summary>
    public static int CheckedTracks(int length, out bool errorInfo)
    {
        int t = Tracks(length, out errorInfo);
        if (t == 0) throw new InvalidDataException($"Not a D64 disk image ({length} bytes; a D64 has 174848 bytes for 35 tracks, 196608 for 40)");
        return t;
    }
}
