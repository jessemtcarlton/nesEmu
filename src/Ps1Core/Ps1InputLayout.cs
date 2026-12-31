using NesCore.Systems;

namespace Ps1Core;

/// <summary>
/// The PlayStation input frame: pads 1 and 2 at bytes 0-3 (<see cref="Playstation.PadButtons"/>), the Analog buttons in byte 4
/// (bit 0 pad 1, bit 1 pad 2), the sticks in 5-10 (signed, 0 the centre: pad 1's left X, Y, right X, Y, then pad 2's left X, Y),
/// the flags in 11; pads 3-8 at bytes 12-23 (players on multitaps); what the ports hold at byte 24 (port 1 in the low four bits,
/// port 2 in the high four: pad, mouse, GunCon, Justifier, multitap); the mice of ports 1 and 2 at bytes 25 and 28, their light
/// guns at 31 and 36 (<see cref="InputDeviceSlot"/>); the neGcons of ports 1 and 2 at bytes 41 and 46 (the twist as an axis, then
/// the I, II and L buttons' depth, 0 = out, FFh = in; a zero depth with the pad's Cross, Square or L1 held reads fully in); pad 2's
/// right stick at bytes 51-52 (<see cref="Pad2RightStickByte"/>: frames of earlier builds hold zero there, the stick at rest). The
/// analog joystick (flight stick) takes the pad's buttons and sticks. Netplay carries each joiner's Analog button, sticks and
/// neGcon depths with its pad (<see cref="ForPlayer"/>, <see cref="Merge"/>).
/// </summary>
public sealed class Ps1InputLayout : InputLayout
{
    /// <summary>The frame byte of the plugs.</summary>
    public const int PlugByte = 24;

    /// <summary>The frame byte of pad 2's right stick X (Y follows; signed, 0 the centre).</summary>
    public const int Pad2RightStickByte = InputSampler.Ps1Pad2RightStickByte;

    /// <summary>The frame byte of axis <paramref name="axis"/> (left X, left Y, right X, right Y) of pad <paramref name="pad"/> (0 or 1).</summary>
    public static int StickOffset(int pad, int axis) =>
        pad == 0 ? Playstation.StickByte + axis : axis < 2 ? Playstation.StickByte + 4 + axis : Pad2RightStickByte + axis - 2;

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
            new InputControl("Pad 2", "Right stick X", InputControlKind.Axis, Pad2RightStickByte, Signed: true, Min: -128, Max: 127),
            new InputControl("Pad 2", "Right stick Y", InputControlKind.Axis, Pad2RightStickByte + 1, Signed: true, Min: -128, Max: 127),
            .. NeGconControls(),
        ], slots: [.. MouseSlots, .. GunSlots, .. TwistSlots], plugs: PlugList) { }

    static InputPort[] MakePorts()
    {
        var ports = new InputPort[8];
        for (int i = 0; i < 8; i++) ports[i] = new InputPort($"Pad {i + 1}", Playstation.PadButtons, i < 2 ? i * 2 : 12 + (i - 2) * 2, 2);
        return ports;
    }

    /// <summary>Netplay: a joiner's pad (the base's port 0 and its own devices), with its Analog button, its sticks (pad 1's in its
    /// frame) and its port 1 neGcon's depths.</summary>
    public override InputFrame ForPlayer(int player, in InputFrame live)
    {
        var f = base.ForPlayer(player, live);
        if (player == 0) return f;
        f[Playstation.AnalogByte] = (byte)(live[Playstation.AnalogByte] & 1);
        for (int a = 0; a < 4; a++) f[StickOffset(0, a)] = live[StickOffset(0, a)];
        for (int i = 0; i < 3; i++) f[NeGconButtonsByte(0) + i] = live[NeGconButtonsByte(0) + i];
        return f;
    }

    /// <summary>Netplay: the base's merge (each player's pad, the device slots), and player 2's Analog button, sticks and neGcon
    /// depths as pad 2's (the port 2 neGcon is player 2's, as its twist slot is).</summary>
    public override InputFrame Merge(ReadOnlySpan<InputFrame> perPlayer)
    {
        var m = base.Merge(perPlayer);
        if (perPlayer.Length < 2) return m;
        var c = perPlayer[1];
        m[Playstation.AnalogByte] = (byte)(m[Playstation.AnalogByte] & ~2 | (c[Playstation.AnalogByte] & 1) << 1);
        for (int a = 0; a < 4; a++) m[StickOffset(1, a)] = c[StickOffset(0, a)];
        for (int i = 0; i < 3; i++) m[NeGconButtonsByte(1) + i] = c[NeGconButtonsByte(0) + i];
        return m;
    }

    /// <summary>The pads the plugs give: a port's own pad, neGcon or joystick, a multitap's four sockets.</summary>
    public override bool PortPlugged(in InputFrame plugs, int port) => Sio.PlayerHasPad(PlugList[0].Read(plugs), PlugList[1].Read(plugs), port);

    /// <summary>The pads the ports and multitaps hold.</summary>
    public override bool PortConnected(IConsoleCore core, int port) => core is not Playstation ps || ps.PlayerHasPad(port);

    /// <summary>The mice and guns plugged in now.</summary>
    public override bool DeviceConnected(IConsoleCore core, string device) => core is Playstation ps && ps.DeviceConnected(device);
}
