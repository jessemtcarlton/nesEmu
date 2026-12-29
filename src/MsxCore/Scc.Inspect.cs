using System.Globalization;
using NesCore;

namespace MsxCore;

/// <summary>
/// The SCC's five channels as the audio viewer shows them: period, volume and enable, the waveform sample playing now and a debug
/// mute that leaves the channel out of <see cref="Tick"/>'s sum. Reads only.
/// </summary>
public sealed partial class Scc
{
    /// <summary>Bit c set: channel c is left out of the output. Debug only: hosts clear it in netplay and hardcore mode; not in
    /// any state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>Channel <paramref name="c"/>'s output now, -1 to 1 (its waveform sample times its volume; 0 while disabled).</summary>
    public float ChannelValue(int c) => (Enable & (1 << c)) == 0 ? 0 : Wave[c * 32 + _index[c]] * Volume[c] / (128f * 15);

    /// <summary>Channel <paramref name="c"/>'s volume, 0 to 15 (0 while disabled).</summary>
    public int ChannelLevel(int c) => (Enable & (1 << c)) == 0 ? 0 : Volume[c];

    /// <summary>Channel <paramref name="c"/>'s state in words; <paramref name="clock"/> is the chip's clock in Hz.</summary>
    public string ChannelState(int c, double clock) => (Enable & (1 << c)) == 0
        ? "disabled"
        : string.Create(CultureInfo.InvariantCulture, $"on, {clock / (32.0 * (Period[c] + 1)):0} Hz (period {Period[c]}), volume {Volume[c]} of 15{(c >= 3 ? ", waveform shared by 4 and 5" : "")}");
}
