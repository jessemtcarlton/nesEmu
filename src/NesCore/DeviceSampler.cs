using NesCore.Systems;

namespace NesCore;

/// <summary>
/// The apps' side of the shared devices (<see cref="InputDeviceSlot"/>): thread-safe like <see cref="InputSampler"/> (the UI and
/// input threads set the pointer and the pads at any time; the emulation thread calls <see cref="Fill"/> once per frame).
/// Player 1's devices follow the host's mouse or touch (<see cref="Aim"/>, <see cref="MoveMouse"/>, <see cref="SetPointerButtons"/>);
/// every player's pad can drive that player's devices (<see cref="SetPad"/>). <see cref="Fill"/> writes the plugs and every slot of
/// the running core's layout into the frame, which movies, netplay and rewind then carry.
/// </summary>
public sealed class DeviceSampler
{
    /// <summary>Players whose devices are kept.</summary>
    public const int Players = 8;
    /// <summary>Picture fraction (of 65536) a held d-pad moves a pad-driven aim per frame: about two pixels of a 256-pixel picture.</summary>
    public const int PadAimStep = 512;
    /// <summary>Mouse counts a held d-pad moves a pad-driven mouse per frame.</summary>
    public const int PadMouseStep = 3;
    /// <summary>Axis steps a held d-pad moves a pad-driven paddle per frame.</summary>
    public const int PadAxisStep = 4;

    readonly int[] _aimX = new int[Players], _aimY = new int[Players]; // picture fractions; -1 = off the picture
    readonly int[] _mouseDx = new int[Players], _mouseDy = new int[Players]; // accumulated counts (Interlocked)
    readonly int[] _buttons = new int[Players]; // the pointer's buttons (DeviceSampler.Pointer*)
    readonly int[] _fire = new int[Players]; // frames the trigger stays pulled after a click
    readonly int[] _pad = new int[Players];  // DevicePad
    readonly int[] _axis = [128, 128, 128, 128, 128, 128, 128, 128];
    readonly int[] _dial = new int[Players];
    readonly int[] _plugs = new int[16];
    volatile bool _plugsSet;
    readonly uint[] _ports = new uint[Players]; // the pads of players 3-8 (a multitap), the core's own bits
    volatile Func<uint, uint>? _portBits;
    int _portSet; // bit n: SetPort has given player n's pad (only those ports are written)

    /// <summary>Pointer buttons (<see cref="SetPointerButtons"/>).</summary>
    public const int PointerLeft = 1, PointerRight = 2, PointerMiddle = 4;

    public DeviceSampler()
    {
        Array.Fill(_aimX, -1);
        Array.Fill(_aimY, -1);
    }

    /// <summary>Player <paramref name="player"/>'s light gun points at (<paramref name="x"/>, <paramref name="y"/>) as fractions of the
    /// picture (0-65535), or off the picture with a negative value. Any thread.</summary>
    public void Aim(int player, int x, int y)
    {
        if ((uint)player >= Players) return;
        bool off = x < 0 || y < 0 || x > 65535 || y > 65535;
        Volatile.Write(ref _aimX[player], off ? -1 : x);
        Volatile.Write(ref _aimY[player], off ? -1 : y);
    }

    /// <summary>The aim from a pixel of a picture of <paramref name="width"/> x <paramref name="height"/> (off when outside).</summary>
    public void AimAtPixel(int player, int px, int py, int width, int height)
    {
        if (width <= 0 || height <= 0 || px < 0 || py < 0 || px >= width || py >= height) { Aim(player, -1, -1); return; }
        Aim(player, (int)(((long)px * 65536 + 32768) / width), (int)(((long)py * 65536 + 32768) / height));
    }

    /// <summary>The aim now (fractions; -1 off the picture).</summary>
    public (int X, int Y) AimOf(int player) => (uint)player < Players ? (Volatile.Read(ref _aimX[player]), Volatile.Read(ref _aimY[player])) : (-1, -1);

