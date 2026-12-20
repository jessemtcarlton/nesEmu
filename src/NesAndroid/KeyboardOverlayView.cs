using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using NesCore.Systems;

namespace NesAndroid;

/// <summary>
/// The on-screen keyboard of an emulated computer, drawn from the core's <see cref="InputKeyboard"/>: a semi-transparent band at
/// the bottom of the screen (its height set by dragging the grip on its top edge), multi-touch, modifiers sticky (Shift, then a
/// letter, types the shifted letter; touching Shift twice releases it), locking keys latched. A small tab at the left end of the
/// band's top edge (at the screen's bottom left while the keyboard is hidden) shows and hides it. Full size: touches outside the
/// band and the tab fall through to the touch controls and the picture under it.
/// </summary>
public sealed class KeyboardOverlayView : View
{
    readonly KeyboardInput _keys;
    readonly Paint _fill = new(PaintFlags.AntiAlias), _stroke = new(PaintFlags.AntiAlias), _text = new(PaintFlags.AntiAlias), _small = new(PaintFlags.AntiAlias);
    readonly Dictionary<int, int> _pointerBit = new(); // pointer id -> key bit it holds (-1: the grip)
    readonly float _d;
    InputKeyboard? _kb;
    float _gripY0, _frac0;

    /// <summary>Height of the band as a fraction of the view's (0.2-0.75), changed by the grip; saved by the activity.</summary>
    public float HeightFraction { get; set; } = 0.4f;
    /// <summary>Opacity of the keys (0.25-1).</summary>
    public float Opacity { get; set; } = 0.7f;
    /// <summary>The keys are shown (else only the tab that shows them).</summary>
    public bool Expanded { get; set; }
    /// <summary>Raised when the user let go of the grip or used the tab (save the height and state).</summary>
    public event Action? Resized;

    public KeyboardOverlayView(Context context, KeyboardInput keys) : base(context)
    {
        _keys = keys;
        _d = context.Resources!.DisplayMetrics!.Density;
        _stroke.SetStyle(Paint.Style.Stroke);
        _stroke.StrokeWidth = 1.2f * _d;
        _text.TextAlign = Paint.Align.Center;
        _small.TextAlign = Paint.Align.Center;
        Visibility = ViewStates.Gone;
    }

    /// <summary>The keyboard to draw (null hides the view).</summary>
    public void Show(InputKeyboard? kb)
    {
        if (kb != _kb) { _pointerBit.Clear(); _keys.ReleaseTouch(); }
        _kb = kb;
        Visibility = kb != null ? ViewStates.Visible : ViewStates.Gone;
        Invalidate();
    }

    RectF Band()
    {
        float h = Expanded ? Height * Math.Clamp(HeightFraction, 0.2f, 0.75f) : 0;
        return new RectF(0, Height - h, Width, Height);
    }

    /// <summary>The show / hide tab: on the band's top edge, at the left.</summary>
    RectF Tab()
    {
        var b = Band();
        float w = 56 * _d, h = 30 * _d;
        return new RectF(8 * _d, b.Top - h, 8 * _d + w, b.Top);
    }

    float GripHeight => 18 * _d;

    (float Unit, float X0, float Y0) Grid(InputKeyboard kb, RectF band)
    {
        float top = band.Top + GripHeight;
        float u = Math.Min(band.Width() / kb.Width, (band.Bottom - top) / kb.Height);
        float x0 = band.Left + (band.Width() - u * kb.Width) / 2, y0 = top + (band.Bottom - top - u * kb.Height) / 2;
        return (u, x0, y0);
    }

