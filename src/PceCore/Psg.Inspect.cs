using System.Globalization;
using NesCore;

namespace PceCore;

public sealed partial class Psg
{
    /// <summary>Debug mutes (bit n = channel n left out of the mix; the channel still runs). Not state.</summary>
    [NonState] public int MuteMask;

    /// <summary>Each channel's last output before balance, -1..1 times its volume (for the viewers' waveforms). Not state.</summary>
    [NonState] public readonly float[] LastOutput = new float[6];

    /// <summary>A channel's level for the viewers: its 5-bit volume while it sounds, else 0.</summary>
    public int ChannelLevel(int ch)
    {
        var c = Channels[ch];
        return (c.Control & 0x80) == 0 ? 0 : c.Control & 0x1F;
    }

    /// <summary>A channel's state in words.</summary>
    public string ChannelState(int ch)
    {
        var c = Channels[ch];
        if ((c.Control & 0x80) == 0) return "off";
        string kind = (c.Control & 0x40) != 0 ? $"direct D/A ${c.Dda:X2}"
            : ch >= 4 && (c.Noise & 0x80) != 0 ? $"noise ${c.Noise & 0x1F:X2}"
            : ch == 1 && (LfoControl & 0x80) == 0 && (LfoControl & 3) != 0 ? "LFO of channel 1"
            : $"wave, period ${(c.Frequency == 0 ? 0x1000 : c.Frequency):X3} ({3579545.0 / 32 / (c.Frequency == 0 ? 0x1000 : c.Frequency):0.#} Hz)";
        return string.Create(CultureInfo.InvariantCulture, $"{kind}  volume {c.Control & 0x1F}  balance ${c.Balance:X2}");
    }
}