    /// <summary>Adds mouse movement (counts; down is positive). Any thread.</summary>
    public void MoveMouse(int player, int dx, int dy)
    {
        if ((uint)player >= Players) return;
        Interlocked.Add(ref _mouseDx[player], dx);
        Interlocked.Add(ref _mouseDy[player], dy);
    }

    /// <summary>The pointer's held buttons (<see cref="PointerLeft"/> ...). A press of left or right also pulls the gun's trigger for
    /// a few frames, so a click shorter than a frame still reaches the game.</summary>
    public void SetPointerButtons(int player, int buttons)
    {
        if ((uint)player >= Players) return;
        int before = Interlocked.Exchange(ref _buttons[player], buttons & 7);
        if ((buttons & ~before & (PointerLeft | PointerRight)) != 0) Interlocked.Exchange(ref _fire[player], 4);
    }

    /// <summary>The pointer's held buttons now.</summary>
    public int PointerButtons(int player) => (uint)player < Players ? Volatile.Read(ref _buttons[player]) : 0;

    /// <summary>The pad actions player <paramref name="player"/> holds this frame (from the bindings; the input thread).</summary>
    public void SetPad(int player, DevicePad pad)
    {
        if ((uint)player < Players) Volatile.Write(ref _pad[player], (int)pad);
    }

    /// <summary>An absolute axis (a paddle) at <paramref name="value"/> (0-255). Any thread.</summary>
    public void SetAxis(int player, int value)
    {
        if ((uint)player < Players) Volatile.Write(ref _axis[player], Math.Clamp(value, 0, 255));
    }

    /// <summary>Turns a dial by <paramref name="delta"/> steps (clockwise positive). Any thread.</summary>
    public void TurnDial(int player, int delta)
    {
        if ((uint)player < Players) Interlocked.Add(ref _dial[player], delta);
    }

    /// <summary>The buttons of player <paramref name="player"/>'s pad (3-8; players 1 and 2 travel in the pad bytes the apps fill
    /// already) as the bits of the running core's pad. <see cref="Fill"/> writes them into the layout's port of that player. Any thread.</summary>
    public void SetPort(int player, uint buttons)
    {
        if ((uint)player >= Players) return;
        Volatile.Write(ref _ports[player], buttons);
        if ((Volatile.Read(ref _portSet) >> player & 1) == 0) Interlocked.Or(ref _portSet, 1 << player);
    }

    /// <summary>Turns the apps' pad bits into the core's for <see cref="SetPort"/> (the PlayStation's pads come as Super NES pads), or null.</summary>
    public Func<uint, uint>? PortBits { get => _portBits; set => _portBits = value; }

    /// <summary>Sets plug <paramref name="plug"/> of the running layout to <paramref name="choice"/>. Any thread.</summary>
    public void SetPlug(int plug, int choice)
    {
        if ((uint)plug >= (uint)_plugs.Length) return;
        Volatile.Write(ref _plugs[plug], choice);
        _plugsSet = true;
    }

    /// <summary>The choice of plug <paramref name="plug"/>.</summary>
    public int Plug(int plug) => (uint)plug < (uint)_plugs.Length ? Volatile.Read(ref _plugs[plug]) : 0;

    /// <summary>Every plug back to its default and every device released (a new game).</summary>
    public void Clear()
    {
        Array.Clear(_plugs); _plugsSet = false; Interlocked.Exchange(ref _portSet, 0);
        for (int p = 0; p < Players; p++)
        {
            Aim(p, -1, -1);
            Interlocked.Exchange(ref _mouseDx[p], 0); Interlocked.Exchange(ref _mouseDy[p], 0); Interlocked.Exchange(ref _dial[p], 0);
            Interlocked.Exchange(ref _buttons[p], 0); Interlocked.Exchange(ref _fire[p], 0);
            Volatile.Write(ref _pad[p], 0); Volatile.Write(ref _axis[p], 128); Volatile.Write(ref _ports[p], 0);
        }
    }

