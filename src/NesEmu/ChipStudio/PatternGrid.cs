using System.Globalization;
using MusicCore.Studio;

namespace NesEmu.ChipStudio;

/// <summary>
/// The chip studio's pattern editor: rows down, the song's tracks across (each chip's channels side by side), a cell as note,
/// instrument, volume, effect and its parameter. Keys: the two piano rows (Z S X D C V G B H N J M, and Q 2 W 3 E R 5 T 6 Y 7 U
/// an octave up) enter notes at <see cref="Octave"/> with <see cref="Instrument"/>; minus enters a note off; hex digits fill the
/// other columns; Delete clears; arrows, Tab, Page Up / Down, Home and End move. Clicking a track's name mutes it.
/// </summary>
sealed class PatternGrid : Control
{
    const int Columns = 5; // note, instrument, volume, effect, parameter
    const string Piano = "ZSXDCVGBHNJM";
    const string PianoHigh = "Q2W3ER5T6Y7U";
    static readonly int[] ColumnChars = [3, 2, 1, 1, 2];
    static readonly int[] ColumnStart = [0, 4, 7, 9, 10];
    const int CellChars = 13;

    Song _song = new();
    int _pattern, _row, _track, _col, _top, _left;
    int _cw = 8, _ch = 16, _rowNumW = 32;
    readonly Font _mono = new("Consolas", 10f);

