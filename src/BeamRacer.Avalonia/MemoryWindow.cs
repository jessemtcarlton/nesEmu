using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NesCore.Systems;
using NesEmu;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// Debug > Memory viewer: a hex view of every memory space the running core lists (<see cref="IConsoleCore.Memory"/>), as the
/// Windows app's. Viewing peeks (no side effects) only the rows shown; a byte of a space that can be written is edited by
/// clicking it and typing hex digits (refused in hardcore mode).
/// </summary>
sealed class MemoryWindow : ViewerWindow
{
    readonly ComboBox _space = new() { Width = 300 };
    readonly TextBox _goto;
    readonly HexView _hex;
    readonly TextBlock _status = new() { Margin = new Thickness(8, 4) };
    IReadOnlyList<MemorySpace> _spaces = [];

    public MemoryWindow(EmulatorHost host) : base(host, "Memory Viewer", 900, 640)
    {
        ToolTip.SetTip(_space, "The memory to show: the CPU's view, video memory, sprite memory, the cartridge's chips.");
        _goto = Box(80, "A hex address; Enter shows it.", "0000");
        _hex = new HexView(this);
        ToolTip.SetTip(_hex, "Click a byte, then type hex digits to change it (spaces that can be written).");
        _space.SelectionChanged += (_, _) => { _hex.Reset(); SafeRefresh(); };
        _goto.KeyDown += (_, e) => { if (e.Key == Key.Enter) { GoTo(); e.Handled = true; } };
        var top = Row(Lbl("Region"), _space, Lbl("Go to $"), _goto, Btn("Go", "Show the address typed beside it (Enter).", GoTo));
        var dock = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(_status, Dock.Bottom);
        dock.Children.Add(top);
        dock.Children.Add(_status);
        dock.Children.Add(_hex);
        Content = dock;
    }

    MemorySpace? Space => _space.SelectedIndex >= 0 && _space.SelectedIndex < _spaces.Count ? _spaces[_space.SelectedIndex] : null;

    void GoTo()
    {
        if (Space is not { } r || !int.TryParse((_goto.Text ?? "").Trim().TrimStart('$'), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int a)) return;
        _hex.GoTo(a - r.BaseAddress < 0 ? a : a - r.BaseAddress);
        _hex.Focus();
    }

    /// <summary>Writes a byte the user typed (under the lock, after the hardcore check).</summary>
    internal void Edit(int offset, byte value)
    {
        if (Space is not { CanWrite: true } r) return;
        lock (Host.EmuLock) { if (Host.HardcoreBlocks("Memory editing")) return; r.Poke(offset, value); }
        SafeRefresh();
    }

    protected override void RefreshView()
    {
        var now = Host.Core.Memory;
        if (!ReferenceEquals(now, _spaces))
        {
            int keep = _space.SelectedIndex;
            _spaces = now;
            _space.ItemsSource = _spaces.Select(s => $"{s.Name} ({s.Size:N0} bytes)").ToList();
            _space.SelectedIndex = _spaces.Count == 0 ? -1 : keep >= 0 && keep < _spaces.Count ? keep : 0;
        }
        if (Space is not { } r) return;
        _hex.Read(r);
        int s = _hex.Selected;
        _status.Text = s < 0 ? (r.CanWrite ? "Click a byte, then type hex digits to edit" : "Read-only region")
            : $"{r.Name}  |  Address ${r.BaseAddress + s:X4}  Value ${_hex.ValueAt(s):X2} ({_hex.ValueAt(s)})" + (r.CanWrite ? "" : "  [read-only]");
    }

    // ---- the selftest's handles
    internal HexView Hex => _hex;
    internal ComboBox Spaces => _space;
    internal string StatusText => _status.Text ?? "";

    /// <summary>The rows: address, 16 bytes in hex, the same as text; only the rows shown are read.</summary>
    internal sealed class HexView : Control
    {
        const double RowH = 18, Left = 8;
        static readonly Typeface Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
        static readonly IBrush Ink = new SolidColorBrush(Color.FromUInt32(Brand.Ink));
        static readonly IBrush Dim = new SolidColorBrush(Color.FromUInt32(Brand.Dim));
        static readonly IBrush Lit = new SolidColorBrush(Color.FromUInt32(Brand.Cyan));
        static readonly IBrush Back = new SolidColorBrush(Color.FromUInt32(Brand.Void));
        readonly MemoryWindow _owner;
        byte[] _buf = [];
        int _start, _size, _base, _top, _sel = -1, _nibble = -1;
        bool _readOnly;
        double _cw = 7.5;

        public HexView(MemoryWindow owner)
        {
            _owner = owner;
            Focusable = true;
            ClipToBounds = true;
        }

        int Rows => Math.Max(1, (int)(Bounds.Height / RowH));

        /// <summary>The selected byte's offset (-1 when none).</summary>
        public int Selected => _sel;

        /// <summary>The first row shown.</summary>
        public int TopRow => _top;

        public int ValueAt(int offset) => offset >= _start && offset - _start < _buf.Length ? _buf[offset - _start] : 0;

        public void Reset() { _top = 0; _sel = -1; _nibble = -1; }

