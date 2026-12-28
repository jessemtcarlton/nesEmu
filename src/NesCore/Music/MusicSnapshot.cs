using NesCore.Nsf;

namespace NesCore.Music;

/// <summary>
/// What the music player's views show, read in one go. The emulation thread changes the list and the track (a gapless switch
/// removes and inserts entries), so a view takes this under the host's lock and sets its controls after it.
/// </summary>
public readonly record struct MusicSnapshot(int Count, int Index, string Title, string Artist, string Info, double ElapsedMs,
    int TotalMs, bool UnknownLength, bool Stopped, bool Shuffle, NsfRepeat Repeat, double SeekFraction = 1);
