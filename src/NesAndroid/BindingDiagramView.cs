using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using NesCore.Systems;
using Theme = NesCore.Branding.Theme;

namespace NesAndroid;

/// <summary>
/// Controller setup (Buttons tab): the console's controller drawn with each button's binding in a box beside it
/// (<see cref="BindingDiagram"/>, the same drawing as the input display). Buttons light while held; tapping a button or its box,
/// or D-pad centre / pad A on the focused box (the D-pad moves between boxes, and out of the diagram at its edges), raises
/// <see cref="ButtonActivated"/>. Knows nothing about bindings: the screen hands it the texts.
/// </summary>
public sealed class BindingDiagramView : View
{
    BindingDiagram? _diagram;
    ConsoleSystem _system;
    string[] _names = [];
    string[] _text = [];
    uint _held;
    int _focus, _capturing = -1, _builtW = -1;
    Bitmap? _pad;
    uint[] _buf = [];
    int[] _argb = [];
    readonly float _d;
    readonly Paint _fill = new() { AntiAlias = true }, _line = new() { AntiAlias = true }, _text1 = new() { AntiAlias = true }, _text2 = new() { AntiAlias = true };
    readonly Paint _bmp = new() { FilterBitmap = false };

    /// <summary>A button (index into the names given to <see cref="SetButtons"/>) was tapped or chosen with the D-pad.</summary>
    public event Action<int>? ButtonActivated;

    public BindingDiagramView(Context c) : base(c)
    {
        _d = c.Resources!.DisplayMetrics!.Density;
        Focusable = true;
        FocusableInTouchMode = false;
        _line.SetStyle(Paint.Style.Stroke);
        _text1.TextSize = Android.Util.TypedValue.ApplyDimension(Android.Util.ComplexUnitType.Sp, 11, c.Resources.DisplayMetrics);
        _text1.SetTypeface(UiUtil.Body(c));
        _text2.TextSize = Android.Util.TypedValue.ApplyDimension(Android.Util.ComplexUnitType.Sp, 12, c.Resources.DisplayMetrics);
        _text2.SetTypeface(UiUtil.Semi(c));
        ContentDescription = "Controller diagram";
    }

    /// <summary>The console drawn and its buttons in the screen's order.</summary>
    public void SetButtons(ConsoleSystem system, IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        if (system == _system && names.SequenceEqual(_names)) return;
        _system = system;
        _names = [.. names];
        _text = new string[_names.Length];
        _held = 0; _capturing = -1; _focus = 0; _builtW = -1;
        RequestLayout();
        Invalidate();
    }

    /// <summary>Each button's binding text (shown in its box).</summary>
    public void SetBindings(IReadOnlyList<string> text)
    {
        ArgumentNullException.ThrowIfNull(text);
        for (int i = 0; i < _names.Length; i++) _text[i] = i < text.Count ? text[i] : "";
        ContentDescription = "Controller diagram: " + string.Join(", ", _names.Select((n, i) => n + " " + _text[i]));
        Invalidate();
    }

    /// <summary>Held buttons (bit n = button n).</summary>
    public uint Held
    {
        get => _held;
        set { if (_held == value) return; _held = value; RenderPad(); Invalidate(); }
    }

    /// <summary>The button waiting for a new binding, or -1.</summary>
    public int Capturing
    {
        get => _capturing;
        set { if (_capturing == value) return; _capturing = value; if (value >= 0) _focus = value; Invalidate(); }
    }

    /// <summary>The layout as drawn (tests).</summary>
    public BindingDiagram? Diagram => _diagram;

    /// <summary>Box width for a view this wide: under a third of it (the drawing gets the rest), between 90 and 200 dp.</summary>
    float BoxW(int w) => Math.Clamp(w / 3.6f, 90 * _d, 200 * _d);

    void Build(int w)
    {
        if (w == _builtW && _diagram != null) return;
        _builtW = w;
        _diagram = null;
        if (_names.Length == 0 || w < 100) return;
        var fm = _text1.GetFontMetrics()!;
        var fm2 = _text2.GetFontMetrics()!;
        float boxH = (fm.Descent - fm.Ascent) + (fm2.Descent - fm2.Ascent) + 10 * _d;
        var d = BindingDiagram.Build(_system, _names, w, 200 * _d, BoxW(w), boxH, 4 * _d, 12 * _d, 4 * _d);
        _diagram = d;
        _pad?.Recycle();
        _pad = Bitmap.CreateBitmap(d.PadPixelW, d.PadPixelH, Bitmap.Config.Argb8888!)!;
        _buf = new uint[d.PadPixelW * d.PadPixelH];
        _argb = new int[_buf.Length];
        RenderPad();
    }

    void RenderPad()
    {
        if (_diagram == null || _pad == null) return;
        _diagram.RenderPad(_held, _buf);
        // premultiplied -> straight ARGB (SetPixels takes straight colours)
        for (int i = 0; i < _buf.Length; i++)
        {
            uint v = _buf[i], a = v >> 24;
            if (a is 0 or 255) { _argb[i] = (int)v; continue; }
            uint r = Math.Min(255u, (v >> 16 & 0xFF) * 255 / a), g = Math.Min(255u, (v >> 8 & 0xFF) * 255 / a), b = Math.Min(255u, (v & 0xFF) * 255 / a);
            _argb[i] = (int)(a << 24 | r << 16 | g << 8 | b);
        }
        _pad.SetPixels(_argb, 0, _pad.Width, 0, 0, _pad.Width, _pad.Height);
    }

