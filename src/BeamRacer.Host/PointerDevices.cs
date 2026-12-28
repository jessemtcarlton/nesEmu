using NesCore;
using NesCore.Display;

namespace NesEmu;

/// <summary>
/// The mouse over the game picture, shared by both desktop apps: it aims a light gun (the NES Zapper when the NES's input setup
/// has one, the Master System's Light Phaser when it is plugged in; left button = trigger, right = shoot off-screen), moves the
/// Arkanoid paddle (X across the picture; left button = its button), and is reported to Lua scripts (emu.getMouseState, input.get)
/// in game pixels. The app passes the pointer in the view's pixels with the view's size.
/// </summary>
public sealed class PointerDevices(EmulatorHost host)
{
    bool _rightDown, _left, _right, _middle;

    /// <summary>The mouse aims a light gun (the app shows a cross-hair cursor).</summary>
    public bool Gun { get; private set; }

    /// <summary>The mouse moves the Arkanoid paddle.</summary>
    public bool Paddle { get; private set; }

    /// <summary>Which devices the mouse drives now, from the NES's input setup or the Master System's Light Phaser choice; call after
    /// a game opens and after the input setup changes. True when <see cref="Gun"/> changed (the cursor follows).</summary>
    public bool Refresh()
    {
        ArgumentNullException.ThrowIfNull(host);
        var c = host.Nes.InputConfig;
        bool Is(PortDevice d) => !c.FourScore && (c.Port1 == d || c.Port2 == d);
        bool gun = host.SmsActive ? host.SmsPhaserSetting && host.RunningSystem != NesCore.Systems.ConsoleSystem.GameGear : Is(PortDevice.Zapper);
        Paddle = Is(PortDevice.Arkanoid) || c.Expansion == ExpansionDevice.ArkanoidFamicom;
        if (!Paddle) host.MouseButton = false;
        if (gun == Gun) return false;
        Gun = gun;
        if (!gun) host.Sampler.AimX = host.Sampler.AimY = -1;
        return true;
    }

    /// <summary>The pointer moved to (<paramref name="x"/>, <paramref name="y"/>) in a view of <paramref name="w"/> x <paramref name="h"/>
    /// pixels showing <paramref name="view"/> (<paramref name="crtWarp"/>: the GPU's curved CRT screen).</summary>
    public void Move(DisplayOptions view, int w, int h, double x, double y, bool crtWarp = false)
    {
        ArgumentNullException.ThrowIfNull(view);
        bool inside = DisplayGeometry.ViewToNes(view, w, h, x, y, out int nx, out int ny, crtWarp);
        if (Gun) Aim(inside && !_rightDown, nx, ny);
        if (Paddle)
        {
            var d = DisplayGeometry.ComputeDestRect(view, w, h);
            if (d.W > 0) host.Sampler.Paddle = Math.Clamp((int)((x - d.X) * 255 / d.W), 0, 255);
        }
        // scripts (emu.getMouseState, input.get, gui.mouse): picture pixels over the picture, and the view's (overlay) pixels
        bool inView = x >= 0 && y >= 0 && x < w && y < h;
        host.SetLuaMouse(inside ? nx : -1, inside ? ny : -1, _left, _right, _middle, inView ? (int)x : -1, inView ? (int)y : -1);
    }

    /// <summary>A button went down at the pointer (call <see cref="Move"/> first).</summary>
    public void Down(DisplayOptions view, int w, int h, double x, double y, bool left, bool right, bool middle)
    {
        _left |= left; _right |= right; _middle |= middle;
        if (Paddle && left) host.MouseButton = true;
        if (Gun && right) _rightDown = true; // aim off-screen while shooting
        Move(view, w, h, x, y);
        if (Gun && (left || right)) host.Sampler.Fire(4);
    }

    /// <summary>A button came up.</summary>
    public void Up(DisplayOptions view, int w, int h, double x, double y, bool left, bool right, bool middle)
    {
        if (left) { _left = false; host.MouseButton = false; }
        if (right) { _right = false; _rightDown = false; }
        if (middle) _middle = false;
        Move(view, w, h, x, y);
    }

    /// <summary>The pointer left the picture.</summary>
    public void Leave()
    {
        _left = _right = _middle = _rightDown = false;
        if (Gun) host.Sampler.AimX = host.Sampler.AimY = -1;
        host.SetLuaMouse(-1, -1, false, false, false);
    }

    void Aim(bool on, int nx, int ny)
    {
        var s = host.Sampler;
        if (!on) { s.AimX = s.AimY = -1; return; }
        s.AimX = nx; s.AimY = ny;
    }
}