    protected override void OnDraw(Canvas canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        var kb = _kb;
        if (kb == null) return;
        var band = Band();
        int a = (int)(255 * Math.Clamp(Opacity, 0.25f, 1f));
        var tab = Tab();
        _fill.Color = Color.Argb(Math.Max(a, 160), 20, 24, 34);
        canvas.DrawRoundRect(tab, 4 * _d, 4 * _d, _fill);
        _stroke.Color = Color.Argb(220, 0, 190, 230);
        canvas.DrawRoundRect(tab, 4 * _d, 4 * _d, _stroke);
        _text.TextSize = 12 * _d;
        _text.Color = Color.Argb(240, 230, 236, 246);
        canvas.DrawText(Expanded ? "KEYS ▾" : "KEYS ▴", tab.CenterX(), tab.CenterY() + 4 * _d, _text);
        if (!Expanded) return;
        _fill.Color = Color.Argb(a * 2 / 3, 8, 10, 16);
        canvas.DrawRect(band, _fill);
        // the grip: a short bar in the middle of the top edge
        _fill.Color = Color.Argb(a, 120, 130, 150);
        float gw = 48 * _d, gy = band.Top + GripHeight / 2;
        canvas.DrawRoundRect(new RectF(band.CenterX() - gw / 2, gy - 2 * _d, band.CenterX() + gw / 2, gy + 2 * _d), 2 * _d, 2 * _d, _fill);
        var (u, x0, y0) = Grid(kb, band);
        _text.TextSize = Math.Clamp(u * 0.34f, 8 * _d, 18 * _d);
        _small.TextSize = _text.TextSize * 0.7f;
        foreach (var k in kb.Keys)
        {
            var r = new RectF(x0 + k.X * u + 1.5f * _d, y0 + k.Y * u + 1.5f * _d, x0 + (k.X + k.W) * u - 1.5f * _d, y0 + (k.Y + k.H) * u - 1.5f * _d);
            bool down = _keys.TouchDown(k.Bit);
            _fill.Color = down ? Color.Argb(a, 0, 190, 230) : Color.Argb(a, 34, 38, 52);
            canvas.DrawRoundRect(r, 3 * _d, 3 * _d, _fill);
            _stroke.Color = Color.Argb(a, 90, 100, 124);
            canvas.DrawRoundRect(r, 3 * _d, 3 * _d, _stroke);
            _text.Color = down ? Color.Black : Color.Argb(Math.Max(a, 200), 230, 236, 246);
            float ty = k.Shifted != null ? r.CenterY() + _text.TextSize * 0.55f : r.CenterY() + _text.TextSize * 0.35f;
            canvas.DrawText(Fit(k.Label, r.Width()), r.CenterX(), ty, _text);
            if (k.Shifted != null)
            {
                _small.Color = down ? Color.Black : Color.Argb(Math.Max(a, 180), 150, 160, 180);
                canvas.DrawText(k.Shifted, r.CenterX(), r.Top + _small.TextSize * 1.05f, _small);
            }
        }
    }

    string Fit(string s, float w)
    {
        while (s.Length > 1 && _text.MeasureText(s) > w * 0.92f) s = s[..^1];
        return s;
    }

    KeyboardKey? KeyAt(float x, float y)
    {
        var kb = _kb;
        if (kb == null) return null;
        var (u, x0, y0) = Grid(kb, Band());
        float gx = (x - x0) / u, gy = (y - y0) / u;
        foreach (var k in kb.Keys) if (gx >= k.X && gx < k.X + k.W && gy >= k.Y && gy < k.Y + k.H) return k;
        return null;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null || _kb == null) return false;
        int idx = e.ActionIndex, id = e.GetPointerId(idx);
        var band = Band();
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
            case MotionEventActions.PointerDown:
            {
                float x = e.GetX(idx), y = e.GetY(idx);
                if (Tab().Contains(x, y))
                {
                    Expanded = !Expanded;
                    if (!Expanded) { foreach (var (_, b) in _pointerBit) if (b >= 0) _keys.Touch(b, false); _pointerBit.Clear(); _keys.ReleaseTouch(); }
                    Invalidate();
                    Resized?.Invoke();
                    return true;
                }
                if (!Expanded || y < band.Top) return false; // above the band: not ours (touches are split per view: it goes to the controls under it)
                if (y < band.Top + GripHeight) { _pointerBit[id] = -1; _gripY0 = y; _frac0 = HeightFraction; return true; }
                if (KeyAt(x, y) is { } k) { _pointerBit[id] = k.Bit; _keys.Touch(k.Bit, true); PerformHapticFeedback(FeedbackConstants.KeyboardTap); Invalidate(); }
                return true;
            }
            case MotionEventActions.Move:
                for (int i = 0; i < e.PointerCount; i++)
                    if (_pointerBit.TryGetValue(e.GetPointerId(i), out int b) && b == -1)
                    {
                        HeightFraction = Math.Clamp(_frac0 + (_gripY0 - e.GetY(i)) / Math.Max(1, Height), 0.2f, 0.75f);
                        Invalidate();
                    }
                return true;
            case MotionEventActions.Up:
            case MotionEventActions.PointerUp:
            case MotionEventActions.Cancel:
                if (e.ActionMasked == MotionEventActions.Cancel)
                {
                    foreach (var (_, b) in _pointerBit) if (b >= 0) _keys.Touch(b, false);
                    _pointerBit.Clear();
                }
                else if (_pointerBit.Remove(id, out int bit))
                {
                    if (bit >= 0) _keys.Touch(bit, false);
                    else Resized?.Invoke();
                }
                Invalidate();
                return true;
        }
        return true;
    }
}
