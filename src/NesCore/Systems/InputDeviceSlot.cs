namespace NesCore.Systems;

/// <summary>
/// Where a device of a <see cref="InputLayout"/> lives in the frame and who drives it. <paramref name="Player"/> is the player
/// (0 = player 1) whose aim, mouse or stick fills it: the host's mouse drives player 1's devices, each player's pad can drive
/// that player's (the d-pad aims or moves, the face buttons are the device's buttons), and in netplay a joiner's own device
/// becomes the slot of its player (<see cref="InputLayout.ForPlayer"/>, <see cref="InputLayout.Merge"/>). A slot is live when
/// plug <paramref name="Plug"/> holds one of <paramref name="Choices"/> (a bit per choice of the plug) or, with no plug (-1), always.
/// The input display and scripts see the slot's parts as <see cref="InputControl"/>s named after <paramref name="Device"/>.
/// </summary>
public sealed record InputDeviceSlot(string Device, InputDeviceKind Kind, int Player, int Offset, int Plug = -1, int Choices = 0)
{
    /// <summary>Light gun buttons (byte 4 of the slot).</summary>
    public const byte GunTrigger = 0x01, GunOnScreen = 0x02, GunA = 0x04, GunB = 0x08, GunC = 0x10, GunStart = 0x20;
    /// <summary>Mouse, trackball, axis and dial buttons (the last byte of the slot).</summary>
    public const byte MouseLeft = 0x01, MouseRight = 0x02, MouseMiddle = 0x04, MouseStart = 0x08;

    /// <summary>Bytes the slot takes in the frame.</summary>
    public int Bytes => SizeOf(Kind);

    /// <summary>Bytes a kind of device takes in the frame.</summary>
    public static int SizeOf(InputDeviceKind kind) => kind switch
    {
        InputDeviceKind.LightGun => 5,
        InputDeviceKind.Mouse or InputDeviceKind.Trackball => 3,
        _ => 2,
    };

    /// <summary>The byte of the slot that holds its buttons.</summary>
    public int ButtonsOffset => Offset + Bytes - 1;

    /// <summary>The slot is live in this frame (its plug holds one of its choices).</summary>
    public bool Live(InputLayout layout, in InputFrame frame)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return Plug < 0 || (Choices >> layout.Plugs[Plug].Read(frame) & 1) != 0;
    }

    /// <summary>A light gun's aim as a fraction of the picture (0-65535 each) and whether it points at the picture.</summary>
    public (int X, int Y, bool OnScreen) Aim(in InputFrame frame) =>
        (frame[Offset] | frame[Offset + 1] << 8, frame[Offset + 2] | frame[Offset + 3] << 8, (frame[Offset + 4] & GunOnScreen) != 0);

    /// <summary>The aim in a picture of <paramref name="width"/> x <paramref name="height"/> pixels.</summary>
    public (int X, int Y, bool OnScreen) AimIn(in InputFrame frame, int width, int height)
    {
        var (x, y, on) = Aim(frame);
        return ((int)((long)x * width >> 16), (int)((long)y * height >> 16), on);
    }

    /// <summary>The slot's buttons.</summary>
    public byte Buttons(in InputFrame frame) => frame[ButtonsOffset];

    /// <summary>A mouse's or trackball's movement (dx, dy) or a dial's turn (dx) since the last frame.</summary>
    public (int Dx, int Dy) Motion(in InputFrame frame) => Kind is InputDeviceKind.Mouse or InputDeviceKind.Trackball
        ? ((sbyte)frame[Offset], (sbyte)frame[Offset + 1]) : Kind == InputDeviceKind.Dial ? ((sbyte)frame[Offset], 0) : (0, 0);

    /// <summary>An axis's value (0-255).</summary>
    public int Value(in InputFrame frame) => frame[Offset];

    /// <summary>Writes a light gun: <paramref name="x"/> / <paramref name="y"/> as fractions of the picture (clamped to 0-65535).</summary>
    public void WriteGun(ref InputFrame frame, int x, int y, byte buttons)
    {
        x = Math.Clamp(x, 0, 65535); y = Math.Clamp(y, 0, 65535);
        frame[Offset] = (byte)x; frame[Offset + 1] = (byte)(x >> 8); frame[Offset + 2] = (byte)y; frame[Offset + 3] = (byte)(y >> 8);
        frame[Offset + 4] = buttons;
    }

    /// <summary>Writes a mouse's or trackball's movement (clamped to -128..127), a dial's turn (<paramref name="dx"/>) or an
    /// axis's value (<paramref name="dx"/>, 0-255), and the buttons.</summary>
    public void WriteMotion(ref InputFrame frame, int dx, int dy, byte buttons)
    {
        switch (Kind)
        {
            case InputDeviceKind.Mouse or InputDeviceKind.Trackball:
                frame[Offset] = (byte)(sbyte)Math.Clamp(dx, -128, 127); frame[Offset + 1] = (byte)(sbyte)Math.Clamp(dy, -128, 127);
                frame[Offset + 2] = buttons;
                break;
            case InputDeviceKind.Dial:
                frame[Offset] = (byte)(sbyte)Math.Clamp(dx, -128, 127); frame[Offset + 1] = buttons;
                break;
            case InputDeviceKind.Axis:
                frame[Offset] = (byte)Math.Clamp(dx, 0, 255); frame[Offset + 1] = buttons;
                break;
        }
    }

    /// <summary>The controls the input display and scripts show for a slot.</summary>
    public IEnumerable<InputControl> Controls()
    {
        int b = ButtonsOffset;
        switch (Kind)
        {
            case InputDeviceKind.LightGun:
                yield return new(Device, "X", InputControlKind.Axis, Offset, Width: 2, Max: 65535);
                yield return new(Device, "Y", InputControlKind.Axis, Offset + 2, Width: 2, Max: 65535);
                yield return new(Device, "Aim", InputControlKind.Valid, b, GunOnScreen);
                yield return new(Device, "Trigger", InputControlKind.Button, b, GunTrigger);
                yield return new(Device, "A", InputControlKind.Button, b, GunA);
                yield return new(Device, "B", InputControlKind.Button, b, GunB);
                yield return new(Device, "C", InputControlKind.Button, b, GunC);
                yield return new(Device, "Start", InputControlKind.Button, b, GunStart);
                break;
            case InputDeviceKind.Mouse or InputDeviceKind.Trackball:
                yield return new(Device, "dX", InputControlKind.Axis, Offset, Signed: true, Min: -128, Max: 127);
                yield return new(Device, "dY", InputControlKind.Axis, Offset + 1, Signed: true, Min: -128, Max: 127);
                yield return new(Device, "Left", InputControlKind.Button, b, MouseLeft);
                yield return new(Device, "Right", InputControlKind.Button, b, MouseRight);
                yield return new(Device, "Middle", InputControlKind.Button, b, MouseMiddle);
                yield return new(Device, "Start", InputControlKind.Button, b, MouseStart);
                break;
            case InputDeviceKind.Dial:
                yield return new(Device, "Turn", InputControlKind.Axis, Offset, Signed: true, Min: -128, Max: 127);
                yield return new(Device, "Button", InputControlKind.Button, b, MouseLeft);
                yield return new(Device, "Button 2", InputControlKind.Button, b, MouseRight);
                break;
            default:
                yield return new(Device, "Position", InputControlKind.Axis, Offset);
                yield return new(Device, "Button", InputControlKind.Button, b, MouseLeft);
                yield return new(Device, "Button 2", InputControlKind.Button, b, MouseRight);
                break;
        }
    }
}
