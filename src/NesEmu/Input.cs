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

    byte GamePad(int index)
    {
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

    public void Apply(Controller[] pads)
    {
        byte p1 = (byte)(Keyboard() | GamePad(0));
        byte p2 = GamePad(1);
        pads[0].Buttons = Clean(p1);
        pads[1].Buttons = Clean(p2);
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
