using MusicCore;
using NesCore.Music;

namespace NesEmu;

// The music player for every rip format but single NSF files (those stay on the NES core's NSF player, EmulatorHost.Nsf.cs) and
// for every playlist (.m3u of music files, NSF tracks included): the MusicConsole core (src/MusicCore). The player's list is
// changed under EmuLock, since the emulation thread renders from it.
public sealed partial class EmulatorHost
{
    /// <summary>The music player core (GBS, VGM / VGZ, SPC, SID, HES, KSS, SAP, GSF, and playlists).</summary>
    public readonly MusicConsole Music = new();

    /// <summary>The music player core is the running one.</summary>
    public bool MusicActive => ReferenceEquals(_core, Music);

    /// <summary>A music player of either kind is showing (the NSF player or the music player): no picture, no rewind, no run-ahead.</summary>
    public bool MusicMode => Nsf != null || MusicActive;

    /// <summary>Opens a music file or a music playlist in the music player.</summary>
    void InstallMusic(string path) => InstallCartCore(Music, () => Music.Load(path), [], path, null, null, null);

    /// <summary>Runs <paramref name="change"/> on the music player under the emulation lock (the list and the transport).</summary>
    public void WithMusic(Action<MusicPlayer> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (EmuLock) change(Music.Player);
        ClearAudio();
    }

    /// <summary>Adds a track (0-based; -1: the whole file) of <paramref name="musicPath"/> to the playlist <paramref name="listPath"/>
    /// (created when missing), and to the music player's list when that list is open. Throws <see cref="InvalidDataException"/>
    /// with a message (a file outside the list's folder, a full list).</summary>
    public void AddToPlaylist(string listPath, string musicPath, int track = -1, string? title = null, int lengthMs = -1, int fadeMs = -1)
    {
        ArgumentNullException.ThrowIfNull(listPath);
        ArgumentNullException.ThrowIfNull(musicPath);
        var e = new MusicEntry
        {
            Path = Path.GetFullPath(musicPath), Name = Path.GetFileName(musicPath), Format = MusicFormats.CodeOfName(musicPath), Track = track,
            Title = title ?? "", LengthMs = lengthMs, FadeMs = fadeMs,
        };
        MusicPlaylist.Append(listPath, e);
        lock (EmuLock)
            if (MusicActive && Music.Player.ListPath is { } open && string.Equals(Path.GetFullPath(listPath), open, StringComparison.OrdinalIgnoreCase))
                Music.Player.Add([e.Clone()]);
    }
}
