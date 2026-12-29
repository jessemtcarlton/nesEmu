using System.Globalization;
using NesCore;
using NesCore.Inspect;

namespace VbCore;

/// <summary>
/// The VSU's six channels as the audio viewer shows them: five waveform channels (the fifth with sweep and modulation) and the
/// noise channel, each one's state in words, its output at the last step, and a debug mute that leaves the channel out of the sum
/// while it keeps running. Reads only.
/// </summary>
public sealed partial class Vsu
{
    /// <summary>Channels.</summary>
    public const int Channels = 6;

    /// <summary>Bit c set: channel c is left out of the output. Debug only: hosts clear it in netplay and hardcore mode; not in any
    /// state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>The audio viewer's waveform history (channels 0-5, the output as 6); null until a viewer asks.</summary>
    [NonState] internal SoundHistory? History;

    /// <summary>Each channel's output at the last step, about -1 to 1 (a viewer cache).</summary>
    [NonState] readonly float[] _channelOut = new float[Channels];

    void RecordHistory(SoundHistory h, float output)
    {
        for (int c = 0; c < Channels; c++) h.Put(c, _channelOut[c]);
        h.Put(Channels, Math.Clamp(output * 4, -1f, 1f));
        h.Next();
    }

    /// <summary>Channel <paramref name="c"/>'s envelope level, 0 to 15 (0 while it is stopped).</summary>
    public int ChannelLevel(int c) => _active[c] ? _env[c] : 0;

    /// <summary>Name of channel <paramref name="c"/> for the viewer.</summary>
    public static string ChannelName(int c) => c switch { 4 => "Wave 5 (sweep / modulation)", 5 => "Noise", _ => $"Wave {c + 1}" };

    /// <summary>Channel <paramref name="c"/>'s state in words.</summary>
    public string ChannelState(int c)
    {
        if (!_active[c]) return "stopped";
        int f = _freqCur[c];
        double hz = c == 5 ? Vb.CpuClock / 40.0 / (2048 - f) : Vb.CpuClock / 4.0 / (2048 - f) / 32;
        string wave = c == 5 ? $"tap {(_ev1[5] >> 4) & 7}" : _ram[c] <= 4 ? $"waveform {_ram[c]}" : "no waveform";
        return string.Create(CultureInfo.InvariantCulture,
            $"on, {hz:0} Hz (frequency {f}), {wave}, envelope {_env[c]}, left {_lrv[c] >> 4} right {_lrv[c] & 15}{((_int[c] & 0x20) != 0 ? $", stops after {(_int[c] & 31) + 1} intervals" : "")}{(c == 4 && (_ev1[4] & 0x40) != 0 ? (_ev1[4] & 0x10) != 0 ? ", modulation" : ", sweep" : "")}");
    }
}
