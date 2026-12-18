using System.Text;
using System.Globalization;

namespace NesCore;

/// <summary>Display state of one channel.</summary>
public struct ApuChannelInfo
{
    public string Name;
    public bool Active;      // producing sound (length counter etc. running)
    public double Hz;        // pitch (0 if none)
    public string Note;      // e.g. "A4 +3c", "" if none
    public int Volume;       // 0-15 (DMC 0-127)
    public int Length;       // length counter (-1 n/a)
    public string Detail;    // duty / sweep / linear counter / mode ...
}

public sealed partial class Apu
{
    [NonState] AudioTap? _tap;
    [NonState] int _muteMask;
    [NonState] bool _slowMix;
    [NonState] readonly ApuChannelInfo[] _info = new ApuChannelInfo[6];

    /// <summary>Noise channel mode flag as last written (always false on a letterless RP2A03; tests/viewers).</summary>
    public bool NoiseShortMode => _noise.Mode;
    /// <summary>CPU cycles since the frame counter's sequence (re)started (tests).</summary>
    public int FrameCounterCycle => _fcCycle;

    /// <summary>Attach to record per-channel levels (debug viewers). Null = no cost.</summary>
    public AudioTap? Tap { get => _tap; set { _tap = value; _slowMix = _tap != null || _muteMask != 0; } }

    /// <summary>Bit per channel to silence in the output (0-4 = pulse1, pulse2, triangle, noise, DMC; 5 = expansion). Default 0.</summary>
    public int MuteMask { get => _muteMask; set { _muteMask = value & 0x3F; _slowMix = _tap != null || _muteMask != 0; } }

    void MixTapped()
    {
        int m = _muteMask;
        int p1 = _p1.Out, p2 = _p2.Out, tr = _tri.Out, nz = _noise.Out, dm = _dmcLevel;
        float ex = _exp != null ? _exp.ExpansionAudio : 0f;
        var t = DiscardOutput ? null : _tap; // run-ahead: speculative frames are not recorded
        if (t != null)
        {
            var a = t.Acc;
            a[0] += PulseTable[p1]; a[1] += PulseTable[p2];
            a[2] += TndTable[3 * tr]; a[3] += TndTable[2 * nz]; a[4] += TndTable[dm]; a[5] += ex;
        }
        if ((m & 1) != 0) p1 = 0;
        if ((m & 2) != 0) p2 = 0;
        if ((m & 4) != 0) tr = 0;
        if ((m & 8) != 0) nz = 0;
        if ((m & 16) != 0) dm = 0;
        _acc += PulseTable[p1 + p2] + TndTable[3 * tr + 2 * nz + dm];
        if (_exp != null && (m & 32) == 0) _acc += ex;
    }

    double Clock => ClockOf(_nes.Region);

    static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };

    /// <summary>Nearest note with cents offset, e.g. "A4 +3c".</summary>
    public static string NoteName(double hz)
    {
        if (hz < 8 || double.IsNaN(hz) || double.IsInfinity(hz)) return "";
        double n = 69 + 12 * Math.Log2(hz / 440.0);
        int r = (int)Math.Round(n);
        int cents = (int)Math.Round((n - r) * 100);
        int idx = ((r % 12) + 12) % 12;
        return $"{NoteNames[idx]}{r / 12 - 1}{(cents >= 0 ? " +" : " ")}{cents}c";
    }

    static ApuChannelInfo Make(string name, double hz, bool active, int vol, int len, string detail) => new()
    {
        Name = name, Hz = hz, Active = active, Note = hz > 0 && name != "Noise" && name != "DMC" ? NoteName(hz) : "", Volume = vol, Length = len, Detail = detail,
    };

    /// <summary>Snapshot of the 6 channels (5 on the 2A03 plus expansion). Call under the emulation lock for a consistent view.</summary>
    public ApuChannelInfo[] GetChannelInfo()
    {
        double clk = Clock;
        var r = _info;
        string[] duty = { "12.5%", "25%", "50%", "75%" };
        for (int i = 0; i < 2; i++)
        {
            var p = i == 0 ? _p1 : _p2;
            bool on = p.Len.Counter > 0 && p.RealPeriod >= 8;
            double hz = p.RealPeriod >= 8 ? clk / (16.0 * (p.RealPeriod + 1)) : 0;
            r[i] = Make(i == 0 ? "Pulse 1" : "Pulse 2", hz, on, p.Env.Output, p.Len.Counter,
                $"per {p.RealPeriod} duty {duty[p.Duty]} {(p.Env.Constant ? "const" : "env")}{(p.Len.Halt ? " halt" : "")} sweep {(p.SweepEnabled ? $"{(p.SweepNegate ? "-" : "+")}{p.SweepShift}/{p.SweepPeriod}" : "off")}");
        }
        double th = _tri.Period >= 2 ? clk / (32.0 * (_tri.Period + 1)) : 0;
        r[2] = Make("Triangle", th, _tri.Len.Counter > 0 && _tri.Linear > 0 && _tri.Period >= 2, _tri.Out, _tri.Len.Counter,
            $"per {_tri.Period} linear {_tri.Linear}/{_tri.LinearReload}{(_tri.Control ? " ctl" : "")}");
        int np = _noise.Period + 1;
        r[3] = Make("Noise", np > 0 ? clk / np : 0, _noise.Len.Counter > 0, _noise.Env.Output, _noise.Len.Counter,
            $"per {np} mode {(_noise.Mode ? "short" : "long")} {(_noise.Env.Constant ? "const" : "env")}");
        int dp = _dmcPeriod + 1;
        r[4] = Make("DMC", dp > 0 ? clk / dp : 0, _dmcBytesLeft > 0 || !_dmcSilence, _dmcLevel, _dmcBytesLeft,
            $"addr ${_dmcCurAddr:X4} len {_dmcSampleLen} left {_dmcBytesLeft} rate {dp} {(_dmcLoop ? "loop" : "")}{(_dmcIrqEnable ? " irq" : "")}");
        r[5] = Make(_exp != null ? _exp.Name : "Expansion", 0, _exp != null, 0, -1, _exp != null ? "mixed" : "none");
        return r;
    }

    /// <summary>One-line frame counter / enable summary.</summary>
    public string FrameCounterText() =>
        $"frame counter {(_fcMode == 0 ? "4-step" : "5-step")}{(_fcInhibit ? " irq-inhibit" : "")}  $4015 {Status():X2}";

    /// <summary>Multi-line text of all channel state (shared by the viewers).</summary>
    public string DescribeText()
    {
        var sb = new StringBuilder();
        foreach (var c in GetChannelInfo())
        {
            sb.Append(c.Name.PadRight(10)).Append(c.Active ? " ON  " : " off ");
            sb.Append(c.Hz > 0 ? $"{c.Hz,8:F1} Hz {c.Note,-9}" : new string(' ', 20));
            sb.Append(CultureInfo.InvariantCulture, $" vol {c.Volume,3}");
            if (c.Length >= 0) sb.Append(CultureInfo.InvariantCulture, $" len {c.Length,3}");
            sb.Append("  ").Append(c.Detail).Append('\n');
        }
        sb.Append(FrameCounterText());
        return sb.ToString();
    }
}
