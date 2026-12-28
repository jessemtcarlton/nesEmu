using System.Globalization;
using NesCore.ChipStudio;

namespace MusicCore.Studio.Midi;

/// <summary>A part of a MIDI file the transcoder places as one: the notes of one track on one channel.</summary>
public sealed class MidiPart
{
    /// <summary>The part's number (its index in <see cref="MidiTranscoder.Parts"/>).</summary>
    public int Index { get; init; }
    /// <summary>The MIDI track (0-based).</summary>
    public int Track { get; init; }
    /// <summary>The MIDI channel (0-based; 9 is General MIDI's drums).</summary>
    public int Channel { get; init; }
    /// <summary>The track's name, or "Track n, channel m".</summary>
    public string Name { get; init; } = "";
    /// <summary>The program (General MIDI instrument) of the part's first note.</summary>
    public int Program { get; init; }
    /// <summary>The part's notes, in start order.</summary>
    public List<MidiNote> Notes { get; } = [];
    /// <summary>The most notes the part sounds at once (on the rows they are placed on).</summary>
    public int Polyphony { get; set; }
    /// <summary>The lowest and highest key.</summary>
    public int LowKey { get; set; }
    /// <inheritdoc cref="LowKey"/>
    public int HighKey { get; set; }
    /// <summary>True for channel 10 (General MIDI drums).</summary>
    public bool Drums => Channel == 9;
}

/// <summary>How a MIDI file becomes a song.</summary>
public sealed class TranscodeOptions
{
    /// <summary>Rows a quarter note (4: sixteenth notes).</summary>
    public int RowsPerBeat { get; set; } = 4;
    /// <summary>Ticks a row (the tick rate follows from the tempo).</summary>
    public int Speed { get; set; } = 6;
    /// <summary>Rows a pattern.</summary>
    public int RowsPerPattern { get; set; } = 64;
    /// <summary>Semitones added to every melodic note.</summary>
    public int Transpose { get; set; }
    /// <summary>Manual placing: part index to the song tracks it plays on (in order). Parts not named are placed automatically;
    /// a part given no tracks is left out.</summary>
    public Dictionary<int, int[]> Tracks { get; } = [];
}

/// <summary>What the transcoder did, for the user: where each part went and what the chips' limits cost.</summary>
public sealed class TranscodeReport
{
    /// <summary>Notes in the file.</summary>
    public int NotesIn { get; set; }
    /// <summary>Notes placed in the song.</summary>
    public int NotesPlaced { get; set; }
    /// <summary>Notes left out: more at once than the part's tracks, or a part with no track.</summary>
    public int NotesDropped { get; set; }
    /// <summary>Notes moved by octaves into a track's range.</summary>
    public int NotesTransposed { get; set; }
    /// <summary>The largest distance between a note's pitch and the pitch its chip plays, in cents.</summary>
    public double MaxCents { get; set; }
    /// <summary>The song tracks each part was placed on.</summary>
    public Dictionary<int, int[]> Placed { get; } = [];
    /// <summary>One line per part and the totals.</summary>
    public List<string> Lines { get; } = [];
}

/// <summary>
/// MIDI to chip: the file's parts (track x channel) placed on a song's chip tracks, by range and polyphony or by hand, then
/// quantised to what the chips have: rows (the tempo's rows per beat), the tracks a part gets (a chord wider than them keeps its
/// highest notes), each track's pitch range (octaves moved), pitch (the period registers' steps, reported in cents), volume steps,
/// and drums onto the noise channels. The result is an ordinary song, edited and exported like any other.
/// </summary>
public static class MidiTranscoder
{
    /// <summary>The file's parts: one per track and channel that has notes.</summary>
    public static List<MidiPart> Parts(MidiFile midi)
    {
        ArgumentNullException.ThrowIfNull(midi);
        var parts = new List<MidiPart>();
        foreach (var g in midi.Notes.GroupBy(n => (n.Track, n.Channel)).OrderBy(g => g.Key.Track).ThenBy(g => g.Key.Channel))
        {
            string tn = g.Key.Track < midi.TrackNames.Count ? midi.TrackNames[g.Key.Track] : "";
            var p = new MidiPart
            {
                Index = parts.Count, Track = g.Key.Track, Channel = g.Key.Channel, Program = g.First().Program,
                Name = (tn.Length > 0 ? tn : "Track " + (g.Key.Track + 1)) + (g.Key.Channel == 9 ? " (drums)" : ", channel " + (g.Key.Channel + 1)),
            };
            p.Notes.AddRange(g);
            p.LowKey = p.Notes.Min(n => n.Key);
            p.HighKey = p.Notes.Max(n => n.Key);
            p.Polyphony = MaxOverlap([.. p.Notes.Select(n => ((int)Math.Min(n.StartTick, int.MaxValue), (int)Math.Min(Math.Max(n.EndTick, n.StartTick + 1), int.MaxValue), n))]);
            parts.Add(p);
        }
        return parts;
    }

