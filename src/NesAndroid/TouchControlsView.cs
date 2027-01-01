using Android.Content;
using Android.Graphics;
using Android.Views;
using NesCore;
using NesCore.Systems;
using System.Globalization;

namespace NesAndroid;

/// <summary>Full-size transparent overlay that draws the on-screen pad and tracks every pointer.</summary>
public sealed class TouchControlsView : View
{
    readonly InputState _input;
    readonly Paint _fill = new(PaintFlags.AntiAlias);
    readonly Paint _stroke = new(PaintFlags.AntiAlias);
    readonly Paint _text = new(PaintFlags.AntiAlias);
    readonly Paint _glow = new(PaintFlags.AntiAlias);
    readonly RectF _rect = new();

    float _dx, _dy, _dr;                 // d-pad center / radius
    float _ax, _ay, _bx, _by, _br;       // A, B centers / radius
    float _selX, _selY, _staX, _staY, _pw, _ph; // select / start centers, pill size
    float _rx, _ry, _rr;                 // rewind button center / radius
    float _fx, _fy;                      // fast-forward button center (radius = _rr)
    const int RewindBit = 0x100, FastForwardBit = 0x200, TurboABit = 0x400, TurboBBit = 0x800, MicBit = 0x1000, PadShift = 16;
    float _tr, _tax, _tay, _tbx, _tby;   // turbo A / B buttons (radius _tr)
    float _mx, _my;                      // microphone button (radius = _rr)
    float _cx, _cy, _cr;                 // the Pokémon Mini's C button
    float _gl, _gt, _gr, _gb;            // Power Pad grid rectangle (4 columns x 3 rows)
    // Super NES face buttons in a diamond (A right, B bottom, X top, Y left; radius _sr) and the L / R shoulder pills
    float _sax, _say, _sbx, _sby, _sxx, _sxy, _syx, _syy, _sr, _lx, _ly, _rsx, _rsy;
    // Mega Drive: A B C in a row (left to right), X Y Z above them (six-button pads); radius _mr, centres _m*x / _mby / _mty
    float _mr, _m1x, _m2x, _m3x, _mby, _mty;
    const int XBit = 0x2000, YBit = 0x4000, LBit = 0x8000, RBit = 1 << 28;
    // the Virtual Boy's right d-pad (centre / radius) and its directions: the NES direction bits moved up by RightShift (bits
    // 20-23, the Power Pad's, which only the NES uses)
    float _ex, _ey, _er;
    const int RightShift = 16;
    int _mask;
    readonly Android.Graphics.Path _path = new();
    readonly Android.Graphics.Path _shape = new();
    // fast-forward / rewind: hold, or slide the finger up off the button to lock it on (TouchLatch.cs)
    readonly TouchLatch _ffLatch = new(), _rwLatch = new();

    /// <summary>When true the overlay is not drawn (a gamepad is in use). Touch brings it back.</summary>
    public bool Hidden { get; set; }
    /// <summary>0 = hide when a controller is used (touch brings it back), 1 = always shown, 2 = never shown (the on-screen
    /// buttons do nothing; Zapper / paddle touches on the picture still work).</summary>
    public int TouchMode { get; set; }
    bool Off => TouchMode == 2;
    bool _mouseGesture;
    /// <summary>Set while the menu panel is open: touches are ignored (and released) until cleared.</summary>
    public bool Blocked { get; set; }

    /// <summary>Lets go of every touch-held button (as if all fingers were lifted).</summary>
    public void ReleaseTouches()
    {
        _ffLatch.Release(); _rwLatch.Release();
        if (_input.FastForwardLock || _input.RewindLock) { _input.ReleaseLocks(); Invalidate(); }
        if (_mask == 0 && _input.Touch == 0) return;
        _mask = 0;
        _input.Touch = 0; _input.Rewind = false; _input.FastForward = false; _input.TurboTouch = 0; _input.Mic = false; _input.PowerPad = 0;
        Invalidate();
    }
    public Action? Touched;
    /// <summary>Show / enable the rewind button.</summary>
    public bool RewindVisible { get; set; } = true;
    /// <summary>Live host input shared with the emulator (Zapper aim / trigger).</summary>
    public InputSampler? Sampler { get; set; }
    /// <summary>Zapper mode: a tap on the game image (not on a button) aims there and fires.</summary>
    public bool ZapperMode { get; set; }

