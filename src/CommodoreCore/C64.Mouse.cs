using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

// The Commodore 1351 mouse in proportional mode (its user's manual): it counts its movement in the SID's POT lines of the port it
// is in, POT X = (X mod 64) * 2 and POT Y = (Y mod 64) * 2 (bit 0 the noise bit, here 0), the left button on the port's fire
// line and the right button on its up line. The SID reads the POT lines of the port CIA 1's port A bits 7-6 select (01 port 1,
// 10 port 2). A pair of paddles (the Programmer's Reference Guide, "Game paddles"): paddle X on POT X, paddle Y on POT Y, each
// 0-255 with the knob's resistance (turned fully clockwise reads 0 here, the frame's 255: the direction is unverified), the fire
// buttons on the port's left (paddle X) and right (paddle Y) lines. The Koala Pad reads like a pair of paddles: the pen's X on
// POT X, Y on POT Y (0-255 here; the real pad's usable range is narrower, unverified), its left button on the left line, its
// right button on the right line.
public sealed partial class C64
{
    /// <summary>A control port's choices.</summary>
    public const int PortJoystick = 0, PortMouse = 1, PortPaddles = 2, PortKoala = 3;

    static readonly string[] PortChoices = ["Joystick", "1351 Mouse", "Paddles", "Koala Pad"];

    /// <summary>The ports' choices: port 1 in the low four bits of frame byte 2, port 2 in the high four.</summary>
    public static readonly InputPlug[] MousePlugs =
    [
        new("Port 1", PortChoices, 2, 0),
        new("Port 2", PortChoices, 2, 4),
    ];

    /// <summary>The mice of ports 1 and 2 (bytes 24 and 27, after the keyboard at 12-20).</summary>
    public static readonly InputDeviceSlot[] MouseSlots =
    [
        new("1351 Mouse (port 1)", InputDeviceKind.Mouse, 0, 24, 0, 1 << PortMouse),
        new("1351 Mouse (port 2)", InputDeviceKind.Mouse, 1, 27, 1, 1 << PortMouse),
    ];

    /// <summary>The paddles: X and Y of port 1 (players 1 and 2, bytes 30 and 32), of port 2 (players 3 and 4, bytes 34 and 36).</summary>
    public static readonly InputDeviceSlot[] PaddleSlots =
    [
        new("Paddle X (port 1)", InputDeviceKind.Axis, 0, 30, 0, 1 << PortPaddles),
        new("Paddle Y (port 1)", InputDeviceKind.Axis, 1, 32, 0, 1 << PortPaddles),
        new("Paddle X (port 2)", InputDeviceKind.Axis, 2, 34, 1, 1 << PortPaddles),
        new("Paddle Y (port 2)", InputDeviceKind.Axis, 3, 36, 1, 1 << PortPaddles),
    ];

    /// <summary>The Koala Pads of ports 1 and 2 (an absolute position like a light gun's; bytes 38 and 43).</summary>
    public static readonly InputDeviceSlot[] KoalaSlots =
    [
        new("Koala Pad (port 1)", InputDeviceKind.LightGun, 0, 38, 0, 1 << PortKoala),
        new("Koala Pad (port 2)", InputDeviceKind.LightGun, 1, 43, 1, 1 << PortKoala),
    ];

    static readonly InputDeviceSlot[] AllSlots = [.. MouseSlots, .. PaddleSlots, .. KoalaSlots];

    protected override IReadOnlyList<InputDeviceSlot>? LayoutSlots => AllSlots;
    protected override IReadOnlyList<InputPlug>? LayoutPlugs => MousePlugs;

    [NonState] readonly int[] _plugs = new int[2];
    /// <summary>The mice's counters (X right, Y up), as the 1351 keeps them.</summary>
    readonly int[] _mouseX = new int[2], _mouseY = new int[2];
    /// <summary>The POT X / POT Y values of the paddles or Koala Pad in each port.</summary>
    [NonState] readonly byte[] _potX = [0xFF, 0xFF], _potY = [0xFF, 0xFF];