    /// <summary>The song for <paramref name="midi"/> on <paramref name="chips"/>, and what was done.</summary>
    public static (Song Song, TranscodeReport Report) Transcode(MidiFile midi, IReadOnlyList<(ChipKind Kind, int Variant)> chips, TranscodeOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(midi);
        ArgumentNullException.ThrowIfNull(chips);
        var o = options ?? new TranscodeOptions();
        if (chips.Count == 0) throw new ArgumentException("Choose at least one chip.", nameof(chips));
        double rowsPerSecond = midi.Bpm / 60 * Math.Clamp(o.RowsPerBeat, 1, 16);
        var song = new Song
        {
            Speed = Math.Clamp(o.Speed, 1, 32), RowsPerPattern = Math.Clamp(o.RowsPerPattern, 16, Song.MaxRows),
            TickHz = Math.Clamp(rowsPerSecond * Math.Clamp(o.Speed, 1, 32), 10, 400),
            Title = midi.TrackNames.FirstOrDefault(n => n.Length > 0) ?? "",
        };
        rowsPerSecond = song.TickHz / song.Speed; // the tick rate's clamp, if any, sets the rows' length
        foreach (var (k, v) in chips) song.AddChip(k, v);
        var tracks = new List<(int Song, TrackInfo Info, ChipDriver Driver)>();
        for (int c = 0; c < song.Chips.Count; c++)
        {
            var chip = SoundChips.Create(song.Chips[c].Kind, song.Chips[c].Variant);
            var driver = ChipDriver.Create(chip, song.Chips[c].Variant, []);
            for (int t = 0; t < driver.Tracks.Count; t++) tracks.Add((song.FirstTrack(c) + t, driver.Tracks[t], driver));
        }
        var report = new TranscodeReport { NotesIn = midi.Notes.Count };
        var parts = Parts(midi);
        // rows: placed by time in seconds, so tempo changes keep their timing
        var rowsOf = new Dictionary<MidiPart, List<(int Start, int End, MidiNote Note)>>();
        int lastRow = 0;
        foreach (var p in parts)
        {
            var rows = p.Notes.Select(n =>
            {
                int s = (int)Math.Round(n.Start * rowsPerSecond);
                return (Start: s, End: Math.Max(s + 1, (int)Math.Round(n.End * rowsPerSecond)), Note: n);
            }).ToList();
            rowsOf[p] = rows;
            p.Polyphony = MaxOverlap(rows);
            if (rows.Count > 0) lastRow = Math.Max(lastRow, rows.Max(r => r.End));
        }
        // the patterns
        int rpp = song.RowsPerPattern;
        int patterns = Math.Min(Song.MaxPatterns, lastRow / rpp + 1);
        if (patterns * rpp <= lastRow) report.Lines.Add($"The song is cut at {patterns * rpp} rows ({Song.MaxPatterns} patterns).");
        for (int i = 0; i < patterns; i++) song.Order.Add(song.AddPattern(rpp));
        int totalRows = patterns * rpp;
        // which tracks each part gets
        var free = new HashSet<int>(tracks.Select(t => t.Song));
        var assigned = new Dictionary<MidiPart, int[]>();
        foreach (var p in parts.Where(p => o.Tracks.ContainsKey(p.Index)))
        {
            var want = o.Tracks[p.Index].Where(t => t >= 0 && t < song.TrackCount).Distinct().ToArray();
            assigned[p] = want;
            foreach (int t in want) free.Remove(t);
        }
        // automatic placing, in rounds: every part its first track (drums first, then the busiest parts), then a second track to
        // the parts that play two notes at once, and so on while tracks are free
        var auto = parts.Where(p => !assigned.ContainsKey(p)).OrderByDescending(p => p.Drums).ThenByDescending(p => p.Notes.Count).ToList();
        var picks = auto.ToDictionary(p => p, _ => new List<int>());
        for (int round = 0; ; round++)
        {
            bool placedAny = false;
            foreach (var p in auto)
            {
                int need = p.Drums ? 1 : Math.Max(1, p.Polyphony);
                if (round >= need) continue;
                var candidates = tracks.Where(t => free.Contains(t.Song) && (p.Drums ? t.Info.Kind == TrackKind.Noise || t.Info.CanNoise : t.Info.Kind != TrackKind.Noise)).ToList();
                if (p.Drums && candidates.Any(t => t.Info.Kind == TrackKind.Noise)) candidates = [.. candidates.Where(t => t.Info.Kind == TrackKind.Noise)];
                if (candidates.Count == 0) continue;
                int pick = candidates
                    .OrderByDescending(t => p.Drums ? 0 : InRange(p, t.Info, o.Transpose))
                    .ThenBy(t => t.Info.Kind == TrackKind.Tone || t.Info.Kind == TrackKind.Fm ? 0 : 1) // tones before waves and samples
                    .ThenBy(t => t.Song)
                    .First().Song;
                picks[p].Add(pick);
                free.Remove(pick);
                placedAny = true;
            }
            if (!placedAny) break;
        }
        foreach (var p in auto) assigned[p] = [.. picks[p]];
        // instruments: one per part and chip kind
        var instOf = new Dictionary<(int Part, ChipKind Kind), int>();
        int Inst(MidiPart p, int songTrack)
        {
            var kind = song.Chips[song.Locate(songTrack).Chip].Kind;
            if (instOf.TryGetValue((p.Index, kind), out int i)) return i;
            if (song.Instruments.Count >= Song.MaxInstruments) return 0;
            var inst = Instrument.Default(kind);
            inst.Name = p.Name + " (" + SoundChips.Name(kind) + ")";
            if (p.Drums) inst.Params["noise"] = 1;
            song.Instruments.Add(inst);
            return instOf[(p.Index, kind)] = song.Instruments.Count - 1;
        }
        // place the notes
        var volumeLevels = new HashSet<(int Track, int Level)>();
        foreach (var p in parts)
        {
            var mine = assigned[p];
            report.Placed[p.Index] = mine;
            if (mine.Length == 0) { report.NotesDropped += p.Notes.Count; continue; }
            var busyUntil = new int[mine.Length];
            var playingKey = new int[mine.Length];
            int dropped = 0, placed = 0;
            foreach (var (start, end, n) in rowsOf[p].OrderBy(r => r.Start).ThenByDescending(r => r.Note.Key))
            {
                if (start >= totalRows) { dropped++; continue; }
                int slot = Array.FindIndex(busyUntil, b => b <= start);
                if (slot < 0)
                {
                    // more at once than the part's tracks: a higher note takes the track of the lowest one sounding
                    int low = 0;
                    for (int k = 1; k < mine.Length; k++) if (playingKey[k] < playingKey[low]) low = k;
                    if (n.Key <= playingKey[low] || Started(song, mine[low], start)) { dropped++; continue; }
                    slot = low;
                }
                int songTrack = mine[slot];
                var (_, info, driver) = tracks.First(t => t.Song == songTrack);
                byte note;
                if (p.Drums || info.Kind == TrackKind.Noise) note = DrumNote(n.Key);
                else
                {
                    int key = n.Key + o.Transpose;
                    double hz = 440 * Math.Pow(2, (key - 69) / 12.0);
                    int shift = 0;
                    while (hz * Math.Pow(2, shift) < info.MinHz && shift < 8) shift++;
                    while (hz * Math.Pow(2, shift) > info.MaxHz && shift > -8) shift--;
                    if (shift != 0) report.NotesTransposed++;
                    key += 12 * shift;
                    note = Cell.NoteOfKey(key);
                    double want = Cell.Hz(note);
                    int local = songTrack - song.FirstTrack(song.Locate(songTrack).Chip);
                    double got = driver.Pitch(local, want);
                    if (got > 0) report.MaxCents = Math.Max(report.MaxCents, Math.Abs(1200 * Math.Log2(got / want)));
                }
                int vol = Math.Clamp((int)Math.Round(n.Velocity / 127.0 * 15), 1, 15);
                volumeLevels.Add((songTrack, Math.Clamp((int)Math.Round(vol / 15.0 * info.VolumeSteps), 1, Math.Max(1, info.VolumeSteps))));
                SetCell(song, songTrack, start, new Cell(note, (short)Inst(p, songTrack), (sbyte)vol));
                if (end < totalRows && CellAt(song, songTrack, end).Note == 0) SetCell(song, songTrack, end, new Cell(Cell.Off));
                busyUntil[slot] = end;
                playingKey[slot] = n.Key;
                placed++;
            }
            report.NotesPlaced += placed;
            report.NotesDropped += dropped;
            string where = string.Join(", ", mine.Select(t => song.Chips[song.Locate(t).Chip].Name + " " + tracks.First(x => x.Song == t).Info.Name));
            report.Lines.Add(string.Create(CultureInfo.InvariantCulture,
                $"{p.Name}: {p.Notes.Count} notes, up to {p.Polyphony} at once, keys {p.LowKey}-{p.HighKey} -> {(mine.Length > 0 ? where : "left out (no track free)")}{(dropped > 0 ? $"; {dropped} notes lost to the channel count" : "")}"));
        }
        // a note-off written where a later note of the track starts is replaced by that note (SetCell keeps notes over offs)
        report.Lines.Add(string.Create(CultureInfo.InvariantCulture,
            $"{report.NotesPlaced} of {report.NotesIn} notes placed, {report.NotesDropped} lost, {report.NotesTransposed} moved by octaves into range; pitch within {report.MaxCents:0.0} cents; {volumeLevels.Select(v => v.Level).Distinct().Count()} volume steps used."));
        return (song, report);
    }

