using NesCore;
using NesCore.Systems;

namespace CommodoreCore;

// The Commodore 1351 mouse in proportional mode (its user's manual): it counts its movement in the SID's POT lines of the port it
// is in, POT X = (X mod 64) * 2 and POT Y = (Y mod 64) * 2 (bit 0 the noise bit, here 0), the left button on the port's fire
// line and the right button on its up line. The SID reads the POT lines of the port CIA 1's port A bits 7-6 select (01 port 1,
// 10 port 2).
public sealed partial class C64
{
    /// <summary>A control port's choices.</summary>
    public const int PortJoystick = 0, PortMouse = 1;

    /// <summary>The ports' choices: port 1 in the low four bits of frame byte 2, port 2 in the high four.</summary>
    public static readonly InputPlug[] MousePlugs =
    [
        new("Port 1", ["Joystick", "1351 Mouse"], 2, 0),
        new("Port 2", ["Joystick", "1351 Mouse"], 2, 4),
    ];

    /// <summary>The mice of ports 1 and 2 (bytes 24 and 27, after the keyboard at 12-20).</summary>
    public static readonly InputDeviceSlot[] MouseSlots =
    [
        new("1351 Mouse (port 1)", InputDeviceKind.Mouse, 0, 24, 0, 1 << PortMouse),
        new("1351 Mouse (port 2)", InputDeviceKind.Mouse, 1, 27, 1, 1 << PortMouse),
    ];

    protected override IReadOnlyList<InputDeviceSlot>? LayoutSlots => MouseSlots;
    protected override IReadOnlyList<InputPlug>? LayoutPlugs => MousePlugs;

    [NonState] readonly int[] _plugs = new int[2];
    /// <summary>The mice's counters (X right, Y up), as the 1351 keeps them.</summary>
    readonly int[] _mouseX = new int[2], _mouseY = new int[2];

    protected override void ApplyMachineInput(in InputFrame frame)
    {
        for (int p = 0; p < 2; p++)
        {
            _plugs[p] = MousePlugs[p].Read(frame);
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
        if (p < 0 || _plugs[p] != PortMouse) { Sid.PotX = Sid.PotY = 0xFF; return; }
        Sid.PotX = (byte)(_mouseX[p] << 1);
        Sid.PotY = (byte)(_mouseY[p] << 1);
    }

    /// <summary>The 1351 in port <paramref name="port"/> (0 or 1) is plugged in.</summary>
    public bool MousePlugged(int port) => (uint)port < 2 && _plugs[port] == PortMouse;
}
