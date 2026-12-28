using System.Globalization;
using System.Text;
using NesCore;
using NesCore.Inspect;

namespace SnesCore;

/// <summary>
/// The eight voices as the audio viewer shows them (<see cref="ISoundInspector"/>): the state in words, the envelope as the level,
/// the waveform history and the debug mute. Reads only; the mute leaves a voice out of the dry mix the host plays, never the
/// registers (ENVX, OUTX), the echo buffer in audio RAM or any other state a game can see, so a muted voice's echo still sounds.
/// </summary>
public sealed partial class SnesDsp
{
    /// <summary>Bit v set: voice v is left out of the dry mix. Debug only: hosts clear it in netplay and hardcore mode; not in any
    /// state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>The audio viewer's history: the eight voices and the master (off until a viewer asks).</summary>
    [NonState] internal readonly SoundHistory History = new(8);

    void RecordHistory()
    {
        for (int v = 0; v < 8; v++) History.Put(v, _out[v] / 16384f);
        History.Put(8, (OutL + OutR) / 65536f);
        History.Next();
    }

    /// <summary>The envelope of voice <paramref name="v"/> (0-2047), the level the viewer shows.</summary>
    internal int VoiceLevel(int v) => _env[v];

    internal string VoiceState(int v)
    {
        int b = v * 16;
        if (_konDelay[v] == 0 && _envMode[v] == Release && _env[v] == 0) return "off";
        int pitch = (Regs[b + 2] | Regs[b + 3] << 8) & 0x3FFF;
        string env = (Regs[b + 5] & 0x80) != 0
            ? _envMode[v] switch { Attack => "attack", Decay => "decay", Sustain => "sustain", _ => "release" }
            : _envMode[v] == Release ? "release" : $"gain ${Regs[b + 7]:X2}";
        string kind = (Regs[0x3D] >> v & 1) != 0 ? "noise" : $"sample ${Regs[b + 4]:X2}";
        string echo = (Regs[0x4D] >> v & 1) != 0 ? ", echo" : "";
        string pmon = (Regs[0x2D] >> v & 1) != 0 && v > 0 ? ", pitch modulation" : "";
        return string.Create(CultureInfo.InvariantCulture,
            $"on, {kind}, pitch ${pitch:X4} ({pitch * 32000.0 / 4096:0} Hz playback), {env} {_env[v] >> 4}/127, volume {(sbyte)Regs[b]}/{(sbyte)Regs[b + 1]}{echo}{pmon}");
    }

    internal string Describe()
    {
        var sb = new StringBuilder();
        for (int v = 0; v < 8; v++) sb.Append(CultureInfo.InvariantCulture, $"Voice {v}: {VoiceState(v)}\r\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"Main volume {(sbyte)Regs[0x0C]}/{(sbyte)Regs[0x1C]}  echo volume {(sbyte)Regs[0x2C]}/{(sbyte)Regs[0x3C]}  feedback {(sbyte)Regs[0x0D]}\r\n");
        sb.Append(CultureInfo.InvariantCulture,
            $"FLG ${Regs[0x6C]:X2}  KON ${Regs[0x4C]:X2}  KOFF ${Regs[0x5C]:X2}  ENDX ${Regs[0x7C]:X2}  PMON ${Regs[0x2D]:X2}  NON ${Regs[0x3D]:X2}  EON ${Regs[0x4D]:X2}\r\n");
        sb.Append(CultureInfo.InvariantCulture, $"DIR ${Regs[0x5D] << 8:X4}  echo start ${Regs[0x6D] << 8:X4}  echo delay {Regs[0x7D] & 15} ({(Regs[0x7D] & 15) * 16} ms)\r\n");
        sb.Append("FIR");
        for (int t = 0; t < 8; t++) sb.Append(CultureInfo.InvariantCulture, $" {(sbyte)Regs[t * 16 + 0x0F]}");
        sb.Append("\r\n");
        for (int v = 0; v < 8; v++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"V{v}");
            for (int r = 0; r < 10; r++) sb.Append(CultureInfo.InvariantCulture, $" {Regs[v * 16 + r]:X2}");
            sb.Append("\r\n");
        }
        return sb.ToString();
    }
}
