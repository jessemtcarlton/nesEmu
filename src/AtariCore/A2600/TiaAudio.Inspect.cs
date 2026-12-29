using System.Globalization;

namespace AtariCore;

/// <summary>
/// The TIA's two sound channels as the audio viewer shows them (2600 and 7800): the AUDC waveform, the pitch AUDF gives, the volume,
/// the output now, a debug mute that leaves a channel out of the sum, and the waveform history while a viewer shows it. Reads
/// only.
/// </summary>
public sealed partial class TiaAudio
{
    /// <summary>Bit c set: channel c is left out of the output. Debug only: hosts clear it in netplay and hardcore mode; not in any
    /// state or movie.</summary>
    [NesCore.NonState] public int MuteMask;

    /// <summary>The waveform history the audio viewer reads (null: the core does not keep one); records only while on.</summary>
    [NesCore.NonState] public NesCore.Inspect.SoundHistory? History;

    void RecordHistory(NesCore.Inspect.SoundHistory h, int sum)
    {
        for (int c = 0; c < 2; c++) h.Put(c, Output[c] != 0 ? Volume[c] / 15f : 0);
        h.Put(2, sum / 15f - 1);
        h.Next();
    }

    /// <summary>Channel <paramref name="c"/>'s output now, 0 to 15.</summary>
    public int ChannelLevel(int c) => Output[c] != 0 ? Volume[c] : 0;

    /// <summary>Channel <paramref name="c"/>'s waveform, pitch and volume in words; <paramref name="clock"/> is the audio clock in
    /// Hz (two a line).</summary>
    public string ChannelState(int c, double clock)
    {
        int ctl = Control[c];
        double f = clock / (Frequency[c] + 1);
        var (name, period) = ctl switch
        {
            0 or 0xB => ("set to 1 (silent unless the volume changes)", 0),
            1 => ("4-bit poly", 15),
            2 => ("div 15 on 4-bit poly", 465),
            3 => ("5-bit poly into 4-bit poly", 465),
            4 or 5 => ("pure tone div 2", 2),
            6 or 0xA => ("div 31 tone", 31),
            7 => ("5-bit poly div 2", 62),
            8 => ("9-bit poly (white noise)", 511),
            9 => ("5-bit poly", 31),
            0xC or 0xD => ("pure tone div 6", 6),
            0xE => ("div 93 tone", 93),
            _ => ("5-bit poly div 6", 186),
        };
        return period == 0
            ? string.Create(CultureInfo.InvariantCulture, $"AUDC {ctl:X}: {name}, volume {Volume[c]}")
            : string.Create(CultureInfo.InvariantCulture, $"{f / period:0.0} Hz (AUDF {Frequency[c]}), AUDC {ctl:X}: {name}, volume {Volume[c]}");
    }
}
