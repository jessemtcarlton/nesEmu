using NesCore.Systems;

namespace Ps1Core;

/// <summary>
/// The PlayStation input frame: pads 1 and 2 at bytes 0-3 (<see cref="Playstation.PadButtons"/>), the Analog buttons in byte 4
/// (bit 0 pad 1, bit 1 pad 2), the sticks in 5-10 (signed, 0 the centre: pad 1's left X, Y, right X, Y, then pad 2's left X, Y),
/// the flags in 11; pads 3-8 at bytes 12-23 (players on multitaps); what the ports hold at byte 24 (port 1 in the low four bits,
/// port 2 in the high four: pad, mouse, GunCon, Justifier, multitap); the mice of ports 1 and 2 at bytes 25 and 28, their light
/// guns at 31 and 36 (<see cref="InputDeviceSlot"/>); the neGcons of ports 1 and 2 at bytes 41 and 46 (the twist as an axis, then
/// the I, II and L buttons' depth, 0 = out, FFh = in; a zero depth with the pad's Cross, Square or L1 held reads fully in). The
/// analog joystick (flight stick) takes the pad's buttons and sticks.
/// </summary>
public sealed class Ps1InputLayout : InputLayout
{
    /// <summary>The frame byte of the plugs.</summary>
    public const int PlugByte = 24;

    static readonly string[] Choices = ["Pad", "Mouse", "GunCon", "Justifier", "Multitap", "NeGcon", "Analog joystick"];

    /// <summary>Port 1's and port 2's choices (<see cref="Sio.PlugPad"/> ...).</summary>
    public static readonly InputPlug[] PlugList = [new("Port 1", Choices, PlugByte, 0), new("Port 2", Choices, PlugByte, 4)];

    /// <summary>The mice of ports 1 and 2.</summary>
    public static readonly InputDeviceSlot[] MouseSlots =
    [
        new("Mouse (port 1)", InputDeviceKind.Mouse, 0, 25, 0, 1 << Sio.PlugMouse),
        new("Mouse (port 2)", InputDeviceKind.Mouse, 1, 28, 1, 1 << Sio.PlugMouse),
    ];

    /// <summary>The light guns of ports 1 and 2 (a GunCon or a Justifier).</summary>
    public static readonly InputDeviceSlot[] GunSlots =
    [
        new("Light gun (port 1)", InputDeviceKind.LightGun, 0, 31, 0, 1 << Sio.PlugGunCon | 1 << Sio.PlugJustifier),
        new("Light gun (port 2)", InputDeviceKind.LightGun, 1, 36, 1, 1 << Sio.PlugGunCon | 1 << Sio.PlugJustifier),
    ];

    /// <summary>The neGcons' twists of ports 1 and 2 (an axis: 0 left, 80h the centre, FFh right).</summary>
    public static readonly InputDeviceSlot[] TwistSlots =
    [
        new("NeGcon (port 1)", InputDeviceKind.Axis, 0, 41, 0, 1 << Sio.PlugNeGcon),
        new("NeGcon (port 2)", InputDeviceKind.Axis, 1, 46, 1, 1 << Sio.PlugNeGcon),
    ];

    /// <summary>The frame byte of port <paramref name="port"/>'s neGcon I button depth (II and L follow it).</summary>
    public static int NeGconButtonsByte(int port) => TwistSlots[port].Offset + 2;

    static IEnumerable<InputControl> NeGconControls()
    {
        for (int p = 0; p < 2; p++)
        {
            int b = NeGconButtonsByte(p);
            yield return new InputControl(TwistSlots[p].Device, "I", InputControlKind.Axis, b);
            yield return new InputControl(TwistSlots[p].Device, "II", InputControlKind.Axis, b + 1);
            yield return new InputControl(TwistSlots[p].Device, "L", InputControlKind.Axis, b + 2);
        }
    }

    /// <summary>The one instance.</summary>
    public static readonly Ps1InputLayout Instance = new();

    Ps1InputLayout() : base(MakePorts(), Playstation.FlagsByte, PortInput.FlagReset, PortInput.FlagPower,
        [
            new InputControl("Pad 1", "Analog", InputControlKind.Button, Playstation.AnalogByte, 0x01),
            new InputControl("Pad 2", "Analog", InputControlKind.Button, Playstation.AnalogByte, 0x02),
            new InputControl("Pad 1", "Left stick X", InputControlKind.Axis, Playstation.StickByte + 0, Signed: true, Min: -128, Max: 127),
            new InputControl("Pad 1", "Left stick Y", InputControlKind.Axis, Playstation.StickByte + 1, Signed: true, Min: -128, Max: 127),
            new InputControl("Pad 1", "Right stick X", InputControlKind.Axis, Playstation.StickByte + 2, Signed: true, Min: -128, Max: 127),
            new InputControl("Pad 1", "Right stick Y", InputControlKind.Axis, Playstation.StickByte + 3, Signed: true, Min: -128, Max: 127),
            new InputControl("Pad 2", "Left stick X", InputControlKind.Axis, Playstation.StickByte + 4, Signed: true, Min: -128, Max: 127),
            new InputControl("Pad 2", "Left stick Y", InputControlKind.Axis, Playstation.StickByte + 5, Signed: true, Min: -128, Max: 127),
            .. NeGconControls(),
        ], slots: [.. MouseSlots, .. GunSlots, .. TwistSlots], plugs: PlugList) { }

    static InputPort[] MakePorts()
    {
        var ports = new InputPort[8];
        for (int i = 0; i < 8; i++) ports[i] = new InputPort($"Pad {i + 1}", Playstation.PadButtons, i < 2 ? i * 2 : 12 + (i - 2) * 2, 2);
        return ports;
    }

    /// <summary>The pads the ports and multitaps hold.</summary>
    public override bool PortConnected(IConsoleCore core, int port) => core is not Playstation ps || ps.PlayerHasPad(port);

    /// <summary>The mice and guns plugged in now.</summary>
    public override bool DeviceConnected(IConsoleCore core, string device) => core is Playstation ps && ps.DeviceConnected(device);
}
