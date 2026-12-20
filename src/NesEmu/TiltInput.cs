using System.Runtime.InteropServices;
using NesCore.Sensors;

namespace NesEmu;

/// <summary>
/// Tilt for MBC7 cartridges on a PC, which has no accelerometer: keys (full tilt while held), a controller stick (player 1's
/// controller, tilt in proportion to the stick), and the mouse while a key or button is held (tilt follows how far the pointer
/// moved since the key went down). The sources add up and are clamped to <see cref="MaxG"/>. Read on the emulation thread once
/// per frame (keys and the mouse only while one of our windows is in front, as for buttons).
/// Further sources (a controller's motion sensor) plug in through <see cref="Extra"/>.
/// </summary>
public sealed class TiltInput(Input input) : ITiltSource
{
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point pt);
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }

    /// <summary>Keys for tilt up (top edge down), down, left and right.</summary>
    public volatile KeySet Keys = new(Bind.Key('I'), Bind.Key('K'), Bind.Key('J'), Bind.Key('L'));
    /// <summary>0 = no stick, 1 = left stick, 2 = right stick.</summary>
    public volatile int Stick = 2;
    /// <summary>Held, mouse movement tilts; none = off.</summary>
    public volatile KeyHold MouseHold = new(default);
    /// <summary>Tilt at a full key press or stick travel, in g.</summary>
    public volatile float MaxG = 1f;
    /// <summary>Pointer travel for a full tilt.</summary>
    public volatile int MousePixels = 200;
    /// <summary>Another tilt source added to these (e.g. a controller's motion sensor); null = none.</summary>
    public volatile ITiltSource? Extra;

    /// <summary>Immutable key sets, so the UI thread can swap them while the emulation thread reads.</summary>
    public sealed record KeySet(Bind Up, Bind Down, Bind Left, Bind Right);
    public sealed record KeyHold(Bind Key);

    bool _mouseHeld;
    Point _anchor;

    public TiltReading Read()
    {
        float x = 0, y = 0;
        bool active = Input.AppActive();
        var k = Keys;
        if (active)
        {
            if (Down(k.Left)) x -= MaxG;
            if (Down(k.Right)) x += MaxG;
            if (Down(k.Up)) y -= MaxG;
            if (Down(k.Down)) y += MaxG;
        }
        if (Stick != 0 && input.Player1Pad(out var pad))
        {
            int sx = Stick == 1 ? pad.LX : pad.RX, sy = Stick == 1 ? pad.LY : pad.RY;
            x += Axis(sx) * MaxG;
            y -= Axis(sy) * MaxG; // stick up (positive) tilts the top edge down
        }
        var hold = MouseHold.Key;
        if (active && !hold.IsNone && Down(hold) && GetCursorPos(out var p))
        {
            if (!_mouseHeld) { _anchor = p; _mouseHeld = true; }
            float scale = MaxG / Math.Max(10, MousePixels);
            x += (p.X - _anchor.X) * scale;
            y += (p.Y - _anchor.Y) * scale;
        }
        else _mouseHeld = false;
        if (Extra?.Read() is { } e) { x += e.X; y += e.Y; }
        return new TiltReading(x, y).Clamp(Math.Max(MaxG, 0.1f) * 1.5f);
    }

    /// <summary>A stick axis as -1..1 with a dead zone of a tenth of its travel.</summary>
    static float Axis(int v)
    {
        const float dead = 3277f;
        float a = Math.Abs(v);
        if (a < dead) return 0;
        return Math.Sign(v) * Math.Min(1f, (a - dead) / (32767f - dead));
    }

    static bool Down(Bind b) => b.IsKey && Win32Keys.Instance.Down(b.Code);
}
