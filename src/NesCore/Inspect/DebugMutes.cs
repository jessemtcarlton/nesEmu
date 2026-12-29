using NesCore.Systems;

namespace NesCore.Inspect;

/// <summary>
/// The debug viewers' sound-channel mutes. A mute is a debug aid only: it is never part of a save state or a movie, it is refused
/// while RetroAchievements hardcore mode or a netplay session applies, and both clear every mute when they start. Unmuting is always
/// allowed. The rules live here, apart from the hosts, so the desktop, Android and the tests run the same ones on a real core.
/// </summary>
public static class DebugMutes
{
    /// <summary>True when a channel may be muted now.</summary>
    public static bool MayMute(bool hardcore, bool netplay) => !hardcore && !netplay;

    /// <summary>Clears every channel mute of <paramref name="core"/> when hardcore or netplay applies; returns how many were cleared.</summary>
    public static int ClearIfRestricted(IConsoleCore core, bool hardcore, bool netplay)
    {
        if (MayMute(hardcore, netplay) || InspectTarget.Of(core) is not ISoundInspector sound) return 0;
        int cleared = 0;
        for (int c = 0; c < sound.SoundChannelCount; c++)
            if (sound.SoundChannelMuted(c)) { sound.SetSoundChannelMuted(c, false); cleared++; }
        return cleared;
    }

    /// <summary>Mutes or unmutes a channel. Refused (false) while hardcore or netplay applies for a mute, when the core has no channel
    /// mutes, or when <paramref name="channel"/> is not one of the core's channels (a viewer still open on another system).</summary>
    public static bool TrySetMuted(IConsoleCore core, int channel, bool muted, bool hardcore, bool netplay)
    {
        if (InspectTarget.Of(core) is not ISoundInspector sound) return false;
        if (channel < 0 || channel >= sound.SoundChannelCount) return false;
        if (muted && !MayMute(hardcore, netplay)) return false;
        sound.SetSoundChannelMuted(channel, muted);
        return true;
    }
}