    /// <summary>The other consoles' devices (light guns, mice: NesCore.DeviceSampler), player 1's share.</summary>
    public DeviceSampler? Devices { get; set; }
    /// <summary>A light gun of another console: a tap on the picture aims there and fires; a tap beside it shoots off the screen.</summary>
    public bool DeviceGunMode { get; set; }
    /// <summary>A mouse of another console: a drag on the picture moves it, a tap clicks the left button.</summary>
    public bool DeviceMouseMode { get; set; }
    /// <summary>A paddle of another console: a finger on the picture sets it by its X (left = 0, right = 255), a tap on it presses
    /// its button.</summary>
    public bool DeviceAxisMode { get; set; }
    float _dragX = -1, _dragY = -1, _dragFromX, _dragFromY;
    Action? _mouseUp;
    /// <summary>Arkanoid mode: dragging on the game image moves the paddle, a tap presses its button.</summary>
    public bool PaddleMode { get; set; }
    /// <summary>The FM Towns mouse (null: off): a finger dragged on the picture (not on a button) moves it, a short tap clicks
    /// the left button; a mouse over the picture moves it with its buttons. Only while an FM Towns game runs.</summary>
    public Action<int, int, int>? TownsMouse { get; set; }
    int _tmId = -1, _tmX, _tmY;
    long _tmT;
    bool _tmMoved;
    Action? _tmRelease;
    /// <summary>Power Pad mode: a 4x3 grid replaces the D-pad / A / B.</summary>
    public bool PowerPadMode { get; set; }
    /// <summary>Show small Turbo A / Turbo B buttons next to A / B.</summary>
    public bool ShowTurbo { get; set; }
    /// <summary>Show the Famicom microphone button (hold to blow).</summary>
    public bool MicVisible { get; set; }
    /// <summary>The running console: the Super NES gets A B X Y in a diamond and L / R, the Game Boy Advance A B and L / R; the
    /// buttons report that console's pad bits (InputSettings.ActionBit).</summary>
    public ConsoleSystem ConsoleLayout
    {
        get => _console;
        set { if (_console == value) return; _console = value; ReleaseTouches(); Relayout(); Invalidate(); }
    }
    ConsoleSystem _console = ConsoleSystem.Nes;
    /// <summary>A PlayStation game on the Super NES layout: the buttons report the PlayStation's pad bits.</summary>
    public bool Ps1 { get; set; }
    /// <summary>A Nintendo 64 game on the Virtual Boy layout: the left d-pad is the stick (pushed all the way), the right d-pad the
    /// C buttons, A / B, L the Z trigger, R, Select the L button, Start.</summary>
    public bool N64 { get; set; }
    /// <summary>A Saturn game on the Mega Drive layout with six buttons: A B C and X Y Z where the Mega Drive has them, Start, and
    /// the Mode pill as the L button (R is on a controller only).</summary>
    public bool Saturn { get; set; }
    bool Snes => _console == ConsoleSystem.SuperNes;
    /// <summary>The Virtual Boy: a second d-pad on the right with A / B under it, Select / Start under the left one, L / R.</summary>
    bool Vb => _console == ConsoleSystem.VirtualBoy;
    bool Shoulders => _console is ConsoleSystem.SuperNes or ConsoleSystem.GameBoyAdvance or ConsoleSystem.VirtualBoy;
    /// <summary>The Mega Drive: A / B / C (bits YBit / B / A, so the Super NES's B and A sit under the same thumb), X / Y / Z
    /// (LBit / XBit / RBit) when <see cref="SixButtons"/>, Start and Mode (Select).</summary>
    bool Mega => _console == ConsoleSystem.MegaDrive;
    /// <summary>The PC Engine: II / I where B / A sit (with turbo switches), or with six-button pads III / II / I in a row and
    /// IV / V / VI above them (the Mega Drive's places); Select and Run.</summary>
    bool Pce => _console == ConsoleSystem.PcEngine;
    /// <summary>Three buttons in a row with three above (the Mega Drive, a six-button PC Engine pad).</summary>
    bool Rows3 => Mega || (Pce && _six);
    string Row1(int i) => Pce ? i switch { 0 => "III", 1 => "II", _ => "I" } : i switch { 0 => "A", 1 => "B", _ => "C" };
    string Row2(int i) => Pce ? i switch { 0 => "IV", 1 => "V", _ => "VI" } : i switch { 0 => "X", 1 => "Y", _ => "Z" };
    /// <summary>Show X / Y / Z for Mega Drive games (the six-button pad setting).</summary>
    public bool SixButtons
    {
        get => _six;
        set { if (_six == value) return; _six = value; Invalidate(); }
    }
    bool _six = true;
    bool Turbo => ShowTurbo && !Shoulders && !Rows3 && !Pm && !Gw;
    /// <summary>The Pokémon Mini reads the NES buttons (PmCore.PmNesPad): A, B, Select = C (a round button above B here), Start =
    /// the power button (a small pill); the microphone button is its shake (the shock sensor), always shown.</summary>
    bool Pm => _console == ConsoleSystem.PokemonMini;
    bool ShowMic => MicVisible || Pm;
    /// <summary>The Game &amp; Watch reads the NES buttons too (GwCore.GwNesPad): A is its Action button (the big round one), B the
    /// Time key and the turbo B bit the Alarm key (two small round buttons, Alarm above Time), Start / Select the Game A / Game B
    /// pills.</summary>
    bool Gw => _console == ConsoleSystem.GameAndWatch;
    string MicLabel => Pm ? "SHAKE" : "MIC";
    /// <summary>The Sega 8-bit consoles use the NES buttons under their own names: B = 1, A = 2, Start and Select = Pause (Start on
    /// the Game Gear; SmsCore.SegaInput).</summary>
    bool Sega => RomFiles.IsSega8(_console);
    string LabelA => Sega ? "2" : Pce ? "I" : "A";
    string LabelB => Sega ? "1" : Pce ? "II" : "B";
    string LabelStart => Pm ? "POWER" : Gw ? "GAME A" : Sega ? _console == ConsoleSystem.GameGear ? "START" : "PAUSE" : Pce ? "RUN" : "START";
    string LabelSelect => Sega ? LabelStart : Saturn ? "L" : Mega ? "MODE" : Gw ? "GAME B" : N64 ? "L" : "SELECT";
    Action? _clearAim, _releasePaddleButton;
    int _pdId = -1; float _pdX; long _pdT; bool _pdMoved;
    public delegate bool NesMapper(double x, double y, out int nx, out int ny);
    /// <summary>Maps view coordinates to NES pixels; set by MainActivity to the host's SurfaceToNes.</summary>
    public NesMapper? MapToNes { get; set; }

    public TouchControlsView(Context context, InputState input) : base(context)
    {
        _input = input;
        _input.LocksReleased = PostInvalidate; // a lock released by the emulator (pause, load, netplay): redraw the button
        _stroke.SetStyle(Paint.Style.Stroke);
        _stroke.StrokeJoin = Paint.Join.Round;
        _glow.SetStyle(Paint.Style.Stroke);
        _glow.StrokeJoin = Paint.Join.Round;
        _glow.Color = Glow;
        _text.TextAlign = Paint.Align.Center;
        _text.Color = LabelColor;
        _text.SetTypeface(UiUtil.Pixel(context));
    }

    // Night Drive pad: hairline Ink outlines over a faint fill; what is held lights up cyan with a glow (a wide translucent
    // stroke, no blur filter, so drawing costs the same as before). Shapes only: the hit areas are the circles in HitTest.
    static readonly Color Fill = Color.Argb(34, 255, 255, 255), FillDown = Color.Argb(90, 0x2E, 0xE6, 0xFF);
    static readonly Color Outline = Color.Argb(150, 0xF3, 0xF1, 0xFF), OutlineDown = Color.Argb(255, 0x2E, 0xE6, 0xFF);
    static readonly Color Glow = Color.Argb(70, 0x2E, 0xE6, 0xFF), LabelColor = Color.Argb(210, 0xF3, 0xF1, 0xFF), ChevronColor = Color.Argb(170, 0xF3, 0xF1, 0xFF);

    /// <summary>Fills and outlines the current _shape; held = cyan with a glow.</summary>
    void Shade(Canvas c, bool down)
    {
        _fill.Color = down ? FillDown : Fill;
        c.DrawPath(_shape, _fill);
        if (down) c.DrawPath(_shape, _glow);
        _stroke.Color = down ? OutlineDown : Outline;
        c.DrawPath(_shape, _stroke);
    }

    /// <summary>A slanted parallelogram centred on (x, y): A / B, turbo and the microphone button.</summary>
    void Slanted(float x, float y, float hw, float hh)
    {
        float s = hh * 2 * NesCore.Branding.Theme.Slant;
        _shape.Reset();
        _shape.MoveTo(x - hw + s * 0.5f, y - hh); _shape.LineTo(x + hw + s * 0.5f, y - hh);
        _shape.LineTo(x + hw - s * 0.5f, y + hh); _shape.LineTo(x - hw - s * 0.5f, y + hh);
        _shape.Close();
    }

    /// <summary>Re-places the controls for the current size (the game area moved: safe zone toggled / insets changed).</summary>
    public void Relayout() { if (Width > 0) { OnSizeChanged(Width, Height, Width, Height); Invalidate(); } }

