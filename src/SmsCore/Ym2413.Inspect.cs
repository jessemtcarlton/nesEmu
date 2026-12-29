using System.Globalization;
using NesCore;

namespace SmsCore;

/// <summary>
/// The YM2413's nine channels as the audio viewer shows them (the MSX's FM unit uses these): each channel's last output, its
/// instrument, key, block and F-number in words, and a debug mute that leaves the channel out of <see cref="Clock"/>'s sum. In rhythm
/// mode channels 7-9 are the bass drum, hi-hat with snare drum, and tom-tom with top cymbal. Reads only.
/// </summary>
public sealed partial class Ym2413
{
    /// <summary>Channels the viewer lists.</summary>
    public const int Channels = 9;

    /// <summary>Each channel's last output (about -1 to 1 before the chip's mix); a viewer cache, not state.</summary>
    [NonState] readonly float[] _channelOut = new float[Channels];

    /// <summary>Bit c set: channel c is left out of the output. Debug only: hosts clear it in netplay and hardcore mode; not in
    /// any state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>Rhythm mode is on (register 0Eh bit 5).</summary>
    public bool Rhythm => (_regs[0x0E] & 0x20) != 0;

    /// <summary>Channel <paramref name="c"/>'s last output, about -1 to 1.</summary>
    public float ChannelValue(int c) => Math.Clamp(_channelOut[c], -1f, 1f);

    /// <summary>Name of channel <paramref name="c"/> for the viewer.</summary>
    public string ChannelName(int c) => Rhythm && c >= 6
        ? c switch { 6 => "FM bass drum", 7 => "FM hi-hat, snare", _ => "FM tom, cymbal" }
        : $"FM {c + 1}";

    /// <summary>Channel <paramref name="c"/>'s volume as a level, 0 (silent: key off and released) to 15 (attenuation 0).</summary>
    public int ChannelLevel(int c)
    {
        if (Rhythm && c >= 6)
        {
            int slot = c == 6 ? 13 : c == 7 ? 15 : 17;
            return _env[slot] >= Silent && _env[slot - 1] >= Silent ? 0 : 15 - (c == 6 ? _regs[0x36] & 0x0F : c == 7 ? _regs[0x37] & 0x0F : _regs[0x38] & 0x0F);
        }
        return _env[2 * c + 1] >= Silent ? 0 : 15 - (_regs[0x30 + c] & 0x0F);
    }

    static readonly string[] Instruments =
    [
        "user", "violin", "guitar", "piano", "flute", "clarinet", "oboe", "trumpet",
        "organ", "horn", "synthesizer", "harpsichord", "vibraphone", "synth bass", "acoustic bass", "electric guitar",
    ];

    /// <summary>Channel <paramref name="c"/>'s state in words.</summary>
    public string ChannelState(int c)
    {
        if (Rhythm && c >= 6)
        {
            byte r = _regs[0x0E];
            string keys = c switch
            {
                6 => (r & 0x10) != 0 ? "bass drum on" : "bass drum off",
                7 => $"hi-hat {((r & 0x01) != 0 ? "on" : "off")}, snare {((r & 0x08) != 0 ? "on" : "off")}",
                _ => $"tom {((r & 0x04) != 0 ? "on" : "off")}, cymbal {((r & 0x02) != 0 ? "on" : "off")}",
            };
            return $"rhythm: {keys}";
        }
        bool key = (_regs[0x20 + c] & 0x10) != 0;
        int fnum = Fnum(c), block = Block(c);
        double hz = fnum * SampleRate * (1 << block) / (1 << 19);
        string stage = _stage[2 * c + 1] switch { Attack => "attack", Decay => "decay", Sustain => "sustain", Release => "release", _ => "off" };
        return string.Create(CultureInfo.InvariantCulture,
            $"{(key ? "key on" : "key off")}, {Instruments[_regs[0x30 + c] >> 4]}, {hz:0} Hz (block {block}, F-number {fnum}), volume {15 - (_regs[0x30 + c] & 0x0F)} of 15, {stage}");
    }
}
