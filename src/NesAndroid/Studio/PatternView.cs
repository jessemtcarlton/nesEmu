using System.Globalization;
using Android.Content;
using Android.Graphics;
using Android.Views;
using MusicCore.Studio;

namespace NesAndroid.Studio;

/// <summary>
/// The phone's pattern grid: the rows down the screen, as many of the song's tracks across as fit (the cursor's track kept in
/// view), each cell "C-4 01 F A04". Tap a cell's part to put the cursor there; drag up and down to scroll, sideways to see other
/// tracks; a track's name at the top shows its chip and mute (tap the name to mute the track). The playing row is lit.
/// </summary>
public sealed class PatternView : View
{
    readonly StudioCursor _cursor;
    readonly object _lock;
    readonly Paint _text = new() { AntiAlias = true };
    readonly Paint _fill = new();
    readonly float _d, _lineH, _charW;
    const int CellChars = 13;
    static readonly int[] ColumnStart = [0, 4, 7, 9, 10];
    static readonly int[] ColumnWidth = [3, 2, 1, 1, 2];
    float _downX, _downY, _accumY, _accumX;
    bool _moved;
    int _top;

    /// <summary>The row the player is on (-1: not playing this pattern).</summary>
    public int PlayRow { get; set; } = -1;

    /// <summary>Raised after a tap moved the cursor or a track's mute changed (UI thread).</summary>
    public event Action? Changed;

    /// <param name="c">The activity.</param>
    /// <param name="cursor">The cursor and song.</param>
    /// <param name="gate">The lock the player renders under (a mute is changed under it).</param>
    public PatternView(Context c, StudioCursor cursor, object gate) : base(c)
    {
        _cursor = cursor;
        _lock = gate;
        _d = c.Resources!.DisplayMetrics!.Density;
        _text.SetTypeface(Typeface.Monospace);
        _text.TextSize = 13f * _d;
        _lineH = _text.FontSpacing + 6 * _d; // a row a finger can hit
        _charW = Math.Max(1f, _text.MeasureText("0"));
        SetBackgroundColor(Color.Rgb(0x14, 0x16, 0x1E));
        Focusable = true;
    }

    float RowNumberWidth => _charW * 3;
    float TrackWidth => _charW * (CellChars + 1);

    /// <summary>Tracks that fit across.</summary>
    public int VisibleTracks => Math.Max(1, (int)((Width - RowNumberWidth) / TrackWidth));

    int VisibleRows => Math.Max(1, (int)((Height - _lineH) / _lineH));

