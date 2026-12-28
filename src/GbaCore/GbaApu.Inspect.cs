using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Inspect;

namespace GbaCore;

/// <summary>
/// The six sound channels as the audio viewer shows them (<see cref="ISoundInspector"/>): the four PSG channels and Direct Sound
/// FIFOs A and B, with the state in words, the current level, the waveform history and the debug mute. Reads only; the mute
/// leaves a channel out of the mix the host plays, never the channels themselves or the FIFOs.
/// </summary>
public sealed partial class GbaApu
{
    /// <summary>Bit c set: channel c (0-3 the PSG, 4-5 FIFO A and B) is left out of the mix. Debug only: hosts clear it in netplay
    /// and hardcore mode; not in any state or movie.</summary>
    [NonState] public int MuteMask;

    [NonState] internal readonly SoundHistory History = new(6);

    void RecordHistory()
    {
        for (int c = 0; c < 4; c++) History.Put(c, _power ? ChannelOutput(c) / 7.5f - 1f : 0f);
        for (int f = 0; f < 2; f++) History.Put(4 + f, _power ? _fifoSample[f] / 128f : 0f);
        History.Put(6, (_curL + _curR) * 0.5f);
        History.Next();
    }

    /// <summary>Level of channel <paramref name="c"/>: 0-15 for the PSG, 0-128 (the size of the signed sample) for a FIFO.</summary>
    internal int ChannelLevel(int c) => !_power ? 0 : c < 4 ? ChannelOutput(c) : Math.Abs((int)_fifoSample[c - 4]);

    internal static int ChannelMax(int c) => c < 4 ? 15 : 128;

    internal static string ChannelName(int c) => c switch { 0 => "Pulse 1", 1 => "Pulse 2", 2 => "Wave", 3 => "Noise", 4 => "FIFO A", _ => "FIFO B" };

    internal string ChannelState(int c)
    {
        if (!_power) return "off (sound disabled)";
        if (c >= 4)
        {
            int f = c - 4;
            int sides = _soundcntH >> (8 + f * 4) & 3;
            if (sides == 0) return $"off, {_fifoCount[f]} bytes queued";
            string side = sides switch { 1 => "right", 2 => "left", _ => "both" };
            return string.Create(CultureInfo.InvariantCulture,
                $"on, timer {(_soundcntH >> (10 + f * 4) & 1)}, volume {((_soundcntH >> (2 + f) & 1) != 0 ? "100" : "50")}%, {side}, {_fifoCount[f]} bytes queued, sample {_fifoSample[f]}");
        }
        if (!_on[c]) return "off";
        switch (c)
        {
            case 0:
            case 1:
                string duty = _duty[c] switch { 0 => "12.5", 1 => "25", 2 => "50", _ => "75" };
                return string.Create(CultureInfo.InvariantCulture, $"on, {131072.0 / (2048 - _period[c]):0} Hz, volume {_volume[c]} of 15, duty {duty}%");
            case 2:
                string output = (_nr32 & 0x80) != 0 ? "75%" : (_nr32 >> 5 & 3) switch { 0 => "muted", 1 => "100%", 2 => "50%", _ => "25%" };
                return string.Create(CultureInfo.InvariantCulture, $"on, {65536.0 / (2048 - _period[2]):0} Hz, output {output}, bank {(_nr30 >> 6 & 1)}{((_nr30 & 0x20) != 0 ? " (64 samples)" : "")}");
            default:
                return $"on, volume {_volume[3]} of 15, shift {_nr43 >> 4}, {((_nr43 & 8) != 0 ? 7 : 15)}-bit LFSR";
        }
    }

    internal string Describe()
    {
        var sb = new StringBuilder();
        for (int c = 0; c < 6; c++) sb.Append(ChannelName(c)).Append(": ").Append(ChannelState(c)).Append("\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"SOUNDCNT_L ${_nr51 << 8 | _nr50:X4}  SOUNDCNT_H ${_soundcntH:X4}  SOUNDBIAS ${_bias:X4}  PSG ratio {(_soundcntH & 3) switch { 0 => "25", 1 => "50", 2 => "100", _ => "?" }}%\r\n");
        sb.Append("Wave RAM");
        for (int i = 0; i < 32; i++) sb.Append(CultureInfo.InvariantCulture, $"{(i == 16 ? " |" : "")} {WaveRam[i]:X2}");
        sb.Append("\r\n");
        return sb.ToString();
    }
}
