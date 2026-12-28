using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using MusicCore.Studio;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The chip studio's pattern editor, as the Windows app's PatternGrid: rows down, the song's tracks across (each chip's
/// channels side by side), a cell as note, instrument, volume, effect and its parameter. Keys: the two piano rows (Z S X D C V G
/// B H N J M, and Q 2 W 3 E R 5 T 6 Y 7 U an octave up) enter notes at <see cref="Octave"/> with <see cref="Instrument"/>; minus
/// enters a note off; hex digits fill the other columns; Delete clears; arrows, Tab, Page Up / Down, Home and End move.
/// Clicking a track's name mutes it. The cell edits are MusicCore's StudioEdit, the same as both other studios'.
/// </summary>
sealed class PatternGridView : Control
{
    const int Columns = 5; // note, instrument, volume, effect, parameter
    const string Piano = "ZSXDCVGBHNJM";
    const string PianoHigh = "Q2W3ER5T6Y7U";
    static readonly int[] ColumnChars = [3, 2, 1, 1, 2];
    static readonly int[] ColumnStart = [0, 4, 7, 9, 10];
    const int CellChars = 13;
    const double FontSize = 13;
    static IBrush B(uint c) => new SolidColorBrush(Color.FromUInt32(c));
    static readonly IBrush Back = B(0xFF161A22), Ink = B(0xFFD8DCE4), Dim = B(0xFF707888), BeatB = B(0xFF202632), PlayB = B(0xFF3A3018),
        CursorB = B(0xFF305090), MutedB = B(0xFFCD5C5C);
    static readonly IPen Line = new Pen(B(0xFF303848), 1);

    Song _song = new();
    int _pattern, _row, _track, _col, _top, _left;
    double _cw = 8, _ch = 18;

    public PatternGridView()
    {
        Focusable = true;
        ClipToBounds = true;
    }

    /// <summary>The song edited.</summary>
    public Song Song { get => _song; set { _song = value; _pattern = 0; _row = _track = _col = _top = _left = 0; InvalidateVisual(); } }
    /// <summary>The pattern shown (an index into the song's patterns).</summary>
    public int PatternIndex { get => _pattern; set { _pattern = Math.Clamp(value, 0, Math.Max(0, _song.Patterns.Count - 1)); _row = Math.Min(_row, Math.Max(0, Rows - 1)); InvalidateVisual(); } }
    /// <summary>The octave the piano keys play (0-7).</summary>
    public int Octave { get; set; } = 3;
    /// <summary>The instrument a note entered takes.</summary>
    public int Instrument { get; set; }
    /// <summary>Rows the cursor moves after an entry.</summary>
    public int Step { get; set; } = 1;
    /// <summary>The row playing (-1: none), drawn highlighted.</summary>
    public int PlayRow { get; set; } = -1;
    /// <summary>The cursor's row and track.</summary>
    public (int Row, int Track) Caret => (_row, _track);
    /// <summary>The cursor's column (0 note, 1 instrument, 2 volume, 3 effect, 4 parameter).</summary>
    public int Column => _col;
    /// <summary>Told after every change to the song's cells.</summary>
    public event Action? Edited;
    /// <summary>Told when a track's mute is clicked.</summary>
    public event Action? MutesChanged;

