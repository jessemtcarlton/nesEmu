namespace NesEmu;

/// <summary>
/// A controller's motion sensors at one input report (PlayStation pads: <see cref="PlayStationReports"/>). Axes are the
/// pad's own, as the public DualShock 4 / DualSense documentation gives them: X to the right, Y up out of the face, Z
/// towards the player. A pad lying still and level on a table reads about (0, +1, 0) g.
/// </summary>
public struct PadMotion
{
    /// <summary>The pad has reported motion data (false: no sensors, or no full report yet).</summary>
    public bool Valid;
    /// <summary>Acceleration in g (the reaction to gravity included).</summary>
    public float AccelX, AccelY, AccelZ;
    /// <summary>Angular rate in degrees per second: X = pitch, Y = yaw, Z = roll.</summary>
    public float GyroX, GyroY, GyroZ;
    /// <summary>Sensor time in microseconds, counted from the first report (the pad's own clock, unwrapped).</summary>
    public long TimestampUs;
    /// <summary>The report's raw sensor clock, kept to unwrap the next one.</summary>
    public uint RawTime;
}
