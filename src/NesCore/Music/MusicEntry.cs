namespace NesCore.Music;

/// <summary>
/// One line of a music playlist: a track of a music file, with the times the list gives it. Times are milliseconds, -1 where
/// the list says nothing (the file's own tags, or the player's defaults, apply then).
/// </summary>
public sealed class MusicEntry
{
    /// <summary>Full path of the music file (resolved inside the playlist's folder; see <see cref="MusicPlaylist.ResolveFile"/>).</summary>
    public string Path = "";
    /// <summary>The file name as the playlist wrote it (relative to the list), kept for saving the list again.</summary>
    public string Name = "";
    /// <summary>Format code of an extended line ("NSF", "GBS", "KSS", ...), upper case; "" for a plain line.</summary>
    public string Format = "";
    /// <summary>Track (song number) in the file, 0-based; -1 = every track of the file in its own order (a plain line).</summary>
    public int Track = -1;
    /// <summary>Title from the playlist ("" = the file's own track title).</summary>
    public string Title = "";
    /// <summary>Play time before the fade (-1: the file's or the default).</summary>
    public int LengthMs = -1;
    /// <summary>Loop length (-1: none given). With <see cref="LoopIsStart"/> it is the loop's start instead.</summary>
    public int LoopMs = -1;
    /// <summary>The loop field was "start-": <see cref="LoopMs"/> is where the loop starts, not its length.</summary>
    public bool LoopIsStart;
    /// <summary>The loop field was a bare "-": the loop is the whole play time.</summary>
    public bool LoopWhole;
    /// <summary>Fade-out length (-1: the default).</summary>
    public int FadeMs = -1;
    /// <summary>Times the loop is played (-1: once, the play time alone).</summary>
    public int LoopCount = -1;
    /// <summary>Why the entry cannot play (missing file, refused name, unreadable rip), or null.</summary>
    public string? Error;

    /// <summary>A copy (the playlist editor changes copies).</summary>
    public MusicEntry Clone() => (MusicEntry)MemberwiseClone();

    /// <summary>The loop's length in ms as the fields give it, or -1.</summary>
    public int LoopLengthMs(int playMs)
    {
        if (LoopWhole) return playMs;
        if (LoopMs < 0) return -1;
        if (!LoopIsStart) return LoopMs;
        return playMs > LoopMs ? playMs - LoopMs : -1;
    }

    /// <summary>Time before the fade: the play time, plus the loop again for each extra loop count (NEZplug's loop count;
    /// how other players combine the fields is unverified).</summary>
    public int PlayMs(int baseMs)
    {
        long ms = baseMs;
        int loop = LoopLengthMs(baseMs);
        if (LoopCount > 1 && loop > 0) ms += (long)(LoopCount - 1) * loop;
        return (int)Math.Min(ms, MusicLimits.MaxTrackMs);
    }
}
