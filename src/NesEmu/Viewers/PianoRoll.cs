using NesCore.Tas;
using System.Globalization;

namespace NesEmu.Viewers;

/// <summary>
/// The TAS editor's input grid: one row per frame (virtualized: only visible rows are painted, so 100k+ frame movies scroll freely),
/// a frame-number column, a console-command column (r = reset, P = power) and a column per button of each controller, from the
/// editor's <see cref="TasLayout"/> (NES: U D L R S s B A per pad; other systems: their own buttons in BizHawk's order), and a
/// read-only text column for light guns, keys and other inputs that are not buttons.
/// Row colours: greenzone (emulated with the current input) green, lag frames red, the playback cursor (next frame to run) blue,
/// selection highlighted in the frame column, markers in the frame column with their note on the right.
/// Mouse: click a button cell to toggle it and drag up/down to paint the same state (one undo step); click the frame column to
/// select (Shift extends) and seek there; right-click for the context menu. Reads the model under the host's emulation lock.
/// </summary>
public sealed class PianoRoll : Control
{
    readonly EmulatorHost _host;
    readonly VScrollBar _scroll = new() { Dock = DockStyle.Right };
    public TasEditor? Editor;
    /// <summary>Selected frames [SelStart, SelEnd] (inclusive, SelStart may be &gt; SelEnd while dragging).</summary>
    public int SelStart, SelEnd;
    public int SelMin => Math.Min(SelStart, SelEnd);
    public int SelMax => Math.Max(SelStart, SelEnd);
    public int SelCount => SelMax - SelMin + 1;
    /// <summary>Keep the playback cursor in view.</summary>
    public bool FollowCursor = true;
    public event Action? SelectionChanged;
    /// <summary>The user clicked a row in the frame column (seek request).</summary>
    public event Action<int>? RowClicked;

    static readonly Color CGreen = Color.FromArgb(214, 245, 214), CGreenAlt = Color.FromArgb(200, 238, 200), CLag = Color.FromArgb(255, 205, 205), CLagAlt = Color.FromArgb(250, 190, 190),
        CWhite = Color.White, CWhiteAlt = Color.FromArgb(244, 244, 244), CCursor = Color.FromArgb(150, 200, 255), CSel = Color.FromArgb(70, 120, 210),
        CMarker = Color.FromArgb(255, 220, 90), CPress = Color.FromArgb(40, 40, 40), CGrid = Color.FromArgb(200, 200, 200), CHeader = Color.FromArgb(232, 232, 236);

    int _rowH, _frameW, _cmdW, _btnW, _headerH;
    Font? _font, _bold;
    int _fontDpi;
    // drag state
    bool _painting, _selecting;
    TasColumn? _paintCol;
    bool _paintValue;
    int _lastPaintFrame = -1;

    public PianoRoll(EmulatorHost host)
    {
        _host = host;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable, true);
        TabStop = true;
        Controls.Add(_scroll);
        _scroll.ValueChanged += (_, _) => Invalidate();
        BackColor = Color.White;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int TopRow { get => _scroll.Value; set => _scroll.Value = Math.Clamp(value, 0, Math.Max(0, _scroll.Maximum - _scroll.LargeChange + 1)); }
    int VisibleRows => Math.Max(1, (ClientSize.Height - _headerH) / Math.Max(1, _rowH));
    TasLayout RollLayout => Editor?.Layout ?? DefaultLayout;
    static readonly TasLayout DefaultLayout = TasLayout.ForNes(2);
    int ButtonColumns => RollLayout.Columns.Count;
    int ExtrasW => RollLayout.HasExtras ? this.Px(170) : 0;
    int ExtrasX => _frameW + _cmdW + ButtonColumns * _btnW;

