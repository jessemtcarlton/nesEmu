using System.Globalization;

namespace NesEmu.Controls;

/// <summary>Virtualized hex-editor panel: address | 16 bytes | ASCII, with change highlighting.</summary>
public sealed class HexView : Control
{
    const int Cols = 16;
    readonly VScrollBar _vs = new() { Dock = DockStyle.Right };
    byte[] _data = Array.Empty<byte>();
    byte[] _prev = Array.Empty<byte>();
    byte[] _fade = Array.Empty<byte>();
    int _size;
    int _selected = -1;
    int _digits;
    int _charW, _rowH;
    public int BaseAddress;
    public bool ReadOnly;

    /// <summary>Called when the user types a byte value (offset, value).</summary>
    public event Action<int, byte>? ByteEdited;
    public event Action? SelectionChanged;

    public HexView()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque | ControlStyles.Selectable, true);
        TabStop = true;
        BackColor = Color.White;
        Font = new Font("Consolas", 10f);
        Measure();
        Controls.Add(_vs);
        _vs.Scroll += (_, _) => Invalidate();
        _vs.ValueChanged += (_, _) => Invalidate();
    }

    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Selected => _selected;
    [System.ComponentModel.Browsable(false), System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int ByteCount => _size;
    public byte ValueAt(int i) => i >= 0 && i < _size ? _data[i] : (byte)0;

    /// <summary>Replaces the viewed region contents; fills the change-highlight state.</summary>
    public void SetData(byte[] data, int size, bool keepHistory)
    {
        if (_data.Length != size || !keepHistory)
        {
            _data = new byte[size]; _prev = new byte[size]; _fade = new byte[size];
            Array.Copy(data, _data, size);
            Array.Copy(data, _prev, size);
            _selected = _selected >= size ? -1 : _selected;
        }
        else
        {
            bool dirty = false;
            for (int i = 0; i < size; i++)
            {
                if (data[i] != _data[i]) { _fade[i] = 255; dirty = true; }
                else if (_fade[i] > 0) { _fade[i] = (byte)Math.Max(0, _fade[i] - 40); dirty = true; }
                _data[i] = data[i];
            }
            _size = size;
            UpdateScroll();
            if (dirty) Invalidate(); // nothing changed: skip the repaint
            return;
        }
        _size = size;
        UpdateScroll();
        Invalidate();
    }

    void UpdateScroll()
    {
        int rows = (_size + Cols - 1) / Cols;
        int visible = VisibleRows;
        _vs.Minimum = 0;
        _vs.LargeChange = Math.Max(1, visible);
        _vs.Maximum = Math.Max(0, rows - 1);
        _vs.Enabled = rows > visible;
        if (_vs.Value > Math.Max(0, rows - visible)) _vs.Value = Math.Max(0, rows - visible);
    }

    int VisibleRows => Math.Max(1, (ClientSize.Height - _rowH) / _rowH);

    protected override void OnResize(EventArgs e) { base.OnResize(e); UpdateScroll(); }

    public void GoTo(int offset)
    {
        if (_size == 0) return;
        offset = Math.Clamp(offset, 0, _size - 1);
        Select(offset);
        EnsureVisible(offset, center: true);
    }

    void Select(int off)
    {
        _selected = off; _digits = 0;
        Invalidate();
        SelectionChanged?.Invoke();
    }

    void EnsureVisible(int off, bool center = false)
    {
        int row = off / Cols;
        int vis = VisibleRows;
        int top = _vs.Value;
        if (center) top = row - vis / 2;
        else if (row < top) top = row;
        else if (row >= top + vis) top = row - vis + 1;
        top = Math.Clamp(top, 0, Math.Max(0, _vs.Maximum - vis + 1));
        _vs.Value = Math.Clamp(top, _vs.Minimum, _vs.Maximum);
    }

    int AddrDigits => BaseAddress + _size > 0x10000 ? 6 : 4;
    int HexX => _charW * (AddrDigits + 2);
    int AsciiX => HexX + _charW * (Cols * 3 + 1);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Color.White);
        int top = _vs.Value;
        int vw = ClientSize.Width - _vs.Width;
        using var hdrBrush = new SolidBrush(Color.FromArgb(240, 240, 245));
        g.FillRectangle(hdrBrush, 0, 0, vw, _rowH);
        var flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        for (int c = 0; c < Cols; c++)
            TextRenderer.DrawText(g, c.ToString("X2", CultureInfo.InvariantCulture), Font, new Point(HexX + c * 3 * _charW, 1), Color.DimGray, flags);
        TextRenderer.DrawText(g, "Addr", Font, new Point(0, 1), Color.DimGray, flags);

        int rows = VisibleRows + 1;
        for (int r = 0; r < rows; r++)
        {
            int rowIdx = top + r;
            int off = rowIdx * Cols;
            if (off >= _size) break;
            int y = _rowH + r * _rowH;
            string addr = (BaseAddress + off).ToString(AddrDigits == 6 ? "X6" : "X4", CultureInfo.InvariantCulture);
            TextRenderer.DrawText(g, addr, Font, new Point(0, y), Color.Navy, flags);
            int n = Math.Min(Cols, _size - off);
            // backgrounds first (change fade, selection), then text in runs of equal color: one DrawText per run
            // instead of two per byte keeps a full repaint cheap enough for every frame
            for (int c = 0; c < n; c++)
            {
                int i = off + c, x = HexX + c * 3 * _charW, f = _fade[i];
                if (f > 0) { _fadeBrush.Color = Color.FromArgb(f, 255, 90, 90); g.FillRectangle(_fadeBrush, x - 2, y, _charW * 2 + 4, _rowH); }
                if (i == _selected) { g.FillRectangle(_selBrush, x - 2, y, _charW * 2 + 4, _rowH); g.FillRectangle(_selBrush, AsciiX + c * _charW, y, _charW, _rowH); }
            }
            for (int pass = 0; pass < 2; pass++) // 0 = hex, 1 = ascii
            {
                int c = 0;
                while (c < n)
                {
                    Color col = CellColor(off + c, pass);
                    _sb.Clear();
                    int start = c;
                    while (c < n && CellColor(off + c, pass) == col)
                    {
                        byte v = _data[off + c];
                        if (pass == 0) { _sb.Append(Hex[v >> 4]).Append(Hex[v & 15]); if (c + 1 < n) _sb.Append(' '); }
                        else _sb.Append(v >= 0x20 && v < 0x7F ? (char)v : '.');
                        c++;
                    }
                    int x = pass == 0 ? HexX + start * 3 * _charW : AsciiX + start * _charW;
                    TextRenderer.DrawText(g, _sb.ToString(), Font, new Point(x, y), col, flags);
                }
            }
        }
    }

    const string Hex = "0123456789ABCDEF";
    readonly System.Text.StringBuilder _sb = new(64);
    readonly SolidBrush _fadeBrush = new(Color.Red), _selBrush = new(Color.FromArgb(0, 120, 215));
    Color CellColor(int i, int pass) => i == _selected ? Color.White : pass == 1 ? Color.Black : _data[i] == 0 ? Color.Gray : Color.Black;

    int HitTest(Point p)
    {
        int r = (p.Y - _rowH) / _rowH;
        if (p.Y < _rowH) return -1;
        int row = _vs.Value + r;
        int c = -1;
        if (p.X >= HexX - 2 && p.X < HexX + Cols * 3 * _charW) c = Math.Min(Cols - 1, (p.X - HexX + 2) / (3 * _charW));
        else if (p.X >= AsciiX && p.X < AsciiX + Cols * _charW) c = (p.X - AsciiX) / _charW;
        if (c < 0) return -1;
        int off = row * Cols + c;
        return off < _size ? off : -1;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        int off = HitTest(e.Location);
        if (off >= 0) Select(off);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        int d = -Math.Sign(e.Delta) * 3;
        _vs.Value = Math.Clamp(_vs.Value + d, _vs.Minimum, Math.Max(_vs.Minimum, _vs.Maximum - VisibleRows + 1));
    }

    protected override bool IsInputKey(Keys keyData) => keyData switch
    {
        Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.PageUp or Keys.PageDown or Keys.Home or Keys.End => true,
        _ => base.IsInputKey(keyData),
    };

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (_size == 0) return;
        int s = _selected < 0 ? 0 : _selected;
        int n;
        switch (e.KeyCode)
        {
            case Keys.Left: n = s - 1; break;
            case Keys.Right: n = s + 1; break;
            case Keys.Up: n = s - Cols; break;
            case Keys.Down: n = s + Cols; break;
            case Keys.PageUp: n = s - Cols * VisibleRows; break;
            case Keys.PageDown: n = s + Cols * VisibleRows; break;
            case Keys.Home: n = 0; break;
            case Keys.End: n = _size - 1; break;
            default: return;
        }
        e.Handled = true;
        n = Math.Clamp(n, 0, _size - 1);
        Select(n);
        EnsureVisible(n);
    }

    protected override void OnKeyPress(KeyPressEventArgs e)
    {
        base.OnKeyPress(e);
        if (ReadOnly || _selected < 0) return;
        int d = Uri.IsHexDigit(e.KeyChar) ? Convert.ToInt32(e.KeyChar.ToString(), 16) : -1;
        if (d < 0) return;
        e.Handled = true;
        byte cur = _data[_selected];
        byte nv = _digits == 0 ? (byte)d : (byte)((cur << 4) | d);
        _data[_selected] = nv;
        ByteEdited?.Invoke(_selected, nv);
        if (++_digits >= 2)
        {
            _digits = 0;
            if (_selected + 1 < _size) { _selected++; EnsureVisible(_selected); SelectionChanged?.Invoke(); }
        }
        Invalidate();
    }

    /// <summary>Cell metrics from the font (WinForms rescales the font when the window moves to a monitor with another DPI).</summary>
    void Measure()
    {
        var sz = TextRenderer.MeasureText("0000000000", Font, new Size(1000, 100), TextFormatFlags.NoPadding);
        _charW = Math.Max(1, sz.Width / 10);
        _rowH = sz.Height + 2;
    }

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        Measure();
        if (IsHandleCreated) { OnResize(EventArgs.Empty); Invalidate(); }
    }
}
