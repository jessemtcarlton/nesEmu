using MusicCore.Studio;

namespace NesAndroid.Studio;

/// <summary>
/// The phone pattern editor's cursor and entry pad, without the views (the NesTest androidtoolstest drives it): which pattern, row,
/// track and column the cursor is on, which tracks fit on the screen, and what each pad key does to the cell under the cursor
/// (MusicCore's <see cref="StudioEdit"/> makes the change). The caller holds the lock the player renders under while it edits.
/// </summary>
public sealed class StudioCursor
{
    Song _song;

    /// <param name="song">The song edited.</param>
    public StudioCursor(Song song)
    {
        ArgumentNullException.ThrowIfNull(song);
        _song = song;
    }

    /// <summary>The song edited; setting another puts the cursor at its start.</summary>
    public Song Song
    {
        get => _song;
        set { ArgumentNullException.ThrowIfNull(value); _song = value; Pattern = Row = Track = Column = FirstTrack = 0; }
    }

    /// <summary>The pattern shown (an index into <see cref="Song.Patterns"/>).</summary>
    public int Pattern { get; private set; }
    /// <summary>The cursor's row, track (across all chips) and column (0 note, 1 instrument, 2 volume, 3 effect, 4 parameter).</summary>
    public int Row { get; private set; }
    public int Track { get; private set; }
    public int Column { get; private set; }
    /// <summary>The first track on the screen.</summary>
    public int FirstTrack { get; private set; }
    /// <summary>Octave the note keys play in (0-7).</summary>
    public int Octave { get; set; } = 3;
    /// <summary>Rows the cursor moves down after an entry (0-16).</summary>
    public int Step { get; set; } = 1;
    /// <summary>The instrument a note is entered with.</summary>
    public int Instrument { get; set; }

    /// <summary>Rows of the pattern shown.</summary>
    public int Rows => _song.Patterns.Count > 0 ? _song.Patterns[Pattern].Rows : 0;

    /// <summary>True when the song has a cell to edit.</summary>
    public bool CanEdit => _song.Patterns.Count > 0 && _song.TrackCount > 0;

    /// <summary>Shows pattern <paramref name="pattern"/> (clamped); the row stays where it can.</summary>
    public void ShowPattern(int pattern)
    {
        Pattern = Math.Clamp(pattern, 0, Math.Max(0, _song.Patterns.Count - 1));
        Row = Math.Clamp(Row, 0, Math.Max(0, Rows - 1));
    }

    /// <summary>Puts the cursor on a cell (from a tap), clamped to the pattern.</summary>
    public void Place(int row, int track, int column)
    {
        if (!CanEdit) return;
        Row = Math.Clamp(row, 0, Rows - 1);
        Track = Math.Clamp(track, 0, _song.TrackCount - 1);
        Column = Math.Clamp(column, 0, StudioEdit.Columns - 1);
    }

    /// <summary>Moves the cursor by rows (wrapping round the pattern, as a tracker does).</summary>
    public void MoveRows(int rows)
    {
        if (!CanEdit) return;
        int n = Rows;
        Row = ((Row + rows) % n + n) % n;
    }

    /// <summary>Moves the cursor by columns, on to the next track's at the edge (clamped at the first and last).</summary>
    public void MoveColumns(int columns)
    {
        if (!CanEdit) return;
        int c = Math.Clamp(Track * StudioEdit.Columns + Column + columns, 0, _song.TrackCount * StudioEdit.Columns - 1);
        Track = c / StudioEdit.Columns;
        Column = c % StudioEdit.Columns;
    }

    /// <summary>Keeps the cursor's track among the <paramref name="visible"/> tracks on the screen; returns the first one shown.</summary>
    public int FitTracks(int visible)
    {
        visible = Math.Max(1, visible);
        int max = Math.Max(0, _song.TrackCount - visible);
        if (Track < FirstTrack) FirstTrack = Track;
        else if (Track >= FirstTrack + visible) FirstTrack = Track - visible + 1;
        FirstTrack = Math.Clamp(FirstTrack, 0, max);
        return FirstTrack;
    }

    /// <summary>The cell under the cursor.</summary>
    public Cell Current => CanEdit ? _song.Patterns[Pattern][Track, Row] : Cell.Empty;

    void Set(Cell c, bool advance)
    {
        _song.Patterns[Pattern][Track, Row] = c;
        if (advance && Step > 0) MoveRows(Step);
    }

    /// <summary>A note key: semitone 0-23 above C of <see cref="Octave"/>, with <see cref="Instrument"/>; the cursor goes to the
    /// note column and on by <see cref="Step"/>. False when the note is out of range.</summary>
    public bool NoteKey(int semitone)
    {
        if (!CanEdit) return false;
        byte note = StudioEdit.Note(Octave, semitone);
        if (note == 0) return false;
        Column = 0;
        Set(StudioEdit.WithNote(Current, note, Math.Min(Instrument, _song.Instruments.Count - 1)), advance: true);
        return true;
    }

    /// <summary>The note-off key (releases the note playing).</summary>
    public void OffKey()
    {
        if (!CanEdit) return;
        Column = 0;
        Set(Current with { Note = Cell.Off }, advance: true);
    }

    /// <summary>The delete key: the column under the cursor emptied (the note column: the whole cell).</summary>
    public void DeleteKey()
    {
        if (!CanEdit) return;
        Set(StudioEdit.Clear(Current, Column), advance: true);
    }

    /// <summary>A hex key (0-15) in the instrument, volume, effect or parameter column; the volume and effect columns move on by the
    /// step, the two-digit ones stay for the second digit. False in the note column.</summary>
    public bool HexKey(int digit)
    {
        if (!CanEdit || Column == 0 || digit is < 0 or > 15) return false;
        Set(StudioEdit.Digit(Current, Column, digit, _song.Instruments.Count), advance: Column is 2 or 3);
        return true;
    }
}