    void Metrics()
    {
        int dpi = DeviceDpi;
        if (_font == null || _fontDpi != dpi)
        {
            _font?.Dispose(); _bold?.Dispose();
            _font = new Font("Consolas", 9f * dpi / 72f, GraphicsUnit.Pixel);
            _bold = new Font("Consolas", 9f * dpi / 72f, FontStyle.Bold, GraphicsUnit.Pixel);
            _fontDpi = dpi;
        }
        _rowH = Math.Max(12, (int)Math.Ceiling(_font.GetHeight()) + this.Px(4));
        _btnW = _rowH + this.Px(2);
        _frameW = TextRenderer.MeasureText("0000000", _font).Width + this.Px(8);
        _cmdW = _btnW;
        _headerH = _rowH * 2;
    }

    /// <summary>Total width the grid needs (for the window layout).</summary>
    public int PreferredGridWidth { get { Metrics(); return _frameW + _cmdW + ButtonColumns * _btnW + ExtrasW + this.Px(160) + _scroll.Width; } }

    public void UpdateScroll()
    {
        Metrics();
        int len;
        lock (_host.EmuLock) len = Editor?.Length ?? 0;
        int total = len + Math.Max(10, VisibleRows / 2); // a few empty rows to append into
        _scroll.Minimum = 0;
        _scroll.LargeChange = VisibleRows;
        _scroll.SmallChange = 1;
        _scroll.Maximum = Math.Max(0, total - 1);
        if (_scroll.Value > Math.Max(0, _scroll.Maximum - _scroll.LargeChange + 1)) TopRow = _scroll.Value;
    }

