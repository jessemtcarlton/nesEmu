using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;

namespace NesAndroid;

/// <summary>
/// The on-screen Family BASIC keyboard: a grid of the keyboard's keys in its own rows (function keys, digits, letters, the
/// arrow keys), drawn here (no images). Multi-touch: a key is held while a finger is on it. CTR, SHIFT and GRPH are sticky:
/// a tap holds them until the next other key is released. <see cref="Changed"/> fires on the UI thread whenever the set of
/// held keys changes (<see cref="Held"/>); a physical keyboard's keys are merged in by the activity.
/// </summary>
public sealed class FamilyKeyboardView : View
{
    // rows of (key cap, width in key units)
    static readonly (string Key, float W)[][] KeyRows =
    {
        new[] { ("F1", 1f), ("F2", 1f), ("F3", 1f), ("F4", 1f), ("F5", 1f), ("F6", 1f), ("F7", 1f), ("F8", 1f), ("CLR HOME", 1.5f), ("INS", 1f), ("DEL", 1f) },
        new[] { ("ESC", 1f), ("1", 1f), ("2", 1f), ("3", 1f), ("4", 1f), ("5", 1f), ("6", 1f), ("7", 1f), ("8", 1f), ("9", 1f), ("0", 1f), ("-", 1f), ("^", 1f), ("¥", 1f), ("STOP", 1.2f) },
        new[] { ("CTR", 1.4f), ("Q", 1f), ("W", 1f), ("E", 1f), ("R", 1f), ("T", 1f), ("Y", 1f), ("U", 1f), ("I", 1f), ("O", 1f), ("P", 1f), ("@", 1f), ("[", 1f), ("RETURN", 1.8f) },
        new[] { ("KANA", 1.6f), ("A", 1f), ("S", 1f), ("D", 1f), ("F", 1f), ("G", 1f), ("H", 1f), ("J", 1f), ("K", 1f), ("L", 1f), (";", 1f), (":", 1f), ("]", 1f), ("UP", 1.2f) },
        new[] { ("LSHIFT", 1.8f), ("Z", 1f), ("X", 1f), ("C", 1f), ("V", 1f), ("B", 1f), ("N", 1f), ("M", 1f), (",", 1f), (".", 1f), ("/", 1f), ("_", 1f), ("RSHIFT", 1.6f) },
        new[] { ("GRPH", 1.6f), ("SPACE", 7f), ("LEFT", 1.2f), ("DOWN", 1.2f), ("RIGHT", 1.2f) },
    };

    readonly List<(RectF Rect, int Code, string Label)> _keys = new();
    readonly Dictionary<int, int> _pointerKey = new(); // pointer id -> key code
    readonly HashSet<int> _sticky = new();
    readonly Paint _keyPaint = new() { AntiAlias = true }, _textPaint = new() { AntiAlias = true, TextAlign = Paint.Align.Center };
    readonly float _density;
    int _builtW = -1, _builtH = -1;

    /// <summary>The held keys changed (UI thread).</summary>
    public event Action? Changed;

    public FamilyKeyboardView(Context c) : base(c)
    {
        _density = c.Resources!.DisplayMetrics!.Density;
        _textPaint.Color = Color.White;
        _textPaint.SetTypeface(Typeface.Monospace);
    }

    static bool IsSticky(int code) => code == FamilyKeyboard.Ctr || code == FamilyKeyboard.LeftShift || code == FamilyKeyboard.RightShift || code == FamilyKeyboard.Grph;

    static string Label(string key) => key switch
    {
        "LSHIFT" or "RSHIFT" => "SHIFT", "CLR HOME" => "CLR", "RETURN" => "RET", "LEFT" => "◀", "RIGHT" => "▶", "UP" => "▲", "DOWN" => "▼",
        "SPACE" => "", _ => key,
    };

    /// <summary>Codes of the keys held now (fingers and sticky modifiers) into <paramref name="codes"/>; returns how many.</summary>
    public int Held(Span<int> codes)
    {
        int n = 0;
        foreach (int c in _sticky) if (n < codes.Length) codes[n++] = c;
        foreach (int c in _pointerKey.Values) if (n < codes.Length && !codes[..n].Contains(c)) codes[n++] = c;
        return n;
    }

    /// <summary>Lets go of every key (the view is hidden).</summary>
    public void ReleaseAll()
    {
        _pointerKey.Clear();
        _sticky.Clear();
        Invalidate();
        Changed?.Invoke();
    }

    void Build(int w, int h)
    {
        foreach (var k in _keys) k.Rect.Dispose();
        _keys.Clear();
        float gap = 3 * _density, rowH = (h - gap) / KeyRows.Length;
        for (int r = 0; r < KeyRows.Length; r++)
        {
            float units = 0;
            foreach (var (_, kw) in KeyRows[r]) units += kw;
            float unit = (w - gap) / units, x = gap, y = gap + r * rowH;
            foreach (var (key, kw) in KeyRows[r])
            {
                float kwPx = kw * unit;
                _keys.Add((new RectF(x, y, x + kwPx - gap, y + rowH - gap), FamilyKeyboard.Code(key), Label(key)));
                x += kwPx;
            }
        }
        _builtW = w; _builtH = h;
    }

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        if (Width != _builtW || Height != _builtH) Build(Width, Height);
        canvas.DrawColor(Color.Argb(200, 10, 10, 18));
        float radius = 4 * _density;
        foreach (var (rect, code, label) in _keys)
        {
            bool down = _sticky.Contains(code) || _pointerKey.ContainsValue(code);
            _keyPaint.Color = down ? Color.Argb(255, 0, 170, 200) : Color.Argb(255, 52, 52, 66);
            canvas.DrawRoundRect(rect, radius, radius, _keyPaint);
            _textPaint.TextSize = Math.Min(rect.Height() * 0.42f, label.Length > 3 ? rect.Width() / (label.Length * 0.62f) : rect.Height() * 0.42f);
            canvas.DrawText(label, rect.CenterX(), rect.CenterY() + _textPaint.TextSize * 0.35f, _textPaint);
        }
    }

    int KeyAt(float x, float y)
    {
        foreach (var (rect, code, _) in _keys) if (rect.Contains(x, y)) return code;
        return 0;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return false;
        if (Width != _builtW || Height != _builtH) Build(Width, Height);
        int idx = e.ActionIndex, id = e.GetPointerId(idx);
        bool changed = false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
            case MotionEventActions.PointerDown:
                {
                    int code = KeyAt(e.GetX(idx), e.GetY(idx));
                    if (code == 0) break;
                    if (IsSticky(code)) { if (!_sticky.Remove(code)) _sticky.Add(code); changed = true; break; }
                    _pointerKey[id] = code;
                    changed = true;
                    break;
                }
            case MotionEventActions.Up:
            case MotionEventActions.PointerUp:
            case MotionEventActions.Cancel:
                {
                    bool all = e.ActionMasked == MotionEventActions.Cancel;
                    if (all ? _pointerKey.Count > 0 : _pointerKey.Remove(id))
                    {
                        if (all) _pointerKey.Clear();
                        _sticky.Clear(); // a sticky modifier lasts for one other key
                        changed = true;
                    }
                    break;
                }
        }
        if (changed) { Invalidate(); Changed?.Invoke(); }
        return true;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _keyPaint.Dispose(); _textPaint.Dispose(); foreach (var k in _keys) k.Rect.Dispose(); }
        base.Dispose(disposing);
    }
}
