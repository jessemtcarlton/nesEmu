namespace NesCore;

/// <summary>The sound channels' digital levels for the audio viewer (<see cref="NesCore.Inspect.ISoundInspector"/>). Reads only.</summary>
public sealed partial class Apu
{
    /// <summary>True when the board adds expansion audio: its channel is then the sixth.</summary>
    internal bool HasExpansionChannel => _exp != null;

    /// <summary>Output level of channel <paramref name="channel"/> (0 pulse 1, 1 pulse 2, 2 triangle, 3 noise, 4 DMC, 5 expansion).
    /// The expansion output is analog: its size, scaled to 0-15.</summary>
    internal int InspectLevel(int channel) => channel switch
    {
        0 => _p1.Out,
        1 => _p2.Out,
        2 => _tri.Out,
        3 => _noise.Out,
        4 => _dmcLevel,
        _ => Math.Clamp((int)Math.Round(Math.Abs(_exp?.ExpansionAudio ?? 0f) * 15), 0, 15),
    };

    /// <summary>Largest level of a channel: the DMC's 7-bit output, 15 for the others.</summary>
    internal static int InspectMaxLevel(int channel) => channel == 4 ? 127 : 15;
}