    /// <summary>An empty grid.</summary>
    public PatternGrid()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.UserMouse, true);
        TabStop = true;
        BackColor = Color.FromArgb(0x16, 0x1A, 0x22);
        ForeColor = Color.FromArgb(0xD8, 0xDC, 0xE4);
    }

    /// <summary>The song edited.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Song Song { get => _song; set { _song = value; _pattern = 0; _row = _track = _col = _top = _left = 0; Invalidate(); } }
    /// <summary>The pattern shown (an index into the song's patterns).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int PatternIndex { get => _pattern; set { _pattern = Math.Clamp(value, 0, Math.Max(0, _song.Patterns.Count - 1)); _row = Math.Min(_row, Rows - 1); Invalidate(); } }
    /// <summary>The octave the piano keys play (0-7).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Octave { get; set; } = 3;
    /// <summary>The instrument a note entered takes.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Instrument { get; set; }
    /// <summary>Rows the cursor moves after an entry.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Step { get; set; } = 1;
    /// <summary>The row playing (-1: none), drawn highlighted.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int PlayRow { get; set; } = -1;
    /// <summary>The cursor's row and track.</summary>
    public (int Row, int Track) Caret => (_row, _track);
    /// <summary>Told after every change to the song's cells.</summary>
    public event Action? Edited;
    /// <summary>Told when a track's mute is clicked.</summary>
    public event Action? MutesChanged;

    int Rows => _song.Patterns.Count > 0 ? _song.Patterns[_pattern].Rows : 0;

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing) _mono.Dispose();
        base.Dispose(disposing);
    }

    /// <inheritdoc/>
    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right or Keys.Tab || base.IsInputKey(keyData);

    /// <inheritdoc/>
    protected override void OnMouseDown(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        Focus();
        int x = e.X - _rowNumW;
        if (x < 0) return;
        int t = _left + x / (_cw * (CellChars + 1));
        if (t >= _song.TrackCount) return;
        if (e.Y < _ch * 2)
        {
            var (chip, k) = _song.Locate(t);
            _song.Chips[chip].TrackMuted[k] = !_song.Chips[chip].TrackMuted[k];
            MutesChanged?.Invoke();
            Invalidate();
            return;
        }
        _track = t;
        int inCell = x % (_cw * (CellChars + 1)) / _cw;
        _col = 0;
        for (int c = Columns - 1; c >= 0; c--) if (inCell >= ColumnStart[c]) { _col = c; break; }
        _row = Math.Clamp(_top + (e.Y - _ch * 2) / _ch, 0, Math.Max(0, Rows - 1));
        Invalidate();
    }

    /// <inheritdoc/>
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        MoveCursor(e.Delta > 0 ? -4 : 4, 0);
        base.OnMouseWheel(e);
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
        Invalidate();
    }

    /// <inheritdoc/>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (_song.Patterns.Count == 0 || _song.TrackCount == 0) return;
        switch (e.KeyCode)
        {
            case Keys.Up: MoveCursor(-1, 0); e.Handled = true; return;
            case Keys.Down: MoveCursor(1, 0); e.Handled = true; return;
            case Keys.Left: MoveCursor(0, -1); e.Handled = true; return;
            case Keys.Right: MoveCursor(0, 1); e.Handled = true; return;
            case Keys.Tab: MoveCursor(0, e.Shift ? -Columns : Columns); e.Handled = true; return;
            case Keys.PageUp: MoveCursor(-16, 0); e.Handled = true; return;
            case Keys.PageDown: MoveCursor(16, 0); e.Handled = true; return;
            case Keys.Home: _row = 0; Invalidate(); e.Handled = true; return;
            case Keys.End: _row = Rows - 1; Invalidate(); e.Handled = true; return;
            case Keys.Delete:
                Set(_col == 0 ? Cell.Empty : Clear(Get(), _col));
                e.Handled = true;
                return;
        }
        if (e.Control || e.Alt) return;
        if (_col == 0)
        {
            if (e.KeyCode == Keys.OemMinus) { Set(new Cell(Cell.Off)); e.Handled = true; return; }
            char k = (char)e.KeyValue;
            int at = Piano.IndexOf(k, StringComparison.Ordinal), up = PianoHigh.IndexOf(k, StringComparison.Ordinal);
            int semis = at >= 0 ? at : up >= 0 ? 12 + up : -1;
            if (semis < 0) return;
            int note = Octave * 12 + semis + 1;
            if (note is < 1 or > 96) return;
            var old = Get();
            Set(old with { Note = (byte)note, Instrument = (short)Instrument });
            e.Handled = true;
            return;
        }
        int digit = e.KeyCode is >= Keys.D0 and <= Keys.D9 ? e.KeyCode - Keys.D0
            : e.KeyCode is >= Keys.NumPad0 and <= Keys.NumPad9 ? e.KeyCode - Keys.NumPad0
            : e.KeyCode is >= Keys.A and <= Keys.F ? 10 + (e.KeyCode - Keys.A) : -1;
        if (digit < 0) return;
        var c = Get();
        c = _col switch
        {
            1 => c with { Instrument = (short)((Math.Max(0, (int)c.Instrument) & 0xF) << 4 | digit) },
            2 => c with { Volume = (sbyte)digit },
            3 => c with { Effect = digit < 10 ? (char)('0' + digit) : (char)('A' + digit - 10) },
            _ => c with { Param = (byte)(c.Param << 4 | digit) },
        };
        if (c.Instrument >= _song.Instruments.Count) c = c with { Instrument = (short)(_song.Instruments.Count - 1) };
        Set(c, advance: _col is 2 or 3);
        e.Handled = true;
    }

    static Cell Clear(Cell c, int col) => col switch
    {
        1 => c with { Instrument = -1 },
        2 => c with { Volume = -1 },
        _ => c with { Effect = '\0', Param = 0 },
    };

    Cell Get() => _song.Patterns[_pattern][_track, _row];

    void Set(Cell c, bool advance = true)
    {
        _song.Patterns[_pattern][_track, _row] = c;
        if (advance) MoveCursor(Step, 0);
        Edited?.Invoke();
        Invalidate();
    }

    /// <inheritdoc/>
    protected override void OnPaint(PaintEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        var g = e.Graphics;
        g.Clear(BackColor);
        var size = TextRenderer.MeasureText(g, "0000000000", _mono, Size.Empty, TextFormatFlags.NoPadding);
        _cw = Math.Max(6, size.Width / 10);
        _ch = size.Height + 2;
        _rowNumW = _cw * 4;
        int visibleRows = Math.Max(1, (Height - _ch * 2) / _ch);
        int trackW = _cw * (CellChars + 1);
        int visibleTracks = Math.Max(1, (Width - _rowNumW) / trackW);
        if (_row < _top) _top = _row;
        if (_row >= _top + visibleRows) _top = _row - visibleRows + 1;
        if (_track < _left) _left = _track;
        if (_track >= _left + visibleTracks) _left = _track - visibleTracks + 1;
        var dim = Color.FromArgb(0x70, 0x78, 0x88);
        using var beat = new SolidBrush(Color.FromArgb(0x20, 0x26, 0x32));
        using var play = new SolidBrush(Color.FromArgb(0x3A, 0x30, 0x18));
        using var cursor = new SolidBrush(Color.FromArgb(0x30, 0x50, 0x90));
        using var line = new Pen(Color.FromArgb(0x30, 0x38, 0x48));
        for (int t = _left; t < _song.TrackCount && t < _left + visibleTracks; t++)
        {
            int x = _rowNumW + (t - _left) * trackW;
            var (chip, k) = _song.Locate(t);
            var sc = _song.Chips[chip];
            bool muted = sc.TrackMuted[k];
            TextRenderer.DrawText(g, sc.Name, Font, new Point(x, 0), k == 0 ? ForeColor : dim, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, (muted ? "(muted) " : "") + ChipDriver.Layout(sc.Kind, sc.Variant)[k].Name, Font, new Point(x, _ch), muted ? Color.IndianRed : ForeColor, TextFormatFlags.NoPadding);
            g.DrawLine(line, x - 3, 0, x - 3, Height);
        }
        if (_song.Patterns.Count == 0) return;
        var pat = _song.Patterns[_pattern];
        for (int i = 0; i < visibleRows && _top + i < pat.Rows; i++)
        {
            int r = _top + i, y = _ch * 2 + i * _ch;
            if (r == PlayRow) g.FillRectangle(play, 0, y, Width, _ch);
            else if (r % 4 == 0) g.FillRectangle(beat, 0, y, Width, _ch);
            TextRenderer.DrawText(g, r.ToString("X2", CultureInfo.InvariantCulture), _mono, new Point(2, y), dim, TextFormatFlags.NoPadding);
            for (int t = _left; t < _song.TrackCount && t < _left + visibleTracks; t++)
            {
                int x = _rowNumW + (t - _left) * trackW;
                if (r == _row && t == _track && Focused)
                    g.FillRectangle(cursor, x + ColumnStart[_col] * _cw, y, ColumnChars[_col] * _cw, _ch);
                var c = pat[t, r];
                TextRenderer.DrawText(g, c.ToString(), _mono, new Point(x, y), c.IsEmpty ? dim : ForeColor, TextFormatFlags.NoPadding);
            }
        }
    }

    /// <inheritdoc/>
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    /// <inheritdoc/>
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
}
