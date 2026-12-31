using NesCore;
using NesCore.Display;

namespace NesEmu;

/// <summary>
/// The mouse over the game picture, shared by both desktop apps: it aims a light gun (the NES Zapper when the NES's input setup
/// has one, the Master System's Light Phaser when it is plugged in; left button = trigger, right = shoot off-screen), moves the
/// Arkanoid paddle (X across the picture; left button = its button), aims player 1's light gun and moves player 1's mouse of
/// the other consoles' shared devices (<see cref="DeviceSampler"/>), and is reported to Lua scripts (emu.getMouseState, input.get)
/// in game pixels. The app passes the pointer in the view's pixels with the view's size.
/// </summary>
public sealed class PointerDevices(EmulatorHost host)
{
    bool _rightDown, _left, _right, _middle;
    double _lastX = double.NaN, _lastY = double.NaN;

    /// <summary>The mouse aims player 1's light gun of the shared devices (a Super Scope, a Menacer, a GunCon ...).</summary>
    public bool SharedGun { get; private set; }

    /// <summary>The mouse moves player 1's mouse or trackball of the shared devices (relative movement).</summary>
    public bool SharedMouse { get; private set; }

    /// <summary>The mouse's X across the picture turns player 1's paddle (or another absolute axis) of the shared devices.</summary>
    public bool SharedAxis { get; private set; }

    /// <summary>The mouse aims a light gun (the app shows a cross-hair cursor).</summary>
    public bool Gun { get; private set; }

    /// <summary>The mouse is the Oeka Kids tablet's pen: it aims like the Zapper, the left button holds the pen down, the right
    /// button clicks.</summary>
    public bool Pen { get; private set; }

    /// <summary>The mouse moves the Arkanoid paddle.</summary>
    public bool Paddle { get; private set; }

    /// <summary>Which devices the mouse drives now, from the NES's input setup or the Master System's Light Phaser choice; call after
    /// a game opens and after the input setup changes. True when <see cref="Gun"/> changed (the cursor follows).</summary>
    public bool Refresh()
    {
        ArgumentNullException.ThrowIfNull(host);
        var c = host.Nes.InputConfig;
        bool Is(PortDevice d) => !c.FourScore && (c.Port1 == d || c.Port2 == d);
        SharedGun = !host.NesActive && host.PointerDrives(NesCore.Systems.InputDeviceKind.LightGun);
        SharedMouse = !host.NesActive && (host.PointerDrives(NesCore.Systems.InputDeviceKind.Mouse) || host.PointerDrives(NesCore.Systems.InputDeviceKind.Trackball)
            || host.PointerDrives(NesCore.Systems.InputDeviceKind.Dial)); // a dial takes the mouse's X movement
        SharedAxis = !host.NesActive && host.PointerDrives(NesCore.Systems.InputDeviceKind.Axis);
        if (!SharedMouse) { _lastX = _lastY = double.NaN; }
        bool gun = SharedGun || (host.SmsActive ? host.SmsPhaserSetting && host.RunningSystem != NesCore.Systems.ConsoleSystem.GameGear
            : Is(PortDevice.Zapper) || (host.NesActive && c.Expansion == ExpansionDevice.OekaKids)); // the Oeka Kids pen aims like the Zapper
        Pen = host.NesActive && c.Expansion == ExpansionDevice.OekaKids;
        Paddle = Is(PortDevice.Arkanoid) || c.Expansion is ExpansionDevice.ArkanoidFamicom or ExpansionDevice.Pachinko;
        if (!Paddle && !Pen) host.MouseButton = false;
        if (gun == Gun) return false;
        Gun = gun;
        if (!gun) { host.Sampler.AimX = host.Sampler.AimY = -1; host.Devices.Aim(0, -1, -1); }
        return true;
    }

