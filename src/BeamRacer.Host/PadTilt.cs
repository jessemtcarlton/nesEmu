namespace NesEmu;

/// <summary>
/// Turns a controller's accelerometer (<see cref="PadMotion"/>) into the two tilt values a tilt cartridge reads: how far
/// gravity has moved along the pad's left-right and near-far edges, in g, relative to a "level" pose the user sets by
/// holding the pad the way they want to play and choosing Set level. Defaults to the pad lying flat.
/// <para>Signs: <see cref="Read"/> gives X &gt; 0 when the right side dips down and Y &gt; 0 when the far edge (the one
/// pointing away from the player) dips down. Both are sin(tilt angle): 0 at level, ±1 on edge.</para>
/// <para>No WinForms or devices here (NesTest links it); the caller supplies the motion samples.</para>
/// </summary>
public sealed class PadTilt
{
    // the level pose's "up" (unit vector, pad axes) and the two directions in the level plane: right and far
    float _ux, _uy = 1, _uz, _rx = 1, _ry, _rz, _fx, _fy, _fz = -1;

    /// <summary>Takes the current pose as level. False (level unchanged) if the sample is invalid or the pad is far from
    /// still (acceleration not within 0.5-1.5 g).</summary>
    public bool SetLevel(in PadMotion m)
    {
        if (!m.Valid) return false;
        float n = MathF.Sqrt(m.AccelX * m.AccelX + m.AccelY * m.AccelY + m.AccelZ * m.AccelZ);
        if (n is < 0.5f or > 1.5f) return false;
        _ux = m.AccelX / n; _uy = m.AccelY / n; _uz = m.AccelZ / n;
        // right: the pad's X axis with its "up" part taken out; if X points (almost) straight up, use Z to build it instead
        float d = _ux;
        float rx = 1 - d * _ux, ry = -d * _uy, rz = -d * _uz;
        float rn = MathF.Sqrt(rx * rx + ry * ry + rz * rz);
        if (rn < 0.1f) { d = _uz; rx = -d * _ux; ry = -d * _uy; rz = 1 - d * _uz; rn = MathF.Sqrt(rx * rx + ry * ry + rz * rz); }
        _rx = rx / rn; _ry = ry / rn; _rz = rz / rn;
        // far = up x right (with up = +Y and right = +X this is -Z, away from the player)
        _fx = _uy * _rz - _uz * _ry; _fy = _uz * _rx - _ux * _rz; _fz = _ux * _ry - _uy * _rx;
        return true;
    }

    /// <summary>Back to the pad lying flat as level.</summary>
    public void ResetLevel() { _ux = _uz = 0; _uy = 1; _rx = 1; _ry = _rz = 0; _fx = _fy = 0; _fz = -1; }

    /// <summary>Tilt in g (see the class remarks for signs), clamped to ±1. False and (0, 0) if the sample is invalid.</summary>
    public bool Read(in PadMotion m, out float x, out float y)
    {
        x = y = 0;
        if (!m.Valid) return false;
        // the accelerometer reads the reaction to gravity ("up"); a side that dips moves "up" away from it
        x = Math.Clamp(-(m.AccelX * _rx + m.AccelY * _ry + m.AccelZ * _rz), -1f, 1f);
        y = Math.Clamp(-(m.AccelX * _fx + m.AccelY * _fy + m.AccelZ * _fz), -1f, 1f);
        return true;
    }
}
