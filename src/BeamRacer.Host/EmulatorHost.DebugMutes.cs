using NesCore.Inspect;
using NesCore.Systems;

namespace NesEmu;

public sealed partial class EmulatorHost
{
    bool _debugMutesSet; // under EmuLock: a mute was set and EnforceDebugMutes has not yet looked

    /// <summary>Sets the debug sound mutes of <paramref name="core"/> from a channel mask (bit n = channel n muted; 0 unmutes all)
    /// (<see cref="DebugMutes"/>). Only the running core is changed: a viewer still open on another system gets false. A mute is
    /// refused, with one notice however many channels it names, while RetroAchievements hardcore mode or a netplay session applies;
    /// unmuting always works.</summary>
    public bool SetDebugSoundMutes(IConsoleCore core, int mask)
    {
        bool hardcore = Hardcore, netplay = NetplayActive;
        lock (EmuLock)
        {
            if (!ReferenceEquals(core, _core) || InspectTarget.Of(core) is not ISoundInspector sound) return false;
            if (mask != 0 && !DebugMutes.MayMute(hardcore, netplay))
            {
                Notice?.Invoke(hardcore ? "Sound channel mutes are disabled in RetroAchievements hardcore mode" : "Sound channel mutes are disabled during netplay");
                return false;
            }
            for (int c = 0; c < sound.SoundChannelCount; c++)
                DebugMutes.TrySetMuted(_core, c, (mask >> c & 1) != 0, hardcore, netplay);
            if (mask != 0) _debugMutesSet = true;
            return true;
        }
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
