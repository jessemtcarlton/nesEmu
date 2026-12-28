using NesCore.ChipStudio;

namespace MusicCore.Studio;

/// <summary>
/// An instrument: the chip-specific settings a note is played with (<see cref="Params"/>: duty, wave shape, FM operators, ADSR,
/// noise mode; each chip reads the ones it has, <see cref="ParamNames"/>), a volume envelope and an arpeggio per tick, and a
/// wave for the chips that play one (32 steps of 0-63, scaled to the chip's depth and length). Any instrument plays on any chip;
/// <see cref="Kind"/> is the chip it was made for.
/// </summary>
public sealed class Instrument
{
    /// <summary>Steps of a wave.</summary>
    public const int WaveLength = 32;
    /// <summary>The longest envelope or arpeggio.</summary>
    public const int MaxSequence = 256;

    /// <summary>The instrument's name.</summary>
    public string Name { get; set; } = "";
    /// <summary>The chip it was made for.</summary>
    public ChipKind Kind { get; set; }
    /// <summary>Chip settings by name (case ignored).</summary>
    public SortedDictionary<string, int> Params { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Volume per tick from the note's start, 0-15 (scaled by the note's volume); the last value holds. Empty: 15.</summary>
    public List<int> Envelope { get; } = [];
    /// <summary>Semitones added per tick, cycling. Empty: none.</summary>
    public List<int> Arpeggio { get; } = [];
    /// <summary>The wave: <see cref="WaveLength"/> steps of 0-63.</summary>
    public int[] Wave { get; } = SineWave();

    /// <summary>A setting, or <paramref name="fallback"/> when the instrument has none.</summary>
    public int Get(string name, int fallback) => Params.TryGetValue(name, out int v) ? v : fallback;

    /// <summary>The envelope's value at tick <paramref name="tick"/> of a note (0-15).</summary>
    public int EnvelopeAt(int tick) => Envelope.Count == 0 ? 15 : Math.Clamp(Envelope[Math.Min(tick, Envelope.Count - 1)], 0, 15);

    /// <summary>The arpeggio's offset at tick <paramref name="tick"/> of a note.</summary>
    public int ArpeggioAt(int tick) => Arpeggio.Count == 0 ? 0 : Arpeggio[tick % Arpeggio.Count];

    /// <summary>A sine of 0-63.</summary>
    public static int[] SineWave()
    {
        var w = new int[WaveLength];
        for (int i = 0; i < WaveLength; i++) w[i] = (int)Math.Round(31.5 + 31.5 * Math.Sin(2 * Math.PI * i / WaveLength));
        return w;
    }

    /// <summary>The settings chip <paramref name="kind"/> reads, with what each means (for the editor and the manual).</summary>
    public static IReadOnlyList<(string Name, string Meaning)> ParamNames(ChipKind kind) => kind switch
    {
        ChipKind.Apu2A03 => [("duty", "pulse duty 0-3 (12.5, 25, 50, 75%); VRC6 0-7"), ("mode", "noise: 1 = short (metallic)")],
        ChipKind.GbApu => [("duty", "pulse duty 0-3"), ("width", "noise: 1 = 7-bit (metallic)")],
        ChipKind.Sn76489 => [("white", "noise: 1 = white, 0 = periodic")],
        ChipKind.Ym2612 =>
        [
            ("alg", "algorithm 0-7"), ("fb", "operator 1 feedback 0-7"),
            ("op1.mul", "operator multiple 0-15 (op1-op4)"), ("op1.dt", "detune 0-7"), ("op1.tl", "total level 0-127 (attenuation)"),
            ("op1.ar", "attack rate 0-31"), ("op1.d1r", "decay rate 0-31"), ("op1.d2r", "sustain rate 0-31"), ("op1.sl", "sustain level 0-15"),
            ("op1.rr", "release rate 0-15"), ("op1.rs", "rate scaling 0-3"),
        ],
        ChipKind.HuC6280 => [("noise", "channels 5 and 6: 1 = noise")],
        ChipKind.SDsp => [("ar", "attack 0-15"), ("dr", "decay 0-7"), ("sl", "sustain level 0-7"), ("sr", "sustain rate 0-31")],
        ChipKind.Ay8910 => [("noise", "1 = noise on the channel"), ("tone", "0 = tone off")],
        ChipKind.Sid => [("wave", "1 triangle, 2 saw, 4 pulse, 8 noise"), ("pw", "pulse width 0-4095"), ("ar", "attack 0-15"), ("dr", "decay 0-15"), ("sl", "sustain 0-15"), ("rr", "release 0-15")],
        ChipKind.Pokey => [("dist", "distortion 0-7 (5 = pure tone, 0 / 4 / 6 / 7 noises)")],
        _ => [],
    };

    /// <summary>A plain instrument for <paramref name="kind"/>: a square, a sine, or a simple FM sound.</summary>
    public static Instrument Default(ChipKind kind)
    {
        var i = new Instrument { Kind = kind, Name = SoundChips.Name(kind) + " default" };
        switch (kind)
        {
            case ChipKind.Apu2A03: case ChipKind.GbApu: i.Params["duty"] = 2; break;
            case ChipKind.Sn76489: i.Params["white"] = 1; break;
            case ChipKind.Ym2612:
                // a soft electric-piano-like sound: algorithm 4 (two pairs), operator 1 and 3 modulating 2 and 4
                i.Params["alg"] = 4; i.Params["fb"] = 5;
                int[] mul = [1, 1, 1, 1], tl = [35, 0, 38, 0];
                for (int op = 0; op < 4; op++)
                {
                    string p = "op" + (op + 1) + ".";
                    i.Params[p + "mul"] = mul[op]; i.Params[p + "tl"] = tl[op]; i.Params[p + "ar"] = 31; i.Params[p + "d1r"] = 6;
                    i.Params[p + "d2r"] = 2; i.Params[p + "sl"] = 3; i.Params[p + "rr"] = 6; i.Params[p + "dt"] = 0; i.Params[p + "rs"] = 0;
                }
                break;
            case ChipKind.SDsp: i.Params["ar"] = 15; i.Params["dr"] = 7; i.Params["sl"] = 7; i.Params["sr"] = 0; break;
            case ChipKind.Sid: i.Params["wave"] = 4; i.Params["pw"] = 2048; i.Params["ar"] = 0; i.Params["dr"] = 9; i.Params["sl"] = 12; i.Params["rr"] = 6; break;
            case ChipKind.Pokey: i.Params["dist"] = 5; break;
        }
        return i;
    }

    /// <summary>A copy.</summary>
    public Instrument Clone()
    {
        var c = new Instrument { Name = Name, Kind = Kind };
        foreach (var (k, v) in Params) c.Params[k] = v;
        c.Envelope.AddRange(Envelope);
        c.Arpeggio.AddRange(Arpeggio);
        Wave.CopyTo(c.Wave, 0);
        return c;
    }
}
