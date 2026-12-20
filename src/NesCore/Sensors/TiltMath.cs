namespace NesCore.Sensors;

/// <summary>
/// A phone or tablet's accelerometer as a tilt cartridge's input. Android reports acceleration in the device's natural
/// orientation (x to the right, y to the top, z out of the screen; at rest the reading points away from the ground: +9.81 m/s2
/// on the axis that points up). The screen may be turned (<c>rotation</c> quarter turns counter-clockwise, Android's
/// Surface.ROTATION_0..270), so the axes are turned with it; then gravity pulling to the right of the screen is +X and pulling
/// towards its bottom is +Y (<see cref="TiltReading"/>). The player's resting position counts as level: <c>level</c> is the
/// reading taken with "set current position as level", subtracted before <c>sensitivity</c> scales the rest.
/// </summary>
public static class TiltMath
{
    /// <summary>Standard gravity in m/s2.</summary>
    public const float StandardGravity = 9.80665f;

    /// <summary>The tilt the screen feels for a device acceleration (m/s2) with the screen turned <paramref name="rotation"/>
    /// quarter turns, before calibration.</summary>
    public static TiltReading Screen(float ax, float ay, int rotation)
    {
        // screen axes from the device's: right and up
        (float right, float up) = (rotation & 3) switch
        {
            1 => (-ay, ax),
            2 => (-ax, -ay),
            3 => (ay, -ax),
            _ => (ax, ay),
        };
        // the reading points up, away from gravity: gravity pulls right when the reading points left
        return new TiltReading(-right / StandardGravity, up / StandardGravity);
    }

    /// <summary>The tilt input for a device acceleration, relative to <paramref name="level"/> (a <see cref="Screen"/> reading
    /// taken at the player's resting position) and scaled by <paramref name="sensitivity"/>, clamped to +-2 g.</summary>
    public static TiltReading Input(float ax, float ay, int rotation, TiltReading level, float sensitivity)
    {
        var s = Screen(ax, ay, rotation);
        return new TiltReading((s.X - level.X) * sensitivity, (s.Y - level.Y) * sensitivity).Clamp(2f);
    }
}
