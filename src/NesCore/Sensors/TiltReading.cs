namespace NesCore.Sensors;

/// <summary>
/// Acceleration along the screen's axes in g (1 g = the earth's gravity), as a console held in front of the player feels it:
/// <see cref="X"/> positive when the right side is lowered (gravity pulls to the right of the screen), <see cref="Y"/>
/// positive when the bottom edge is lowered (gravity pulls towards the bottom of the screen). Level is (0, 0).
/// In an input frame each axis is a signed 16-bit count of <see cref="Unit"/> g.
/// </summary>
public readonly record struct TiltReading(float X, float Y)
{
    /// <summary>One count of the input frame encoding: 1/4096 g (range just under +-8 g).</summary>
    public const float Unit = 1f / 4096;

    /// <summary>Level: no tilt.</summary>
    public static TiltReading Level => default;

    /// <summary>An axis as stored in an input frame.</summary>
    public static short Encode(float g)
    {
        if (float.IsNaN(g)) return 0;
        float c = MathF.Round(g / Unit);
        return (short)Math.Clamp(c, short.MinValue + 1, short.MaxValue);
    }

    /// <summary>An axis from its input frame encoding.</summary>
    public static float Decode(short counts) => counts * Unit;

    /// <summary>Both axes clamped to +-<paramref name="limit"/> g.</summary>
    public TiltReading Clamp(float limit) => new(Math.Clamp(X, -limit, limit), Math.Clamp(Y, -limit, limit));
}
