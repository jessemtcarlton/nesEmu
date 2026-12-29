using System.Globalization;

namespace AtariCore;

/// <summary>Mikey's four sound channels as the audio viewer shows them: the timer's rate, the shift register's taps, the volume,
/// integration and the output now, and a debug mute. Reads only.</summary>
public sealed partial class Mikey
{
    /// <summary>Bit c set: channel c is left out of the output. Debug only: hosts clear it in netplay and hardcore mode; not in any
    /// state or movie.</summary>
    [NesCore.NonState] public int MuteMask;

    /// <summary>Channel <paramref name="c"/>'s state in words.</summary>
    public string ChannelState(int c)
    {
        int sel = ACtl[c] & 7;
        bool on = (ACtl[c] & 0x08) != 0;
        string rate = !on ? "timer off" : sel == 7 ? "clocked by the linked timer"
            : string.Create(CultureInfo.InvariantCulture, $"{1e6 / (1 << sel) / (ABackup[c] + 1):0} Hz shifts (backup {ABackup[c]}, {1 << sel} us)");
        int taps = AFeedback[c] | ((ACtl[c] & 0x80) != 0 ? 0x100 : 0);
        return string.Create(CultureInfo.InvariantCulture,
            $"{rate}, taps ${taps:X3}, volume {AVolume[c]}{((ACtl[c] & 0x20) != 0 ? ", integrating" : "")}, output {AOutput[c]}, attenuation ${Atten[c]:X2}");
    }
}
