using NesCore.ChipStudio;

namespace MusicCore.Studio;

/// <summary>
/// A chip studio song: the chips it plays on (each with its mixer settings), the instruments, the patterns (rows x tracks; a
/// track is one channel of one chip, the chips' tracks side by side in <see cref="Chips"/> order) and the order the patterns
/// play in. Time runs in ticks of <see cref="TickHz"/>; a row lasts <see cref="Speed"/> ticks unless an Fxx effect changes it.
/// </summary>
public sealed class Song
{
    /// <summary>The most chips a song may use.</summary>
    public const int MaxChips = 8;
    /// <summary>The most rows a pattern may have.</summary>
    public const int MaxRows = 256;
    /// <summary>The most patterns, instruments and order entries a song may have.</summary>
    public const int MaxPatterns = 256, MaxInstruments = 256, MaxOrder = 1024;

    /// <summary>The song's title.</summary>
    public string Title { get; set; } = "";
    /// <summary>Who wrote it.</summary>
    public string Author { get; set; } = "";
    /// <summary>Ticks a second (60: once a television frame, as most game drivers run).</summary>
    public double TickHz { get; set; } = 60;
    /// <summary>Ticks a row at the start.</summary>
    public int Speed { get; set; } = 6;
    /// <summary>Rows a new pattern gets.</summary>
    public int RowsPerPattern { get; set; } = 64;
    /// <summary>The chips, in track order.</summary>
    public List<SongChip> Chips { get; } = [];
    /// <summary>The instruments (a cell's instrument number is an index here).</summary>
    public List<Instrument> Instruments { get; } = [];
    /// <summary>The patterns.</summary>
    public List<Pattern> Patterns { get; } = [];
    /// <summary>The pattern numbers in play order.</summary>
    public List<int> Order { get; } = [];
    /// <summary>The order entry the song goes back to at its end.</summary>
    public int LoopOrder { get; set; }

    /// <summary>Tracks across every chip.</summary>
    public int TrackCount => Chips.Sum(c => c.Tracks);

    /// <summary>The chip and the chip's own track number of song track <paramref name="track"/>.</summary>
    public (int Chip, int Track) Locate(int track)
    {
        for (int c = 0; c < Chips.Count; c++)
        {
            if (track < Chips[c].Tracks) return (c, track);
            track -= Chips[c].Tracks;
        }
        throw new ArgumentOutOfRangeException(nameof(track));
    }

    /// <summary>The first song track of chip <paramref name="chip"/>.</summary>
    public int FirstTrack(int chip) => Chips.Take(chip).Sum(c => c.Tracks);

    /// <summary>Adds a chip at the end, with empty tracks in every pattern.</summary>
    public SongChip AddChip(ChipKind kind, int variant = 0)
    {
        if (Chips.Count >= MaxChips) throw new InvalidOperationException($"A song has at most {MaxChips} chips.");
        var c = new SongChip(kind, variant);
        Chips.Add(c);
        foreach (var p in Patterns) p.AddTracks(c.Tracks);
        return c;
    }

    /// <summary>Removes chip <paramref name="chip"/> and its tracks.</summary>
    public void RemoveChip(int chip)
    {
        int first = FirstTrack(chip), n = Chips[chip].Tracks;
        Chips.RemoveAt(chip);
        foreach (var p in Patterns) p.RemoveTracks(first, n);
    }

    /// <summary>A new empty pattern of <see cref="RowsPerPattern"/> rows; returns its number.</summary>
    public int AddPattern(int rows = 0)
    {
        if (Patterns.Count >= MaxPatterns) throw new InvalidOperationException($"A song has at most {MaxPatterns} patterns.");
        Patterns.Add(new Pattern(rows > 0 ? rows : RowsPerPattern, TrackCount));
        return Patterns.Count - 1;
    }

    /// <summary>The instrument numbered <paramref name="index"/>, or null.</summary>
    public Instrument? InstrumentAt(int index) => index >= 0 && index < Instruments.Count ? Instruments[index] : null;

    /// <summary>A song with one chip, one instrument for it and one empty pattern in the order.</summary>
    public static Song New(ChipKind kind, int variant = 0)
    {
        var s = new Song();
        s.AddChip(kind, variant);
        s.Instruments.Add(Instrument.Default(kind));
        s.Order.Add(s.AddPattern());
        return s;
    }

    /// <summary>The song's length in ticks once through the order (Bxx / Dxx jumps followed, each order entry at most once).</summary>
    public long LengthTicks()
    {
        long ticks = 0;
        int speed = Math.Max(1, Speed);
        var seen = new HashSet<int>();
        int o = 0;
        while (o >= 0 && o < Order.Count && seen.Add(o))
        {
            var p = PatternAt(o);
            int next = o + 1, startRow = 0;
            for (int row = startRow; p != null && row < p.Rows; row++)
            {
                int jump = -1, brk = -1;
                for (int t = 0; t < p.Tracks; t++)
                {
                    var cell = p[t, row];
                    switch (cell.Effect)
                    {
                        case 'F' when cell.Param > 0: speed = cell.Param; break;
                        case 'B': jump = cell.Param; break;
                        case 'D': brk = cell.Param; break;
                    }
                }
                ticks += speed;
                if (jump >= 0 || brk >= 0) { next = jump >= 0 ? jump : o + 1; break; }
            }
            o = next;
        }
        return ticks;
    }

    /// <summary>The pattern order entry <paramref name="order"/> plays, or null when it names none.</summary>
    public Pattern? PatternAt(int order) =>
        order >= 0 && order < Order.Count && Order[order] >= 0 && Order[order] < Patterns.Count ? Patterns[Order[order]] : null;
}