    protected override void OnSizeChanged(int w, int h, int oldw, int oldh)
    {
        base.OnSizeChanged(w, h, oldw, oldh);
        float m = Math.Min(w, h);
        if (h > w)
        {
            float top = GameLayout.GameHeight(w, h);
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
        // Turbo A sits below A, turbo B above B: clear of the rewind / fast-forward circles and the select / start pills in all three layouts.
        _tr = _br * 0.55f;
        float gap = _br * 0.12f;
        _tax = _ax; _tay = _ay + _br + _tr + gap;
        _tbx = _bx; _tby = _by - _br - _tr - gap;
        _mx = w * 0.5f; _my = _rr * 1.6f;
        _cr = _br * 0.7f; _cx = _bx; _cy = _by - _br - _cr - gap; // the Pokémon Mini's C above B
        // Super NES: the four face buttons around the middle of where A and B sit; L / R next to rewind / fast-forward (above
        // them in the side bars, where there is no room beside them)
        float fcx = (_ax + _bx) / 2, fcy = (_ay + _by) / 2, fd = _br * 1.12f;
        _sr = _br * 0.74f;
        _sax = fcx + fd; _say = fcy; _sbx = fcx; _sby = fcy + fd; _sxx = fcx; _sxy = fcy - fd; _syx = fcx - fd; _syy = fcy;
        // Mega Drive: three across where A and B sit, kept on screen
        _mr = _sr * 0.85f;
        float msp = _mr * 2.1f, mcx = Math.Clamp(fcx, msp + _mr * 1.1f, w - msp - _mr * 1.1f);
        _m1x = mcx - msp; _m2x = mcx; _m3x = mcx + msp;
        _mby = fcy + _mr * 0.6f; _mty = _mby - _mr * 2.3f;
        bool bars = h <= w && (w - h * 4f / 3f) / 2f >= h * 0.28f;
        if (bars) { _lx = _rx; _rsx = _fx; _ly = _rsy = Math.Max(_ph * 1.6f, _ry - _rr - _ph * 2.2f); }
        else { _lx = _rx + _rr + _pw * 1.3f; _ly = _ry; _rsx = _fx - _rr - _pw * 1.3f; _rsy = _fy; }
        if (h > w) { float top = GameLayout.GameHeight(w, h), ah = h - top; _gl = w * 0.19f; _gr = w * 0.81f; _gt = top + ah * 0.04f; _gb = top + ah * 0.74f; }
        else { _gl = w * 0.3f; _gr = w * 0.7f; _gt = h * 0.12f; _gb = h * 0.88f; }
        if (Vb) VbLayout(w, h, bars);
        _text.TextSize = _br * 0.6f;
        _stroke.StrokeWidth = Math.Max(2f, m * 0.004f);
        _glow.StrokeWidth = _stroke.StrokeWidth * 5;
    }

    /// <summary>The Virtual Boy pad: both d-pads a little smaller, level with each other; A / B under the right one, Select /
    /// Start under the left one (as on the pad).</summary>
    void VbLayout(int w, int h, bool bars)
    {
        _dr *= 0.8f; _br *= 0.85f;
        if (h > w)
        {
            float top = GameLayout.GameHeight(w, h), ah = h - top;
            _dx = w * 0.24f; _dy = top + ah * 0.34f;
            _ax = w * 0.88f; _ay = top + ah * 0.72f; _bx = w * 0.68f; _by = top + ah * 0.80f;
            _selX = w * 0.14f; _staX = w * 0.36f; _selY = _staY = top + ah * 0.82f;
            _ex = w - _dx;
        }
        else if (bars)
        {
            float sw = (w - h * 4f / 3f) / 2f;
            _dy = h * 0.46f;
            _ax = w - sw * 0.27f; _ay = h * 0.78f; _bx = w - sw * 0.73f; _by = h * 0.86f;
            _selX = _staX = sw * 0.5f; _selY = h * 0.78f; _staY = h * 0.9f;
            _ex = w - _dx;
        }
        else
        {
            _dx = w * 0.12f; _dy = h * 0.45f;
            _ax = w * 0.93f; _ay = h * 0.8f; _bx = w * 0.82f; _by = h * 0.87f;
            _selX = w * 0.08f; _staX = w * 0.2f; _selY = _staY = h - _ph * 2.2f;
            _ex = w - _dx;
        }
        _ey = _dy; _er = _dr;
        _text.TextSize = _br * 0.6f;
    }

    protected override void OnDraw(Canvas canvas)
    {
        if (Hidden || Off) return;
        if (PowerPadMode) { DrawPowerPad(canvas); DrawCommon(canvas); return; }
        DrawDpad(canvas, _dx, _dy, _dr, _mask);
        if (Vb) DrawDpad(canvas, _ex, _ey, _er, _mask >> RightShift);

        if (Rows3)
        {
            Round(canvas, _m1x, _mby, _mr, (_mask & YBit) != 0, Row1(0));
            Round(canvas, _m2x, _mby, _mr, (_mask & Controller.B) != 0, Row1(1));
            Round(canvas, _m3x, _mby, _mr, (_mask & Controller.A) != 0, Row1(2));
            if (_six)
            {
                float r = _mr * 0.75f;
                Round(canvas, _m1x, _mty, r, (_mask & LBit) != 0, Row2(0));
                Round(canvas, _m2x, _mty, r, (_mask & XBit) != 0, Row2(1));
                Round(canvas, _m3x, _mty, r, (_mask & RBit) != 0, Row2(2));
            }
        }
        else if (Snes)
        {
            Round(canvas, _sax, _say, _sr, (_mask & Controller.A) != 0, "A");
            Round(canvas, _sbx, _sby, _sr, (_mask & Controller.B) != 0, "B");
            Round(canvas, _sxx, _sxy, _sr, (_mask & XBit) != 0, "X");
            Round(canvas, _syx, _syy, _sr, (_mask & YBit) != 0, "Y");
        }
        else if (Gw)
        {
            float old = _text.TextSize;
            _text.TextSize = old * 0.6f; // the names inside the buttons
            Round(canvas, _ax, _ay, _br, (_mask & Controller.A) != 0, "ACTION");
            Round(canvas, _bx, _by, _cr, (_mask & Controller.B) != 0, "TIME");
            Round(canvas, _cx, _cy, _cr, (_mask & TurboBBit) != 0, "ALARM");
            _text.TextSize = old;
        }
        else
        {
            Round(canvas, _ax, _ay, _br, (_mask & Controller.A) != 0, LabelA);
            Round(canvas, _bx, _by, _br, (_mask & Controller.B) != 0, LabelB);
        }
        if (Shoulders)
        {
            Pill(canvas, _lx, _ly, (_mask & LBit) != 0, N64 ? "Z" : "L");
            Pill(canvas, _rsx, _rsy, (_mask & RBit) != 0, "R");
        }
        if (Pm) Round(canvas, _cx, _cy, _cr, (_mask & Controller.Select) != 0, "C");
        else Pill(canvas, _selX, _selY, (_mask & Controller.Select) != 0, LabelSelect);
        Pill(canvas, _staX, _staY, (_mask & Controller.Start) != 0, LabelStart);
        if (Turbo)
        {
            Round(canvas, _tax, _tay, _tr, (_mask & TurboABit) != 0, "t" + LabelA);
            Round(canvas, _tbx, _tby, _tr, (_mask & TurboBBit) != 0, "t" + LabelB);
        }
        DrawCommon(canvas);
    }

    void DrawCommon(Canvas canvas)
    {
        if (PowerPadMode)
        {
            Pill(canvas, _selX, _selY, (_mask & Controller.Select) != 0, "SELECT");
            Pill(canvas, _staX, _staY, (_mask & Controller.Start) != 0, "START");
        }
        if (RewindVisible) DrawRewind(canvas);
        DrawFastForward(canvas);
        if (ShowMic)
        {
            float old = _text.TextSize;
            _text.TextSize = Math.Min(old, _rr * 0.55f); // "SHAKE" inside the small button
            Round(canvas, _mx, _my, _rr * 1.15f, (_mask & MicBit) != 0, MicLabel);
            _text.TextSize = old;
        }
    }

    void DrawPowerPad(Canvas c)
    {
        float cw = (_gr - _gl) / 4f, ch = (_gb - _gt) / 3f;
        float oldSize = _text.TextSize;
        _text.TextSize = Math.Min(cw, ch) * 0.4f;
        for (int i = 0; i < 12; i++)
        {
            int col = i % 4, row = i / 4;
            float l = _gl + col * cw + 3, t = _gt + row * ch + 3;
            _rect.Set(l, t, l + cw - 6, t + ch - 6);
            bool down = ((_mask >> (PadShift + i)) & 1) != 0;
            CutDrawable.Shape(_shape, _rect.Left, _rect.Top, _rect.Right, _rect.Bottom, Math.Min(cw, ch) * 0.14f, 0);
            Shade(c, down);
            c.DrawText((i + 1).ToString(CultureInfo.InvariantCulture), l + (cw - 6) / 2, t + (ch - 6) / 2 + _text.TextSize * 0.35f, _text);
        }
        _text.TextSize = oldSize;
    }

    void DrawRewind(Canvas c)
    {
        bool locked = _input.RewindLock, down = locked || (_mask & RewindBit) != 0;
        _shape.Reset();
        _shape.AddCircle(_rx, _ry, _rr, Android.Graphics.Path.Direction.Cw!);
        Shade(c, down);
        if (locked) DrawLock(c, _rx, _ry);
        // two left-pointing triangles (rewind glyph)
        float s = _rr * 0.38f;
        _fill.Color = down ? OutlineDown : LabelColor;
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
        bool locked = _input.FastForwardLock, down = locked || (_mask & FastForwardBit) != 0;
        _shape.Reset();
        _shape.AddCircle(_fx, _fy, _rr, Android.Graphics.Path.Direction.Cw!);
        Shade(c, down);
        if (locked) DrawLock(c, _fx, _fy);
        // two right-pointing triangles (fast-forward glyph)
        float s = _rr * 0.38f;
        _fill.Color = down ? OutlineDown : LabelColor;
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

    static readonly Color LockColor = Color.Argb(255, 0x2E, 0xE6, 0xFF); // cyan: amber stays the warning colour

    /// <summary>The "locked on" badge: a cyan disc with a padlock at the button's top right.</summary>
    void DrawLock(Canvas c, float x, float y)
    {
        float s = _rr * 0.42f, cx = x + _rr * 0.75f, cy = y - _rr * 0.75f;
        _fill.Color = LockColor;
        c.DrawCircle(cx, cy, s, _fill);
        var ink = Color.Argb(255, 0x0A, 0x0A, 0x14);
        float bw = s * 0.9f, bh = s * 0.7f, top = cy - bh * 0.15f;
        _fill.Color = ink;
        _rect.Set(cx - bw / 2, top, cx + bw / 2, top + bh);
        c.DrawRoundRect(_rect, s * 0.1f, s * 0.1f, _fill);
        float sr = bw * 0.3f, oldW = _stroke.StrokeWidth;
        _stroke.StrokeWidth = s * 0.16f;
        _stroke.Color = ink;
        _rect.Set(cx - sr, top - sr * 1.6f, cx + sr, top + sr * 0.4f);
        c.DrawArc(_rect, 180, 180, false, _stroke);
        c.DrawLine(cx - sr, top - sr * 0.6f, cx - sr, top, _stroke);
        c.DrawLine(cx + sr, top - sr * 0.6f, cx + sr, top, _stroke);
        _stroke.StrokeWidth = oldW;
    }

    void Rect(Canvas c, float l, float t, float r, float b) { _rect.Set(l, t, r, b); c.DrawRoundRect(_rect, 6, 6, _fill); }

    /// <summary>A d-pad centred on (x, y), radius r: one cross outline with cut tips, chevrons in each arm; a held direction
    /// (<paramref name="mask"/>: NES direction bits) lights its arm cyan.</summary>
    void DrawDpad(Canvas canvas, float x, float y, float r, int mask)
    {
        float t = r * 0.36f;
        DrawCross(canvas, t, x, y, r);
        _fill.Color = FillDown;
        float q = r * 0.6f;
        if ((mask & Controller.Left) != 0) Rect(canvas, x - r, y - t, x - r + q, y + t);
        if ((mask & Controller.Right) != 0) Rect(canvas, x + r - q, y - t, x + r, y + t);
        if ((mask & Controller.Up) != 0) Rect(canvas, x - t, y - r, x + t, y - r + q);
        if ((mask & Controller.Down) != 0) Rect(canvas, x - t, y + r - q, x + t, y + r);
        Chevron(canvas, -1, 0, Controller.Left, x, y, r, mask); Chevron(canvas, 1, 0, Controller.Right, x, y, r, mask);
        Chevron(canvas, 0, -1, Controller.Up, x, y, r, mask); Chevron(canvas, 0, 1, Controller.Down, x, y, r, mask);
    }

    /// <summary>The d-pad's cross: arms of half-width t, each tip with its corners cut.</summary>
    void DrawCross(Canvas c, float t, float x, float y, float r)
    {
        float k = t * 0.45f;
        _shape.Reset();
        _shape.MoveTo(x - t + k, y - r); _shape.LineTo(x + t - k, y - r); _shape.LineTo(x + t, y - r + k); _shape.LineTo(x + t, y - t);
        _shape.LineTo(x + r - k, y - t); _shape.LineTo(x + r, y - t + k); _shape.LineTo(x + r, y + t - k); _shape.LineTo(x + r - k, y + t);
        _shape.LineTo(x + t, y + t); _shape.LineTo(x + t, y + r - k); _shape.LineTo(x + t - k, y + r); _shape.LineTo(x - t + k, y + r);
        _shape.LineTo(x - t, y + r - k); _shape.LineTo(x - t, y + t); _shape.LineTo(x - r + k, y + t); _shape.LineTo(x - r, y + t - k);
        _shape.LineTo(x - r, y - t + k); _shape.LineTo(x - r + k, y - t); _shape.LineTo(x - t, y - t); _shape.LineTo(x - t, y - r + k);
        _shape.Close();
        Shade(c, false);
    }

    /// <summary>A chevron pointing outwards in one arm of the d-pad (cyan while that direction is held).</summary>
    void Chevron(Canvas c, int ux, int uy, int bit, float x, float y, float r, int mask)
    {
        float s = r * 0.16f, d = r * 0.68f, cx = x + ux * d, cy = y + uy * d;
        _path.Reset();
        _path.MoveTo(cx + ux * s, cy + uy * s);
        _path.LineTo(cx - ux * s * 0.6f + uy * s, cy - uy * s * 0.6f + ux * s);
        _path.LineTo(cx - ux * s * 0.6f - uy * s, cy - uy * s * 0.6f - ux * s);
        _path.Close();
        _fill.Color = (mask & bit) != 0 ? OutlineDown : ChevronColor;
        c.DrawPath(_path, _fill);
    }

    /// <summary>A round button's place, drawn as a slanted parallelogram (A, B, turbo, microphone).</summary>
    void Round(Canvas c, float x, float y, float r, bool down, string label)
    {
        Slanted(x, y, r * 0.8f, r * 0.8f);
        Shade(c, down);
        _text.Color = down ? OutlineDown : LabelColor;
        c.DrawText(label, x, y + _text.TextSize * 0.35f, _text);
        _text.Color = LabelColor;
    }

    /// <summary>Select / Start: slanted pills with Silkscreen labels.</summary>
    void Pill(Canvas c, float x, float y, bool down, string label)
    {
        Slanted(x, y, _pw, _ph);
        Shade(c, down);
        float old = _text.TextSize;
        _text.TextSize = _ph * 0.7f;
        _text.Color = down ? OutlineDown : LabelColor;
        c.DrawText(label, x, y + _text.TextSize * 0.35f, _text);
        _text.TextSize = old;
        _text.Color = LabelColor;
    }

    /// <summary>4-way: only one direction at a time (90-degree wedges). 8-way (default): diagonals too.</summary>
    public bool FourWay { get; set; }

    /// <summary>
    /// Direction for a touch at (dx, dy) from the d-pad centre, by angle (the old per-axis dead zone made every touch more than
    /// ~16 degrees off an axis on the outer pad a diagonal: "up" slightly left of centre pressed Up+Left). 8-way: 45-degree
    /// sectors, a diagonal only within 22.5 degrees of it; 4-way: 90-degree sectors.
    /// </summary>
    public static int DpadDirection(float dx, float dy, float dead, bool fourWay)
    {
        if (dx * dx + dy * dy < dead * dead) return 0;
        double a = Math.Atan2(-dy, dx) * 180 / Math.PI; // 0 = right, 90 = up
        if (a < 0) a += 360;
        if (fourWay)
            return a < 45 || a >= 315 ? Controller.Right : a < 135 ? Controller.Up : a < 225 ? Controller.Left : Controller.Down;
        int sector = (int)((a + 22.5) / 45) % 8; // 0 = R, 1 = UR, 2 = U, ...
        return sector switch
        {
            0 => Controller.Right, 1 => Controller.Right | Controller.Up, 2 => Controller.Up, 3 => Controller.Up | Controller.Left,
            4 => Controller.Left, 5 => Controller.Left | Controller.Down, 6 => Controller.Down, _ => Controller.Down | Controller.Right,
        };
    }

    int HitTest(float x, float y)
    {
        int m = 0;
        if (Off) return 0;
        float ddx = x - _dx, ddy = y - _dy;
        if (PowerPadMode)
        {
            if (x >= _gl && x < _gr && y >= _gt && y < _gb)
            {
                int col = Math.Min(3, (int)((x - _gl) * 4f / (_gr - _gl))), row = Math.Min(2, (int)((y - _gt) * 3f / (_gb - _gt)));
                m |= 1 << (PadShift + row * 4 + col);
            }
        }
        else
        {
            if (ddx * ddx + ddy * ddy <= _dr * _dr * 2.0f)
            {
                m |= DpadDirection(ddx, ddy, _dr * 0.2f, FourWay);
            }
            if (Vb && Sq(x - _ex, y - _ey) <= _er * _er * 2.0f) m |= DpadDirection(x - _ex, y - _ey, _er * 0.2f, FourWay) << RightShift;
            if (Rows3)
            {
                float b2 = _mr * 1.15f; b2 *= b2; // neighbours nearly touch: a finger between two presses both
                if (Sq(x - _m1x, y - _mby) <= b2) m |= YBit;
                if (Sq(x - _m2x, y - _mby) <= b2) m |= Controller.B;
                if (Sq(x - _m3x, y - _mby) <= b2) m |= Controller.A;
                if (_six)
                {
                    float t2 = _mr * 0.95f; t2 *= t2;
                    if (Sq(x - _m1x, y - _mty) <= t2) m |= LBit;
                    if (Sq(x - _m2x, y - _mty) <= t2) m |= XBit;
                    if (Sq(x - _m3x, y - _mty) <= t2) m |= RBit;
                }
            }
            else if (Snes)
            {
                float s2 = _sr * 1.3f; s2 *= s2; // the diamond's circles touch: a finger between two presses both
                if (Sq(x - _sax, y - _say) <= s2) m |= Controller.A;
                if (Sq(x - _sbx, y - _sby) <= s2) m |= Controller.B;
                if (Sq(x - _sxx, y - _sxy) <= s2) m |= XBit;
                if (Sq(x - _syx, y - _syy) <= s2) m |= YBit;
            }
            else if (Gw)
            {
                float r2 = _br * 1.25f, c2 = _cr * 1.25f; r2 *= r2; c2 *= c2;
                if (Sq(x - _ax, y - _ay) <= r2) m |= Controller.A;
                if (Sq(x - _bx, y - _by) <= c2) m |= Controller.B;
                if (Sq(x - _cx, y - _cy) <= c2) m |= TurboBBit; // Alarm (GwNesPad reads turbo B as it)
            }
            else
            {
                float r2 = _br * 1.25f; r2 *= r2;
                if (Sq(x - _ax, y - _ay) <= r2) m |= Controller.A;
                if (Sq(x - _bx, y - _by) <= r2) m |= Controller.B;
            }
            if (Shoulders)
            {
                if (Math.Abs(x - _lx) <= _pw * 1.1f && Math.Abs(y - _ly) <= _ph * 2f) m |= LBit;
                if (Math.Abs(x - _rsx) <= _pw * 1.1f && Math.Abs(y - _rsy) <= _ph * 2f) m |= RBit;
            }
            if (Turbo)
            {
                float t2 = _tr * 1.3f; t2 *= t2;
                if (Sq(x - _tax, y - _tay) <= t2) m |= TurboABit;
                if (Sq(x - _tbx, y - _tby) <= t2) m |= TurboBBit;
            }
        }
        if (ShowMic && Sq(x - _mx, y - _my) <= _rr * _rr * 2f) m |= MicBit;
        if (Pm ? !PowerPadMode && Sq(x - _cx, y - _cy) <= _cr * _cr * 1.5f
            : Math.Abs(x - _selX) <= _pw * 1.1f && Math.Abs(y - _selY) <= _ph * 2f) m |= Controller.Select;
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
        var g = GameLayout.GameArea(w, h);
        int gw = g.Width(), gh = g.Height();
        int dw = gw, dh = gw * 3 / 4;
        if (dh > gh) { dh = gh; dw = gh * 4 / 3; }
        float l = g.Left + (gw - dw) / 2f, t = g.Top + (gh - dh) / 2f;
        if (x < l || y < t || x >= l + dw || y >= t + dh) return false;
        nx = Math.Clamp((int)((x - l) * Ppu.Width / dw), 0, Ppu.Width - 1);
        ny = Math.Clamp((int)((y - t) * Ppu.Height / dh), 0, Ppu.Height - 1);
        return true;
    }

    /// <summary>Another console's gun: aims at the touched point of the picture (off the screen beside it) and pulls the trigger.</summary>
    void DeviceShoot(float x, float y)
    {
        var d = Devices;
        if (d == null) return;
        if (GameToNes(x, y, out int nx, out int ny)) d.AimAtPixel(0, nx, ny, Ppu.Width, Ppu.Height);
        else d.Aim(0, -1, -1);
        d.SetPointerButtons(0, DeviceSampler.PointerLeft); // a press pulls the trigger for a few frames
        d.SetPointerButtons(0, 0);
        PerformHapticFeedback(FeedbackConstants.VirtualKey);
    }

    /// <summary>Another console's mouse: the first finger on the picture drags it (in picture pixels); a tap that hardly moved
    /// clicks the left button for a tenth of a second.</summary>
    void DeviceMouseTouch(MotionEvent e, MotionEventActions action)
    {
        var d = Devices;
        if (d == null || e.PointerCount == 0) return;
        float x = e.GetX(0), y = e.GetY(0);
        bool inside = GameToNes(x, y, out int nx, out int ny);
        switch (action)
        {
            case MotionEventActions.Down:
                if (!inside || HitTest(x, y) != 0) { _dragX = -1; return; }
                _dragX = _dragFromX = nx; _dragY = _dragFromY = ny;
                break;
            case MotionEventActions.Move:
                if (_dragX < 0 || !inside) return;
                d.MoveMouse(0, (int)(nx - _dragX), (int)(ny - _dragY));
                _dragX = nx; _dragY = ny;
                break;
            case MotionEventActions.Up:
                if (_dragX >= 0 && Math.Abs(nx - _dragFromX) + Math.Abs(ny - _dragFromY) < 3)
                {
                    d.SetPointerButtons(0, DeviceSampler.PointerLeft);
                    _mouseUp ??= () => Devices?.SetPointerButtons(0, 0);
                    RemoveCallbacks(_mouseUp);
                    PostDelayed(_mouseUp, 100);
                }
                _dragX = -1;
                break;
            case MotionEventActions.Cancel:
                _dragX = -1;
                break;
        }
    }

    void DeviceAxisTouch(MotionEvent e, MotionEventActions action)
    {
        var d = Devices;
        if (d == null || e.PointerCount == 0) return;
        float x = e.GetX(0), y = e.GetY(0);
        bool inside = GameToNes(x, y, out int nx, out int ny);
        switch (action)
        {
            case MotionEventActions.Down:
                if (!inside || HitTest(x, y) != 0) { _dragX = -1; return; }
                _dragX = _dragFromX = nx; _dragFromY = ny;
                d.SetAxis(0, 0, nx * 255 / Math.Max(1, Ppu.Width - 1));
                break;
            case MotionEventActions.Move:
                if (_dragX < 0 || !inside) return;
                d.SetAxis(0, 0, nx * 255 / Math.Max(1, Ppu.Width - 1));
                _dragX = nx;
                break;
            case MotionEventActions.Up:
                if (_dragX >= 0 && Math.Abs(nx - _dragFromX) + Math.Abs(ny - _dragFromY) < 3)
                {
                    d.SetPointerButtons(0, DeviceSampler.PointerLeft);
                    _mouseUp ??= () => Devices?.SetPointerButtons(0, 0);
                    RemoveCallbacks(_mouseUp);
                    PostDelayed(_mouseUp, 100);
                }
                _dragX = -1;
                break;
            case MotionEventActions.Cancel:
                _dragX = -1;
                break;
        }
    }

    void Shoot(int nx, int ny)
    {
        var g = Sampler;
        if (g == null) return;
        g.AimX = nx; g.AimY = ny;
        g.Fire(4);
        PerformHapticFeedback(FeedbackConstants.VirtualKey);
        // keep the aim long enough for the game to read the flash, then point off-screen again
        _clearAim ??= () => { var s = Sampler; if (s != null) s.AimX = s.AimY = -1; };
        RemoveCallbacks(_clearAim);
        PostDelayed(_clearAim, 500);
    }

    /// <summary>Arkanoid: finger drag = absolute paddle position over the game image; a short tap = button press.</summary>
    void PaddleTouch(MotionEvent e, MotionEventActions action, int skip)
    {
        float slop = 24f * Resources!.DisplayMetrics!.Density;
        int n = e.PointerCount;
        for (int i = 0; i < n; i++)
        {
            if (i == skip) continue;
            float px = e.GetX(i), py = e.GetY(i);
            int id = e.GetPointerId(i);
            if (HitTest(px, py) != 0 || id == _ffLatch.Owner || id == _rwLatch.Owner) continue; // a finger sliding up off fast-forward / rewind
            if (!GameToNes(px, py, out int nx, out _)) continue;
            if ((action == MotionEventActions.Down || action == MotionEventActions.PointerDown) && i == e.ActionIndex)
            { _pdId = id; _pdX = px; _pdT = e.EventTime; _pdMoved = false; }
            if (id == _pdId && Math.Abs(px - _pdX) > slop) _pdMoved = true;
            _input.PaddleTouch = nx;
        }
        if ((action == MotionEventActions.Up || action == MotionEventActions.PointerUp) && skip >= 0 && e.GetPointerId(skip) == _pdId)
        {
            if (!_pdMoved && e.EventTime - _pdT < 350)
            {
                _input.PaddleButtonTouch = true;
                _releasePaddleButton ??= () => _input.PaddleButtonTouch = false;
                RemoveCallbacks(_releasePaddleButton);
                PostDelayed(_releasePaddleButton, 150);
            }
            _pdId = -1;
        }
    }

    static float Sq(float a, float b) => a * a + b * b;

    /// <summary>The held on-screen buttons as the running console's pad bits (InputSettings.ActionBit's layout).</summary>
    int ConsoleBits(int mask)
    {
        int Bit(int m, int b) => (mask & m) != 0 ? b : 0;
        // the PlayStation on the Super NES layout (Ps1Core.Playstation.PadButtons: Up Down Left Right Cross Circle Square Triangle
        // Start Select L1 R1)
        // the Nintendo 64 on the Virtual Boy layout (N64Core.Nintendo64.PadButtons: A B Z Start Up Down Left Right L R C-Up C-Down
        // C-Left C-Right, then the stick's directions: EmulatorHost.StickUp...)
        if (N64)
            return Bit(Controller.A, 1 << 0) | Bit(Controller.B, 1 << 1) | Bit(LBit, 1 << 2) | Bit(Controller.Start, 1 << 3)
                | Bit(Controller.Select, 1 << 8) | Bit(RBit, 1 << 9) | ((mask >> RightShift) & 0xF0) << 6
                | Bit(Controller.Up, EmulatorHost.StickUp) | Bit(Controller.Down, EmulatorHost.StickDown)
                | Bit(Controller.Left, EmulatorHost.StickLeft) | Bit(Controller.Right, EmulatorHost.StickRight);
        // the Saturn on the Mega Drive layout (SaturnCore.Saturn.PadButtons: Up Down Left Right A B C X Y Z L R Start)
        if (Saturn)
            return Bit(Controller.Up, 1 << 0) | Bit(Controller.Down, 1 << 1) | Bit(Controller.Left, 1 << 2) | Bit(Controller.Right, 1 << 3)
                | Bit(YBit, 1 << 4) | Bit(Controller.B, 1 << 5) | Bit(Controller.A, 1 << 6) | Bit(LBit, 1 << 7) | Bit(XBit, 1 << 8) | Bit(RBit, 1 << 9)
                | Bit(Controller.Select, 1 << 10) | Bit(Controller.Start, 1 << 12);
        if (Ps1)
            return Bit(Controller.Up, 1 << 0) | Bit(Controller.Down, 1 << 1) | Bit(Controller.Left, 1 << 2) | Bit(Controller.Right, 1 << 3)
                | Bit(Controller.B, 1 << 4) | Bit(Controller.A, 1 << 5) | Bit(YBit, 1 << 6) | Bit(XBit, 1 << 7)
                | Bit(Controller.Start, 1 << 8) | Bit(Controller.Select, 1 << 9) | Bit(LBit, 1 << 10) | Bit(RBit, 1 << 11);
        return _console switch
        {
            ConsoleSystem.SuperNes => Bit(Controller.B, 1 << 0) | Bit(YBit, 1 << 1) | Bit(Controller.Select, 1 << 2) | Bit(Controller.Start, 1 << 3)
                | Bit(Controller.Up, 1 << 4) | Bit(Controller.Down, 1 << 5) | Bit(Controller.Left, 1 << 6) | Bit(Controller.Right, 1 << 7)
                | Bit(Controller.A, 1 << 8) | Bit(XBit, 1 << 9) | Bit(LBit, 1 << 10) | Bit(RBit, 1 << 11),
            ConsoleSystem.VirtualBoy => Bit(Controller.Up, 1 << 0) | Bit(Controller.Down, 1 << 1) | Bit(Controller.Left, 1 << 2) | Bit(Controller.Right, 1 << 3)
                | ((mask >> RightShift) & 0xF0) // the right d-pad: Up / Down / Left / Right are 10h-80h on both
                | Bit(Controller.A, 1 << 8) | Bit(Controller.B, 1 << 9) | Bit(LBit, 1 << 10) | Bit(RBit, 1 << 11)
                | Bit(Controller.Start, 1 << 12) | Bit(Controller.Select, 1 << 13),
            ConsoleSystem.MegaDrive => Bit(Controller.Up, 1) | Bit(Controller.Down, 2) | Bit(Controller.Left, 4) | Bit(Controller.Right, 8)
                | Bit(YBit, 0x10) | Bit(Controller.B, 0x20) | Bit(Controller.A, 0x40) | Bit(Controller.Start, 0x80)
                | Bit(LBit, 0x100) | Bit(XBit, 0x200) | Bit(RBit, 0x400) | Bit(Controller.Select, 0x800),
            // PceCore.Pce.Button*: Up Down Left Right I II Select Run III IV V VI Turbo I Turbo II
            ConsoleSystem.PcEngine => Bit(Controller.Up, 1) | Bit(Controller.Down, 2) | Bit(Controller.Left, 4) | Bit(Controller.Right, 8)
                | Bit(Controller.A, 0x10) | Bit(Controller.B, 0x20) | Bit(Controller.Select, 0x40) | Bit(Controller.Start, 0x80)
                | Bit(YBit, 0x100) | Bit(LBit, 0x200) | Bit(XBit, 0x400) | Bit(RBit, 0x800) | Bit(TurboABit, 0x1000) | Bit(TurboBBit, 0x2000),
            ConsoleSystem.GameBoyAdvance => Bit(Controller.A, 1 << 0) | Bit(Controller.B, 1 << 1) | Bit(Controller.Select, 1 << 2) | Bit(Controller.Start, 1 << 3)
                | Bit(Controller.Right, 1 << 4) | Bit(Controller.Left, 1 << 5) | Bit(Controller.Up, 1 << 6) | Bit(Controller.Down, 1 << 7)
                | Bit(RBit, 1 << 8) | Bit(LBit, 1 << 9),
            _ => mask & 0xFF,
        };
    }

    static bool IsMouse(MotionEvent e) => (e.Source & InputSourceType.Mouse) == InputSourceType.Mouse && e.GetToolType(0) == MotionEventToolType.Mouse;

    /// <summary>
    /// Mouse over the game picture: Zapper aims at the pointer (left button fires), the Arkanoid paddle follows the pointer's X
    /// (left button = paddle button). Returns false when the mouse is not used as a device (then it clicks like a finger).
    /// </summary>
    bool MouseDevice(MotionEvent e)
    {
        if (!ZapperMode && !PaddleMode) return false;
        var action = e.ActionMasked;
        float x = e.GetX(), y = e.GetY();
        bool inside = GameToNes(x, y, out int nx, out int ny);
        if (HitTest(x, y) != 0 && action == MotionEventActions.Down) return false; // a click on an on-screen button
        bool primary = (e.ButtonState & MotionEventButtonState.Primary) != 0;
        if (ZapperMode)
        {
            var g = Sampler;
            if (g == null) return true;
            if (_clearAim != null) RemoveCallbacks(_clearAim);
            if (inside) { g.AimX = nx; g.AimY = ny; } else g.AimX = g.AimY = -1;
            if (action == MotionEventActions.Down && primary && inside) g.Fire(4);
            if (action == MotionEventActions.HoverExit) g.AimX = g.AimY = -1;
        }
        else
        {
            if (inside) _input.PaddleTouch = nx;
            if (action is MotionEventActions.Down or MotionEventActions.Move) _input.PaddleButtonTouch = primary && (inside || _input.PaddleButtonTouch);
            if (action is MotionEventActions.Up or MotionEventActions.Cancel or MotionEventActions.HoverExit) _input.PaddleButtonTouch = false;
        }
        return true;
    }

    bool TownsMouseActive => TownsMouse != null && ConsoleLayout == ConsoleSystem.FmTowns;

    /// <summary>The FM Towns mouse from a finger or a mouse on the picture, in its pixels (640 wide; the NES-pixel map is scaled).
    /// Returns true when the event was used.</summary>
    bool TownsMouseTouch(MotionEvent e, MotionEventActions action, bool mouse)
    {
        var m = TownsMouse!;
        int i = action is MotionEventActions.PointerDown or MotionEventActions.PointerUp ? e.ActionIndex : 0;
        float x = e.GetX(i), y = e.GetY(i);
        int id = e.GetPointerId(i);
        if (action is MotionEventActions.Down or MotionEventActions.PointerDown)
        {
            if (_tmId >= 0 || HitTest(x, y) != 0 || !GameToNes(x, y, out int nx, out int ny)) return false;
            _tmId = id; _tmX = nx * 5 / 2; _tmY = ny * 2; _tmT = e.EventTime; _tmMoved = false;
            if (mouse) m(0, 0, MouseButtons(e));
            return true;
        }
        if (id != _tmId && action != MotionEventActions.Move) return false;
        int k = e.FindPointerIndex(_tmId);
        if (k < 0) { _tmId = -1; return false; }
        if (GameToNes(e.GetX(k), e.GetY(k), out int px, out int py))
        {
            px = px * 5 / 2; py *= 2;
            int dx = px - _tmX, dy = py - _tmY;
            if (Math.Abs(dx) + Math.Abs(dy) > 6) _tmMoved = true;
            _tmX = px; _tmY = py;
            m(dx, dy, mouse ? MouseButtons(e) : 0);
        }
        if (action is MotionEventActions.Up or MotionEventActions.PointerUp or MotionEventActions.Cancel)
        {
            _tmId = -1;
            if (mouse) m(0, 0, 0);
            else if (!_tmMoved && e.EventTime - _tmT < 350 && action != MotionEventActions.Cancel)
            {
                m(0, 0, 1); // a tap: the left button for a moment
                _tmRelease ??= () => TownsMouse?.Invoke(0, 0, 0);
                RemoveCallbacks(_tmRelease);
                PostDelayed(_tmRelease, 120);
            }
        }
        return action != MotionEventActions.Move || k >= 0;
    }

    static int MouseButtons(MotionEvent e) =>
        ((e.ButtonState & MotionEventButtonState.Primary) != 0 ? 1 : 0) | ((e.ButtonState & MotionEventButtonState.Secondary) != 0 ? 2 : 0);

    /// <summary>Scripts' mouse (LuaPointer): the first pointer over the game picture; a touch or the primary mouse button = left.</summary>
    void TrackLuaPointer(MotionEvent e, bool hover)
    {
        var action = e.ActionMasked;
        if (GameToNes(e.GetX(0), e.GetY(0), out int nx, out int ny)) { LuaPointer.X = nx; LuaPointer.Y = ny; }
        else if (hover || action == MotionEventActions.Down) { LuaPointer.X = LuaPointer.Y = -1; }
        // the surface's own pixels (it sits at this view's origin, as GameToNes assumes): the bars beside the picture too
        float vx = e.GetX(0), vy = e.GetY(0);
        bool inView = vx >= 0 && vy >= 0 && vx < Width && vy < Height;
        LuaPointer.ViewX = inView ? (int)vx : -1; LuaPointer.ViewY = inView ? (int)vy : -1;
        bool up = action is MotionEventActions.Up or MotionEventActions.Cancel || action == MotionEventActions.HoverExit;
        if (IsMouse(e))
        {
            var b = e.ButtonState;
            LuaPointer.Left = !up && (b & MotionEventButtonState.Primary) != 0;
            LuaPointer.Right = !up && (b & MotionEventButtonState.Secondary) != 0;
            LuaPointer.Middle = !up && (b & MotionEventButtonState.Tertiary) != 0;
            if (action == MotionEventActions.HoverExit) LuaPointer.X = LuaPointer.Y = LuaPointer.ViewX = LuaPointer.ViewY = -1;
        }
        else if (!hover) LuaPointer.Left = !up && (LuaPointer.X >= 0 || LuaPointer.ViewX >= 0); // a tap in a bar is a click too
    }

    public override bool OnHoverEvent(MotionEvent? e)
    {
        if (e != null) TrackLuaPointer(e, true);
        if (e != null && !Blocked && IsMouse(e) && MouseDevice(e)) return true;
        return base.OnHoverEvent(e);
    }

    /// <summary>
    /// Fast-forward / rewind hold-or-lock (TouchLatch): only the finger that went down on the button can lock it, so the
    /// D-pad / A / B fingers are never involved. A lock released elsewhere (pause, menu, load, netplay) wins over the overlay's
    /// copy; locking one releases the other's lock. Returns true when a lock changed.
    /// </summary>
    bool TrackLatches(MotionEvent e, MotionEventActions action)
    {
        if (!_input.FastForwardLock) _ffLatch.Locked = false;
        if (!_input.RewindLock) _rwLatch.Locked = false;
        if (!RewindVisible) _rwLatch.Release();
        bool ffWas = _ffLatch.Locked, rwWas = _rwLatch.Locked;
        if (Off) { _ffLatch.Release(); _rwLatch.Release(); } // on-screen buttons switched off
        else if (action == MotionEventActions.Cancel) { _ffLatch.Cancel(); _rwLatch.Cancel(); }
        else
        {
            int ai = e.ActionIndex;
            if (action is MotionEventActions.Down or MotionEventActions.PointerDown)
            {
                int id = e.GetPointerId(ai);
                float x = e.GetX(ai), y = e.GetY(ai);
                _ffLatch.Down(id, (x - _fx) / _rr, (y - _fy) / _rr);
                if (RewindVisible) _rwLatch.Down(id, (x - _rx) / _rr, (y - _ry) / _rr);
            }
            for (int i = 0; i < e.PointerCount; i++)
            {
                int id = e.GetPointerId(i);
                float x = e.GetX(i), y = e.GetY(i);
                if (_ffLatch.Move(id, (x - _fx) / _rr, (y - _fy) / _rr) == TouchLatch.Change.Locked) _rwLatch.Locked = false;
                if (_rwLatch.Move(id, (x - _rx) / _rr, (y - _ry) / _rr) == TouchLatch.Change.Locked) _ffLatch.Locked = false;
            }
            if (action is MotionEventActions.Up or MotionEventActions.PointerUp)
            {
                int id = e.GetPointerId(ai);
                _ffLatch.Up(id); _rwLatch.Up(id);
            }
        }
        _input.FastForwardLock = _ffLatch.Locked;
        _input.RewindLock = _rwLatch.Locked;
        bool ffNow = _ffLatch.Locked, rwNow = _rwLatch.Locked;
        if ((ffNow && !ffWas) || (rwNow && !rwWas)) PerformHapticFeedback(FeedbackConstants.LongPress); // locked: a firmer tick
        else if ((ffWas && !ffNow) || (rwWas && !rwNow)) PerformHapticFeedback(FeedbackConstants.VirtualKey);
        return ffNow != ffWas || rwNow != rwWas;
    }

    public override bool OnTouchEvent(MotionEvent? e)
    {
        if (e == null) return false;
        TrackLuaPointer(e, false);
        if (Blocked) { ReleaseTouches(); return true; } // menu panel open: fingers already down here stay inert
        if (TownsMouseActive && (_tmId >= 0 || e.ActionMasked is MotionEventActions.Down or MotionEventActions.PointerDown)
            && TownsMouseTouch(e, e.ActionMasked, IsMouse(e)) && e.PointerCount == 1) return true; // the only finger is the mouse
        if (IsMouse(e))
        {
            // a mouse press that starts on the game picture (Zapper / paddle) stays a device gesture until it is released
            var ma = e.ActionMasked;
            if (ma == MotionEventActions.Down) _mouseGesture = MouseDevice(e);
            else if (_mouseGesture) MouseDevice(e);
            bool was = _mouseGesture;
            if (ma is MotionEventActions.Up or MotionEventActions.Cancel) _mouseGesture = false;
            if (was) return true;
        }
        var action = e.ActionMasked;
        if (action == MotionEventActions.Down && Hidden) { Hidden = false; Touched?.Invoke(); Invalidate(); }
        int skip = -1;
        if (action == MotionEventActions.PointerUp || action == MotionEventActions.Up) skip = e.ActionIndex;
        bool lockChanged = TrackLatches(e, action);
        int mask = 0;
        if (action != MotionEventActions.Cancel)
        {
            int n = e.PointerCount;
            for (int i = 0; i < n; i++)
            {
                if (i == skip) continue;
                float px = e.GetX(i), py = e.GetY(i);
                int hm = HitTest(px, py);
                if (ZapperMode && hm == 0 && i == e.ActionIndex && (action == MotionEventActions.Down || action == MotionEventActions.PointerDown)
                    && GameToNes(px, py, out int nx, out int ny)) { Shoot(nx, ny); continue; }
                if (DeviceGunMode && hm == 0 && i == e.ActionIndex && (action == MotionEventActions.Down || action == MotionEventActions.PointerDown))
                {
                    DeviceShoot(px, py);
                    continue;
                }
                mask |= hm;
            }
        }
        if (_ffLatch.Owner >= 0) mask |= FastForwardBit; // the pressing finger holds it on its way up to the lock, off the circle
        if (_rwLatch.Owner >= 0) mask |= RewindBit;
        if (PaddleMode && action != MotionEventActions.Cancel) PaddleTouch(e, action, skip);
        if (DeviceMouseMode) DeviceMouseTouch(e, action);
        if (DeviceAxisMode) DeviceAxisTouch(e, action);
        if (lockChanged) Invalidate();
        if (mask != _mask)
        {
            if ((mask & ~_mask) != 0) PerformHapticFeedback(FeedbackConstants.VirtualKey);
            _mask = mask;
            _input.Touch = ConsoleBits(mask);
            _input.Rewind = (mask & RewindBit) != 0;
            _input.FastForward = (mask & FastForwardBit) != 0;
            _input.TurboTouch = (mask >> 10) & 3;
            _input.Mic = (mask & MicBit) != 0;
            _input.PowerPad = PowerPadMode ? (mask >> PadShift) & 0xFFF : 0; // the Virtual Boy's right d-pad shares the bits
            Invalidate();
        }
        return true;
    }
}
