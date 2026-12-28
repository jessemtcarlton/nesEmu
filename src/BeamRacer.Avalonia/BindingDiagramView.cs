using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using NesCore;
using NesCore.Systems;
using Brand = NesCore.Branding.Theme;

namespace BeamRacer.CrossPlatform;

/// <summary>
/// The Controllers window's drawing of a console's controller with each button's binding in a box beside it: the shared layout
/// and pad picture (<see cref="BindingDiagram"/>), drawn as the Windows app's BindingDiagramControl draws it. Buttons light while
/// what is bound to them is held (<see cref="Held"/>); clicking a button or its box, or Enter / Space on the focused box (arrow
/// keys move between boxes), raises <see cref="ButtonActivated"/>; hovering shows the full binding text.
/// </summary>
sealed class BindingDiagramView : Control
{
    /// <summary>Size and box size and spacing at 100%, as the Windows app's.</summary>
    public const int DesignWidth = 770, DesignHeight = 200, BoxW = 216, BoxH = 22, Gap = 4;

    BindingDiagram? _diagram;
    ConsoleSystem _system;
    string[] _names = [];
    string[] _short = [], _full = [];
    uint _held;
    int _hover = -1, _focus, _capturing = -1;
    WriteableBitmap? _pad;
    uint[] _buf = [];
    Size _builtFor;
    static readonly Typeface Face = new(FontFamily.Default);
    const double FontSize = 12;

    /// <summary>A button (index into the names given to <see cref="SetButtons"/>) was clicked or chosen with Enter / Space.</summary>
    public event Action<int>? ButtonActivated;

    public BindingDiagramView()
    {
        Focusable = true;
        Width = DesignWidth; Height = DesignHeight;
    }

    /// <summary>The console drawn and its buttons in the screen's order.</summary>
    public void SetButtons(ConsoleSystem system, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (system == _system && names.SequenceEqual(_names)) return;
        _system = system;
        _names = [.. names];
        _short = new string[_names.Length]; _full = new string[_names.Length];
        _held = 0; _hover = -1; _capturing = -1; _focus = 0;
        Rebuild();
    }

    /// <summary>Each button's binding: <paramref name="shortText"/> in its box, <paramref name="fullText"/> when hovered.</summary>
    public void SetBindings(IReadOnlyList<string> shortText, IReadOnlyList<string> fullText)
    {
        ArgumentNullException.ThrowIfNull(shortText);
        ArgumentNullException.ThrowIfNull(fullText);
        for (int i = 0; i < _names.Length; i++)
        {
            _short[i] = i < shortText.Count ? shortText[i] : "";
            _full[i] = i < fullText.Count ? fullText[i] : "";
        }
        UpdateTip();
        InvalidateVisual();
    }

    /// <summary>Buttons held now (bit n = button n).</summary>
    public uint Held
    {
        get => _held;
        set { if (_held == value) return; _held = value; RenderPad(); InvalidateVisual(); }
    }

    /// <summary>The button waiting for a new binding (its box shows "Press..."), or -1.</summary>
    public int Capturing
    {
        get => _capturing;
        set { if (_capturing == value) return; _capturing = value; InvalidateVisual(); }
    }

    /// <summary>The layout as drawn now (selftest).</summary>
    public BindingDiagram? Diagram => _diagram;

    /// <summary>The tip shown now (selftest).</summary>
    public string TipText => ToolTip.GetTip(this) as string ?? "";

    double K => Math.Max(0.5, Math.Min(Bounds.Width / DesignWidth, Bounds.Height / DesignHeight));

    void Rebuild()
    {
        _diagram = null;
        double w = Bounds.Width > 0 ? Bounds.Width : Width, h = Bounds.Height > 0 ? Bounds.Height : Height;
        _builtFor = new Size(w, h);
        if (_names.Length == 0 || w < 50 || h < 50) { InvalidateVisual(); return; }
        float k = (float)Math.Max(0.5, Math.Min(w / DesignWidth, h / DesignHeight)), boxH = Math.Max(BoxH * k, (float)FontSize + 10 * k), gap = Gap * k;
        var d = BindingDiagram.Build(_system, _names, (float)w, (float)h - 4 * k, BoxW * k, boxH, gap, BindingDiagram.Lead * k, 4 * k, (float)h - 1);
        for (int tries = 0; d.Height > h && tries < 6; tries++)
        {
            boxH *= 0.9f; gap *= 0.8f;
            d = BindingDiagram.Build(_system, _names, (float)w, (float)h - 4 * k, BoxW * k, boxH, gap, BindingDiagram.Lead * k, 4 * k, (float)h - 1);
        }
        _diagram = d;
        _pad?.Dispose();
        _pad = new WriteableBitmap(new PixelSize(d.PadPixelW, d.PadPixelH), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        _buf = new uint[d.PadPixelW * d.PadPixelH];
        RenderPad();
        InvalidateVisual();
    }

    void RenderPad()
    {
        if (_diagram == null || _pad == null) return;
        _diagram.RenderPad(_held, _buf);
        using var fb = _pad.Lock();
        int w = fb.Size.Width;
        var ints = MemoryMarshal.Cast<uint, int>(_buf.AsSpan());
        for (int y = 0; y < fb.Size.Height; y++) Marshal.Copy(ints.Slice(y * w, w).ToArray(), 0, fb.Address + y * fb.RowBytes, w);
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); if (e.NewSize != _builtFor) Rebuild(); }

    static IBrush B(uint argb) => new SolidColorBrush(Color.FromUInt32(argb));

