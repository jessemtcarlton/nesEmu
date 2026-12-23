using MusicCore;
using NesCore.Music;

namespace NesAndroid;

// The music player for every rip format but NSF (NSF files stay on the NES core's NSF player, EmulatorHost.Nsf.cs): the
// MusicConsole core (src/MusicCore), loaded from the document's bytes. Playlists (.m3u) name files next to them, which a document
// picked on Android does not give access to: they open in the desktop app only (docs/site/manual/music-player.md).
public sealed partial class EmulatorHost
{
    /// <summary>The music player core (GBS, VGM / VGZ, SPC, SID, HES, KSS, SAP, GSF).</summary>
    public readonly MusicConsole Music = new();

    /// <summary>The music player core is the running one.</summary>
    public bool MusicActive => ReferenceEquals(_core, Music);

    /// <summary>A music player of either kind is showing (the NSF player or the music player): no picture, no rewind, no run-ahead.</summary>
    public bool MusicMode => Nsf != null || MusicActive;

    /// <summary>Runs <paramref name="change"/> on the music player under the emulation lock (the list and the transport).</summary>
    public void WithMusic(Action<MusicPlayer> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (EmuLock) change(Music.Player);
        Music.ClearAudio(); // drop stale audio
    }

    /// <summary>Play / pause of the music player; after the end of the list, starts again from the first entry.</summary>
    public void MusicTogglePlay()
    {
        if (!MusicActive) return;
        if (MusicStopped) { _ = MusicPlayer.RunStepAsync(WithMusic, _ => 0, p => p.Start(0)); UserPaused = false; }
        else SetPausedSynced(!UserPaused);
        NsfStateChanged?.Invoke();
    }

    /// <summary>The list ran out (read under the emulation lock: the emulation thread ends a track).</summary>
    bool MusicStopped { get { lock (EmuLock) return Music.Player.Stopped; } }

    /// <summary>Plays entry <paramref name="index"/> of the music player's list.</summary>
    public void MusicPlay(int index) { _ = MusicPlayer.RunStepAsync(WithMusic, _ => index, p => p.Start(index)); UserPaused = false; NsfStateChanged?.Invoke(); }

    /// <summary>Music is playing (the background playback service keeps it going).</summary>
    public bool MusicPlaying => MusicActive && !UserPaused && !MusicStopped;
}
