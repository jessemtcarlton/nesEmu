using System.Runtime.InteropServices;
using NesCore;

namespace NesEmu;

/// <summary>Keyboard (GetAsyncKeyState while our process is foreground) and XInput gamepads.</summary>
public sealed class Input
{
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [StructLayout(LayoutKind.Sequential)]
    struct XInputGamepad { public ushort Buttons; public byte LT, RT; public short LX, LY, RX, RY; }
    [StructLayout(LayoutKind.Sequential)]
    struct XInputState { public uint Packet; public XInputGamepad Pad; }
    [DllImport("xinput1_4.dll")] static extern uint XInputGetState(uint index, out XInputState state);

    bool _xinputBroken;
    readonly long[] _nextProbe = new long[4];

    static bool Down(Keys k) => (GetAsyncKeyState((int)k) & 0x8000) != 0;

    static bool AppActive()
    {
        var h = GetForegroundWindow();
        if (h == IntPtr.Zero) return false;
        GetWindowThreadProcessId(h, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    public bool FastForwardHeld => AppActive() && Down(Keys.Tab);
    public bool RewindHeld => AppActive() && Down(Keys.Back);

    /// <summary>Vs. System front panel: F2/F3 = coin 1/2 (held), F4 = service.</summary>
    public void ApplyVs(VsSystem? vs)
    {
        if (vs == null) return;
        bool act = AppActive();
        vs.SetCoin(0, act && Down(Keys.F2));
        vs.SetCoin(1, act && Down(Keys.F3));
        vs.Service = act && Down(Keys.F4);
    }

    static byte Keyboard()
    {
        if (!AppActive()) return 0;
        byte b = 0;
        if (Down(Keys.X)) b |= Controller.A;
        if (Down(Keys.Z)) b |= Controller.B;
        if (Down(Keys.Enter)) b |= Controller.Start;
        if (Down(Keys.RShiftKey) || Down(Keys.Space)) b |= Controller.Select;
        if (Down(Keys.Up)) b |= Controller.Up;
        if (Down(Keys.Down)) b |= Controller.Down;
        if (Down(Keys.Left)) b |= Controller.Left;
        if (Down(Keys.Right)) b |= Controller.Right;
        return b;
    }

    /// <summary>Returns the NES buttons; <paramref name="turbo"/> gets bit 0 = turbo A (Y), bit 1 = turbo B (right bumper).</summary>
    byte GamePad(int index, out int turbo)
    {
        turbo = 0;
        if (_xinputBroken) return 0;
        long now = Environment.TickCount64;
        if (now < _nextProbe[index]) return 0;
        try
        {
            if (XInputGetState((uint)index, out var s) != 0)
            {
                _nextProbe[index] = now + 2000; // disconnected: probe rarely
                return 0;
            }
            if ((s.Pad.Buttons & 0x8000) != 0) turbo |= PortInput.TurboA;  // Y
            if ((s.Pad.Buttons & 0x0200) != 0) turbo |= PortInput.TurboB;  // right bumper
            int bt = s.Pad.Buttons;
            byte b = 0;
            if ((bt & 0x0001) != 0 || s.Pad.LY > 16000) b |= Controller.Up;
            if ((bt & 0x0002) != 0 || s.Pad.LY < -16000) b |= Controller.Down;
            if ((bt & 0x0004) != 0 || s.Pad.LX < -16000) b |= Controller.Left;
            if ((bt & 0x0008) != 0 || s.Pad.LX > 16000) b |= Controller.Right;
            if ((bt & 0x0010) != 0) b |= Controller.Start;
            if ((bt & 0x0020) != 0) b |= Controller.Select;
            if ((bt & 0x1000) != 0) b |= Controller.A;                        // A
            if ((bt & 0x2000) != 0 || (bt & 0x4000) != 0) b |= Controller.B;  // B / X
            return b;
        }
        catch { _xinputBroken = true; return 0; }
    }

    // Power Pad: 4 x 3 key grid (buttons 1-4 / 5-8 / 9-12)
    static readonly Keys[] PowerPadKeys =
    {
        Keys.D1, Keys.D2, Keys.D3, Keys.D4,
        Keys.Q, Keys.W, Keys.E, Keys.R,
        Keys.A, Keys.S, Keys.D, Keys.F,
    };

    /// <summary>
    /// Fills the frame sampler: pads 1-4 (keyboard + XInput controllers 1-4), turbo (keyboard S = turbo A, A = turbo B for P1;
    /// gamepad Y / RB), microphone (M), Power Pad key grid and the Arkanoid button (mouse button or X). Aim / paddle position come from the mouse.
    /// </summary>
    public void Apply(InputSampler s, InputConfig cfg, bool mouseButton)
    {
        bool active = AppActive();
        bool powerPad = cfg.Port1 is PortDevice.PowerPadA or PortDevice.PowerPadB || cfg.Port2 is PortDevice.PowerPadA or PortDevice.PowerPadB;
        byte p1 = (byte)(Keyboard() | GamePad(0, out int t0));
        byte p2 = GamePad(1, out int t1);
        byte p3 = GamePad(2, out int t2);
        byte p4 = GamePad(3, out int t3);
        if (active && !powerPad)
        {
            if (Down(Keys.S)) t0 |= PortInput.TurboA;
            if (Down(Keys.A)) t0 |= PortInput.TurboB;
        }
        s.Pad1 = Clean(p1); s.Pad2 = Clean(p2); s.Pad3 = Clean(p3); s.Pad4 = Clean(p4);
        s.Turbo = t0 | t1 << 2 | t2 << 4 | t3 << 6;
        s.Mic = active && Down(Keys.M);
        int pad = 0;
        if (active && powerPad)
            for (int i = 0; i < 12; i++) if (Down(PowerPadKeys[i])) pad |= 1 << i;
        s.PowerPad = pad;
        bool vaus = cfg.Port1 == PortDevice.Arkanoid || cfg.Port2 == PortDevice.Arkanoid || cfg.Expansion == ExpansionDevice.ArkanoidFamicom;
        s.PaddleButton = mouseButton || (active && vaus && Down(Keys.X));
    }

    static byte Clean(byte b)
    {
        if ((b & (Controller.Left | Controller.Right)) == (Controller.Left | Controller.Right))
            b &= unchecked((byte)~(Controller.Left | Controller.Right));
        if ((b & (Controller.Up | Controller.Down)) == (Controller.Up | Controller.Down))
            b &= unchecked((byte)~(Controller.Up | Controller.Down));
        return b;
    }
}
