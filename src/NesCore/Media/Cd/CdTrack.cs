namespace NesCore.Media;

/// <summary>What a CD track holds: CD-DA music or a CD-ROM data mode.</summary>
public enum CdTrackType : byte
{
    /// <summary>CD-DA: 2352 bytes of 16-bit stereo samples (44.1 kHz) per sector.</summary>
    Audio,
    /// <summary>CD-ROM mode 1: 2048 bytes of user data per sector (the Sega CD's and PC Engine CD's data tracks).</summary>
    Mode1,
    /// <summary>CD-ROM mode 2 (XA form 1 read as 2048-byte user data after its 8-byte subheader).</summary>
    Mode2,
}

/// <summary>
/// One track of a <see cref="CdImage"/>: its number, type and where it lies on the disc in sectors (LBA: 0 is the first track's
/// INDEX 01, which is MSF 00:02:00), with its pregap (the sectors between INDEX 00, or a cue sheet's PREGAP, and INDEX 01) and
/// where its sectors are in their file.
/// </summary>
public sealed class CdTrack
{
    /// <summary>Track number, 1-99.</summary>
    public int Number { get; init; }
    public CdTrackType Type { get; init; }
    /// <summary>The subchannel Q control nibble: bit 2 data track, bit 0 pre-emphasis, bit 1 copy permitted, bit 3 four channels.</summary>
    public int Control { get; init; }
    /// <summary>LBA of INDEX 01 (the track's start in the table of contents).</summary>
    public int Start { get; init; }
    /// <summary>Sectors of pregap before <see cref="Start"/> (INDEX 00 to INDEX 01, plus a cue sheet's PREGAP).</summary>
    public int Pregap { get; init; }
    /// <summary>Sectors from <see cref="Start"/> to the next track's pregap (or the lead-out).</summary>
    public int Length { get; init; }
    /// <summary>The track is a data track (CD-ROM).</summary>
    public bool IsData => Type != CdTrackType.Audio;
    /// <summary>LBA just after the track.</summary>
    public int End => Start + Length;

    // where the track's sectors are: its file (CdImage's file list), the byte offset of the sector at Start, the sector size in
    // the file, the LBAs of the first sector the file holds for this track (a PREGAP is not in the file) and of the one after
    // its last, and big-endian samples
    internal int File { get; init; }
    internal long FileOffset { get; init; }
    internal int SectorSize { get; init; }
    internal int FileLba { get; init; }
    internal int FileEndLba { get; init; } = int.MaxValue;
    internal bool SwapSamples { get; init; }
    // bytes from one sector to the next in the file (a CHD's 2448-byte frames), 0 when the sectors are packed
    internal int Stride { get; init; }
}
