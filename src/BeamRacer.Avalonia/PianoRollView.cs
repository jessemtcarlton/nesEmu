using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NesCore;
using NesCore.Tas;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The TAS editor's input grid, as the Windows app's PianoRoll: one row per frame (only the rows shown are drawn, so long
/// movies scroll freely), the frame number, a console-command column (r = reset, P = power) and 8 button columns per pad
/// (U D L R S s B A). Row colours: greenzone (emulated with the current input) green, lag frames red, the playback cursor (the
/// next frame to run) blue; the selection and markers in the frame column, a marker's note on the right. Mouse: click a button
/// cell to toggle it and drag up or down to paint the same state (one undo step); click the frame column to select (Shift
/// extends) and seek there. Keys: arrows, Page Up / Down, Home, End (Shift extends). Reads the model under the emulation lock.
/// </summary>
sealed class PianoRollView : Control
{
    const double RowH = 18, FrameW = 64, BtnW = 20, HeaderH = 36, BarW = 12;
    const string Letters = "UDLRSsBA";
    static readonly byte[] Bits = [Controller.Up, Controller.Down, Controller.Left, Controller.Right, Controller.Start, Controller.Select, Controller.B, Controller.A];
    static readonly Typeface Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
    static readonly Typeface MonoBold = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace", FontStyle.Normal, FontWeight.Bold);
    static IBrush B(uint argb) => new SolidColorBrush(Color.FromUInt32(argb));
    static readonly IBrush Back = B(Brand.Void), Header = B(Brand.Night), Ink = B(Brand.Ink), Dim = B(Brand.Dim),
        Green = B(0xFF16351F), GreenAlt = B(0xFF1B3D25), Lag = B(0xFF3D1A1E), LagAlt = B(0xFF472025), Plain = B(0xFF14141C), PlainAlt = B(0xFF191923),
        Past = B(0xFF101016), CursorRow = B(0xFF1E4F7A), Sel = B(0xFF2B8CC4), Marker = B(0xFF6B5410), Press = B(Brand.Ink), PressInk = B(Brand.Void),
        Note = B(Brand.Amber);
    static readonly IPen Grid = new Pen(new SolidColorBrush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)), 1);
    static readonly IPen Rule = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), 1);

    readonly EmulatorHost _host;
    int _top;
    bool _painting, _selecting;
    int _paintPad = -1, _paintBit = -1, _lastPaintFrame = -1;
    bool _paintValue;

    public PianoRollView(EmulatorHost host)
    {
        _host = host;
        Focusable = true;
        ClipToBounds = true;
        MinWidth = FrameW + BtnW + 16 * BtnW + BarW;
        ToolTip.SetTip(this, "Click a button cell to toggle it and drag to paint; click a frame number to go there.");
    }

    public TasEditor? Editor { get; set; }
    /// <summary>Selected frames [SelStart, SelEnd] (inclusive; SelStart may be past SelEnd while dragging).</summary>
    public int SelStart { get; set; }
    public int SelEnd { get; set; }
    public int SelMin => Math.Min(SelStart, SelEnd);
    public int SelMax => Math.Max(SelStart, SelEnd);
    public int SelCount => SelMax - SelMin + 1;
    /// <summary>Keep the playback cursor in view.</summary>
    public bool FollowCursor { get; set; } = true;
    public event Action? SelectionChanged;
    /// <summary>A row of the frame column was clicked (a seek request).</summary>
    public event Action<int>? RowClicked;

    int Pads => Editor?.Pads ?? 2;
    int VisibleRows => Math.Max(1, (int)((Bounds.Height - HeaderH) / RowH));
    int Length { get { lock (_host.EmuLock) return Editor?.Length ?? 0; } }
    int TotalRows => Length + Math.Max(10, VisibleRows / 2); // a few empty rows to append into

    public int TopRow
    {
        get => _top;
        set { _top = Math.Clamp(value, 0, Math.Max(0, TotalRows - VisibleRows)); InvalidateVisual(); }
    }

    /// <summary>The grid's width for the window's layout.</summary>
    public double GridWidth => FrameW + BtnW + Pads * 8 * BtnW + 200 + BarW;

    public void EnsureVisible(int frame)
    {
        int vis = VisibleRows;
        if (frame < TopRow) TopRow = Math.Max(0, frame - 2);
        else if (frame >= TopRow + vis) TopRow = frame - vis + 3;
    }

    public void Select(int frame)
    {
        SelStart = SelEnd = frame;
        EnsureVisible(frame);
        SelectionChanged?.Invoke();
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var b = Bounds;
        double w = b.Width - BarW;
        context.FillRectangle(Back, new Rect(0, 0, b.Width, b.Height));
        context.FillRectangle(Header, new Rect(0, 0, b.Width, HeaderH));
        Cell(context, "Frame", 0, 0, FrameW, RowH * 2, MonoBold, Dim);
        Cell(context, "C", FrameW, RowH, BtnW, RowH, MonoBold, Dim);
        int pads = Pads;
        for (int p = 0; p < pads; p++)
        {
            double x0 = FrameW + BtnW + p * 8 * BtnW;
            Cell(context, "P" + (p + 1), x0, 0, 8 * BtnW, RowH, MonoBold, Ink);
            for (int k = 0; k < 8; k++) Cell(context, Letters[k].ToString(), x0 + k * BtnW, RowH, BtnW, RowH, MonoBold, Dim);
        }
        context.DrawLine(Rule, new Point(0, HeaderH - 0.5), new Point(w, HeaderH - 0.5));
        var ed = Editor;
        if (ed != null)
        {
            lock (_host.EmuLock) Rows(context, ed, w, pads);
        }
        // the columns' rules
        context.DrawLine(Rule, new Point(FrameW, HeaderH), new Point(FrameW, b.Height));
        for (int p = 0; p < pads; p++)
            for (int k = 0; k <= 8; k++)
            {
                double x = FrameW + BtnW + p * 8 * BtnW + k * BtnW;
                context.DrawLine(k is 0 or 8 ? Rule : Grid, new Point(x, k == 0 ? 0 : HeaderH), new Point(x, b.Height));
            }
        // the scroll bar
        int total = TotalRows, vis = VisibleRows;
        double track = b.Height - HeaderH;
        context.FillRectangle(Header, new Rect(b.Width - BarW, HeaderH, BarW, track));
        if (total > vis)
        {
            double h = Math.Max(16, track * vis / total);
            double top = HeaderH + (track - h) * _top / Math.Max(1, total - vis);
            context.FillRectangle(Dim, new Rect(b.Width - BarW + 2, top, BarW - 4, h));
        }
    }

    void Rows(DrawingContext context, TasEditor ed, double w, int pads)
    {
        var m = ed.Movie;
        int vis = VisibleRows + 1, len = m.Frames.Count;
        int cursor = ed.Seeking ? ed.SeekTarget : ed.Frame;
        int selA = SelMin, selB = SelMax;
        for (int i = 0; i < vis; i++)
        {
            int f = _top + i;
            double y = HeaderH + i * RowH;
            bool alt = (f / 5 & 1) != 0;
            IBrush bg = f == cursor ? CursorRow : ed.IsLag(f) ? (alt ? LagAlt : Lag) : ed.IsEmulated(f) ? (alt ? GreenAlt : Green) : f >= len ? Past : alt ? PlainAlt : Plain;
            context.FillRectangle(bg, new Rect(0, y, w, RowH));
            bool sel = f >= selA && f <= selB;
            bool marker = m.Markers.TryGetValue(f, out var note);
            if (sel) context.FillRectangle(Sel, new Rect(0, y, FrameW, RowH));
            else if (marker) context.FillRectangle(Marker, new Rect(0, y, FrameW, RowH));
            Cell(context, f.ToString(CultureInfo.InvariantCulture), 0, y, FrameW - 6, RowH, f == cursor ? MonoBold : Mono, f < len || sel ? Ink : Dim, right: true);
            if (f < len)
            {
                var p = m.Frames[f];
                string cmd = p.Has(PortInput.FlagPower) ? "P" : p.Has(PortInput.FlagReset) ? "r" : "";
                if (cmd.Length > 0) Pressed(context, cmd, FrameW, y);
                for (int pad = 0; pad < pads; pad++)
                {
                    byte v = p[pad];
                    if (v == 0) continue;
                    double x0 = FrameW + BtnW + pad * 8 * BtnW;
                    for (int k = 0; k < 8; k++) if ((v & Bits[k]) != 0) Pressed(context, Letters[k].ToString(), x0 + k * BtnW, y);
                }
            }
            if (marker)
            {
                double x = FrameW + BtnW + pads * 8 * BtnW + 6;
                using (context.PushClip(new Rect(x, y, Math.Max(10, w - x), RowH))) Cell(context, "◆ " + note, x, y, 2000, RowH, Mono, Note, left: true);
            }
            context.DrawLine(Grid, new Point(0, y + RowH - 0.5), new Point(w, y + RowH - 0.5));
        }
    }

    static void Pressed(DrawingContext context, string s, double x, double y)
    {
        context.FillRectangle(Press, new Rect(x + 2, y + 2, BtnW - 4, RowH - 4));
        Cell(context, s, x, y, BtnW, RowH, MonoBold, PressInk);
    }

    static void Cell(DrawingContext context, string s, double x, double y, double w, double h, Typeface face, IBrush brush, bool right = false, bool left = false)
    {
        var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, 12, brush);
        double tx = left ? x : right ? x + w - ft.Width : x + (w - ft.Width) / 2;
        context.DrawText(ft, new Point(tx, y + (h - ft.Height) / 2));
    }

    // ---- hit testing and input
    int RowAt(double y) => y < HeaderH ? -1 : _top + (int)((y - HeaderH) / RowH);

    /// <summary>-2 the frame column, -1 the command column, else pad * 8 + button; int.MaxValue past the buttons.</summary>
    int ColumnAt(double x)
    {
        if (x < FrameW) return -2;
        if (x < FrameW + BtnW) return -1;
        int c = (int)((x - FrameW - BtnW) / BtnW);
        return c < Pads * 8 ? c : int.MaxValue;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        Focus();
        var ed = Editor;
        var pt = e.GetCurrentPoint(this);
        int row = RowAt(pt.Position.Y);
        if (ed == null || row < 0) return;
        if (pt.Position.X >= Bounds.Width - BarW) { TopRow = (int)((pt.Position.Y - HeaderH) / Math.Max(1, Bounds.Height - HeaderH) * TotalRows) - VisibleRows / 2; return; }
        if (pt.Properties.IsRightButtonPressed)
        {
            if (row < SelMin || row > SelMax) Select(row);
            return; // the context menu opens on its own
        }
        if (!pt.Properties.IsLeftButtonPressed) return;
        bool shift = (e.KeyModifiers & KeyModifiers.Shift) != 0;
        e.Handled = true;
        PressCell(row, ColumnAt(pt.Position.X), shift);
        if (_painting) e.Pointer.Capture(this);
    }

    /// <summary>A left click on a cell (also the selftest's): select and seek, toggle reset, or start painting a button.</summary>
    internal void PressCell(int row, int col, bool shift)
    {
        var ed = Editor;
        if (ed == null) return;
        if (col == -2 || col == int.MaxValue)
        {
            if (shift) SelEnd = row;
            else SelStart = SelEnd = row;
            _selecting = true;
            SelectionChanged?.Invoke();
            InvalidateVisual();
            if (!shift) RowClicked?.Invoke(row);
            return;
        }
        if (col == -1)
        {
            lock (_host.EmuLock) ed.SetFlag(row, PortInput.FlagReset, !(row < ed.Length && ed.Movie.Frames[row].Has(PortInput.FlagReset)));
            InvalidateVisual();
            return;
        }
        _paintPad = col / 8;
        _paintBit = col % 8;
        lock (_host.EmuLock)
        {
            _paintValue = !ed.GetButton(row, _paintPad, Bits[_paintBit]);
            ed.BeginBatch("Draw input");
            ed.SetButtons(row, _paintPad, Bits[_paintBit], _paintValue);
        }
        _painting = true;
        _lastPaintFrame = row;
        InvalidateVisual();
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        if (!_painting && !_selecting) return;
        double y = e.GetPosition(this).Y;
        if (y < HeaderH && _top > 0) TopRow = _top - 1;
        else if (y > Bounds.Height) TopRow = _top + 1;
        Drag(Math.Max(0, RowAt(Math.Max(HeaderH, Math.Min(y, Bounds.Height - 1)))));
    }

    /// <summary>The pointer dragged to <paramref name="row"/>: extends the selection or paints the rows passed.</summary>
    internal void Drag(int row)
    {
        var ed = Editor;
        if (ed == null) return;
        if (_selecting && row != SelEnd) { SelEnd = row; SelectionChanged?.Invoke(); InvalidateVisual(); }
        if (_painting && row != _lastPaintFrame)
        {
            lock (_host.EmuLock)
            {
                int a = Math.Min(row, _lastPaintFrame), b = Math.Max(row, _lastPaintFrame);
                for (int f = a; f <= b; f++) ed.SetButtons(f, _paintPad, Bits[_paintBit], _paintValue);
            }
            _lastPaintFrame = row;
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerReleased(e);
        Release();
        e.Pointer.Capture(null);
    }

    /// <summary>The button went up: a painted stroke becomes one undo step.</summary>
    internal void Release()
    {
        if (_painting) lock (_host.EmuLock) Editor?.EndBatch();
        _painting = _selecting = false;
        InvalidateVisual();
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerWheelChanged(e);
        TopRow = _top - (int)(e.Delta.Y * 3);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        int len = Length;
        int d = e.Key switch { Key.Up => -1, Key.Down => 1, Key.PageUp => -VisibleRows, Key.PageDown => VisibleRows, _ => 0 };
        if (d == 0 && e.Key is not (Key.Home or Key.End)) return;
        int target = Math.Clamp(e.Key == Key.Home ? 0 : e.Key == Key.End ? len : SelEnd + d, 0, len + 50);
        if ((e.KeyModifiers & KeyModifiers.Shift) != 0) SelEnd = target;
        else SelStart = SelEnd = target;
        EnsureVisible(target);
        SelectionChanged?.Invoke();
        InvalidateVisual();
        e.Handled = true;
    }
}
