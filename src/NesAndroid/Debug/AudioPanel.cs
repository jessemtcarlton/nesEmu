using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using NesCore;

namespace NesAndroid.Debug;

/// <summary>Audio tab: per-channel oscilloscopes + channel state. Tap a strip to mute/unmute, long-press to solo; with a D-pad
/// or remote, up / down pick a strip (cyan outline), OK mutes, holding OK solos.</summary>
public sealed class AudioPanel : DebugPanel
{
    const int Rows = AudioTap.ChannelCount;
    const int Window = 512;
    static readonly uint[] ChanColors =
    {
        0xFFE05050, 0xFFE09040, 0xFF50C060, 0xFFA0A0A0, 0xFFA060E0, 0xFF40B0E0, 0xFFF0F060,
    };

    sealed class ScopeView : View
    {
        readonly AudioPanel _p;
        readonly Paint _line = new(PaintFlags.AntiAlias) { StrokeWidth = 2f };
        readonly Paint _grid = new() { StrokeWidth = 1f };
        readonly Paint _fill = new();
        readonly Paint _text = new(PaintFlags.AntiAlias);
        readonly Android.Graphics.Path _path = new();
        float _downY; long _downT;
        int _cursor; // the strip the D-pad picked (0 .. Rows - 2: the mix row has no switch)
        bool _longPressed;

        public ScopeView(Context c, AudioPanel p) : base(c)
        {
            _p = p;
            _line.SetStyle(Paint.Style.Stroke);
            _grid.Color = Color.Rgb(0x30, 0x38, 0x48);
            _fill.Color = Color.Rgb(0x10, 0x14, 0x1C);
            _text.TextSize = 11f * c.Resources!.DisplayMetrics!.Density;
            Focusable = true;
        }

        public override bool OnKeyDown(Keycode keyCode, KeyEvent? e)
        {
            switch (keyCode)
            {
                case Keycode.DpadUp when _cursor > 0: _cursor--; Invalidate(); return true;
                case Keycode.DpadDown when _cursor < Rows - 2: _cursor++; Invalidate(); return true;
                case Keycode.DpadCenter or Keycode.Enter:
                    if (e?.RepeatCount == 0) { e.StartTracking(); _longPressed = false; }
                    return true;
            }
            return base.OnKeyDown(keyCode, e); // past the first / last strip: the focus moves on
        }

        public override bool OnKeyLongPress(Keycode keyCode, KeyEvent? e)
        {
            if (keyCode is not (Keycode.DpadCenter or Keycode.Enter)) return base.OnKeyLongPress(keyCode, e);
            _longPressed = true;
            _p._solo ^= 1 << _cursor;
            _p._maskDirty = true;
            Invalidate();
            return true;
        }

        public override bool OnKeyUp(Keycode keyCode, KeyEvent? e)
        {
            if (keyCode is not (Keycode.DpadCenter or Keycode.Enter)) return base.OnKeyUp(keyCode, e);
            if (!_longPressed && e?.IsCanceled != true) { _p._mute ^= 1 << _cursor; _p._maskDirty = true; Invalidate(); }
            _longPressed = false;
            return true;
        }

        protected override void OnDraw(Canvas canvas)
        {
            base.OnDraw(canvas);
            int w = Width, h = Height;
            float rowH = h / (float)Rows, gap = 2f;
            for (int r = 0; r < Rows; r++)
            {
                float top = r * rowH + gap, bot = (r + 1) * rowH - gap, mid = (top + bot) / 2;
                canvas.DrawRect(0, top, w, bot, _fill);
                canvas.DrawLine(0, mid, w, mid, _grid);
                bool silenced = r < Rows - 1 && (_p._appliedMask & (1 << r)) != 0;
                _line.Color = silenced ? Color.Rgb(0x60, 0x60, 0x60) : new Color((int)ChanColors[r]);
                float scale = AudioTap.FullScale[r] / 2f, amp = (bot - top) / 2 - 2;
                _path.Reset();
                var d = _p._data[r];
                for (int i = 0; i < Window; i++)
                {
                    float x = i * (w - 1f) / (Window - 1);
                    float y = mid - Math.Clamp(d[i] / scale, -1f, 1f) * amp;
                    if (i == 0) _path.MoveTo(x, y); else _path.LineTo(x, y);
                }
                canvas.DrawPath(_path, _line);
                string label = AudioTap.Names[r] + (r < Rows - 1 && (_p._solo & (1 << r)) != 0 ? " [solo]" : silenced ? " [muted]" : "");
                _text.Color = UiUtil.Dim;
                canvas.DrawText(label, 6, top + _text.TextSize + 2, _text);
                if (r == _cursor && IsFocused && !IsInTouchMode)
                {
                    _grid.Color = UiUtil.Accent;
                    _grid.SetStyle(Paint.Style.Stroke);
                    _grid.StrokeWidth = 3f;
                    canvas.DrawRect(1.5f, top, w - 1.5f, bot, _grid);
                    _grid.SetStyle(Paint.Style.Fill);
                    _grid.StrokeWidth = 1f;
                    _grid.Color = Color.Rgb(0x30, 0x38, 0x48);
                }
            }
        }

