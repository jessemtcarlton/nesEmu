namespace BeamRacer.Sdk;

/// <summary>The kinds of device besides a pad that the app fills in a platform's frame (<see cref="DeviceSpec"/>), each with one
/// fixed encoding (SDK 1.1). The numbers are the app's own and never change.</summary>
public enum DeviceKind
{
    /// <summary>A positional light gun, 5 bytes: X u16, Y u16 as fractions of the picture (0-65535), then the buttons
    /// (<see cref="DeviceSpec.GunTrigger"/> ...).</summary>
    LightGun,
    /// <summary>A mouse, 3 bytes: the movement since the last frame (dx s8, dy s8, down positive), then the buttons
    /// (<see cref="DeviceSpec.Left"/> ...).</summary>
    Mouse,
    /// <summary>An absolute axis (a paddle, a pedal), 2 bytes: the value (0-255, 128 the centre), then the buttons.</summary>
    Axis,
    /// <summary>A relative dial or spinner, 2 bytes: the turn since the last frame (s8, clockwise positive), then the buttons.</summary>
    Dial,
    /// <summary>A trackball, 3 bytes as a mouse's.</summary>
    Trackball,
}
