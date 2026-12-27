using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using NesCore;
using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// Controller setup: a console's controller drawn large with each button's binding in a box beside it (<see cref="BindingDiagram"/>).
/// Buttons light while whatever is bound to them is held (<see cref="Held"/>); clicking a button or its box, or Enter / Space on
/// the focused box (arrow keys move between boxes), raises <see cref="ButtonActivated"/> so the screen can capture a new binding;
/// hovering shows the full binding text. Knows nothing about bindings itself: the screen hands it the texts.
/// </summary>
public sealed class BindingDiagramControl : Control
{
    /// <summary>Size and box size and spacing at 100%: the control scales the boxes with its width (the form's autoscaling sets it),
    /// at least as tall as the font needs.</summary>
    public const int DesignWidth = 770, DesignHeight = 200, BoxW = 216, BoxH = 22, Gap = 4;

    BindingDiagram? _diagram;
    ConsoleSystem _system;
    string[] _names = [];
    string[] _short = [], _full = [];
    uint _held;
    int _hover = -1, _focus, _capturing = -1;
    Bitmap? _pad;
    uint[] _buf = [];
    readonly ToolTip _tip = Tips.Track(new ToolTip { InitialDelay = 300, ReshowDelay = 100, AutoPopDelay = 15000 });

    /// <summary>A button (index into the names given to <see cref="SetButtons"/>) was clicked or chosen with Enter / Space.</summary>
    public event Action<int>? ButtonActivated;