    /// <summary>Keeps the cursor's row in view, or while the song plays the player's row.</summary>
    void FitRows()
    {
        int vis = VisibleRows;
        int keep = PlayRow >= 0 ? PlayRow : _cursor.Row;
        if (keep < _top) _top = keep;
        else if (keep >= _top + vis) _top = keep - vis + 1;
        _top = Math.Clamp(_top, 0, Math.Max(0, _cursor.Rows - vis));
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        var song = _cursor.Song;
        if (!_cursor.CanEdit) return;
        FitRows();
        int first = _cursor.FitTracks(VisibleTracks), vis = VisibleTracks;
        float x0 = RowNumberWidth;
        // track names
        _fill.Color = Color.Rgb(0x22, 0x26, 0x32);
        canvas.DrawRect(0, 0, Width, _lineH, _fill);
        for (int t = first; t < Math.Min(song.TrackCount, first + vis); t++)
        {
            var (chip, track) = song.Locate(t);
            var sc = song.Chips[chip];
            bool muted = sc.Muted || (track < sc.TrackMuted.Length && sc.TrackMuted[track]);
            string name = ChipDriver.Layout(sc.Kind, sc.Variant)[track].Name;
            _text.Color = muted ? UiUtil.Dim : (chip % 2 == 0 ? UiUtil.Accent : UiUtil.Good);
            canvas.DrawText(Fit((muted ? "× " : "") + name, CellChars), x0 + (t - first) * TrackWidth + _charW / 2, _lineH - 8 * _d, _text);
        }
        var pattern = song.Patterns[_cursor.Pattern];
        for (int r = _top, i = 0; r < pattern.Rows && i < VisibleRows; r++, i++)
        {
            float y = _lineH * (i + 1);
            if (r == PlayRow) { _fill.Color = Color.Rgb(0x2E, 0x4A, 0x2E); canvas.DrawRect(0, y, Width, y + _lineH, _fill); }
            else if (r % 4 == 0) { _fill.Color = Color.Rgb(0x1C, 0x1F, 0x29); canvas.DrawRect(0, y, Width, y + _lineH, _fill); }
            if (r == _cursor.Row) { _fill.Color = Color.Rgb(0x30, 0x36, 0x48); canvas.DrawRect(0, y, Width, y + _lineH, _fill); }
            _text.Color = UiUtil.Dim;
            canvas.DrawText(r.ToString("X2", CultureInfo.InvariantCulture), 2 * _d, y + _lineH - 8 * _d, _text);
            for (int t = first; t < Math.Min(song.TrackCount, first + vis); t++)
            {
                float x = x0 + (t - first) * TrackWidth + _charW / 2;
                if (r == _cursor.Row && t == _cursor.Track)
                {
                    int col = _cursor.Column;
                    _fill.Color = UiUtil.Accent;
                    _fill.Alpha = 110;
                    canvas.DrawRect(x + ColumnStart[col] * _charW, y + 2 * _d, x + (ColumnStart[col] + ColumnWidth[col]) * _charW, y + _lineH - 2 * _d, _fill);
                    _fill.Alpha = 255;
                }
                var cell = pattern[t, r];
                _text.Color = cell.IsEmpty ? Color.Rgb(0x50, 0x56, 0x66) : UiUtil.Fg;
                canvas.DrawText(cell.ToString(), x, y + _lineH - 8 * _d, _text);
            }
        }
    }

    static string Fit(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                _downX = e.GetX(); _downY = e.GetY(); _accumX = _accumY = 0; _moved = false;
                Parent?.RequestDisallowInterceptTouchEvent(true);
                return true;
            case MotionEventActions.Move:
            {
                float dx = e.GetX() - _downX, dy = e.GetY() - _downY;
                if (Math.Abs(dx) > 10 * _d || Math.Abs(dy) > 10 * _d) _moved = true;
                if (!_moved) return true;
                _accumY += dy; _accumX += dx;
                _downX = e.GetX(); _downY = e.GetY();
                int rows = (int)(_accumY / _lineH), tracks = (int)(_accumX / TrackWidth);
                if (rows != 0) { _accumY -= rows * _lineH; _top = Math.Max(0, _top - rows); _cursor.Place(Math.Clamp(_cursor.Row, _top, _top + VisibleRows - 1), _cursor.Track, _cursor.Column); }
                if (tracks != 0) { _accumX -= tracks * TrackWidth; _cursor.Place(_cursor.Row, _cursor.Track - tracks, _cursor.Column); }
                if (rows != 0 || tracks != 0) { Invalidate(); Changed?.Invoke(); }
                return true;
            }
            case MotionEventActions.Up:
                if (!_moved) Tap(e.GetX(), e.GetY());
                return true;
        }
        return base.OnTouchEvent(e);
    }

    void Tap(float x, float y)
    {
        if (!_cursor.CanEdit) return;
        int t = _cursor.FirstTrack + (int)((x - RowNumberWidth) / TrackWidth);
        if (x < RowNumberWidth || t >= _cursor.Song.TrackCount) return;
        if (y < _lineH)
        {
            // the track's name: its mute
            var (chip, track) = _cursor.Song.Locate(t);
            var sc = _cursor.Song.Chips[chip];
            lock (_lock) if (track < sc.TrackMuted.Length) sc.TrackMuted[track] = !sc.TrackMuted[track];
            Invalidate();
            Changed?.Invoke();
            return;
        }
        int row = _top + (int)((y - _lineH) / _lineH);
        int inCell = (int)((x - RowNumberWidth - (t - _cursor.FirstTrack) * TrackWidth - _charW / 2) / _charW);
        int col = 0;
        for (int c = StudioEdit.Columns - 1; c >= 0; c--) if (inCell >= ColumnStart[c]) { col = c; break; }
        _cursor.Place(row, t, col);
        Invalidate();
        Changed?.Invoke();
    }
}