        public void GoTo(int offset)
        {
            if (_size <= 0) return;
            _sel = Math.Clamp(offset, 0, _size - 1);
            _top = Math.Max(0, _sel / 16 - Rows / 2);
            _nibble = -1;
            InvalidateVisual();
        }

        /// <summary>Peeks the rows shown (the caller holds the lock).</summary>
        public void Read(MemorySpace r)
        {
            _size = r.Size;
            _base = r.BaseAddress;
            _readOnly = !r.CanWrite;
            int rows = (_size + 15) / 16;
            _top = Math.Clamp(_top, 0, Math.Max(0, rows - Rows));
            _start = _top * 16;
            int length = Math.Max(0, Math.Min(_size - _start, (Rows + 1) * 16));
            if (_buf.Length != length) _buf = new byte[length];
            r.PeekBlock(_start, _buf);
            InvalidateVisual();
        }

        FormattedText Text(string s, IBrush b) => new(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Mono, 13, b);

        public override void Render(DrawingContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            context.FillRectangle(Back, new Rect(Bounds.Size));
            _cw = Text("0", Ink).Width;
            int digits = (_base + _size - 1).ToString("X", CultureInfo.InvariantCulture).Length;
            digits = Math.Max(4, digits);
            for (int i = 0; i * 16 < _buf.Length && i <= Rows; i++)
            {
                int rowOff = _start + i * 16;
                double y = i * RowH;
                context.DrawText(Text((_base + rowOff).ToString("X" + digits, CultureInfo.InvariantCulture), Dim), new Point(Left, y));
                var ascii = new char[16];
                for (int k = 0; k < 16; k++)
                {
                    int at = i * 16 + k;
                    if (at >= _buf.Length) { ascii[k] = ' '; continue; }
                    byte v = _buf[at];
                    bool sel = rowOff + k == _sel;
                    double x = HexX(digits, k);
                    if (sel) context.FillRectangle(new SolidColorBrush(Color.FromArgb(0x80, 0x2B, 0x8C, 0xC4)), new Rect(x - 1, y, _cw * 2 + 2, RowH));
                    context.DrawText(Text(v.ToString("X2", CultureInfo.InvariantCulture), sel ? Lit : Ink), new Point(x, y));
                    ascii[k] = v >= 0x20 && v < 0x7F ? (char)v : '.';
                }
                context.DrawText(Text(new string(ascii), Dim), new Point(HexX(digits, 16) + _cw * 2, y));
            }
        }

        double HexX(int digits, int k) => Left + _cw * (digits + 2) + k * _cw * 3 + (k >= 8 ? _cw : 0);

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            ArgumentNullException.ThrowIfNull(e);
            base.OnPointerPressed(e);
            Focus();
            var p = e.GetPosition(this);
            int digits = Math.Max(4, (_base + _size - 1).ToString("X", CultureInfo.InvariantCulture).Length);
            int row = (int)(p.Y / RowH);
            for (int k = 0; k < 16; k++)
            {
                double x = HexX(digits, k);
                if (p.X >= x - 2 && p.X < x + _cw * 2 + 2)
                {
                    int off = _start + row * 16 + k;
                    if (off < _size) { _sel = off; _nibble = -1; InvalidateVisual(); _owner.SafeRefresh(); }
                    return;
                }
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            ArgumentNullException.ThrowIfNull(e);
            base.OnPointerWheelChanged(e);
            _top = Math.Max(0, _top - (int)Math.Round(e.Delta.Y * 3));
            _owner.SafeRefresh();
            e.Handled = true;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            ArgumentNullException.ThrowIfNull(e);
            base.OnKeyDown(e);
            int move = e.Key switch { Key.Left => -1, Key.Right => 1, Key.Up => -16, Key.Down => 16, Key.PageUp => -16 * Rows, Key.PageDown => 16 * Rows, _ => 0 };
            if (move != 0 && _sel >= 0) { GoToKeepTop(_sel + move); e.Handled = true; return; }
            if (move != 0) { _top = Math.Max(0, _top + move / 16); _owner.SafeRefresh(); e.Handled = true; return; }
            int digit = e.Key switch { >= Key.D0 and <= Key.D9 => e.Key - Key.D0, >= Key.NumPad0 and <= Key.NumPad9 => e.Key - Key.NumPad0, >= Key.A and <= Key.F => e.Key - Key.A + 10, _ => -1 };
            if (digit >= 0 && _sel >= 0 && !_readOnly) { TypeDigit(digit); e.Handled = true; }
        }

        /// <summary>A hex digit typed on the selected byte: the high nibble, then the low one, which writes it and moves on.</summary>
        internal void TypeDigit(int digit)
        {
            int v = ValueAt(_sel);
            if (_nibble < 0) { v = (digit << 4) | (v & 0x0F); _nibble = 1; }
            else { v = (v & 0xF0) | digit; _nibble = -1; }
            _owner.Edit(_sel, (byte)v);
            if (_nibble < 0 && _sel + 1 < _size) GoToKeepTop(_sel + 1);
        }

        void GoToKeepTop(int offset)
        {
            _sel = Math.Clamp(offset, 0, Math.Max(0, _size - 1));
            if (_sel / 16 < _top) _top = _sel / 16;
            else if (_sel / 16 >= _top + Rows) _top = _sel / 16 - Rows + 1;
            _owner.SafeRefresh();
        }
    }
}
