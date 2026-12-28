using NesCore;
using NesCore.Systems;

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
    void BlockExtraTime()
    {
        Nes.BlockExtraTimeFor(Netplay != null, Movies, Tas != null, Hardcore, MusicMode);
        // the other cores' enhancements: the user's per-system settings, unless netplay or a movie decides them; no overclock in
        // hardcore mode (NesCore.Systems.EnhancementGate)
        var np = Netplay;
        EnhancementGate.BeforeFrames(_core, EnhancementSettings, np != null || Movies.Active || Tas != null, Hardcore || np?.AnyHardcore == true);
        ApplyLayers(); // the layer switches (EmulatorHost.Layers.cs)
    }

    /// <summary>The enhancement settings of every system family (UI thread replaces the set; the emulation thread applies it
    /// before each pass of frames).</summary>
    public volatile EnhancementSet EnhancementSettings = EnhancementSet.Empty;
}
