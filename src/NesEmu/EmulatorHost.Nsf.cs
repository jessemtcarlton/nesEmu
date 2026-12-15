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
        Nsf = cart.IsNsf ? new NsfPlayer(Nes) { Repeat = NsfRepeatMode } : null;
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

    public void NsfPlay(int index) { NsfDo(p => p.Start(index)); Paused = false; }
    public void NsfNext() => NsfDo(p => p.Next());
    public void NsfPrevious() => NsfDo(p => p.Previous());

    public void SetNsfRepeat(NsfRepeat r)
    {
        NsfRepeatMode = r;
        lock (EmuLock) if (Nsf != null) Nsf.Repeat = r;
    }
}
