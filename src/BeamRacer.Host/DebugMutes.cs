using NesCore.Inspect;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// The debug viewers' sound-channel mutes. A mute is a debug aid only: it is never part of a save state or a movie, it is refused
/// while RetroAchievements hardcore mode or a netplay session applies, and both clear every mute when they start. Unmuting is always
/// allowed. The rules are here, apart from the host, so the tests run them on a real core.
/// </summary>
public static class DebugMutes
{
    /// <summary>True when a channel may be muted now.</summary>
    public static bool MayMute(bool hardcore, bool netplay) => !hardcore && !netplay;

    /// <summary>Clears every channel mute of <paramref name="core"/> when hardcore or netplay applies; returns how many were cleared.</summary>
    public static int ClearIfRestricted(IConsoleCore core, bool hardcore, bool netplay)
    {
        if (MayMute(hardcore, netplay) || core is not ISoundInspector sound) return 0;
        int cleared = 0;
        for (int c = 0; c < sound.SoundChannelCount; c++)
            if (sound.SoundChannelMuted(c)) { sound.SetSoundChannelMuted(c, false); cleared++; }
        return cleared;
    }

    /// <summary>Mutes or unmutes a channel; a mute is refused (false) while hardcore or netplay applies or the core has no channel mutes.</summary>
    public static bool TrySetMuted(IConsoleCore core, int channel, bool muted, bool hardcore, bool netplay)
    {
        if (core is not ISoundInspector sound) return false;
        if (muted && !MayMute(hardcore, netplay)) return false;
        sound.SetSoundChannelMuted(channel, muted);
        return true;
    }
}
