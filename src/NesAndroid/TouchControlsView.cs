using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;

namespace NesAndroid;

/// <summary>Full-size transparent overlay that draws the on-screen pad and tracks every pointer.</summary>
public sealed class TouchControlsView : View
{
    readonly InputState _input;
    readonly Paint _fill = new(PaintFlags.AntiAlias);
    readonly Paint _stroke = new(PaintFlags.AntiAlias);
    readonly Paint _text = new(PaintFlags.AntiAlias);
    readonly RectF _rect = new();

    float _dx, _dy, _dr;                 // d-pad center / radius
    float _ax, _ay, _bx, _by, _br;       // A, B centers / radius
    float _selX, _selY, _staX, _staY, _pw, _ph; // select / start centers, pill size
    float _rx, _ry, _rr;                 // rewind button center / radius
    float _fx, _fy;                      // fast-forward button center (radius = _rr)
    const int RewindBit = 0x100, FastForwardBit = 0x200;
    int _mask;
    readonly Android.Graphics.Path _path = new();

    /// <summary>When true the overlay is not drawn (a gamepad is in use). Touch brings it back.</summary>
    public bool Hidden { get; set; }
    public Action? Touched;
    /// <summary>Show / enable the rewind button.</summary>
    public bool RewindVisible { get; set; } = true;
    /// <summary>Non-null = Zapper mode: a tap on the game image (not on a button) aims there and fires.</summary>
    public Zapper? Gun { get; set; }
    public delegate bool NesMapper(double x, double y, out int nx, out int ny);
    /// <summary>Maps view coordinates to NES pixels; set by MainActivity to the host's SurfaceToNes.</summary>
    public NesMapper? MapToNes { get; set; }
    Action? _clearAim;

    public TouchControlsView(Context context, InputState input) : base(context)
    {
        _input = input;
        _stroke.SetStyle(Paint.Style.Stroke);
        _text.TextAlign = Paint.Align.Center;
        _text.Color = Color.Argb(200, 255, 255, 255);
        _text.FakeBoldText = true;
    }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        float m = Math.Min(w, h);
        if (h > w)
        {
            float top = w * 3f / 4f;
            float ah = h - top;
            _dr = Math.Min(w * 0.2f, ah * 0.27f);
            _dx = w * 0.26f; _dy = top + ah * 0.42f;
            _br = Math.Min(w * 0.115f, ah * 0.17f);
            _ax = w * 0.86f; _ay = top + ah * 0.34f;
            _bx = w * 0.64f; _by = top + ah * 0.5f;
            _pw = Math.Min(_br * 1.1f, w * 0.13f); _ph = _pw * 0.36f;
            _selX = w * 0.35f; _staX = w * 0.65f; _selY = _staY = top + ah * 0.85f;
            _rr = _br * 0.62f; _rx = w * 0.09f; _ry = top + ah * 0.1f;
            _fx = w - _rx; _fy = Math.Min(_ry, _ay - _br * 1.25f - _rr);
        }
        else if ((w - h * 4f / 3f) / 2f >= h * 0.28f)
        {
            // Landscape with room either side of the 4:3 picture: keep every control in the side bars.
            float sw = (w - h * 4f / 3f) / 2f;
            _dr = Math.Min(sw * 0.42f, h * 0.24f);
            _dx = sw * 0.5f; _dy = h * 0.55f;
            _br = Math.Min(sw * 0.2f, h * 0.12f);
            _ax = w - sw * 0.27f; _ay = h * 0.48f;
            _bx = w - sw * 0.73f; _by = h * 0.6f;
            _pw = Math.Min(sw * 0.3f, h * 0.13f); _ph = _pw * 0.36f;
            _selX = sw * 0.5f; _staX = w - sw * 0.5f; _selY = _staY = h - _ph * 2.6f;
            _rr = Math.Min(sw * 0.17f, h * 0.07f); _rx = sw * 0.5f; _ry = h * 0.2f;
            _fx = w - sw * 0.5f; _fy = _ry;
        }
        else
        {
            _dr = Math.Min(h * 0.24f, w * 0.14f);
            _dx = Math.Min(w * 0.17f, w * 0.17f); _dy = h * 0.62f;
            _br = Math.Min(h * 0.14f, w * 0.09f);
            _ax = w - w * 0.07f - _br; _ay = h * 0.52f;
            _bx = _ax - _br * 2.4f; _by = _ay + _br * 0.9f;
            _pw = _br * 1.1f; _ph = _pw * 0.36f;
            _selX = w * 0.5f - _pw * 1.2f; _staX = w * 0.5f + _pw * 1.2f; _selY = _staY = h - _ph * 2.2f;
            _rr = Math.Min(h * 0.075f, w * 0.05f); _rx = w * 0.1f; _ry = h * 0.22f;
            _fx = w - _rx; _fy = _ry;
        }
        _text.TextSize = _br * 0.7f;
        _stroke.StrokeWidth = Math.Max(2f, m * 0.004f);
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (Hidden) return;
        // D-pad: plus shape
        float t = _dr * 0.36f;
        DrawShape(canvas, _dx - _dr, _dy - t, _dx + _dr, _dy + t, t * 0.5f, _mask & (Controller.Left | Controller.Right), Controller.Left | Controller.Right);
        DrawShape(canvas, _dx - t, _dy - _dr, _dx + t, _dy + _dr, t * 0.5f, _mask & (Controller.Up | Controller.Down), Controller.Up | Controller.Down);
        // highlight active direction
        _fill.Color = Color.Argb(110, 255, 255, 255);
        float q = _dr * 0.6f;
        if ((_mask & Controller.Left) != 0) Rect(canvas, _dx - _dr, _dy - t, _dx - _dr + q, _dy + t);
        if ((_mask & Controller.Right) != 0) Rect(canvas, _dx + _dr - q, _dy - t, _dx + _dr, _dy + t);
        if ((_mask & Controller.Up) != 0) Rect(canvas, _dx - t, _dy - _dr, _dx + t, _dy - _dr + q);
        if ((_mask & Controller.Down) != 0) Rect(canvas, _dx - t, _dy + _dr - q, _dx + t, _dy + _dr);

