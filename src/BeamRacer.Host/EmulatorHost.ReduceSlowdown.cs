using NesCore;

namespace NesEmu;

// "Reduce slowdown" (NesCore/Nes.Slowdown.cs): the setting, and the rule that turns it off whenever the timeline must match
// another console or a recording exactly.
public sealed partial class EmulatorHost
{
    /// <summary>The "Reduce slowdown" setting (Off by default: the real console).</summary>
    public SlowdownReduction ReduceSlowdown
    {
        get => Nes.ReduceSlowdown;
        set { lock (EmuLock) Nes.ReduceSlowdown = value; }
    }

    /// <summary>Before the frames of every loop pass (emulation thread): no extra time in netplay, movies, the TAS editor,
    /// RetroAchievements hardcore mode or the NSF player.</summary>
    void BlockExtraTime() => Nes.BlockExtraTimeFor(Netplay != null, Movies, Tas != null, Hardcore, Nsf != null);
}
