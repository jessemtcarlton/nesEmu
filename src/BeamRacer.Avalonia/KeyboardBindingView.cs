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
/// The Controllers window's Keyboard tab drawing, as the Windows app's KeyboardBindingControl: every key of the emulated
/// keyboard with its legend and, under it, the PC keys bound to it. Click a key, then press the PC key (by position; Esc
/// cancels); right-click a key, or press the Menu key over it while no key waits, for Clear and Default. The editing is the
/// shared <see cref="KeyboardBindingEditor"/>.
/// </summary>
sealed class KeyboardBindingView : Control
{
    readonly KeyboardBindingEditor _ed;
    KeyboardKey? _hover, _menuKey;
    readonly MenuItem _clear = new() { Header = KeyboardBindingEditor.ClearItem }, _default = new() { Header = KeyboardBindingEditor.DefaultItem };

    public KeyboardBindingView(KeyboardBindingEditor editor)
    {
        _ed = editor;
        Focusable = true;
        ClipToBounds = true;
        ToolTip.SetTip(this, KeyboardBindingEditor.ViewTip);
        _clear.Click += (_, _) => { if (_menuKey is { } k) Said(_ed.Clear(k)); };
        _default.Click += (_, _) => { if (_menuKey is { } k) Said(_ed.Default(k)); };
        ContextMenu = new ContextMenu { ItemsSource = new[] { _clear, _default } };
        ContextMenu.Opening += (_, e) => { if (_menuKey == null) e.Cancel = true; };
    }

    /// <summary>A line for the window's status.</summary>
    public event Action<string>? Status;

    public KeyboardBindingEditor Editor => _ed;

    void Said(string text) { InvalidateVisual(); Status?.Invoke(text); }

    float Unit => (float)Math.Min((Bounds.Width - 8) / _ed.Keyboard.Width, (Bounds.Height - 8) / _ed.Keyboard.Height);

    KeyboardKey? KeyAt(Point p) { float u = Unit; return u <= 0 ? null : _ed.KeyAt((float)(p.X - 4) / u, (float)(p.Y - 4) / u); }

    protected override Size MeasureOverride(Size availableSize) => new(Math.Min(availableSize.Width, 770), Math.Min(availableSize.Height, 520));

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        var k = KeyAt(e.GetPosition(this));
        if (k != _hover) { _hover = k; InvalidateVisual(); }
    }

    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); _hover = null; InvalidateVisual(); }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        Focus();
        var pt = e.GetCurrentPoint(this);
        var k = KeyAt(pt.Position);
        _menuKey = null;
        if (k == null) { _ed.StopWaiting(); InvalidateVisual(); return; }
        if (pt.Properties.IsRightButtonPressed) { _ed.StopWaiting(); _menuKey = k; InvalidateVisual(); return; } // the context menu opens on release
        Said(_ed.Wait(k));
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (_ed.Waiting == null && _hover != null && (e.Key == Key.Apps || (e.Key == Key.F10 && e.KeyModifiers.HasFlag(KeyModifiers.Shift))))
        {
            _menuKey = _hover;
            ContextMenu?.Open(this);
            e.Handled = true;
            return;
        }
        if (TakeKey(e.Key == Key.Escape, AvaloniaKeys.ToHid(e.PhysicalKey))) { e.Handled = true; return; }
        base.OnKeyDown(e);
    }

    /// <summary>A key went down while a key waits (the window forwards every key while one does): true when it was taken.</summary>
    public bool TakeKey(bool escape, int hid)
    {
        if (_ed.Take(hid, escape) is not { } said) return false;
        Said(said);
        return true;
    }

    // ---- the selftest's handles
    internal void TestClick(KeyboardKey k) => Said(_ed.Wait(k));
    internal void TestMenu(KeyboardKey k, bool clear) { _menuKey = k; (clear ? _clear : _default).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.FillRectangle(new SolidColorBrush(Color.FromUInt32(Brand.Void)), new Rect(Bounds.Size));
        float u = Unit;
        if (u <= 0) return;
        var face = new SolidColorBrush(Color.FromUInt32(Brand.Raised));
        var ink = new SolidColorBrush(Color.FromUInt32(Brand.Ink));
        var dim = new SolidColorBrush(Color.FromUInt32(Brand.Dim));
        var cyan = new SolidColorBrush(Color.FromUInt32(Brand.Cyan));
        var edge = new Pen(new SolidColorBrush(Color.FromUInt32(Brand.Edge)), 1);
        var wait = new Pen(new SolidColorBrush(Color.FromUInt32(Brand.Amber)), 2);
        var hover = new Pen(cyan, 1.5);
        var face1 = new Typeface(FontFamily.Default);
        double legend = Math.Clamp(u / 4f, 7, 13), small = Math.Clamp(u / 5f, 6, 11);
        foreach (var k in _ed.Keyboard.Keys)
        {
            var r = new Rect(4 + k.X * u + 1, 4 + k.Y * u + 1, Math.Max(1, k.W * u - 2), Math.Max(1, k.H * u - 2));
            context.DrawRectangle(face, k == _ed.Waiting ? wait : k == _hover ? hover : edge, r);
            double y = r.Y + 1;
            if (k.Shifted != null)
            {
                var sh = Text(k.Shifted, face1, small, dim);
                context.DrawText(sh, new Point(r.X + 2, y));
                y += sh.Height;
            }
            context.DrawText(Text(k.Label, face1, legend, ink), new Point(r.X + 2, y));
            var bound = Text(_ed.BoundText(k), face1, small, k == _ed.Waiting || _ed.IsBound(k) ? cyan : dim);
            bound.MaxTextWidth = Math.Max(1, r.Width - 4);
            bound.MaxLineCount = 1;
            context.DrawText(bound, new Point(r.X + 2, r.Bottom - bound.Height - 1));
        }
    }

    static FormattedText Text(string s, Typeface face, double size, IBrush brush) =>
        new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, size, brush) { Trimming = TextTrimming.CharacterEllipsis };
}
