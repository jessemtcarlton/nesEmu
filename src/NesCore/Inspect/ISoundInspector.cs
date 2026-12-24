namespace NesCore.Inspect;

/// <summary>
/// A console's sound channels for the audio viewer: a name, the state in words, the current digital output level, and a mute
/// switch that only changes what the host plays. Optional and side-effect free to read; the mute is debug-only: hosts clear it
/// during netplay and in hardcore mode, and it is never saved in a state or a movie (<see cref="SetSoundChannelMuted"/>).
/// </summary>
public interface ISoundInspector
{
    /// <summary>Channels the console has (the Game Boy: two pulse, wave, noise).</summary>
    int SoundChannelCount { get; }

    /// <summary>Largest value <see cref="SoundChannelLevel"/> returns for channel <paramref name="channel"/> (the NES's DMC: 127).</summary>
    int SoundChannelMaxLevel(int channel);

    /// <summary>Name for the viewer.</summary>
    string SoundChannelName(int channel);

    /// <summary>The channel's state in words, e.g. "on, 440 Hz, volume 12, duty 50%" (for the viewer, not per frame).</summary>
    string SoundChannelState(int channel);

    /// <summary>The channel's current output level, 0 to <see cref="SoundChannelMaxLevel"/>: the digital level before the mixer (an
    /// expansion channel reports the size of its analog output scaled to the same range).</summary>
    int SoundChannelLevel(int channel);

    /// <summary>True while the channel is muted (its output is left out of the host's sound).</summary>
    bool SoundChannelMuted(int channel);

    /// <summary>Mutes or unmutes a channel. Changes only the output the host plays, never the emulated state or the picture.</summary>
    void SetSoundChannelMuted(int channel, bool muted);
}
