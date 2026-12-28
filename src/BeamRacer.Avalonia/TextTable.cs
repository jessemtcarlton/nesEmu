using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// A drawn table for the tool windows: a header, columns of text read from callbacks (so a list of a hundred thousand RAM
/// search results or live values costs only the rows shown), an optional tick column, selection with the mouse (Ctrl and Shift
/// add) and the keys, a scroll bar, double-click / Enter to act on the selected rows and Delete to remove them. Each column's
/// tip shows over its header.
/// </summary>
sealed class TextTable : Control
{
    const double RowHeight = 20, HeaderHeight = 22, BarWidth = 12, TickWidth = 32;
    static readonly Typeface Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
    static readonly IBrush Ink = new SolidColorBrush(Color.FromUInt32(Brand.Ink));
    static readonly IBrush Dim = new SolidColorBrush(Color.FromUInt32(Brand.Dim));
    static readonly IBrush Back = new SolidColorBrush(Color.FromUInt32(Brand.Void));
    static readonly IBrush HeaderBack = new SolidColorBrush(Color.FromUInt32(Brand.Night));
    static readonly IBrush Selected = new SolidColorBrush(Color.FromArgb(0x70, 0x2B, 0x8C, 0xC4));
    static readonly IPen Grid = new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1);

    readonly (string Header, double Width, string Tip)[] _columns;
    readonly HashSet<int> _selection = [];
    int _top, _anchor = -1, _current = -1, _count;

    public TextTable(params (string Header, double Width, string Tip)[] columns)
    {
        _columns = columns;
        Focusable = true;
        ClipToBounds = true;
        MinHeight = HeaderHeight + RowHeight * 3;
        ToolTip.SetTip(this, columns.Length > 0 ? columns[0].Tip : null);
    }

    /// <summary>Rows in the table.</summary>
    public Func<int> RowCount { get; set; } = () => 0;

    /// <summary>The text of row, column.</summary>
    public Func<int, int, string> Cell { get; set; } = (_, _) => "";

    /// <summary>A row's own text colour (0xAARRGGBB), or null for the usual one.</summary>
    public Func<int, uint?>? RowColor { get; set; }

    /// <summary>With a tick column first: whether a row is ticked. Clicking the tick raises <see cref="TickClicked"/>.</summary>
    public Func<int, bool>? Ticked { get; set; }

    public event Action<int>? TickClicked;

    /// <summary>The selection changed.</summary>
    public event Action? SelectionChanged;

    /// <summary>Double-click or Enter on the selected rows.</summary>
    public event Action? Activated;

    /// <summary>Delete on the selected rows.</summary>
    public event Action? DeletePressed;

    /// <summary>The selected rows, in order.</summary>
    public IReadOnlyList<int> SelectedRows => [.. _selection.Where(r => r < _count).Order()];

    /// <summary>The row with the keyboard focus (-1 when none).</summary>
    public int Current => _current < _count ? _current : -1;

    /// <summary>The first row shown.</summary>
    public int Top => _top;

    int Visible => Math.Max(1, (int)((Bounds.Height - HeaderHeight) / RowHeight));

    /// <summary>Selects one row (and shows it).</summary>
    public void Select(int row)
    {
        _selection.Clear();
        if (row >= 0) _selection.Add(row);
        _current = _anchor = row;
        Show(row);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    /// <summary>Selects every row.</summary>
    public void SelectAll()
    {
        _selection.Clear();
        for (int i = 0; i < _count; i++) _selection.Add(i);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    void Show(int row)
    {
        if (row < 0) return;
        if (row < _top) _top = row;
        else if (row >= _top + Visible) _top = row - Visible + 1;
    }

    /// <summary>Takes up a new row count (and drops a selection past it) and draws again: call after the rows changed.</summary>
    public void Refresh()
    {
        int n = RowCount();
        if (n != _count)
        {
            _count = n;
            if (_selection.RemoveWhere(r => r >= n) > 0) SelectionChanged?.Invoke();
        }
        _top = Math.Clamp(_top, 0, Math.Max(0, _count - Visible));
        InvalidateVisual();
    }

    double TickW => Ticked != null ? TickWidth : 0;

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _count = RowCount();
        var b = Bounds;
        context.FillRectangle(Back, new Rect(0, 0, b.Width, b.Height));
        context.FillRectangle(HeaderBack, new Rect(0, 0, b.Width, HeaderHeight));
        double x = 4 + TickW;
        foreach (var col in _columns)
        {
            Text(context, col.Header, x, 3, Dim);
            x += col.Width;
            context.DrawLine(Grid, new Point(x - 4, 0), new Point(x - 4, b.Height));
        }
        int visible = Visible;
        _top = Math.Clamp(_top, 0, Math.Max(0, _count - visible));
        for (int i = 0; i < visible && _top + i < _count; i++)
        {
            int row = _top + i;
            double y = HeaderHeight + i * RowHeight;
            if (_selection.Contains(row)) context.FillRectangle(Selected, new Rect(0, y, b.Width - BarWidth, RowHeight));
            var brush = RowColor?.Invoke(row) is uint c ? new SolidColorBrush(Color.FromUInt32(c)) : Ink;
            if (Ticked != null) Text(context, Ticked(row) ? "[x]" : "[ ]", 2, y + 2, brush);
            x = 4 + TickW;
            for (int k = 0; k < _columns.Length; k++)
            {
                using (context.PushClip(new Rect(x, y, Math.Max(0, _columns[k].Width - 8), RowHeight))) Text(context, Cell(row, k), x, y + 2, brush);
                x += _columns[k].Width;
            }
            context.DrawLine(Grid, new Point(0, y + RowHeight), new Point(b.Width - BarWidth, y + RowHeight));
        }
        // the scroll bar: where the rows shown are in the list
        if (_count > visible)
        {
            double track = b.Height - HeaderHeight;
            double h = Math.Max(16, track * visible / _count);
            double top = HeaderHeight + (track - h) * _top / Math.Max(1, _count - visible);
            context.FillRectangle(HeaderBack, new Rect(b.Width - BarWidth, HeaderHeight, BarWidth, track));
            context.FillRectangle(Dim, new Rect(b.Width - BarWidth + 2, top, BarWidth - 4, h));
        }
    }

    static void Text(DrawingContext context, string text, double x, double y, IBrush brush)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Mono, 12.5, brush);
        context.DrawText(ft, new Point(x, y));
    }

    int RowAt(double y) => y < HeaderHeight ? -1 : _top + (int)((y - HeaderHeight) / RowHeight);

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        if (p.Y >= HeaderHeight) return;
        // the header's tip: the column under the pointer
        double x = 4 + TickW;
        foreach (var col in _columns)
        {
            if (p.X < x + col.Width) { ToolTip.SetTip(this, col.Tip); return; }
            x += col.Width;
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        Focus();
        var p = e.GetPosition(this);
        if (p.X >= Bounds.Width - BarWidth && _count > Visible)
        {
            // a click in the scroll bar jumps there
            double f = Math.Clamp((p.Y - HeaderHeight) / Math.Max(1, Bounds.Height - HeaderHeight), 0, 1);
            _top = (int)(f * Math.Max(0, _count - Visible));
            InvalidateVisual();
            return;
        }
        int row = RowAt(p.Y);
        if (row < 0 || row >= _count) return;
        if (Ticked != null && p.X < TickWidth) { TickClicked?.Invoke(row); InvalidateVisual(); return; }
        if (e.ClickCount == 2) { Activated?.Invoke(); return; }
        Click(row, e.KeyModifiers);
    }

    void Click(int row, KeyModifiers mods)
    {
        if (mods.HasFlag(KeyModifiers.Shift) && _anchor >= 0)
        {
            if (!mods.HasFlag(KeyModifiers.Control)) _selection.Clear();
            for (int i = Math.Min(_anchor, row); i <= Math.Max(_anchor, row); i++) _selection.Add(i);
        }
        else if (mods.HasFlag(KeyModifiers.Control)) { if (!_selection.Remove(row)) _selection.Add(row); _anchor = row; }
        else { _selection.Clear(); _selection.Add(row); _anchor = row; }
        _current = row;
        Show(row);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerWheelChanged(e);
        _top = Math.Clamp(_top - (int)Math.Round(e.Delta.Y * 3), 0, Math.Max(0, _count - Visible));
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        int to = e.Key switch
        {
            Key.Down => _current + 1, Key.Up => _current - 1, Key.PageDown => _current + Visible, Key.PageUp => _current - Visible,
            Key.Home => 0, Key.End => _count - 1, _ => int.MinValue,
        };
        if (to != int.MinValue && _count > 0) { Click(Math.Clamp(to, 0, _count - 1), e.KeyModifiers & KeyModifiers.Shift); e.Handled = true; return; }
        if (e.Key == Key.Enter) { Activated?.Invoke(); e.Handled = true; }
        else if (e.Key == Key.Delete) { DeletePressed?.Invoke(); e.Handled = true; }
        else if (e.Key == Key.Space && Ticked != null && _current >= 0 && _current < _count) { TickClicked?.Invoke(_current); InvalidateVisual(); e.Handled = true; }
        else if (e.Key == Key.A && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { SelectAll(); e.Handled = true; }
    }
}