    public void EnsureVisible(int frame)
    {
        int vis = VisibleRows;
        if (frame < TopRow) TopRow = Math.Max(0, frame - 2);
        else if (frame >= TopRow + vis) TopRow = frame - vis + 3;
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); UpdateScroll(); Invalidate(); }
    protected override void OnDpiChangedAfterParent(EventArgs e) { base.OnDpiChangedAfterParent(e); _fontDpi = 0; UpdateScroll(); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Metrics();
        var g = e.Graphics;
        g.Clear(Color.White);
        var ed = Editor;
        int w = ClientSize.Width - _scroll.Width;
        // header: pad names and button letters
        using (var hb = new SolidBrush(CHeader)) g.FillRectangle(hb, 0, 0, w, _headerH);
        using var gridPen = new Pen(CGrid);
        DrawCell(g, "Frame", 0, 0, _frameW, _headerH, _bold!, Color.Black);
        DrawCell(g, "C", _frameW, _rowH, _cmdW, _rowH, _bold!, Color.Black);
        var layout = RollLayout;
        int gx0 = _frameW + _cmdW;
        foreach (var grp in layout.Groups)
        {
            int n = grp.Columns.Count;
            DrawCell(g, grp.Name, gx0, 0, n * _btnW, _rowH, _bold!, Color.Black);
            for (int b = 0; b < n; b++) DrawCell(g, grp.Columns[b].Label, gx0 + b * _btnW, _rowH, _btnW, _rowH, _bold!, Color.Black);
            g.DrawLine(Pens.Gray, gx0, 0, gx0, ClientSize.Height);
            gx0 += n * _btnW;
        }
        if (layout.HasExtras) DrawCell(g, "Other", ExtrasX, 0, ExtrasW, _headerH, _bold!, Color.Black);
        g.DrawLine(Pens.Gray, 0, _headerH - 1, w, _headerH - 1);
        if (ed == null) return;

        lock (_host.EmuLock)
        {
            var m = ed.Movie;
            int top = TopRow, vis = VisibleRows + 1, len = m.Frames.Count;
            int cursor = ed.Seeking ? ed.SeekTarget : ed.Frame;
            int selA = SelMin, selB = SelMax;
            for (int i = 0; i < vis; i++)
            {
                int f = top + i;
                int y = _headerH + i * _rowH;
                bool alt = (f / 5 & 1) != 0;
                Color bg = f == cursor ? CCursor : ed.IsLag(f) ? (alt ? CLagAlt : CLag) : ed.IsEmulated(f) ? (alt ? CGreenAlt : CGreen) : (alt ? CWhiteAlt : CWhite);
                if (f >= len && f != cursor) bg = Color.FromArgb(250, 250, 250);
                using (var b = new SolidBrush(bg)) g.FillRectangle(b, 0, y, w, _rowH);
                bool sel = f >= selA && f <= selB;
                bool marker = m.Markers.TryGetValue(f, out var note);
                if (sel) using (var b = new SolidBrush(CSel)) g.FillRectangle(b, 0, y, _frameW, _rowH);
                else if (marker) using (var b = new SolidBrush(CMarker)) g.FillRectangle(b, 0, y, _frameW, _rowH);
                DrawCell(g, f.ToString(CultureInfo.InvariantCulture), 0, y, _frameW - this.Px(4), _rowH, f == cursor ? _bold! : _font!, sel ? Color.White : f < len ? Color.Black : Color.Gray, right: true);
                if (f < len)
                {
                    var p = m.Frames[f];
                    string cmd = layout.Command(p);
                    if (cmd.Length > 0) DrawPressed(g, cmd, _frameW, y);
                    var cols = layout.Columns;
                    for (int c = 0; c < cols.Count; c++) if (layout.Get(p, cols[c])) DrawPressed(g, cols[c].Label, _frameW + _cmdW + c * _btnW, y);
                    if (layout.HasExtras && layout.Extras(p) is { Length: > 0 } extra)
                        TextRenderer.DrawText(g, extra, _font!, new Rectangle(ExtrasX + this.Px(3), y, ExtrasW - this.Px(6), _rowH), Color.FromArgb(60, 60, 90), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                if (marker)
                {
                    int x = ExtrasX + ExtrasW + this.Px(6);
                    TextRenderer.DrawText(g, "◆ " + note, _font!, new Rectangle(x, y, Math.Max(10, w - x), _rowH), Color.FromArgb(120, 80, 0), TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
                g.DrawLine(gridPen, 0, y + _rowH - 1, w, y + _rowH - 1);
            }
            int gx = _frameW;
            g.DrawLine(Pens.Gray, gx, _headerH, gx, ClientSize.Height);
            g.DrawLine(gridPen, gx + _cmdW, _headerH, gx + _cmdW, ClientSize.Height);
            int cx = _frameW + _cmdW;
            foreach (var grp in layout.Groups)
                for (int b = 1; b <= grp.Columns.Count; b++)
                {
                    int x = cx + b * _btnW;
                    g.DrawLine(b == grp.Columns.Count ? Pens.Gray : gridPen, x, _headerH, x, ClientSize.Height);
                    if (b == grp.Columns.Count) cx = x;
                }
            if (layout.HasExtras) g.DrawLine(Pens.Gray, ExtrasX + ExtrasW, _headerH, ExtrasX + ExtrasW, ClientSize.Height);
        }
    }

    void DrawPressed(Graphics g, string s, int x, int y)
    {
        int pad = Math.Max(1, this.Px(2));
        using (var b = new SolidBrush(CPress)) g.FillRectangle(b, x + pad, y + pad, _btnW - 2 * pad, _rowH - 2 * pad - 1);
        DrawCell(g, s, x, y, _btnW, _rowH, _bold!, Color.White);
    }

    static void DrawCell(Graphics g, string s, int x, int y, int w, int h, Font f, Color c, bool right = false) =>
        TextRenderer.DrawText(g, s, f, new Rectangle(x, y, w, h), c,
            TextFormatFlags.VerticalCenter | (right ? TextFormatFlags.Right : TextFormatFlags.HorizontalCenter) | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

    // ------------------------------------------------------------------ hit testing
    /// <summary>Row of a client y (-1 = header).</summary>
    public int RowAt(int y) => y < _headerH ? -1 : TopRow + (y - _headerH) / Math.Max(1, _rowH);

    /// <summary>Column of a client x: -2 frame column, -1 command column, else the index in <see cref="TasLayout.Columns"/>,
    /// int.MaxValue outside (the read-only column too).</summary>
    int ColumnAt(int x)
    {
        if (x < _frameW) return -2;
        if (x < _frameW + _cmdW) return -1;
        int c = (x - _frameW - _cmdW) / _btnW;
        return c < ButtonColumns ? c : int.MaxValue;
    }

    /// <summary>The button column under a client x (null: none), for the tooltip.</summary>
    public TasColumn? ColumnUnder(int x) { Metrics(); int c = ColumnAt(x); return c >= 0 && c < ButtonColumns ? RollLayout.Columns[c] : null; }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        var ed = Editor;
        if (ed == null) return;
        int row = RowAt(e.Y);
        if (row < 0) return;
        int col = ColumnAt(e.X);
        if (e.Button == MouseButtons.Right)
        {
            if (row < SelMin || row > SelMax) { SelStart = SelEnd = row; SelectionChanged?.Invoke(); Invalidate(); }
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (col == -2 || col == int.MaxValue)
        {
            if ((ModifierKeys & Keys.Shift) != 0) SelEnd = row; else SelStart = SelEnd = row;
            _selecting = true;
            SelectionChanged?.Invoke();
            Invalidate();
            if ((ModifierKeys & Keys.Shift) == 0) RowClicked?.Invoke(row);
            return;
        }
        if (col == -1)
        {
            lock (_host.EmuLock) ed.SetCommand(row, false, !ed.HasReset(row));
            Invalidate();
            return;
        }
        var pc = RollLayout.Columns[col];
        _paintCol = pc;
        lock (_host.EmuLock)
        {
            _paintValue = !ed.GetButton(row, pc.Port, pc.Mask);
            ed.BeginBatch("Draw input");
            ed.SetButtons(row, pc.Port, pc.Mask, _paintValue);
        }
        _painting = true; _lastPaintFrame = row;
        Capture = true;
        UpdateScroll();
        Invalidate();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var ed = Editor;
        if (ed == null) return;
        int row = Math.Max(0, RowAt(Math.Max(_headerH, e.Y)));
        if (e.Y < _headerH && TopRow > 0 && (_painting || _selecting)) { TopRow--; row = TopRow; }
        else if (e.Y > ClientSize.Height && (_painting || _selecting)) { TopRow++; }
        if (_selecting && row != SelEnd) { SelEnd = row; SelectionChanged?.Invoke(); Invalidate(); }
        if (_painting && row != _lastPaintFrame && _paintCol is { } pc)
        {
            lock (_host.EmuLock)
            {
                int a = Math.Min(row, _lastPaintFrame), b = Math.Max(row, _lastPaintFrame);
                for (int f = a; f <= b; f++) ed.SetButtons(f, pc.Port, pc.Mask, _paintValue);
            }
            _lastPaintFrame = row;
            Invalidate();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_painting) { lock (_host.EmuLock) Editor?.EndBatch(); UpdateScroll(); }
        _painting = _selecting = false;
        Capture = false;
        Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        TopRow -= e.Delta / 120 * 3;
    }

    protected override bool IsInputKey(Keys k) => (k & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End || base.IsInputKey(k);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int len; lock (_host.EmuLock) len = Editor?.Length ?? 0;
        int d = e.KeyCode switch { Keys.Up => -1, Keys.Down => 1, Keys.PageUp => -VisibleRows, Keys.PageDown => VisibleRows, _ => 0 };
        int target = e.KeyCode == Keys.Home ? 0 : e.KeyCode == Keys.End ? len : SelEnd + d;
        if (d == 0 && e.KeyCode is not (Keys.Home or Keys.End)) return;
        target = Math.Clamp(target, 0, len + 50);
        if (e.Shift) SelEnd = target; else SelStart = SelEnd = target;
        EnsureVisible(target);
        SelectionChanged?.Invoke();
        Invalidate();
        e.Handled = true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _font?.Dispose(); _bold?.Dispose(); }
        base.Dispose(disposing);
    }
}
