using NesCore;
using NesCore.Nsf;

namespace NesEmu;

/// <summary>NSF / NSFe music files: the player state (playlist, fade, auto-advance) for the main window's player view.</summary>
public sealed partial class EmulatorHost
{
    /// <summary>Player of the loaded NSF (null when a game is loaded). Mutate only under <see cref="EmuLock"/>.</summary>
    public NsfPlayer? Nsf { get; private set; }
    /// <summary>Repeat mode applied to the next NSF too (remembered in the settings by the UI).</summary>
    public NsfRepeat NsfRepeatMode = NsfRepeat.Off;

    void NsfAfterLoad(Cartridge cart)
    {
        Nsf?.StopScan();
        // scanTracks: each track is scanned in the background (seek snapshots, the scrub bar's outline and clip marks)
        Nsf = cart.IsNsf ? new NsfPlayer(Nes, scanTracks: true) { Repeat = NsfRepeatMode } : null;
    }

    /// <summary>Runs an action on the NSF player under the emulation lock (no-op without an NSF), then flushes queued audio.</summary>
    public void NsfDo(Action<NsfPlayer> a)
    {
        lock (EmuLock)
        {
            if (Nsf == null) return;
            a(Nsf);
        }
        ClearAudio();
    }

    /// <summary>Runs an action on the NSF player under the emulation lock without flushing the audio (loop points).</summary>
    public void NsfDoQuiet(Action<NsfPlayer> a) { lock (EmuLock) if (Nsf != null) a(Nsf); }

    /// <summary>Scrubbing: moves the current track to <paramref name="ms"/> (see <see cref="NsfPlayer.Seek"/>).</summary>
    public void NsfSeek(double ms) => NsfDo(p => p.Seek(ms));

    public void NsfPlay(int index) { NsfDo(p => p.Start(index)); Paused = false; }
    public void NsfNext() => NsfDo(p => p.Next());
    public void NsfPrevious() => NsfDo(p => p.Previous());

    public void SetNsfRepeat(NsfRepeat r)
    {
        NsfRepeatMode = r;
        lock (EmuLock) if (Nsf != null) Nsf.Repeat = r;
    }
}