    public BindingDiagramControl()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        TabStop = true;
        AccessibleRole = AccessibleRole.Diagram;
        AccessibleName = "Controller diagram";
    }

    /// <summary>The console drawn and its buttons in the screen's order (names in the console's own words: "Up", "A", "Turbo A").</summary>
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
        bool changed = false;
        for (int i = 0; i < _names.Length; i++)
        {
            string s = i < shortText.Count ? shortText[i] : "", f = i < fullText.Count ? fullText[i] : "";
            if (_short[i] != s || _full[i] != f) { _short[i] = s; _full[i] = f; changed = true; }
        }
        if (changed) { UpdateTip(); Invalidate(); }
    }

    /// <summary>Buttons held right now (bit n = button n): lit on the drawing, their boxes outlined.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public uint Held
    {
        get => _held;
        set { if (_held == value) return; _held = value; RenderPad(); Invalidate(); }
    }

    /// <summary>The button waiting for a new binding (its box shows "Press..."), or -1.</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public int Capturing
    {
        get => _capturing;
        set { if (_capturing == value) return; _capturing = value; Invalidate(); }
    }

    /// <summary>The layout as drawn now (tests, selftest).</summary>
    public BindingDiagram? Diagram => _diagram;

    float K => Math.Max(0.5f, Math.Min(Width / (float)DesignWidth, Height / (float)DesignHeight));

    void Rebuild()
    {
        _diagram = null;
        if (_names.Length == 0 || Width < 50 || Height < 50) { Invalidate(); return; }
        float k = K, boxH = Math.Max(BoxH * k, Font.Height + 6 * k), gap = Gap * k;
        var d = BindingDiagram.Build(_system, _names, Width, Height - 4 * k, BoxW * k, boxH, gap, BindingDiagram.Lead * k, 4 * k, Height - 1);
        // a tall column: smaller boxes rather than spilling out of the control
        for (int tries = 0; d.Height > Height && tries < 6; tries++)
        {
            boxH *= 0.9f; gap *= 0.8f;
            d = BindingDiagram.Build(_system, _names, Width, Height - 4 * k, BoxW * k, boxH, gap, BindingDiagram.Lead * k, 4 * k, Height - 1);
        }
        _diagram = d;
        _pad?.Dispose();
        _pad = new Bitmap(d.PadPixelW, d.PadPixelH, PixelFormat.Format32bppPArgb);
        _buf = new uint[d.PadPixelW * d.PadPixelH];
        RenderPad();
        Invalidate();
    }

    unsafe void RenderPad()
    {
        if (_diagram == null || _pad == null) return;
        _diagram.RenderPad(_held, _buf);
        var bits = _pad.LockBits(new Rectangle(0, 0, _pad.Width, _pad.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        try
        {
            for (int y = 0; y < _pad.Height; y++)
                _buf.AsSpan(y * _pad.Width, _pad.Width).CopyTo(new Span<uint>((byte*)bits.Scan0 + y * bits.Stride, _pad.Width));
        }
        finally { _pad.UnlockBits(bits); }
    }

    protected override void OnSizeChanged(EventArgs e) { base.OnSizeChanged(e); Rebuild(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(BackColor);
        var d = _diagram;
        if (d == null) return;
        float k = K;
        if (_pad != null) g.DrawImageUnscaled(_pad, (int)d.PadX, (int)d.PadY);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int nameW = 0;
        foreach (var n in _names) nameW = Math.Max(nameW, TextRenderer.MeasureText(g, n, Font).Width);
        using var lead = new Pen(Theme.Muted, Math.Max(1, k));
        using var leadHot = new Pen(Theme.Cyan, 2 * k);
        foreach (var c in d.Callouts)
        {
            if (float.IsNaN(c.AnchorX)) continue; // a button the controller has no place for (turbo): just its box
            bool hot = c.Button == _hover || (Focused && c.Button == _focus) || c.Button == _capturing;
            float ex = c.Right ? c.X - 4 * k : c.X + c.W + 4 * k;
            g.DrawLine(hot ? leadHot : lead, c.LeaderX, c.LeaderY, ex, c.LeaderY);
            g.DrawLine(hot ? leadHot : lead, ex, c.LeaderY, c.AnchorX, c.AnchorY);
            float r = 2.5f * k;
            using var dot = new SolidBrush(hot ? Theme.Cyan : Theme.Ink);
            g.FillEllipse(dot, c.AnchorX - r, c.AnchorY - r, 2 * r, 2 * r);
        }
        g.SmoothingMode = SmoothingMode.None;
        foreach (var c in d.Callouts)
        {
            int i = c.Button;
            bool held = (_held & 1u << i) != 0, capturing = i == _capturing, hot = i == _hover || (Focused && i == _focus);
            var box = Rectangle.Round(new RectangleF(c.X, c.Y, c.W - 1, c.H - 1));
            using (var bg = new SolidBrush(capturing ? Theme.Waiting : hot ? Theme.Hover : Theme.Raised)) g.FillRectangle(bg, box);
            using (var edge = new Pen(held ? Theme.Cyan : hot ? Theme.Cyan : Theme.Edge, held || hot ? 2 * k : Math.Max(1, k)))
            {
                edge.Alignment = PenAlignment.Inset;
                g.DrawRectangle(edge, box);
            }
            int pad = (int)(6 * k);
            var nameRect = new Rectangle(box.X + pad, box.Y, nameW, box.Height);
            var textRect = new Rectangle(nameRect.Right + pad, box.Y, box.Right - nameRect.Right - 2 * pad, box.Height);
            const TextFormatFlags f = TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, c.Name, Font, nameRect, held ? Theme.Cyan : Theme.Dim, f);
            TextRenderer.DrawText(g, capturing ? "Press…" : _short[i], Font, textRect, Theme.Ink, f);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int h = _diagram?.HitTest(e.X, e.Y) ?? -1;
        if (h == _hover) return;
        _hover = h;
        Cursor = h >= 0 ? Cursors.Hand : Cursors.Default;
        UpdateTip();
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (_hover >= 0) { _hover = -1; UpdateTip(); Invalidate(); } }

    void UpdateTip()
    {
        int i = _hover >= 0 ? _hover : Focused ? _focus : -1;
        string t = i >= 0 && i < _names.Length ? _names[i] + ": " + _full[i] : "";
        if (_tip.GetToolTip(this) != t) _tip.SetToolTip(this, t);
        AccessibleDescription = t;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        int h = _diagram?.HitTest(e.X, e.Y) ?? -1;
        if (h < 0) return;
        _focus = h;
        Focus();
        ButtonActivated?.Invoke(h);
    }

    protected override bool IsInputKey(Keys keyData) => (keyData & Keys.KeyCode) is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(keyData);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var d = _diagram;
        if (d == null || _names.Length == 0) return;
        var cur = d.Callouts[Math.Clamp(_focus, 0, _names.Length - 1)];
        int next = -1;
        switch (e.KeyCode)
        {
            case Keys.Up or Keys.Down:
            {
                // the nearest box above / below in the same column
                bool down = e.KeyCode == Keys.Down;
                float best = float.MaxValue;
                foreach (var c in d.Callouts)
                    if (c.Right == cur.Right && (down ? c.Y > cur.Y : c.Y < cur.Y) && Math.Abs(c.Y - cur.Y) < best) { best = Math.Abs(c.Y - cur.Y); next = c.Button; }
                break;
            }
            case Keys.Left or Keys.Right:
            {
                // the box level with this one in the other column
                bool right = e.KeyCode == Keys.Right;
                if (right == cur.Right) break;
                float best = float.MaxValue;
                foreach (var c in d.Callouts)
                    if (c.Right == right && Math.Abs(c.Y - cur.Y) < best) { best = Math.Abs(c.Y - cur.Y); next = c.Button; }
                break;
            }
            case Keys.Enter or Keys.Space:
                e.Handled = e.SuppressKeyPress = true;
                ButtonActivated?.Invoke(cur.Button);
                return;
        }
        if (next >= 0) { _focus = next; e.Handled = true; UpdateTip(); Invalidate(); }
    }

    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); UpdateTip(); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _pad?.Dispose(); _tip.Dispose(); }
        base.Dispose(disposing);
    }
}
