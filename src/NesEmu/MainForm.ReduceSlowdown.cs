using NesCore;

namespace NesEmu;

public sealed partial class MainForm
{
    /// <summary>Puts the NES's saved Overclock CPU (reduce slowdown) on the host (NesCore/Nes.Slowdown.cs); it is changed on the
    /// Settings window's Enhancements page.</summary>
    void ApplyReduceSlowdown()
    {
        var saved = (SlowdownReduction)Math.Clamp(_settings.ReduceSlowdown, 0, (int)SlowdownReduction.Fixed100);
        Host.ReduceSlowdown = saved;
        _settings.ReduceSlowdown = (int)saved;
    }
}
