using System.Globalization;
using System.Text;
using NesCore;

namespace MdCore;

/// <summary>
/// The YM2612's six FM channels as the audio viewer shows them: state in words, the channel's last output (the 9-bit DAC value),
/// and the debug mute, which leaves a channel out of <see cref="Left"/> / <see cref="Right"/> and nothing else. Reads only.
/// </summary>
public sealed partial class Ym2612
{
    /// <summary>Bit c set: channel c is left out of the mix. Debug only: hosts clear it in netplay and hardcore mode; not in any
    /// state or movie.</summary>
    [NonState] public int MuteMask;

    /// <summary>Each channel's last 9-bit output (0 when its pan sends it nowhere), for the viewers.</summary>
    [NonState] internal readonly int[] LastOutput = new int[Channels];

    /// <summary>Channel <paramref name="ch"/>'s state in words: key on, frequency, algorithm, feedback, pan, envelope phases.</summary>
    internal string ChannelState(int ch)
    {
        bool keyed = false;
        for (int s = 0; s < 4; s++) keyed |= _key[ch * 4 + s];
        string pan = (_pan[ch] & 3) switch { 0 => "muted pan", 1 => "right", 2 => "left", _ => "both" };
        if (ch == 5 && _dacEnable) return $"DAC (PCM) on, sample {_dac - 128}, {pan}";
        // the YM2612's note: fnum * clock / (144 * 2^(21 - block)), clock 7.67 MHz (NTSC)
        double hz = _fnum[ch] * 7670454.0 / 144 / (1 << (21 - _block[ch]));
        var sb = new StringBuilder();
        sb.Append(keyed ? "key on" : "key off");
        sb.Append(CultureInfo.InvariantCulture, $", {hz:0} Hz (block {_block[ch]} fnum {_fnum[ch]}), algorithm {_algorithm[ch]}, feedback {_feedback[ch]}, {pan}");
        if (ch == 2 && (_mode & 0xC0) != 0) sb.Append(", special mode");
        sb.Append(", operators");
        for (int s = 0; s < 4; s++)
        {
            int op = ch * 4 + s;
            char phase = _egState[op] switch { EgAttack => 'A', EgDecay => 'D', EgSustain => 'S', _ => 'R' };
            sb.Append(CultureInfo.InvariantCulture, $" {phase}{(MaxAtt - _att[op]) >> 3}");
        }
        return sb.ToString();
    }

    /// <summary>The chip's registers and modes, for the viewer's text.</summary>
    internal string Describe()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"LFO {((_lfoReg & 8) != 0 ? $"on, rate {_lfoReg & 7}" : "off")}  mode ${_mode:X2}  timer A {_timerAValue}  timer B {_timerBValue}  DAC {(_dacEnable ? "on" : "off")}  status ${_status:X2}\r\n");
        for (int ch = 0; ch < Channels; ch++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"FM {ch + 1} ops (DT MUL TL KS AR D1R D2R SL RR SSG):");
            for (int s = 0; s < 4; s++)
            {
                int o = ch * 4 + s;
                sb.Append(CultureInfo.InvariantCulture, $"  {_dt[o]} {_mul[o]} {_tl[o]} {_ks[o]} {_ar[o]} {_d1r[o]} {_d2r[o]} {_sl[o]} {_rr[o]} {_ssg[o]:X}");
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }
}