        protected override void OnFocusChanged(bool gainFocus, FocusSearchDirection direction, Rect? previouslyFocusedRect)
        {
            base.OnFocusChanged(gainFocus, direction, previouslyFocusedRect);
            Invalidate();
        }

        public override bool OnTouchEvent(MotionEvent? e)
        {
            if (e == null) return false;
            switch (e.Action)
            {
                case MotionEventActions.Down: _downY = e.GetY(); _downT = e.EventTime; return true;
                case MotionEventActions.Up:
                {
                    int row = (int)(_downY / (Height / (float)Rows));
                    if (row >= 0 && row < Rows - 1)
                    {
                        if (e.EventTime - _downT >= 500) _p._solo ^= 1 << row; // long press: solo
                        else _p._mute ^= 1 << row;
                        _p._maskDirty = true;
                        Invalidate();
                    }
                    return true;
                }
            }
            return true;
        }
    }

    readonly LinearLayout _root;
    readonly ScopeView _scopes;
    readonly TextView _info;
    readonly float[][] _data = new float[Rows][];
    readonly float[] _raw = new float[AudioTap.Size];
    readonly AudioTap _tap = new();
    string _text = "";
    int _mute, _solo, _appliedMask;
    bool _maskDirty = true, _lastAllowed = true, _refused;

    public AudioPanel(Context c)
    {
        float d = c.Resources!.DisplayMetrics!.Density;
        for (int i = 0; i < Rows; i++) _data[i] = new float[Window];
        _root = new LinearLayout(c) { Orientation = Android.Widget.Orientation.Vertical };
        _scopes = new ScopeView(c, this);
        _info = UiUtil.Mono(c, 10);
        _info.SetPadding((int)(6 * d), (int)(4 * d), (int)(6 * d), (int)(4 * d));
        var hint = UiUtil.Mono(c, 10);
        hint.Text = "tap strip: mute / unmute   long-press: solo";
        hint.SetTextColor(UiUtil.Dim);
        hint.SetPadding((int)(6 * d), (int)(2 * d), 0, 0);
        _root.AddView(hint);
        _root.AddView(_scopes, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 3f));
        var sv = new ScrollView(c);
        sv.AddView(_info);
        _root.AddView(sv, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 2f));
    }

    public override View View => _root;

    bool _fresh = true;
    int _maskShown = -1; // ~60 fps scopes
    long _lastWritten = -1, _lastText;

    public override void Capture(Nes nes)
    {
        var apu = nes.Apu;
        if (apu.Tap != _tap) apu.Tap = _tap;
        // the mutes go through the shared rules: refused while hardcore or netplay applies, and cleared then
        bool allowed = NesCore.Inspect.DebugMutes.MayMute(MutesRestricted, false);
        if (allowed) _refused = false;
        else if (!_refused && (_mute != 0 || _solo != 0))
        {
            // a refused tap: the boxes go back to the core's state, and the user is told once (Capture runs off the UI thread)
            _refused = true;
            _root.Post(() =>
            {
                _mute = 0; _solo = 0; _maskDirty = true; _root.Invalidate();
                Toast.MakeText(_root.Context, "Sound channel mutes are disabled in hardcore mode and during netplay", ToastLength.Short)!.Show();
            });
        }
        if (_maskDirty || allowed != _lastAllowed)
        {
            _lastAllowed = allowed;
            _appliedMask = !allowed ? 0 : _solo != 0 ? ~_solo & 0x3F : _mute & 0x3F;
            apu.MuteMask = _appliedMask;
            _maskDirty = false;
        }
        long written = _tap.Written;
        _fresh = written != _lastWritten;
        if (_fresh)
        {
            _lastWritten = written;
            for (int c = 0; c < Rows; c++)
            {
                _tap.Copy(c, _raw);
                AudioTap.Trigger(_raw, _data[c], Window);
            }
        }
        long now = Environment.TickCount64;
        if (now - _lastText >= 250 || _text.Length == 0) { _lastText = now; _text = apu.DescribeText(); }
    }

    public override void Detach(Nes nes)
    {
        if (nes.Apu.Tap == _tap) nes.Apu.Tap = null;
        nes.Apu.MuteMask = 0;
        _maskDirty = true;
    }

    public override void Render()
    {
        if (!Loaded) { _info.Text = "No ROM loaded."; return; }
        if (_info.Text != _text) _info.Text = _text;
        if (_fresh || _maskShown != _appliedMask) { _maskShown = _appliedMask; _scopes.Invalidate(); }
    }
}