    /// <summary>Emulation thread, once per frame: the plugs and every slot of <paramref name="layout"/> into <paramref name="frame"/>.
    /// A slot that is not live is left zero; a mouse's movement is taken (and cleared) only by a live slot.</summary>
    public void Fill(ref InputFrame frame, InputLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Plugs.Count == 0 && layout.Slots.Count == 0) return;
        for (int i = 0; i < layout.Plugs.Count && i < _plugs.Length; i++) layout.Plugs[i].Write(ref frame, _plugsSet ? Volatile.Read(ref _plugs[i]) : 0);
        var conv = _portBits;
        int set = Volatile.Read(ref _portSet);
        for (int k = 2; k < layout.Ports.Count && k < Players; k++)
        {
            if ((set >> k & 1) == 0) continue;
            uint b = Volatile.Read(ref _ports[k]);
            layout.SetButtons(ref frame, k, conv != null ? conv(b) : b);
        }
        Span<bool> used = stackalloc bool[Players * 5];
        // the pointer (the mouse, a touch) is player 1's: when player 1 has no live device of a kind, the first live one of that
        // kind takes it (a Super NES mouse in port 2 alone, a gun in port 2)
        Span<bool> lent = stackalloc bool[5];
        foreach (var d in layout.Slots)
            if (d.Player == 0 && d.Live(layout, frame)) lent[(int)d.Kind] = true;
        foreach (var d in layout.Slots)
        {
            if (!d.Live(layout, frame)) continue;
            int p = d.Player;
            int k = (int)d.Kind;
            if (used[p * 5 + k]) continue; // one live device of a kind per player takes the movement
            used[p * 5 + k] = true;
            bool borrow = !lent[k];
            lent[k] = true;
            var pad = (DevicePad)Volatile.Read(ref _pad[p]);
            int ptr = Volatile.Read(ref _buttons[p]);
            if (borrow && p != 0)
            {
                ptr |= Volatile.Read(ref _buttons[0]);
                Interlocked.Add(ref _mouseDx[p], Interlocked.Exchange(ref _mouseDx[0], 0));
                Interlocked.Add(ref _mouseDy[p], Interlocked.Exchange(ref _mouseDy[0], 0));
                Interlocked.Add(ref _dial[p], Interlocked.Exchange(ref _dial[0], 0));
                Interlocked.Add(ref _fire[p], Interlocked.Exchange(ref _fire[0], 0));
                int ax = Volatile.Read(ref _aimX[0]), ay = Volatile.Read(ref _aimY[0]);
                if (ax >= 0 && ay >= 0) { Volatile.Write(ref _aimX[p], ax); Volatile.Write(ref _aimY[p], ay); } // a pad-aimed gun keeps its own
            }
            switch (d.Kind)
            {
                case InputDeviceKind.LightGun:
                    FillGun(ref frame, d, p, pad, ptr);
                    break;
                case InputDeviceKind.Mouse or InputDeviceKind.Trackball:
                {
                    int dx = Interlocked.Exchange(ref _mouseDx[p], 0), dy = Interlocked.Exchange(ref _mouseDy[p], 0);
                    if ((pad & DevicePad.Left) != 0) dx -= PadMouseStep;
                    if ((pad & DevicePad.Right) != 0) dx += PadMouseStep;
                    if ((pad & DevicePad.Up) != 0) dy -= PadMouseStep;
                    if ((pad & DevicePad.Down) != 0) dy += PadMouseStep;
                    // movement past what a frame's byte holds is kept for the next frame
                    int cx = Math.Clamp(dx, -127, 127), cy = Math.Clamp(dy, -127, 127);
                    if (cx != dx) Interlocked.Add(ref _mouseDx[p], dx - cx);
                    if (cy != dy) Interlocked.Add(ref _mouseDy[p], dy - cy);
                    d.WriteMotion(ref frame, cx, cy, MotionButtons(pad, ptr));
                    break;
                }
                case InputDeviceKind.Dial:
                {
                    int t = Interlocked.Exchange(ref _dial[p], 0) + Interlocked.Exchange(ref _mouseDx[p], 0);
                    if ((pad & DevicePad.Left) != 0) t -= PadMouseStep;
                    if ((pad & DevicePad.Right) != 0) t += PadMouseStep;
                    int ct = Math.Clamp(t, -127, 127);
                    if (ct != t) Interlocked.Add(ref _dial[p], t - ct);
                    d.WriteMotion(ref frame, ct, 0, MotionButtons(pad, ptr));
                    break;
                }
                default:
                {
                    int v = Volatile.Read(ref _axis[p]);
                    if ((pad & DevicePad.Left) != 0) v -= PadAxisStep;
                    if ((pad & DevicePad.Right) != 0) v += PadAxisStep;
                    v = Math.Clamp(v, 0, 255);
                    if ((pad & (DevicePad.Left | DevicePad.Right)) != 0) Volatile.Write(ref _axis[p], v);
                    d.WriteMotion(ref frame, v, 0, MotionButtons(pad, ptr));
                    break;
                }
            }
        }
    }

    static byte MotionButtons(DevicePad pad, int ptr)
    {
        int b = 0;
        if ((ptr & PointerLeft) != 0 || (pad & DevicePad.Fire) != 0) b |= InputDeviceSlot.MouseLeft;
        if ((ptr & PointerRight) != 0 || (pad & DevicePad.Second) != 0) b |= InputDeviceSlot.MouseRight;
        if ((ptr & PointerMiddle) != 0 || (pad & DevicePad.Third) != 0) b |= InputDeviceSlot.MouseMiddle;
        if ((pad & DevicePad.Start) != 0) b |= InputDeviceSlot.MouseStart;
        return (byte)b;
    }

    void FillGun(ref InputFrame frame, InputDeviceSlot d, int p, DevicePad pad, int ptr)
    {
        int x = Volatile.Read(ref _aimX[p]), y = Volatile.Read(ref _aimY[p]);
        if ((pad & (DevicePad.Up | DevicePad.Down | DevicePad.Left | DevicePad.Right)) != 0)
        {
            // the pad moves the aim from where it is (from the centre when it was off the picture)
            if (x < 0 || y < 0) { x = 32768; y = 32768; }
            if ((pad & DevicePad.Left) != 0) x -= PadAimStep;
            if ((pad & DevicePad.Right) != 0) x += PadAimStep;
            if ((pad & DevicePad.Up) != 0) y -= PadAimStep;
            if ((pad & DevicePad.Down) != 0) y += PadAimStep;
            x = Math.Clamp(x, 0, 65535); y = Math.Clamp(y, 0, 65535);
            Volatile.Write(ref _aimX[p], x); Volatile.Write(ref _aimY[p], y);
        }
        int f = Volatile.Read(ref _fire[p]);
        if (f > 0) Interlocked.CompareExchange(ref _fire[p], f - 1, f);
        bool off = (ptr & PointerRight) != 0 || (pad & DevicePad.OffScreen) != 0;
        bool trigger = f > 0 || (ptr & (PointerLeft | PointerRight)) != 0 || (pad & (DevicePad.Fire | DevicePad.OffScreen)) != 0;
        int b = trigger ? InputDeviceSlot.GunTrigger : 0;
        bool on = !off && x >= 0 && y >= 0;
        if (on) b |= InputDeviceSlot.GunOnScreen;
        if ((pad & DevicePad.Second) != 0 || (ptr & PointerMiddle) != 0) b |= InputDeviceSlot.GunA;
        if ((pad & DevicePad.Third) != 0) b |= InputDeviceSlot.GunB;
        if ((pad & DevicePad.Fourth) != 0) b |= InputDeviceSlot.GunC;
        if ((pad & DevicePad.Start) != 0) b |= InputDeviceSlot.GunStart;
        d.WriteGun(ref frame, on ? x : 0, on ? y : 0, (byte)b);
    }
}
