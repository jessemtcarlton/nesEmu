using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore.Library;
using Brand = NesCore.Branding.Theme;

namespace NesAndroid;

/// <summary>
/// The library's A-Z picker: # and A to Z down the shelf's right edge, each letter as tall as the strip allows. A tap or a drag
/// jumps to the letter (a large bubble shows the letter under the finger); letters with no game are drawn faded. With a D-pad
/// or remote: Right from the shelf reaches it, Up / Down move the letter and jump at once, Left goes back to the shelf.
/// </summary>
public sealed class LetterStrip : View
{
    readonly Paint _text = new(PaintFlags.AntiAlias) { TextAlign = Paint.Align.Center };
    readonly Paint _mark = new(PaintFlags.AntiAlias);
    readonly float _d;
    /// <summary>The letters as strings, made once (OnDraw draws them on every frame of a drag).</summary>
    static readonly string[] Letters = [.. ShelfLetters.All.Select(c => c.ToString())];
    /// <summary>Where the strip sits in the window (GetLocationInWindow, the bubble's place), reused on every jump.</summary>
    readonly int[] _at = new int[2];
    int[] _starts = new int[ShelfLetters.All.Length];
    int _current = -1;
    bool _dragging;

    /// <summary>Called with the list position to jump to.</summary>
    public Action<int>? Jump;

    public LetterStrip(Context c) : base(c)
    {
        _d = c.Resources!.DisplayMetrics!.Density;
        _text.SetTypeface(UiUtil.Semi(c));
        _hide = new Java.Lang.Runnable(HideBubble);
        Focusable = true;
        FocusableInTouchMode = false;
        ContentDescription = "Jump to a letter";
        Array.Fill(_starts, -1);
        Background = UiUtil.Chip(c, UiUtil.Surface, transparent: true);
    }

    /// <summary>Where each letter starts in the list (ShelfLetters.Starts); redraws.</summary>
    public void SetStarts(int[] starts)
    {
        _starts = starts;
        Invalidate();
    }

    float Row => Math.Max(1, (Height - PaddingTop - PaddingBottom) / (float)ShelfLetters.All.Length);

    int IndexAt(float y) => Math.Clamp((int)((y - PaddingTop) / Row), 0, ShelfLetters.All.Length - 1);

    protected override void OnDraw(Canvas canvas)
    {
        base.OnDraw(canvas);
        float row = Row, cx = Width / 2f;
        _text.TextSize = Math.Min(row * 0.78f, 13 * _d);
        for (int i = 0; i < ShelfLetters.All.Length; i++)
        {
            float cy = PaddingTop + row * i + row / 2;
            bool has = _starts[i] >= 0;
            if (i == _current && (_dragging || IsFocused))
            {
                _mark.Color = UiUtil.Accent;
                canvas.DrawCircle(cx, cy, Math.Min(row, Width) * 0.48f, _mark);
                _text.Color = UiUtil.Bg;
            }
            else _text.Color = has ? UiUtil.Fg : UiUtil.Col(Brand.Muted);
            canvas.DrawText(Letters[i], cx, cy - (_text.Descent() + _text.Ascent()) / 2, _text);
        }
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return false;
        switch (e.ActionMasked)
        {
            case MotionEventActions.Down:
                Parent?.RequestDisallowInterceptTouchEvent(true);
                _dragging = true;
                Pick(IndexAt(e.GetY()));
                return true;
            case MotionEventActions.Move:
                Pick(IndexAt(e.GetY()));
                return true;
            case MotionEventActions.Up or MotionEventActions.Cancel:
                _dragging = false;
                HideBubble();
                Invalidate();
                return true;
        }
        return base.OnTouchEvent(e);
    }

    public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
    {
        switch (keyCode)
        {
            case Keycode.DpadUp: Pick(Math.Max(0, (_current < 0 ? 0 : _current) - 1)); return true;
            case Keycode.DpadDown: Pick(Math.Min(ShelfLetters.All.Length - 1, _current + 1)); return true;
            case Keycode.DpadCenter or Keycode.Enter or Keycode.ButtonA: if (_current >= 0) Pick(_current); return true;
        }
        // a letter typed on a keyboard jumps to it as well
        if (e?.UnicodeChar is int u and > 0 && ShelfLetters.All.IndexOf(char.ToUpperInvariant((char)u)) is int k and >= 0) { Pick(k); return true; }
        return base.OnKeyDown(keyCode, e);
    }

    protected override void OnFocusChanged(bool gainFocus, FocusSearchDirection direction, Rect? previouslyFocusedRect)
    {
        base.OnFocusChanged(gainFocus, direction, previouslyFocusedRect);
        if (gainFocus && _current < 0) _current = Array.FindIndex(_starts, s => s >= 0);
        if (!gainFocus) HideBubble();
        Invalidate();
    }

    void Pick(int i)
    {
        if (i < 0) return;
        _current = i;
        ShowBubble(i);
        Invalidate();
        int target = ShelfLetters.Target(_starts, i);
        if (target >= 0) Jump?.Invoke(target);
    }

    // ------------------------------------------------------------ the bubble: the letter large, left of the strip
    PopupWindow? _bubble;
    TextView? _bubbleView;

    void ShowBubble(int i)
    {
        if (_bubble == null)
        {
            _bubbleView = new TextView(Context) { Gravity = GravityFlags.Center, TextSize = 34, Typeface = UiUtil.Display(Context!) };
            _bubbleView.SetTextColor(UiUtil.Bg);
            _bubbleView.Background = new CutDrawable(Brand.Cyan, 0, 0, Brand.CardCut * _d);
            int size = (int)(64 * _d);
            _bubble = new PopupWindow(_bubbleView, size, size, false) { Touchable = false };
        }
        _bubbleView!.Text = Letters[i];
        int[] at = _at;
        GetLocationInWindow(at);
        int s = (int)(64 * _d);
        int x = at[0] - s - (int)(12 * _d), y = at[1] + (int)(PaddingTop + Row * i + Row / 2) - s / 2;
        if (_bubble.IsShowing) _bubble.Update(x, y, -1, -1);
        else if (WindowToken != null) _bubble.ShowAtLocation(this, GravityFlags.NoGravity, x, y);
        RemoveCallbacks(_hide);
        PostDelayed(_hide, _dragging ? 1500 : 700);
    }

    /// <summary>Hides the bubble a moment after the last jump (each jump puts it off again).</summary>
    readonly Java.Lang.Runnable _hide;

    void HideBubble() { if (_bubble?.IsShowing == true) _bubble.Dismiss(); }

    protected override void OnDetachedFromWindow()
    {
        HideBubble();
        base.OnDetachedFromWindow();
    }
}
