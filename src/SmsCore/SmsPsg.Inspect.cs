using System.Globalization;
using NesCore;

namespace SmsCore;

/// <summary>
/// The SN76489's four channels as the audio viewer shows them (the SMS, Game Gear, SG-1000, Mega Drive and other cores that
/// carry this chip use these): state in words, level, the signed output for the scopes and the debug mute. Reads only.
/// </summary>
public sealed partial class SmsPsg
{
    /// <summary>Bit c set: channel c (0-2 tone, 3 noise) is left out of the output. Debug only: hosts clear it in netplay and
    /// hardcore mode; not in any state or movie.</summary>
    [NonState] public int MuteMask;

    float MonoMuted()
    {
        float s = 0;
        for (int c = 0; c < 4; c++)
            if ((MuteMask >> c & 1) == 0) s += ChannelValue(c);
        return s;
    }

    /// <summary>Channel <paramref name="c"/>'s output now, about -0.25 to 0.25.</summary>
    public float ChannelValue(int c)
    {
        bool high = c < 3 ? _output[c] != 0 : (_lfsr & 1) != 0;
        return high ? Levels[_volume[c]] : -Levels[_volume[c]];
    }

    /// <summary>The volume of channel <paramref name="c"/> as a level, 0 (silent) to 15 (attenuation 0).</summary>
    public int ChannelLevel(int c) => 15 - _volume[c];

    /// <summary>Name of channel <paramref name="c"/> for the viewer.</summary>
    public static string ChannelName(int c) => c < 3 ? $"PSG tone {c + 1}" : "PSG noise";

    /// <summary>Channel <paramref name="c"/>'s state in words; <paramref name="clock"/> is the chip's input clock in Hz.</summary>
    public string ChannelState(int c, double clock)
    {
        if (_volume[c] == 15) return "silent (attenuation 15)";
        string vol = $"volume {15 - _volume[c]} of 15";
        if (c < 3)
            return _period[c] <= 1
                ? $"on, period {_period[c]} (held high: sample playback), {vol}"
                : string.Create(CultureInfo.InvariantCulture, $"on, {clock / (32.0 * _period[c]):0} Hz (period {_period[c]}), {vol}");
        string rate = (_noise & 3) switch { 0 => "clock/512", 1 => "clock/1024", 2 => "clock/2048", _ => "tone 3's rate" };
        return $"on, {((_noise & 4) != 0 ? "white" : "periodic")} noise at {rate}, {vol}";
    }
}