    /// <summary>The pointer moved to (<paramref name="x"/>, <paramref name="y"/>) in a view of <paramref name="w"/> x <paramref name="h"/>
    /// pixels showing <paramref name="view"/> (<paramref name="crtWarp"/>: the GPU's curved CRT screen).</summary>
    public void Move(DisplayOptions view, int w, int h, double x, double y, bool crtWarp = false)
    {
        ArgumentNullException.ThrowIfNull(view);
        bool inside = DisplayGeometry.ViewToNes(view, w, h, x, y, out int nx, out int ny, crtWarp);
        if (Gun) Aim(inside && !_rightDown, nx, ny);
        if (SharedGun)
        {
            if (inside && !_rightDown) host.Devices.AimAtPixel(0, nx, ny, Math.Max(1, view.SourceWidth), Math.Max(1, view.SourceHeight));
            else host.Devices.Aim(0, -1, -1);
        }
        if (SharedMouse)
        {
            // relative: the pointer's travel in picture pixels since the last move (a pointer leaving the window stops; the
            // pad's d-pad keeps moving it)
            var dr = DisplayGeometry.ComputeDestRect(view, w, h);
            if (!double.IsNaN(_lastX) && dr.W > 0 && dr.H > 0)
                host.Devices.MoveMouse(0, (int)Math.Round((x - _lastX) * view.CroppedWidth / dr.W), (int)Math.Round((y - _lastY) * view.CroppedHeight / dr.H));
            _lastX = x; _lastY = y;
        }
        if (Paddle || SharedAxis)
        {
            var d = DisplayGeometry.ComputeDestRect(view, w, h);
            int v = d.W > 0 ? Math.Clamp((int)((x - d.X) * 255 / d.W), 0, 255) : 128;
            if (Paddle && d.W > 0) host.Sampler.Paddle = v;
            if (SharedAxis && d.W > 0) host.Devices.SetAxis(0, v); // player 1's paddle, twist or pedal: the pointer's X across the picture
        }
        // scripts (emu.getMouseState, input.get, gui.mouse): picture pixels over the picture, and the view's (overlay) pixels
        bool inView = x >= 0 && y >= 0 && x < w && y < h;
        host.SetLuaMouse(inside ? nx : -1, inside ? ny : -1, _left, _right, _middle, inView ? (int)x : -1, inView ? (int)y : -1);
    }

    /// <summary>A button went down at the pointer (call <see cref="Move"/> first).</summary>
    public void Down(DisplayOptions view, int w, int h, double x, double y, bool left, bool right, bool middle)
    {
        _left |= left; _right |= right; _middle |= middle;
        if ((Paddle || Pen) && left) host.MouseButton = true;
        if (Gun && right && !Pen) _rightDown = true; // aim off-screen while shooting
        Move(view, w, h, x, y);
        if (Pen) { if (right) host.Sampler.Fire(4); } // the pen's click; the left button holds the pen down (MouseButton)
        else if (Gun && (left || right)) host.Sampler.Fire(4);
        host.Devices.SetPointerButtons(0, Buttons());
    }

    int Buttons() => (_left ? DeviceSampler.PointerLeft : 0) | (_right ? DeviceSampler.PointerRight : 0) | (_middle ? DeviceSampler.PointerMiddle : 0);

    /// <summary>A button came up.</summary>
    public void Up(DisplayOptions view, int w, int h, double x, double y, bool left, bool right, bool middle)
    {
        if (left) { _left = false; host.MouseButton = false; }
        if (right) { _right = false; _rightDown = false; }
        if (middle) _middle = false;
        Move(view, w, h, x, y);
        host.Devices.SetPointerButtons(0, Buttons());
    }

    /// <summary>The pointer left the picture.</summary>
    public void Leave()
    {
        _left = _right = _middle = _rightDown = false;
        _lastX = _lastY = double.NaN;
        if (Gun) host.Sampler.AimX = host.Sampler.AimY = -1;
        host.Devices.Aim(0, -1, -1);
        host.Devices.SetPointerButtons(0, 0);
        host.SetLuaMouse(-1, -1, false, false, false);
    }

    void Aim(bool on, int nx, int ny)
    {
        var s = host.Sampler;
        if (!on) { s.AimX = s.AimY = -1; return; }
        s.AimX = nx; s.AimY = ny;
    }
}