    int Rows => _song.Patterns.Count > 0 ? _song.Patterns[_pattern].Rows : 0;
    double RowNumW => _cw * 4;
    double TrackW => _cw * (CellChars + 1);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        ClickAt(p.X, p.Y);
        e.Handled = true;
    }

    /// <summary>A click at a point: a track's name mutes it, a cell takes the cursor.</summary>
    internal void ClickAt(double px, double py)
    {
        double x = px - RowNumW;
        if (x < 0) return;
        int t = _left + (int)(x / TrackW);
        if (t >= _song.TrackCount) return;
        if (py < _ch * 2)
        {
            var (chip, k) = _song.Locate(t);
            _song.Chips[chip].TrackMuted[k] = !_song.Chips[chip].TrackMuted[k];
            MutesChanged?.Invoke();
            InvalidateVisual();
            return;
        }
        _track = t;
        int inCell = (int)(x % TrackW / _cw);
        _col = 0;
        for (int c = Columns - 1; c >= 0; c--) if (inCell >= ColumnStart[c]) { _col = c; break; }
        _row = Math.Clamp(_top + (int)((py - _ch * 2) / _ch), 0, Math.Max(0, Rows - 1));
        InvalidateVisual();
    }

    /// <summary>Puts the cursor on a cell (the selftest's way).</summary>
    internal void MoveTo(int row, int track, int column)
    {
        _row = row;
        _track = track;
        _col = column;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        MoveCursor(e.Delta.Y > 0 ? -4 : 4, 0);
        e.Handled = true;
    }

    void MoveCursor(int rows, int cols)
    {
        int rowCount = Rows;
        if (rowCount == 0 || _song.TrackCount == 0) return;
        _row = (_row + rows % rowCount + rowCount) % rowCount;
        int c = _track * Columns + _col + cols, total = _song.TrackCount * Columns;
        c = (c % total + total) % total;
        _track = c / Columns;
        _col = c % Columns;
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Key(e.Key, e.KeyModifiers)) e.Handled = true;
    }

    /// <summary>One key as the grid takes it; true when it was used.</summary>
    internal bool Key(Key key, KeyModifiers mods)
    {
        if (_song.Patterns.Count == 0 || _song.TrackCount == 0) return false;
        switch (key)
        {
            case Avalonia.Input.Key.Up: MoveCursor(-1, 0); return true;
            case Avalonia.Input.Key.Down: MoveCursor(1, 0); return true;
            case Avalonia.Input.Key.Left: MoveCursor(0, -1); return true;
            case Avalonia.Input.Key.Right: MoveCursor(0, 1); return true;
            case Avalonia.Input.Key.Tab: MoveCursor(0, (mods & KeyModifiers.Shift) != 0 ? -Columns : Columns); return true;
            case Avalonia.Input.Key.PageUp: MoveCursor(-16, 0); return true;
            case Avalonia.Input.Key.PageDown: MoveCursor(16, 0); return true;
            case Avalonia.Input.Key.Home: _row = 0; InvalidateVisual(); return true;
            case Avalonia.Input.Key.End: _row = Rows - 1; InvalidateVisual(); return true;
            case Avalonia.Input.Key.Delete: Set(StudioEdit.Clear(Get(), _col)); return true;
        }
        if ((mods & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta)) != 0) return false;
        char k = key is >= Avalonia.Input.Key.A and <= Avalonia.Input.Key.Z ? (char)('A' + (key - Avalonia.Input.Key.A))
            : key is >= Avalonia.Input.Key.D0 and <= Avalonia.Input.Key.D9 ? (char)('0' + (key - Avalonia.Input.Key.D0)) : '\0';
        if (_col == 0)
        {
            if (key is Avalonia.Input.Key.OemMinus or Avalonia.Input.Key.Subtract) { Set(new Cell(Cell.Off)); return true; }
            int at = Piano.IndexOf(k, StringComparison.Ordinal), up = PianoHigh.IndexOf(k, StringComparison.Ordinal);
            int semis = k == '\0' ? -1 : at >= 0 ? at : up >= 0 ? 12 + up : -1;
            if (semis < 0) return false;
            byte note = StudioEdit.Note(Octave, semis);
            if (note == 0) return false;
            Set(StudioEdit.WithNote(Get(), note, Instrument));
            return true;
        }
        int digit = k is >= '0' and <= '9' ? k - '0'
            : key is >= Avalonia.Input.Key.NumPad0 and <= Avalonia.Input.Key.NumPad9 ? key - Avalonia.Input.Key.NumPad0
            : k is >= 'A' and <= 'F' ? 10 + (k - 'A') : -1;
        if (digit < 0) return false;
        Set(StudioEdit.Digit(Get(), _col, digit, _song.Instruments.Count), advance: _col is 2 or 3);
        return true;
    }

    Cell Get() => _song.Patterns[_pattern][_track, _row];

    void Set(Cell c, bool advance = true)
    {
        _song.Patterns[_pattern][_track, _row] = c;
        if (advance) MoveCursor(Step, 0);
        Edited?.Invoke();
        InvalidateVisual();
    }

    static FormattedText T(string s, IBrush b, double size = FontSize) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, DisasmView.Mono, size, b);

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var b = Bounds;
        context.FillRectangle(Back, new Rect(0, 0, b.Width, b.Height));
        var probe = T("0000000000", Ink);
        _cw = Math.Max(6, probe.Width / 10);
        _ch = probe.Height + 2;
        int visibleRows = Math.Max(1, (int)((b.Height - _ch * 2) / _ch));
        int visibleTracks = Math.Max(1, (int)((b.Width - RowNumW) / TrackW));
        if (_row < _top) _top = _row;
        if (_row >= _top + visibleRows) _top = _row - visibleRows + 1;
        if (_track < _left) _left = _track;
        if (_track >= _left + visibleTracks) _left = _track - visibleTracks + 1;
        for (int t = _left; t < _song.TrackCount && t < _left + visibleTracks; t++)
        {
            double x = RowNumW + (t - _left) * TrackW;
            var (chip, k) = _song.Locate(t);
            var sc = _song.Chips[chip];
            bool muted = sc.TrackMuted[k];
            context.DrawText(T(sc.Name, k == 0 ? Ink : Dim, 12), new Point(x, 0));
            context.DrawText(T((muted ? "(muted) " : "") + ChipDriver.Layout(sc.Kind, sc.Variant)[k].Name, muted ? MutedB : Ink, 12), new Point(x, _ch));
            context.DrawLine(Line, new Point(x - 3, 0), new Point(x - 3, b.Height));
        }
        if (_song.Patterns.Count == 0) return;
        var pat = _song.Patterns[_pattern];
        for (int i = 0; i < visibleRows && _top + i < pat.Rows; i++)
        {
            int r = _top + i;
            double y = _ch * 2 + i * _ch;
            if (r == PlayRow) context.FillRectangle(PlayB, new Rect(0, y, b.Width, _ch));
            else if (r % 4 == 0) context.FillRectangle(BeatB, new Rect(0, y, b.Width, _ch));
            context.DrawText(T(r.ToString("X2", CultureInfo.InvariantCulture), Dim), new Point(2, y));
            for (int t = _left; t < _song.TrackCount && t < _left + visibleTracks; t++)
            {
                double x = RowNumW + (t - _left) * TrackW;
                if (r == _row && t == _track && IsFocused) context.FillRectangle(CursorB, new Rect(x + ColumnStart[_col] * _cw, y, ColumnChars[_col] * _cw, _ch));
                var c = pat[t, r];
                context.DrawText(T(c.ToString(), c.IsEmpty ? Dim : Ink), new Point(x, y));
            }
        }
    }

    protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); InvalidateVisual(); }
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }
}
