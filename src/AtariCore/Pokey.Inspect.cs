using System.Globalization;

namespace AtariCore;

/// <summary>
/// POKEY's four channels as the audio viewer shows them (the 5200 and the 8-bit computers): divider, distortion, volume and the
/// joined and high-pass settings of AUDCTL in words, the channel's output now and a debug mute that leaves it out of the sum.
/// Reads only.
/// </summary>
public sealed partial class Pokey
{
    /// <summary>Bit c set: channel c is left out of the output. Debug only: hosts clear it in netplay and hardcore mode; not in any
    /// state or movie.</summary>
    [NesCore.NonState] public int MuteMask;

    /// <summary>Channel <paramref name="c"/>'s output now, 0 to 15.</summary>
    public int ChannelLevel(int c) => Level(c);

    /// <summary>Channel <paramref name="c"/>'s state in words; <paramref name="clock"/> is the machine's clock in Hz.</summary>
    public string ChannelState(int c, double clock)
    {
        byte ctl = Audc[c];
        int vol = ctl & 0x0F;
        bool joinedLow = c == 0 && (Audctl & 0x10) != 0 || c == 2 && (Audctl & 0x08) != 0;
        if (joinedLow) return "the low half of a 16-bit pair (heard through the next channel)";
        if ((ctl & 0x10) != 0) return $"volume only {vol} (sample playback)";
        if (vol == 0) return "volume 0";
        bool fast = c == 0 && (Audctl & 0x40) != 0 || c == 2 && (Audctl & 0x20) != 0;
        bool joined = c == 1 && (Audctl & 0x10) != 0 || c == 3 && (Audctl & 0x08) != 0;
        bool fastJoined = joined && (c == 1 ? (Audctl & 0x40) != 0 : (Audctl & 0x20) != 0);
        double input = fast || fastJoined ? clock : (Audctl & 1) != 0 ? clock / 114 : clock / 28;
        int divider = joined ? ((Audf[c] << 8) | Audf[c - 1]) + (fastJoined ? 7 : 1) : Audf[c] + (fast ? 4 : 1);
        string dist = (ctl >> 5) switch
        {
            1 or 3 => "5-bit poly + pure", 0 => "5 + 17/9-bit poly", 2 => "5 + 4-bit poly", 4 => "17/9-bit poly", 6 => "4-bit poly", _ => "pure tone",
        };
        string hp = c == 0 && (Audctl & 4) != 0 ? ", high-pass by 3" : c == 1 && (Audctl & 2) != 0 ? ", high-pass by 4" : "";
        return string.Create(CultureInfo.InvariantCulture,
            $"{input / (2.0 * divider):0} Hz (AUDF {(joined ? $"{Audf[c]:X2}{Audf[c - 1]:X2}" : $"{Audf[c]:X2}")}{(joined ? ", 16-bit" : "")}), {dist}, volume {vol}{hp}");
    }
}
