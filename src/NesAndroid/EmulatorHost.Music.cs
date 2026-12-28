using MusicCore;
using NesCore.Systems;
using NesCore.Music;

namespace NesAndroid;

// The music player for every rip format but NSF (NSF files stay on the NES core's NSF player, EmulatorHost.Nsf.cs): the
// MusicConsole core (src/MusicCore), loaded from the document's bytes. A playlist (.m3u) names files in its own library folder: it
// opens with that folder's documents as its files (MusicLists.cs, MainActivity.Playlists.cs; docs/site/manual/music-player.md).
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

    /// <summary>Opens a playlist of the library: <paramref name="list"/> (its files read through their documents, MusicLists.cs) becomes the
    /// music player's list, and its first playable entry starts off the emulation lock. Throws as a load does: the running game is untouched
    /// then. <paramref name="text"/> is the playlist's own text (the game's image, as for any other document).</summary>
    public void OpenMusicList(byte[] text, string displayName, MusicPlayer list)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(list);
        try { LoadCartridgeGame(ConsoleSystem.Music, text, displayName, null, null, null, null, null, list); }
        finally { RaiseFaultNotice(); }
        UserPaused = false;
        _ = MusicPlayer.RunStepAsync(WithMusic, _ => 0, p => p.Start(0));
        NsfStateChanged?.Invoke();
    }

    /// <summary>Music is playing (the background playback service keeps it going).</summary>
    public bool MusicPlaying => MusicActive && !UserPaused && !MusicStopped;
}
