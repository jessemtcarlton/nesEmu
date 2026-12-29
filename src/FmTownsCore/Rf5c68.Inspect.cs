using System.Globalization;

namespace FmTownsCore;

/// <summary>The RF5C68's eight PCM channels as the audio viewer shows them: pitch, envelope, pan, the start, loop and play
/// addresses, the output now and a debug mute. Reads only.</summary>
public sealed partial class Rf5c68
{
    /// <summary>Bit c set: channel c is left out of the output (it still plays on). Debug only: hosts clear it in netplay and
    /// hardcore mode; not in any state or movie.</summary>
    [NesCore.NonState] public int MuteMask;

    [NesCore.NonState] readonly int[] _chOut = new int[8];

    /// <summary>Channel <paramref name="c"/>'s last sample times its envelope (-127 x 255 to 127 x 255).</summary>
    public int ChannelValue(int c) => _chOut[c];

    /// <summary>Channel <paramref name="c"/>'s state in words; <paramref name="rate"/> is the chip's sample rate.</summary>
    public string ChannelState(int c, double rate)
    {
        if ((Control & 0x80) == 0) return "the chip is off";
        if ((ChannelOff >> c & 1) != 0) return "off";
        return string.Create(CultureInfo.InvariantCulture,
            $"{rate * Step[c] / 2048:0} Hz playback (step ${Step[c]:X4}), envelope {Env[c]}, pan L{Pan[c] & 15} R{Pan[c] >> 4}, start ${Start[c] << 8:X4}, loop ${LoopStart[c]:X4}, at ${(Addr[c] >> 11) & 0xFFFF:X4}");
    }
}
