namespace NesEmu;

public sealed partial class EmulatorHost
{
    bool _debugMutesSet;

    /// <summary>Mutes or unmutes a sound channel for the debug viewers (<see cref="DebugMutes"/>). Refused, with a notice, while
    /// RetroAchievements hardcore mode or a netplay session applies; unmuting always works.</summary>
    public bool SetDebugSoundMute(int channel, bool muted)
    {
        bool hardcore = Hardcore, netplay = NetplayActive;
        if (muted && !DebugMutes.MayMute(hardcore, netplay))
        {
            Notice?.Invoke(hardcore ? "Sound channel mutes are disabled in RetroAchievements hardcore mode" : "Sound channel mutes are disabled during netplay");
            return false;
        }
        lock (EmuLock)
        {
            if (!DebugMutes.TrySetMuted(_core, channel, muted, hardcore, netplay)) return false;
        }
        if (muted) _debugMutesSet = true;
        return true;
    }

    /// <summary>Emulation thread, under EmuLock, after a real frame: while hardcore or netplay applies, every mute is cleared.
    /// Costs one flag test while no mute is set.</summary>
    void EnforceDebugMutes()
    {
        if (!_debugMutesSet) return;
        bool hardcore = Hardcore, netplay = NetplayActive;
        if (!hardcore && !netplay) return;
        DebugMutes.ClearIfRestricted(_core, hardcore, netplay);
        _debugMutesSet = false;
    }
}
