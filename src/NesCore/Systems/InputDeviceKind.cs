namespace NesCore.Systems;

/// <summary>The kinds of device besides a pad that a core can take from the frame. Each has one fixed encoding in the
/// <see cref="InputFrame"/> (<see cref="InputDeviceSlot"/>), so the apps fill every core's devices with the same code.
/// Stored in movies and netplay: append only.</summary>
public enum InputDeviceKind : byte
{
    /// <summary>A positional light gun: where on the picture it points, the trigger, the shot off the screen and up to four other
    /// buttons (5 bytes: X u16, Y u16 as fractions of the picture, 0-65535; then <see cref="InputDeviceSlot.GunTrigger"/> ...).</summary>
    LightGun,
    /// <summary>A mouse: the movement since the last frame and the buttons (3 bytes: dx s8, dy s8 (down is positive), buttons
    /// <see cref="InputDeviceSlot.MouseLeft"/> ...).</summary>
    Mouse,
    /// <summary>An absolute axis: a paddle, a pedal, an analog lever (2 bytes: value u8, 0-255 with 128 the centre; buttons).</summary>
    Axis,
    /// <summary>A relative dial or spinner (2 bytes: turn since the last frame s8, clockwise positive; buttons).</summary>
    Dial,
    /// <summary>A trackball: two relative axes and buttons, the mouse's encoding (3 bytes).</summary>
    Trackball,
}