    protected override void OnMeasure(int widthMeasureSpec, int heightMeasureSpec)
    {
        int w = MeasureSpec.GetSize(widthMeasureSpec);
        Build(w);
        SetMeasuredDimension(w, _diagram == null ? 0 : (int)Math.Ceiling(_diagram.Height) + 2);
    }

    static Color C(uint argb) => new(unchecked((int)argb));

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        Build(Width);
        var d = _diagram;
        if (d == null) return;
        if (_pad != null) canvas.DrawBitmap(_pad, MathF.Round(d.PadX), MathF.Round(d.PadY), _bmp);
        bool focused = IsFocused;
        foreach (var c in d.Callouts)
        {
            if (float.IsNaN(c.AnchorX)) continue;
            bool hot = (focused && c.Button == _focus) || c.Button == _capturing;
            _line.Color = hot ? UiUtil.Accent : C(Theme.Muted);
            _line.StrokeWidth = hot ? 2 * _d : Math.Max(1, _d);
            float ex = c.Right ? c.X - 4 * _d : c.X + c.W + 4 * _d;
            canvas.DrawLine(c.LeaderX, c.LeaderY, ex, c.LeaderY, _line);
            canvas.DrawLine(ex, c.LeaderY, c.AnchorX, c.AnchorY, _line);
            _fill.Color = hot ? UiUtil.Accent : UiUtil.Fg;
            canvas.DrawCircle(c.AnchorX, c.AnchorY, 2 * _d, _fill);
        }
        float pad = 6 * _d;
        foreach (var c in d.Callouts)
        {
            int i = c.Button;
            bool held = (_held & 1u << i) != 0, capturing = i == _capturing, hot = focused && i == _focus;
            _fill.Color = capturing ? C(Theme.Mix(Theme.Raised, Theme.Amber, 0.35f)) : UiUtil.Panel;
            canvas.DrawRoundRect(c.X, c.Y, c.X + c.W, c.Y + c.H, 4 * _d, 4 * _d, _fill);
            _line.Color = held || hot ? UiUtil.Accent : C(Theme.Edge);
            _line.StrokeWidth = held || hot ? 2 * _d : Math.Max(1, _d);
            float inset = _line.StrokeWidth / 2;
            canvas.DrawRoundRect(c.X + inset, c.Y + inset, c.X + c.W - inset, c.Y + c.H - inset, 4 * _d, 4 * _d, _line);
            var fm = _text1.GetFontMetrics()!;
            float y1 = c.Y + 4 * _d - fm.Ascent;
            _text1.Color = held ? UiUtil.Accent : UiUtil.Dim;
            canvas.DrawText(c.Name, c.X + pad, y1, _text1);
            _text2.Color = UiUtil.Fg;
            string t = capturing ? "press…" : _text[i];
            int n = _text2.BreakText(t, true, c.W - 2 * pad, null);
            if (n < t.Length) t = t[..Math.Max(0, _text2.BreakText(t, true, c.W - 2 * pad - _text2.MeasureText("…"), null))] + "…";
            canvas.DrawText(t, c.X + pad, y1 + fm.Descent - _text2.GetFontMetrics()!.Ascent + 2 * _d, _text2);
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null || _diagram == null) return base.OnTouchEvent(e);
        if (e.Action == MotionEventActions.Down) return _diagram.HitTest(e.GetX(), e.GetY()) >= 0;
        if (e.Action == MotionEventActions.Up)
        {
            int h = _diagram.HitTest(e.GetX(), e.GetY());
            if (h >= 0) { _focus = h; PerformClick(); ButtonActivated?.Invoke(h); Invalidate(); }
            return true;
        }
        return true;
    }

    public override bool PerformClick() { base.PerformClick(); return true; }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        var d = _diagram;
        if (d == null || _names.Length == 0) return base.OnKeyDown(keyCode, e);
        var cur = d.Callouts[Math.Clamp(_focus, 0, _names.Length - 1)];
        int next = -1;
        switch (keyCode)
        {
            case Keycode.DpadUp or Keycode.DpadDown:
            {
                bool down = keyCode == Keycode.DpadDown;
                float best = float.MaxValue;
                foreach (var c in d.Callouts)
                    if (c.Right == cur.Right && (down ? c.Y > cur.Y : c.Y < cur.Y) && Math.Abs(c.Y - cur.Y) < best) { best = Math.Abs(c.Y - cur.Y); next = c.Button; }
                break;
            }
            case Keycode.DpadLeft or Keycode.DpadRight:
            {
                bool right = keyCode == Keycode.DpadRight;
                if (right == cur.Right) break;
                float best = float.MaxValue;
                foreach (var c in d.Callouts)
                    if (c.Right == right && Math.Abs(c.Y - cur.Y) < best) { best = Math.Abs(c.Y - cur.Y); next = c.Button; }
                break;
            }
            case Keycode.DpadCenter or Keycode.Enter or Keycode.ButtonA:
                ButtonActivated?.Invoke(cur.Button);
                return true;
        }
        if (next < 0) return base.OnKeyDown(keyCode, e); // the edge: focus leaves the diagram
        _focus = next;
        Invalidate();
        return true;
    }

    protected override void OnFocusChanged(bool gainFocus, FocusSearchDirection direction, Rect? previouslyFocusedRect)
    {
        base.OnFocusChanged(gainFocus, direction, previouslyFocusedRect);
        Invalidate();
    }

    protected override void OnDetachedFromWindow()
    {
        base.OnDetachedFromWindow();
        _pad?.Recycle();
        _pad = null;
        _builtW = -1;
    }
}
