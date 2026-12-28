using NesCore;
using NesCore.Nsf;

namespace NesAndroid;

// NSF / NSFe music files: the shared NsfPlayer (playlist, fade, auto-advance) driven by the emulation loop, and the
// state the player screen / media notification read.
public sealed unsafe partial class EmulatorHost
{
    /// <summary>Player of the loaded NSF (null for games). Mutate only under <see cref="EmuLock"/>.</summary>
    public NsfPlayer? Nsf { get; private set; }
    /// <summary>Repeat mode applied to NSFs (persisted by the activity).</summary>
    public NsfRepeat NsfRepeatMode = NsfRepeat.Off;
    /// <summary>Raised on the emulation thread when the NSF track changes or playback stops (notification refresh).</summary>
    public event Action? NsfStateChanged;

    void NsfAfterLoad(Cartridge cart)
    {
        Nsf?.StopScan();
        // scanTracks: each track is scanned in the background (seek snapshots, the scrub bar's outline and clip marks)
        Nsf = cart.IsNsf ? new NsfPlayer(Nes, scanTracks: true) { Repeat = NsfRepeatMode } : null;
        if (Nsf != null) Nsf.TrackChanged += () => NsfStateChanged?.Invoke();
    }

    /// <summary>A Game Boy game replaces an NSF (EmuLock).</summary>
    void NsfLeave()
    {
        Nsf?.StopScan();
        Nsf = null;
    }

    /// <summary>After each emulated frame (under EmuLock): fade / end of track / auto-advance; stops at the end of the list.</summary>
    void NsfTick()
    {
        if (MusicActive && Music.Player.Stopped && !UserPaused) { UserPaused = true; NsfStateChanged?.Invoke(); } // the music player: the end of the list
        if (Nsf == null) return;
        Nsf.Update();
        if (Nsf.Stopped && !UserPaused) { UserPaused = true; NsfStateChanged?.Invoke(); }
    }

    public bool NsfPlaying => Nsf != null && !UserPaused && !(Nsf.Stopped);

    void NsfDo(Action<NsfPlayer> a)
    {
        lock (EmuLock)
        {
            if (Nsf == null) return;
            a(Nsf);
            Nes.Apu.ReadSamples(_sampleBuf); // drop stale audio
        }
    }

    /// <summary>Scrubbing: moves the current track to <paramref name="ms"/>.</summary>
    public void NsfSeek(double ms) => NsfDo(p => p.Seek(ms));
    /// <summary>Loop points (no audio flush).</summary>
    public void NsfDoQuiet(Action<NsfPlayer> a) { lock (EmuLock) if (Nsf != null) a(Nsf); }

    public void NsfPlay(int index) { NsfDo(p => p.Start(index)); UserPaused = false; NsfStateChanged?.Invoke(); }
    public void NsfNext() { NsfDo(p => p.Next()); UserPaused = false; }
    public void NsfPrevious() { NsfDo(p => p.Previous()); UserPaused = false; }

    /// <summary>Play / pause; after the end of the list, starts again from the first track.</summary>
    public void NsfTogglePlay()
    {
        var p = Nsf;
        if (p == null) return;
        if (p.Stopped) NsfPlay(0);
        else { SetPausedSynced(!UserPaused); NsfStateChanged?.Invoke(); }
    }

    public void SetNsfRepeat(NsfRepeat r)
    {
        NsfRepeatMode = r;
        lock (EmuLock) if (Nsf != null) Nsf.Repeat = r;
    }

    /// <summary>Apu / expansion-chip mute masks (player channel switches).</summary>
    public void SetNsfMutes(int apuMask, int chipMask)
    {
        lock (EmuLock)
        {
            Nes.Apu.MuteMask = apuMask;
            if (Nsf != null) Nsf.Mapper.ChipMuteMask = chipMask;
        }
    }
}
