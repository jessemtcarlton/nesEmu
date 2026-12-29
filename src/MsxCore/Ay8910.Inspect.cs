using System.Globalization;
using NesCore;

namespace MsxCore;

/// <summary>
/// The AY-3-8910's three channels as the audio viewer shows them: tone and noise as the mixer (R7) sets them, the level or the
/// envelope, the current output and a debug mute that leaves the channel out of <see cref="Output"/>. Reads only.
/// </summary>
public sealed partial class Ay8910
{
    /// <summary>Bit c set: channel c is left out of the output. Debug only: hosts clear it in netplay and hardcore mode; not in
    /// any state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>Channel <paramref name="c"/>'s output now, 0 to 1 (its level while the tone and noise gates pass).</summary>
    public float ChannelValue(int c)
    {
        byte mix = Regs[7];
        bool tone = (mix & (1 << c)) != 0 || _toneOut[c];
        bool noise = (mix & (8 << c)) != 0 || _noiseOut;
        return tone && noise ? Levels[ChannelLevel(c)] / Levels[15] : 0;
    }

    /// <summary>Channel <paramref name="c"/>'s level, 0 to 15: its register or, in envelope mode, the envelope's step now.</summary>
    public int ChannelLevel(int c)
    {
        int lv = Regs[8 + c];
        return (lv & 0x10) != 0 ? _envDone ? _envHeld : EnvelopeLevel : lv & 0x0F;
    }

    /// <summary>Channel <paramref name="c"/>'s state in words; <paramref name="clock"/> is the chip's clock in Hz.</summary>
    public string ChannelState(int c, double clock)
    {
        byte mix = Regs[7];
        bool tone = (mix & (1 << c)) == 0, noise = (mix & (8 << c)) == 0;
        int period = Regs[c * 2] | (Regs[c * 2 + 1] & 0x0F) << 8;
        bool env = (Regs[8 + c] & 0x10) != 0;
        string level = env ? $"envelope (shape {Regs[13] & 15}, now {ChannelLevel(c)})" : $"volume {Regs[8 + c] & 15} of 15";
        if (!tone && !noise) return $"off in the mixer, {level}";
        string what = tone
            ? string.Create(CultureInfo.InvariantCulture, $"tone {clock / (16.0 * Math.Max(1, period)):0} Hz (period {period})")
            : "";
        if (noise) what += (what.Length > 0 ? " + " : "") + $"noise (period {Regs[6] & 0x1F})";
        return $"{what}, {level}";
    }
}