    static double InRange(MidiPart p, TrackInfo t, int transpose)
    {
        if (t.MaxHz <= 0) return 0;
        int inside = p.Notes.Count(n => 440 * Math.Pow(2, (n.Key + transpose - 69) / 12.0) is var hz && hz >= t.MinHz && hz <= t.MaxHz);
        return inside / (double)Math.Max(1, p.Notes.Count);
    }

    static int MaxOverlap(List<(int Start, int End, MidiNote Note)> rows)
    {
        var ev = rows.SelectMany(r => new[] { (r.Start, 1), (r.End, -1) }).OrderBy(e => e.Item1).ThenBy(e => e.Item2);
        int cur = 0, max = 0;
        foreach (var (_, d) in ev) { cur += d; max = Math.Max(max, cur); }
        return max;
    }

    /// <summary>A General MIDI drum's noise note: bass drums low, snares and toms in the middle, hi-hats and cymbals high.</summary>
    public static byte DrumNote(int key) => key switch
    {
        35 or 36 => Cell.NoteOfKey(36),
        41 or 43 or 45 or 47 => Cell.NoteOfKey(48),
        37 or 38 or 39 or 40 => Cell.NoteOfKey(60),
        48 or 50 => Cell.NoteOfKey(64),
        42 or 44 or 46 => Cell.NoteOfKey(90),
        _ => Cell.NoteOfKey(84),
    };

    static Cell CellAt(Song s, int track, int row) => s.Patterns[s.Order[row / s.RowsPerPattern]][track, row % s.RowsPerPattern];

    static bool Started(Song s, int track, int row) => CellAt(s, track, row).Note is >= 1 and <= 96;

    static void SetCell(Song s, int track, int row, Cell c) => s.Patterns[s.Order[row / s.RowsPerPattern]][track, row % s.RowsPerPattern] = c;
}