    protected override void ApplyMachineInput(in InputFrame frame)
    {
        for (int p = 0; p < 2; p++)
        {
            _plugs[p] = MousePlugs[p].Read(frame);
            if (_plugs[p] == PortPaddles)
            {
                // a paddle's 0-255 is the knob turned anticlockwise to clockwise; the SID counts the resistance (more anticlockwise)
                var px = PaddleSlots[p * 2]; var py = PaddleSlots[p * 2 + 1];
                _potX[p] = PaddlePot(px.Value(frame));
                _potY[p] = PaddlePot(py.Value(frame));
                if ((px.Buttons(frame) & InputDeviceSlot.MouseLeft) != 0) Joy[p] |= 0x04;
                if ((py.Buttons(frame) & InputDeviceSlot.MouseLeft) != 0) Joy[p] |= 0x08;
                continue;
            }
            if (_plugs[p] == PortKoala)
            {
                var k = KoalaSlots[p];
                var (x, y, on) = k.Aim(frame);
                (_potX[p], _potY[p]) = on ? KoalaPots(x, y) : ((byte)0xFF, (byte)0xFF); // the pen off the pad reads no paddle
                byte kb = k.Buttons(frame);
                if ((kb & InputDeviceSlot.GunTrigger) != 0) Joy[p] |= 0x04;
                if ((kb & InputDeviceSlot.GunA) != 0) Joy[p] |= 0x08;
                continue;
            }
            if (_plugs[p] != PortMouse) continue;
            var slot = MouseSlots[p];
            var (dx, dy) = slot.Motion(frame);
            _mouseX[p] = (_mouseX[p] + dx) & 0x3F;
            _mouseY[p] = (_mouseY[p] - dy) & 0x3F;
            byte b = slot.Buttons(frame);
            // the left button pulls fire, the right one up (Joy[0] is port 1, Joy[1] port 2)
            if ((b & InputDeviceSlot.MouseLeft) != 0) Joy[p] |= 0x10;
            if ((b & InputDeviceSlot.MouseRight) != 0) Joy[p] |= 0x01;
        }
        UpdatePots();
    }

    /// <summary>The SID's POT X / POT Y: the selected port's mouse (CIA 1 port A bits 7-6: 01 port 1, 10 port 2), else no paddle.</summary>
    void UpdatePots()
    {
        int sel = Cia1.PortAOut >> 6 & 3;
        int p = sel == 1 ? 0 : sel == 2 ? 1 : -1;
        if (p >= 0 && _plugs[p] is PortPaddles or PortKoala) { Sid.PotX = _potX[p]; Sid.PotY = _potY[p]; return; }
        if (p < 0 || _plugs[p] != PortMouse) { Sid.PotX = Sid.PotY = 0xFF; return; }
        Sid.PotX = (byte)(_mouseX[p] << 1);
        Sid.PotY = (byte)(_mouseY[p] << 1);
    }

    /// <summary>A paddle's POT value from the frame's position (0 anticlockwise .. 255 clockwise): fully clockwise reads 0.</summary>
    public static byte PaddlePot(int position) => (byte)(255 - Math.Clamp(position, 0, 255));

    /// <summary>A Koala Pad's POT X / POT Y from the pen's place on the pad (fractions 0-65535; left / top reads 0).</summary>
    public static (byte X, byte Y) KoalaPots(int x, int y) => ((byte)(Math.Clamp(x, 0, 65535) >> 8), (byte)(Math.Clamp(y, 0, 65535) >> 8));

    /// <summary>What port <paramref name="port"/> (0 or 1) holds (<see cref="PortJoystick"/> ...).</summary>
    public int PortDevice(int port) => (uint)port < 2 ? _plugs[port] : PortJoystick;

    /// <summary>The 1351 in port <paramref name="port"/> (0 or 1) is plugged in.</summary>
    public bool MousePlugged(int port) => (uint)port < 2 && _plugs[port] == PortMouse;
}
