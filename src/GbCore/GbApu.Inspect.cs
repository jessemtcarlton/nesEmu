using NesCore;

namespace GbCore;

/// <summary>The sound channels as the audio viewer shows them (<see cref="NesCore.Inspect.ISoundInspector"/>): state in words, the
/// current digital level and the debug mute. Reads only; the mute changes what the mixer leaves out, not the channel.</summary>
public sealed partial class GbApu
{
    /// <summary>Bit c set: channel c (0 pulse 1, 1 pulse 2, 2 wave, 3 noise) is left out of the mix. Debug only: hosts clear it in netplay
    /// and in hardcore mode, and it is not part of any state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>Digital output level of channel <paramref name="c"/> (0-15) as the mixer sees it.</summary>
    internal int ChannelLevel(int c) => _out[c];

    /// <summary>The channel's state in words, for the viewer.</summary>
    internal string ChannelState(int c)
    {
        if (!_on[c]) return "off";
        switch (c)
        {
            case 0:
            case 1:
                string duty = _duty[c] switch { 0 => "12.5", 1 => "25", 2 => "50", _ => "75" };
                return $"on, {131072.0 / (2048 - _period[c]):0} Hz, volume {_volume[c]} of 15, duty {duty}%";
            case 2:
                string output = (_nr32 >> 5 & 3) switch { 0 => "muted", 1 => "100%", 2 => "50%", _ => "25%" };
                return $"on, {65536.0 / (2048 - _period[2]):0} Hz, output {output}";
            default:
                return $"on, volume {_volume[3]} of 15, shift {_nr43 >> 4}, {((_nr43 & 8) != 0 ? 7 : 15)}-bit LFSR";
        }
    }
}