    FormattedText Text(string s, uint color) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, FontSize, B(color));

    public override void Render(DrawingContext g)
    {
        ArgumentNullException.ThrowIfNull(g);
        g.FillRectangle(B(Brand.Night), new Rect(Bounds.Size));
        var d = _diagram;
        if (d == null) return;
        double k = K;
        if (_pad != null) g.DrawImage(_pad, new Rect(d.PadX, d.PadY, _pad.PixelSize.Width, _pad.PixelSize.Height));
        double nameW = 0;
        foreach (var n in _names) nameW = Math.Max(nameW, Text(n, Brand.Dim).Width);
        var lead = new Pen(B(Brand.Muted), Math.Max(1, k));
        var leadHot = new Pen(B(Brand.Cyan), 2 * k);
        foreach (var c in d.Callouts)
        {
            if (float.IsNaN(c.AnchorX)) continue; // a button the controller has no place for (turbo): just its box
            bool hot = c.Button == _hover || (IsFocused && c.Button == _focus) || c.Button == _capturing;
            double ex = c.Right ? c.X - 4 * k : c.X + c.W + 4 * k;
            g.DrawLine(hot ? leadHot : lead, new Point(c.LeaderX, c.LeaderY), new Point(ex, c.LeaderY));
            g.DrawLine(hot ? leadHot : lead, new Point(ex, c.LeaderY), new Point(c.AnchorX, c.AnchorY));
            double r = 2.5 * k;
            g.DrawEllipse(B(hot ? Brand.Cyan : Brand.Ink), null, new Point(c.AnchorX, c.AnchorY), r, r);
        }
        foreach (var c in d.Callouts)
        {
            int i = c.Button;
            bool held = (_held & 1u << i) != 0, capturing = i == _capturing, hot = i == _hover || (IsFocused && i == _focus);
            var box = new Rect(Math.Round(c.X), Math.Round(c.Y), Math.Round(c.W) - 1, Math.Round(c.H) - 1);
            uint fill = capturing ? Brand.Mix(Brand.Raised, Brand.Amber, 0.35f) : hot ? Brand.Mix(Brand.Raised, Brand.Rim, 0.6f) : Brand.Raised;
            double edge = held || hot ? 2 * k : Math.Max(1, k);
            g.DrawRectangle(B(fill), new Pen(B(held || hot ? Brand.Cyan : Brand.Edge), edge), box.Deflate(edge / 2));
            double pad = 6 * k;
            using (g.PushClip(box))
            {
                var name = Text(c.Name, held ? Brand.Cyan : Brand.Dim);
                g.DrawText(name, new Point(box.X + pad, box.Y + (box.Height - name.Height) / 2));
                var text = Text(capturing ? "Press…" : _short[i], Brand.Ink);
                text.MaxTextWidth = Math.Max(1, box.Width - nameW - 3 * pad);
                text.MaxLineCount = 1;
                text.Trimming = TextTrimming.CharacterEllipsis;
                g.DrawText(text, new Point(box.X + 2 * pad + nameW, box.Y + (box.Height - text.Height) / 2));
            }
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        var p = e.GetPosition(this);
        int h = _diagram?.HitTest((float)p.X, (float)p.Y) ?? -1;
        if (h == _hover) return;
        _hover = h;
        Cursor = h >= 0 ? new Cursor(StandardCursorType.Hand) : Cursor.Default;
        UpdateTip();
        InvalidateVisual();
    }

    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); if (_hover >= 0) { _hover = -1; UpdateTip(); InvalidateVisual(); } }

    void UpdateTip()
    {
        int i = _hover >= 0 ? _hover : IsFocused ? _focus : -1;
        string t = i >= 0 && i < _names.Length ? _names[i] + ": " + _full[i] : "";
        ToolTip.SetTip(this, t.Length > 0 ? t : null);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        var p = e.GetPosition(this);
        int h = _diagram?.HitTest((float)p.X, (float)p.Y) ?? -1;
        if (h < 0) return;
        Activate(h);
    }

    /// <summary>Chooses button <paramref name="i"/> as a click would.</summary>
    public void Activate(int i)
    {
        _focus = i;
        Focus();
        ButtonActivated?.Invoke(i);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var d = _diagram;
        if (d == null || _names.Length == 0 || e.Handled) return;
        var cur = d.Callouts[Math.Clamp(_focus, 0, _names.Length - 1)];
        int next = -1;
        switch (e.Key)
        {
            case Key.Up or Key.Down:
            {
                bool down = e.Key == Key.Down;
                float best = float.MaxValue;
                foreach (var c in d.Callouts)
                    if (c.Right == cur.Right && (down ? c.Y > cur.Y : c.Y < cur.Y) && Math.Abs(c.Y - cur.Y) < best) { best = Math.Abs(c.Y - cur.Y); next = c.Button; }
                break;
            }
            case Key.Left or Key.Right:
            {
                bool right = e.Key == Key.Right;
                if (right == cur.Right) break;
                float best = float.MaxValue;
                foreach (var c in d.Callouts)
                    if (c.Right == right && Math.Abs(c.Y - cur.Y) < best) { best = Math.Abs(c.Y - cur.Y); next = c.Button; }
                break;
            }
            case Key.Enter or Key.Space:
                e.Handled = true;
                ButtonActivated?.Invoke(cur.Button);
                return;
        }
        if (next >= 0) { _focus = next; e.Handled = true; UpdateTip(); InvalidateVisual(); }
    }

    protected override void OnGotFocus(GotFocusEventArgs e) { base.OnGotFocus(e); UpdateTip(); InvalidateVisual(); }
    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e) { base.OnLostFocus(e); InvalidateVisual(); }
}
