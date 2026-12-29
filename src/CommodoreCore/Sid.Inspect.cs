using System.Globalization;
using NesCore;
using NesCore.Inspect;

namespace CommodoreCore;

/// <summary>
/// The SID's three voices as the audio viewer shows them (the C64 and the SID music player): waveform, frequency, pulse width,
/// envelope and routing in words, the voice's output now, and a debug mute that leaves the voice out of the mixer (the volume
/// register's DC, which games use for sample playback, is not a voice and stays). Reads only.
/// </summary>
public sealed partial class Sid
{
    /// <summary>Voices.</summary>
    public const int Voices = 3;

    /// <summary>Bit v set: voice v is left out of the output. Debug only: hosts clear it in netplay and hardcore mode; not in any
    /// state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>The waveform history the audio viewer reads (voices 0-2, the output as channel 3), filled at the output rate while
    /// it is on; null when no machine gave one.</summary>
    [NonState] internal SoundHistory? History;

    void RecordHistory(SoundHistory h, float output)
    {
        for (int v = 0; v < Voices; v++) h.Put(v, VoiceValue(v));
        h.Put(Voices, output);
        h.Next();
    }

    /// <summary>Voice <paramref name="v"/>'s output now, -1 to 1: its waveform times its envelope.</summary>
    public float VoiceValue(int v) => _env[v] == 0 ? 0 : (WaveOut(v) - _zero) * _env[v] / (2048f * 255f);

    /// <summary>Voice <paramref name="v"/>'s envelope, 0 to 255.</summary>
    public int VoiceLevel(int v) => _env[v];

    static readonly string[] WaveNames = ["none", "triangle", "sawtooth", "triangle + sawtooth", "pulse", "triangle + pulse", "sawtooth + pulse", "triangle + sawtooth + pulse"];

    /// <summary>Voice <paramref name="v"/>'s state in words.</summary>
    public string VoiceState(int v)
    {
        int c = _ctrl[v];
        string wave = (c & 0x80) != 0 ? (c & 0x70) != 0 ? "noise + " + WaveNames[(c >> 4) & 7] : "noise" : WaveNames[(c >> 4) & 7];
        double hz = _freq[v] * _clockRate / 16777216.0;
        string env = _envState[v] switch { Attack => "attack", Decay => "decay / sustain", _ => "release" };
        bool filtered = (Regs[0x17] & (1 << v)) != 0;
        return string.Create(CultureInfo.InvariantCulture,
            $"{((c & 1) != 0 ? "gate on" : "gate off")}, {wave}, {hz:0} Hz{((c & 0x40) != 0 ? $", pulse width {_pw[v] * 100 / 4096}%" : "")}, envelope {_env[v]} ({env}, ADSR {_ad[v] >> 4}/{_ad[v] & 15}/{_sr[v] >> 4}/{_sr[v] & 15}){((c & 2) != 0 ? ", sync" : "")}{((c & 4) != 0 ? ", ring" : "")}{(filtered ? ", filtered" : "")}{(v == 2 && (Regs[0x18] & 0x80) != 0 && !filtered ? ", 3OFF" : "")}");
    }

    /// <summary>The filter and volume in words, for the viewer's text.</summary>
    public string FilterState()
    {
        int fc = (Regs[0x15] & 7) | Regs[0x16] << 3, mode = Regs[0x18];
        string kinds = string.Join(" + ", new[] { (0x10, "low"), (0x20, "band"), (0x40, "high") }.Where(k => (mode & k.Item1) != 0).Select(k => k.Item2));
        return string.Create(CultureInfo.InvariantCulture,
            $"{(_model == SidModel.Mos6581 ? "6581" : "8580")}: volume {mode & 15}, filter {(kinds.Length > 0 ? kinds + " pass" : "off")}, cutoff {fc} ({CutoffHz(_model, fc):0} Hz), resonance {Regs[0x17] >> 4}");
    }
}