        Round(canvas, _ax, _ay, _br, (_mask & Controller.A) != 0, "A");
        Round(canvas, _bx, _by, _br, (_mask & Controller.B) != 0, "B");
        Pill(canvas, _selX, _selY, (_mask & Controller.Select) != 0, "SELECT");
        Pill(canvas, _staX, _staY, (_mask & Controller.Start) != 0, "START");
        if (RewindVisible) DrawRewind(canvas);
        DrawFastForward(canvas);
    }

    void DrawRewind(Canvas c)
    {
        bool down = (_mask & RewindBit) != 0;
        _fill.Color = Color.Argb(down ? 150 : 70, 255, 255, 255);
        c.DrawCircle(_rx, _ry, _rr, _fill);
        _stroke.Color = Color.Argb(140, 255, 255, 255);
        c.DrawCircle(_rx, _ry, _rr, _stroke);
        // two left-pointing triangles (rewind glyph)
        float s = _rr * 0.38f;
        _fill.Color = Color.Argb(down ? 255 : 200, 255, 255, 255);
        for (int i = 0; i < 2; i++)
        {
            float cx = _rx + (i - 0.5f) * s * 1.6f;
            _path.Reset();
            _path.MoveTo(cx - s * 0.8f, _ry);
            _path.LineTo(cx + s * 0.8f, _ry - s);
            _path.LineTo(cx + s * 0.8f, _ry + s);
            _path.Close();
            c.DrawPath(_path, _fill);
        }
    }

    void DrawFastForward(Canvas c)
    {
        bool down = (_mask & FastForwardBit) != 0;
        _fill.Color = Color.Argb(down ? 150 : 70, 255, 255, 255);
        c.DrawCircle(_fx, _fy, _rr, _fill);
        _stroke.Color = Color.Argb(140, 255, 255, 255);
        c.DrawCircle(_fx, _fy, _rr, _stroke);
        // two right-pointing triangles (fast-forward glyph)
        float s = _rr * 0.38f;
        _fill.Color = Color.Argb(down ? 255 : 200, 255, 255, 255);
        for (int i = 0; i < 2; i++)
        {
            float cx = _fx + (i - 0.5f) * s * 1.6f;
            _path.Reset();
            _path.MoveTo(cx + s * 0.8f, _fy);
            _path.LineTo(cx - s * 0.8f, _fy - s);
            _path.LineTo(cx - s * 0.8f, _fy + s);
            _path.Close();
            c.DrawPath(_path, _fill);
        }
    }

    void Rect(Canvas c, float l, float t, float r, float b) { _rect.Set(l, t, r, b); c.DrawRoundRect(_rect, 6, 6, _fill); }

    void DrawShape(Canvas c, float l, float t, float r, float b, float rad, int _, int __)
    {
        _rect.Set(l, t, r, b);
        _fill.Color = Color.Argb(70, 255, 255, 255);
        c.DrawRoundRect(_rect, rad, rad, _fill);
        _stroke.Color = Color.Argb(140, 255, 255, 255);
        c.DrawRoundRect(_rect, rad, rad, _stroke);
    }

    void Round(Canvas c, float x, float y, float r, bool down, string label)
    {
        _fill.Color = Color.Argb(down ? 150 : 70, 255, 255, 255);
        c.DrawCircle(x, y, r, _fill);
        _stroke.Color = Color.Argb(140, 255, 255, 255);
        c.DrawCircle(x, y, r, _stroke);
        c.DrawText(label, x, y + _text.TextSize * 0.35f, _text);
    }

    void Pill(Canvas c, float x, float y, bool down, string label)
    {
        _rect.Set(x - _pw, y - _ph, x + _pw, y + _ph);
        _fill.Color = Color.Argb(down ? 150 : 70, 255, 255, 255);
        c.DrawRoundRect(_rect, _ph, _ph, _fill);
        _stroke.Color = Color.Argb(140, 255, 255, 255);
        c.DrawRoundRect(_rect, _ph, _ph, _stroke);
        float old = _text.TextSize;
        _text.TextSize = _ph * 0.8f;
        c.DrawText(label, x, y + _text.TextSize * 0.35f, _text);
        _text.TextSize = old;
    }

    int HitTest(float x, float y)
    {
        int m = 0;
        float ddx = x - _dx, ddy = y - _dy;
        if (ddx * ddx + ddy * ddy <= _dr * _dr * 2.0f)
        {
            float dead = _dr * 0.28f;
            if (ddx < -dead) m |= Controller.Left;
            else if (ddx > dead) m |= Controller.Right;
            if (ddy < -dead) m |= Controller.Up;
            else if (ddy > dead) m |= Controller.Down;
        }
        float r2 = _br * 1.25f; r2 *= r2;
        if (Sq(x - _ax, y - _ay) <= r2) m |= Controller.A;
        if (Sq(x - _bx, y - _by) <= r2) m |= Controller.B;
        if (Math.Abs(x - _selX) <= _pw * 1.1f && Math.Abs(y - _selY) <= _ph * 2f) m |= Controller.Select;
        if (Math.Abs(x - _staX) <= _pw * 1.1f && Math.Abs(y - _staY) <= _ph * 2f) m |= Controller.Start;
        if (RewindVisible && Sq(x - _rx, y - _ry) <= _rr * _rr * 1.5f) m |= RewindBit;
        if (Sq(x - _fx, y - _fy) <= _rr * _rr * 1.5f) m |= FastForwardBit;
        return m;
    }

    /// <summary>Maps a view point to NES pixels, mirroring GameLayout (portrait: game on top, max 4:3) and the 4:3 letterbox of EmulatorHost.Present.</summary>
    bool GameToNes(float x, float y, out int nx, out int ny)
    {
        // Prefer the host's display geometry (aspect, cropping, integer scaling); the game surface sits at the view origin.
        if (MapToNes != null) return MapToNes(x, y, out nx, out ny);
        nx = ny = -1;
        int w = Width, h = Height;
        if (w <= 0 || h <= 0) return false;
        int gh = h > w ? Math.Min(h, w * 3 / 4) : h;
        int dw = w, dh = w * 3 / 4;
        if (dh > gh) { dh = gh; dw = gh * 4 / 3; }
        float l = (w - dw) / 2f, t = (gh - dh) / 2f;
        if (x < l || y < t || x >= l + dw || y >= t + dh) return false;
        nx = Math.Clamp((int)((x - l) * Ppu.Width / dw), 0, Ppu.Width - 1);
        ny = Math.Clamp((int)((y - t) * Ppu.Height / dh), 0, Ppu.Height - 1);
        return true;
    }

    void Shoot(int nx, int ny)
    {
        var g = Gun!;
        g.AimX = nx; g.AimY = ny;
        g.Fire(4);
        PerformHapticFeedback(FeedbackConstants.VirtualKey);
        // keep the aim long enough for the game to read the flash, then point off-screen again
        _clearAim ??= () => { var gun = Gun; if (gun != null) gun.AimX = gun.AimY = -1; };
        RemoveCallbacks(_clearAim);
        PostDelayed(_clearAim, 500);
    }

    static float Sq(float a, float b) => a * a + b * b;

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return false;
        var action = e.ActionMasked;
        if (action == MotionEventActions.Down && Hidden) { Hidden = false; Touched?.Invoke(); Invalidate(); }
        int skip = -1;
        if (action == MotionEventActions.PointerUp || action == MotionEventActions.Up) skip = e.ActionIndex;
        int mask = 0;
        if (action != MotionEventActions.Cancel)
        {
            int n = e.PointerCount;
            for (int i = 0; i < n; i++)
            {
                if (i == skip) continue;
                float px = e.GetX(i), py = e.GetY(i);
                int hm = HitTest(px, py);
                if (Gun != null && hm == 0 && i == e.ActionIndex && (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
                    && GameToNes(px, py, out int nx, out int ny)) { Shoot(nx, ny); continue; }
                mask |= hm;
            }
        }
        if (mask != _mask)
        {
            if ((mask & ~_mask) != 0) PerformHapticFeedback(FeedbackConstants.VirtualKey);
            _mask = mask;
            _input.Touch = mask & 0xFF;
            _input.Rewind = (mask & RewindBit) != 0;
            _input.FastForward = (mask & FastForwardBit) != 0;
            Invalidate();
        }
        return true;
    }
}
