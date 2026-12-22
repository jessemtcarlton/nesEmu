namespace NesCore.Vr;

/// <summary>A position and orientation in an OpenXR space (metres; a unit quaternion X, Y, Z, W): XrPosef.</summary>
public readonly record struct VrPose(double Qx, double Qy, double Qz, double Qw, double X, double Y, double Z)
{
    /// <summary>No rotation, at the origin.</summary>
    public static readonly VrPose Identity = new(0, 0, 0, 1, 0, 0, 0);

    /// <summary>The vector (<paramref name="x"/>, <paramref name="y"/>, <paramref name="z"/>) turned by this pose's rotation.</summary>
    public (double X, double Y, double Z) Rotate(double x, double y, double z)
    {
        // v + 2w (q x v) + 2 q x (q x v)
        double cx = Qy * z - Qz * y, cy = Qz * x - Qx * z, cz = Qx * y - Qy * x;
        double dx = Qy * cz - Qz * cy, dy = Qz * cx - Qx * cz, dz = Qx * cy - Qy * cx;
        return (x + 2 * (Qw * cx + dx), y + 2 * (Qw * cy + dy), z + 2 * (Qw * cz + dz));
    }

    /// <summary>A point given in this pose's own frame, in the space's frame.</summary>
    public (double X, double Y, double Z) Transform(double x, double y, double z)
    {
        var (rx, ry, rz) = Rotate(x, y, z);
        return (X + rx, Y + ry, Z + rz);
    }

    /// <summary>Where this pose looks, turned about the vertical axis (radians; 0 = along -Z, positive = to the left).</summary>
    public double Yaw
    {
        get
        {
            var (fx, _, fz) = Rotate(0, 0, -1);
            return Math.Atan2(-fx, -fz);
        }
    }

    /// <summary>A rotation of <paramref name="yaw"/> radians about the vertical (Y) axis.</summary>
    public static VrPose FromYaw(double yaw, double x, double y, double z) => new(0, Math.Sin(yaw / 2), 0, Math.Cos(yaw / 2), x, y, z);
}
