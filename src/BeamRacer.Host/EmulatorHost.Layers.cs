using NesCore.Systems;

namespace NesEmu;

// The layer switches (NesCore.Systems.LayerSettings): the user's choice per system for this session, given to the running core
// before every pass of frames, the real console's picture while netplay, a movie or the TAS editor or hardcore mode runs.
public sealed partial class EmulatorHost
{
    /// <summary>The layer switches chosen (View > Layers, Lua's layers.*); not saved.</summary>
    public LayerSettings Layers { get; } = new();

    /// <summary>Why the layer switches are off now, or null.</summary>
    public string? LayersLocked
    {
        get
        {
            var np = Netplay;
            return LayerSettings.LockReason(np != null, Movies.Active || Tas != null, Hardcore || np?.AnyHardcore == true);
        }
    }

    /// <summary>Before the frames of every loop pass (emulation thread).</summary>
    void ApplyLayers()
    {
        lock (EmuLock) Layers.BeforeFrames(_core, LayersLocked);
    }
}
