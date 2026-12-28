using System.Globalization;
using NesCore.ChipStudio;
using NesCore.Nsf;

namespace MusicCore.Studio;

/// <summary>The order list's edits (the chip studio's buttons beside the order).</summary>
public enum OrderEdit
{
    /// <summary>A new empty pattern at the end of the order.</summary>
    New,
    /// <summary>The selected entry's pattern again, after it.</summary>
    Repeat,
    /// <summary>A copy of the selected entry's pattern, after it.</summary>
    Copy,
    /// <summary>The entry out of the order (the pattern is kept).</summary>
    Remove,
    /// <summary>The entry one earlier.</summary>
    Up,
    /// <summary>The entry one later.</summary>
    Down,
    /// <summary>The song loops back to this entry.</summary>
    LoopHere,
    /// <summary>The entry plays the next pattern.</summary>
    NextPattern,
    /// <summary>The entry plays the previous pattern.</summary>
    PreviousPattern,
}

/// <summary>
/// The chip studio's edits that are not about a window, shared by the desktop studio (<c>ChipStudioForm</c>) and the Android one:
/// the chips offered, the order list's edits, a cell column's entry and clearing, number lists typed for envelopes and waves, and
/// file names made from a title. The caller holds the lock the player renders under while an edit changes the song.
/// </summary>
public static class StudioEdit
{
    /// <summary>The chips the studio offers, with the variants worth naming.</summary>
    public static readonly (ChipKind Kind, int Variant)[] Offered =
    [
        (ChipKind.Apu2A03, 0), (ChipKind.Apu2A03, (int)NsfChips.Vrc6), (ChipKind.Apu2A03, (int)NsfChips.Mmc5), (ChipKind.Apu2A03, (int)NsfChips.N163),
        (ChipKind.Apu2A03, (int)NsfChips.Sunsoft5B), (ChipKind.Apu2A03, (int)NsfChips.Fds), (ChipKind.GbApu, 0), (ChipKind.Sn76489, 0),
        (ChipKind.Ym2612, 0), (ChipKind.HuC6280, 0), (ChipKind.SDsp, 0), (ChipKind.Ay8910, 0), (ChipKind.Sid, 0), (ChipKind.Sid, 1),
        (ChipKind.Pokey, 0), (ChipKind.Pokey, 2),
    ];

    /// <summary>Columns of a cell: note, instrument, volume, effect, parameter.</summary>
    public const int Columns = 5;

