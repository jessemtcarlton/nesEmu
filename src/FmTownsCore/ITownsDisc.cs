namespace FmTownsCore;

/// <summary>
/// What the FM Towns CD-ROM drive needs from a disc image: the table of contents and sectors by logical block address (LBA 0 =
/// 00:02:00). A minimal local reader (<see cref="DiscImage"/>) implements it for .cue / .bin, .ccd / .img and .iso; the shared CD
/// image layer can implement it instead when it lands (docs/cleanroom/FMTOWNS.md, "CD images").
/// </summary>
public interface ITownsDisc
{
    /// <summary>Tracks, numbered from 1.</summary>
    int TrackCount { get; }
    /// <summary>First LBA of track <paramref name="track"/> (its index 1).</summary>
    int TrackStart(int track);
    /// <summary>Track <paramref name="track"/> holds CD-DA (else data).</summary>
    bool TrackIsAudio(int track);
    /// <summary>The lead-out LBA (the disc's length).</summary>
    int LeadOut { get; }
    /// <summary>Reads the 2048 user bytes of a Mode 1 (or Mode 2 form 1) sector; false outside the data tracks.</summary>
    bool ReadData(int lba, Span<byte> into);
    /// <summary>Reads 2352 bytes of CD-DA (16-bit little-endian stereo); false outside the audio tracks.</summary>
    bool ReadAudio(int lba, Span<byte> into);
    /// <summary>A stable identity for states and the library (CRC32 of the first data sectors and the TOC).</summary>
    uint Id { get; }
}
