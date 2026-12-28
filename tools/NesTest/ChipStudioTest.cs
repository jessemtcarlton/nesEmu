using MusicCore.Studio;
using NesCore.ChipStudio;
using NesCore.Nsf;

/// <summary>
/// The chip debugger, chip loop, chip studio and MIDI transcoder (`NesTest chipstudio [--part name]`): every chip's tracks play
/// the pitch the driver says (measured from the samples), mute / solo / scopes, register files that restore themselves, live
/// taps on each core's chip classes, capture and loop determinism, song files, WAV / VGM / NSF export round trips, the MIDI
/// parser and the quantiser, and hostile input for every parser.
/// </summary>
static partial class ChipStudioTest
{
    static int _fail;

    static void Check(string name, bool ok, string extra = "")
    {
        if (!ok) _fail++;
        Console.WriteLine($"{(ok ? "PASS" : "FAIL")}  {name} {extra}");
    }

    public static int Run(string[] args)
    {
        _fail = 0;
        int at = Array.IndexOf(args, "--part");
        string part = at >= 0 && at + 1 < args.Length ? args[at + 1] : "all";
        bool All(string p) => part == "all" || part == p;
        if (All("pitch")) Pitch();
        if (All("mute")) Mutes();
        if (All("registers")) Registers();
        if (All("taps")) Taps();
        if (All("loop")) Loop();
        if (All("song")) SongFiles();
        if (All("export")) Export();
        if (All("midi")) Midi();
        if (All("hostile")) Hostile();
        Console.WriteLine(_fail == 0 ? "chipstudio: all passed" : $"chipstudio: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>A song of one chip whose track <paramref name="track"/> plays <paramref name="note"/> from row 0 with <paramref name="inst"/>.</summary>
    static Song OneNote(ChipKind kind, int variant, int track, byte note, Instrument? inst = null)
    {
        var s = Song.New(kind, variant);
        if (inst != null) s.Instruments[0] = inst;
        s.Patterns[0][track, 0] = new Cell(note, 0);
        return s;
    }

    /// <summary>Renders <paramref name="seconds"/> of a song, mono (left + right).</summary>
    static float[] Mono(SongPlayer p, double seconds)
    {
        int n = (int)(SoundChip.Rate * seconds);
        var st = new float[n * 2];
        p.Render(st);
        var m = new float[n];
        for (int i = 0; i < n; i++) m[i] = st[2 * i] + st[2 * i + 1];
        return m;
    }

    /// <summary>The frequency of a periodic signal: upward crossings of its mean (with hysteresis) over the time between the
    /// first and the last. 0 when there are fewer than three crossings.</summary>
    static double Frequency(ReadOnlySpan<float> x)
    {
        double mean = 0;
        foreach (float v in x) mean += v;
        mean /= x.Length;
        double peak = 0;
        foreach (float v in x) peak = Math.Max(peak, Math.Abs(v - mean));
        double hyst = peak * 0.3;
        bool high = x[0] - mean > 0;
        int first = -1, last = -1, n = 0;
        for (int i = 1; i < x.Length; i++)
        {
            double v = x[i] - mean;
            if (!high && v > hyst) { high = true; if (first < 0) first = i; else n++; last = i; }
            else if (high && v < -hyst) high = false;
        }
        return n < 2 || last <= first ? 0 : n * (double)SoundChip.Rate / (last - first);
    }

    static double Rms(ReadOnlySpan<float> x)
    {
        double mean = 0, s = 0;
        foreach (float v in x) mean += v;
        mean /= Math.Max(1, x.Length);
        foreach (float v in x) s += (v - mean) * (v - mean);
        return Math.Sqrt(s / Math.Max(1, x.Length));
    }

    static uint Hash(ReadOnlySpan<float> s)
    {
        uint h = 2166136261;
        foreach (float f in s) { short v = (short)Math.Round(Math.Clamp(f, -1f, 1f) * 32767f); h = (h ^ (byte)v) * 16777619; h = (h ^ (byte)(v >> 8)) * 16777619; }
        return h;
    }

    /// <summary>A sine FM voice: algorithm 7, operator 1 alone at full level (a clean tone to measure).</summary>
    static Instrument FmSine()
    {
        var i = new Instrument { Kind = ChipKind.Ym2612, Name = "sine" };
        i.Params["alg"] = 7; i.Params["fb"] = 0;
        for (int op = 1; op <= 4; op++)
        {
            i.Params[$"op{op}.tl"] = op == 1 ? 0 : 127; i.Params[$"op{op}.mul"] = 1; i.Params[$"op{op}.ar"] = 31;
            i.Params[$"op{op}.d1r"] = 0; i.Params[$"op{op}.d2r"] = 0; i.Params[$"op{op}.sl"] = 0; i.Params[$"op{op}.rr"] = 15;
        }
        return i;
    }

    /// <summary>An instrument that plays a clean tone on any chip (triangle on the SID, pure tone on POKEY, square elsewhere).</summary>
    static Instrument Plain(ChipKind kind)
    {
        if (kind == ChipKind.Ym2612) return FmSine();
        var i = Instrument.Default(kind);
        if (kind == ChipKind.Sid) { i.Params["wave"] = 1; i.Params["ar"] = 0; i.Params["dr"] = 0; i.Params["sl"] = 15; }
        return i;
    }

    const int AllExpansions = (int)(NsfChips.Vrc6 | NsfChips.Mmc5 | NsfChips.N163 | NsfChips.Sunsoft5B | NsfChips.Fds);

    static IEnumerable<(ChipKind Kind, int Variant)> EveryChip() =>
    [
        (ChipKind.Apu2A03, AllExpansions), (ChipKind.GbApu, 0), (ChipKind.Sn76489, 0), (ChipKind.Ym2612, 0), (ChipKind.HuC6280, 0),
        (ChipKind.SDsp, 0), (ChipKind.Ay8910, 0), (ChipKind.Sid, 0), (ChipKind.Sid, 1), (ChipKind.Pokey, 0), (ChipKind.Pokey, 2),
    ];

    // ------------------------------------------------------------------ pitch

    /// <summary>Every pitched track of every chip plays A-4 (and a low and a high note) at the pitch its driver claims, measured
    /// from the chip's samples; noise tracks sound, and fall silent at a note off.</summary>
    static void Pitch()
    {
        byte[] notes = [Cell.NoteOfKey(57), Cell.NoteOfKey(69), Cell.NoteOfKey(81)]; // A-3, A-4, A-5
        foreach (var (kind, variant) in EveryChip())
        {
            var layout = ChipDriver.Layout(kind, variant);
            for (int t = 0; t < layout.Count; t++)
            {
                var info = layout[t];
                string name = $"pitch {SoundChips.Name(kind, variant)} {info.Name}";
                if (info.Kind == TrackKind.Noise)
                {
                    var s = OneNote(kind, variant, t, notes[1], Plain(kind));
                    s.Patterns[0][t, 4] = new Cell(Cell.Off); // 0.4 s in
                    var p = new SongPlayer(s);
                    var on = Mono(p, 0.25);
                    Mono(p, 0.3);
                    var off = Mono(p, 0.2);
                    Check(name + " sounds, then stops", Rms(on) > 0.01 && Rms(off) < Rms(on) * 0.05, $"(rms {Rms(on):0.0000} then {Rms(off):0.00000})");
                    continue;
                }
                foreach (byte note in notes)
                {
                    double want = Cell.Hz(note);
                    var s = OneNote(kind, variant, t, note, Plain(kind));
                    var p = new SongPlayer(s);
                    Mono(p, 0.1); // let envelopes and filters settle
                    var x = Mono(p, 0.5);
                    double claimed = p.Drivers[0].Pitch(t, want), got = Frequency(x);
                    bool near = Math.Abs(got - claimed) <= claimed * 0.01 + 1;
                    bool inTune = Math.Abs(claimed - want) <= want * 0.035;
                    Check($"{name} {Cell.NoteText(note)}", near && inTune, $"(wanted {want:0.0} Hz, driver {claimed:0.0}, measured {got:0.0})");
                }
            }
        }
    }

    // ------------------------------------------------------------------ mute, solo, scopes

    /// <summary>Two tracks at different pitches: muting one leaves the other's pitch; the scopes show each alone; unmuting brings it
    /// back; a mute never changes the register file.</summary>
    static void Mutes()
    {
        foreach (var (kind, variant) in EveryChip())
        {
            var layout = ChipDriver.Layout(kind, variant);
            var tone = Enumerable.Range(0, layout.Count).Where(t => layout[t].Kind != TrackKind.Noise).Take(2).ToArray();
            if (tone.Length < 2) continue;
            string name = $"mute {SoundChips.Name(kind, variant)}";
            var s = Song.New(kind, variant);
            s.Instruments[0] = Plain(kind);
            byte lo = Cell.NoteOfKey(57), hi = Cell.NoteOfKey(76); // A-3 and E-5
            s.Patterns[0][tone[0], 0] = new Cell(lo, 0);
            s.Patterns[0][tone[1], 0] = new Cell(hi, 0);
            s.Patterns[0][tone[0], 3] = new Cell(Cell.NoteOfKey(60), 0); // a new note on the muted track, 0.3 s in: still not heard
            var p = new SongPlayer(s);
            var chip = p.Chips[0];
            chip.Scopes = true;
            Mono(p, 0.1);
            s.Chips[0].TrackMuted[tone[0]] = true;
            Mono(p, 0.1); // the chips' DC blockers settle after the step the mute makes
            var onlyHi = Mono(p, 0.4);
            double fHi = Frequency(onlyHi), wantHi = p.Drivers[0].Pitch(tone[1], Cell.Hz(hi));
            Check(name + ": the other track alone", Math.Abs(fHi - wantHi) <= wantHi * 0.015 + 1, $"(measured {fHi:0.0}, wanted {wantHi:0.0})");
            var scope = new float[SoundChip.ScopeLength];
            int n = chip.ReadScope(layout[tone[0]].ChipChannel, scope);
            double fScope = Frequency(scope.AsSpan(0, n)), wantLo = p.Drivers[0].Pitch(tone[0], Cell.Hz(Cell.NoteOfKey(60))); // the muted track's second note
            Check(name + ": the muted track's scope still shows it", n == SoundChip.ScopeLength && Math.Abs(fScope - wantLo) <= wantLo * 0.05 + 2, $"(scope {fScope:0.0} Hz, wanted {wantLo:0.0})");
            int regsBefore = chip.Registers.Count;
            var values = Enumerable.Range(0, chip.Registers.Count).Select(chip.Registers.Value).ToArray();
            s.Chips[0].TrackMuted[tone[0]] = false;
            chip.Solo(layout[tone[1]].ChipChannel);
            Check(name + ": solo mutes the rest", chip.IsMuted(layout[tone[0]].ChipChannel) && !chip.IsMuted(layout[tone[1]].ChipChannel));
            chip.Solo(-1);
            var both = Mono(p, 0.3);
            Check(name + ": unmuted, both sound", Rms(both) > Rms(onlyHi) * 1.1, $"(rms {Rms(both):0.0000} vs {Rms(onlyHi):0.0000})");
            Check(name + ": a mute leaves the registers", regsBefore == chip.Registers.Count && values.SequenceEqual(Enumerable.Range(0, chip.Registers.Count).Select(chip.Registers.Value).Take(values.Length)));
        }
    }
}