    /// <summary>Applies an order edit at entry <paramref name="selected"/>; returns the entry to select after it. Throws
    /// <see cref="InvalidOperationException"/> when the song is full.</summary>
    public static int Order(Song song, OrderEdit edit, int selected)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (song.Order.Count == 0) song.Order.Add(0);
        int i = Math.Clamp(selected, 0, song.Order.Count - 1);
        int r;
        switch (edit)
        {
            case OrderEdit.New:
                Room(song, pattern: true);
                song.Order.Add(song.AddPattern());
                r = song.Order.Count - 1;
                break;
            case OrderEdit.Repeat:
                Room(song, pattern: false);
                song.Order.Insert(i + 1, song.Order[i]);
                r = i + 1;
                break;
            case OrderEdit.Copy:
            {
                Room(song, pattern: true);
                int from = song.Order[i];
                int p = song.AddPattern(song.Patterns[from].Rows);
                for (int t = 0; t < song.TrackCount; t++)
                    for (int row = 0; row < song.Patterns[from].Rows; row++) song.Patterns[p][t, row] = song.Patterns[from][t, row];
                song.Order.Insert(i + 1, p);
                r = i + 1;
                break;
            }
            case OrderEdit.Remove:
                if (song.Order.Count > 1) song.Order.RemoveAt(i);
                r = Math.Min(i, song.Order.Count - 1);
                break;
            case OrderEdit.Up:
                if (i > 0) (song.Order[i - 1], song.Order[i]) = (song.Order[i], song.Order[i - 1]);
                r = Math.Max(0, i - 1);
                break;
            case OrderEdit.Down:
                if (i < song.Order.Count - 1) (song.Order[i + 1], song.Order[i]) = (song.Order[i], song.Order[i + 1]);
                r = Math.Min(song.Order.Count - 1, i + 1);
                break;
            case OrderEdit.LoopHere:
                song.LoopOrder = i;
                r = i;
                break;
            case OrderEdit.NextPattern:
                song.Order[i] = Math.Min(song.Patterns.Count - 1, song.Order[i] + 1);
                r = i;
                break;
            case OrderEdit.PreviousPattern:
                song.Order[i] = Math.Max(0, song.Order[i] - 1);
                r = i;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(edit));
        }
        song.LoopOrder = Math.Clamp(song.LoopOrder, 0, song.Order.Count - 1);
        return r;
    }

    static void Room(Song song, bool pattern)
    {
        if (song.Order.Count >= Song.MaxOrder) throw new InvalidOperationException($"The order holds {Song.MaxOrder} entries at most.");
        if (pattern && song.Patterns.Count >= Song.MaxPatterns) throw new InvalidOperationException($"A song holds {Song.MaxPatterns} patterns at most.");
    }

    /// <summary>The order list's line for entry <paramref name="index"/>: "03 ↻ pattern 01" (↻ on the loop entry).</summary>
    public static string OrderText(Song song, int index)
    {
        ArgumentNullException.ThrowIfNull(song);
        return string.Create(CultureInfo.InvariantCulture, $"{index:X2}{(index == song.LoopOrder ? " ↻" : "  ")} pattern {song.Order[index]:X2}");
    }

    /// <summary>The note of semitone <paramref name="semitone"/> (0-23) above C of <paramref name="octave"/>, or 0 when it falls
    /// outside C-0 .. B-7.</summary>
    public static byte Note(int octave, int semitone)
    {
        int note = octave * 12 + semitone + 1;
        return note is < 1 or > 96 ? (byte)0 : (byte)note;
    }

    /// <summary>A note played into a cell with the current instrument (the cell's volume and effect stay).</summary>
    public static Cell WithNote(Cell cell, byte note, int instrument) => cell with { Note = note, Instrument = (short)Math.Max(-1, instrument) };

    /// <summary>Column <paramref name="column"/> of a cell emptied (0: the whole cell).</summary>
    public static Cell Clear(Cell cell, int column) => column switch
    {
        0 => Cell.Empty,
        1 => cell with { Instrument = -1 },
        2 => cell with { Volume = -1 },
        _ => cell with { Effect = '\0', Param = 0 },
    };

    /// <summary>A hex digit (0-15) typed into column <paramref name="column"/> (1 instrument, 2 volume, 3 effect, 4 parameter): the
    /// instrument and parameter shift the digit in from the right; the instrument is kept below <paramref name="instruments"/>. A
    /// digit outside 0-15 leaves the cell as it was.</summary>
    public static Cell Digit(Cell cell, int column, int digit, int instruments)
    {
        if (digit is < 0 or > 15) return cell;
        var c = column switch
        {
            1 => cell with { Instrument = (short)((Math.Max(0, (int)cell.Instrument) & 0xF) << 4 | digit) },
            2 => cell with { Volume = (sbyte)digit },
            3 => cell with { Effect = digit < 10 ? (char)('0' + digit) : (char)('A' + digit - 10) },
            4 => cell with { Param = (byte)(cell.Param << 4 | digit) },
            _ => cell,
        };
        if (c.Instrument >= instruments) c = c with { Instrument = (short)(instruments - 1) };
        return c;
    }

    /// <summary>The effect letters a cell takes (Cell's list: arpeggio, slides, vibrato, volume slide, jump, break, speed).</summary>
    public const string EffectLetters = "0124ABDF";

    /// <summary>Numbers typed in a box ("15 12 9", commas and semicolons too): at most <paramref name="count"/>, each clamped to
    /// <paramref name="min"/>..<paramref name="max"/>; words that are not numbers are left out.</summary>
    public static List<int> Numbers(string? text, int min, int max, int count)
    {
        var r = new List<int>();
        if (text == null) return r;
        foreach (var w in text.Split([' ', ',', ';', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
            if (r.Count < count && int.TryParse(w, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) r.Add(Math.Clamp(v, min, max));
        return r;
    }

    /// <summary>A file name made of <paramref name="name"/> without the characters no file system takes; <paramref name="fallback"/>
    /// when nothing is left.</summary>
    public static string SafeName(string? name, string fallback)
    {
        const string bad = "\"*/:<>?\\|";
        var s = new string([.. (name ?? "").Where(c => c >= ' ' && !bad.Contains(c, StringComparison.Ordinal) && !Path.GetInvalidFileNameChars().Contains(c))]).Trim();
        return s.Length > 0 ? s : fallback;
    }

    /// <summary>Adds a chip to the song (with a default instrument for it when the song has none); false with
    /// <paramref name="error"/> when the song is full.</summary>
    public static bool AddChip(Song song, ChipKind kind, int variant, out string? error)
    {
        ArgumentNullException.ThrowIfNull(song);
        error = null;
        if (song.Chips.Count >= Song.MaxChips) { error = $"A song holds {Song.MaxChips} chips at most."; return false; }
        song.AddChip(kind, variant);
        if (!song.Instruments.Any(i => i.Kind == kind) && song.Instruments.Count < Song.MaxInstruments) song.Instruments.Add(Instrument.Default(kind));
        return true;
    }

    /// <summary>A new instrument for the chip of track <paramref name="track"/>; its index, or -1 when the song is full.</summary>
    public static int AddInstrument(Song song, int track)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (song.Instruments.Count >= Song.MaxInstruments || song.Chips.Count == 0) return -1;
        var kind = song.Chips[song.Locate(Math.Clamp(track, 0, song.TrackCount - 1)).Chip].Kind;
        song.Instruments.Add(Instrument.Default(kind));
        return song.Instruments.Count - 1;
    }

    /// <summary>True when an instrument of <paramref name="kind"/> has a wave table the studio edits.</summary>
    public static bool HasWave(ChipKind kind) => kind is ChipKind.Apu2A03 or ChipKind.GbApu or ChipKind.HuC6280 or ChipKind.SDsp;
}
