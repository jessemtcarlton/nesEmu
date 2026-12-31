namespace Ps1Core;

// Precise geometry (Pgxp.cs): the projection of RTPS / RTPT again in floating point, beside the hardware's integer result.
public sealed partial class Gte
{
    /// <summary>The precise-geometry tables while that enhancement is on (null: off, one test per projected vertex).</summary>
    [NonState] internal Pgxp? Pg;

    /// <summary>The projected vertex in floating point: X = H * IR1 / SZ3 + OFX, with IR1 and SZ3 taken from the MAC values
    /// before they were cut to integers (and the division exact, not the hardware's Newton-Raphson one). Returns its tag, or 0
    /// when the hardware result is not a plain projection (the divide overflowed, IR1 / IR2 saturated, at 0 too with lm, SX /
    /// SY clamped), so the integer vertex is used there. <paramref name="m1"/>-<paramref name="m3"/>: MAC1-3 before the shift by sf;
    /// <paramref name="sx"/> / <paramref name="sy"/>: the hardware's position before the clamp, <paramref name="ox"/> /
    /// <paramref name="oy"/> after it.</summary>
    int PreciseVertex(long m1, long m2, long m3, long sx, long sy, int ox, int oy)
    {
        var pg = Pg!;
        uint h = C[26] & 0xFFFF, sz3 = D[19];
        long s1 = m1 >> _sh, s2 = m2 >> _sh, lo = _lm ? 0 : -0x8000;
        if (h >= sz3 * 2 || sx != ox || sy != oy || s1 < lo || s1 > 0x7FFF || s2 < lo || s2 > 0x7FFF || m3 <= 0) return 0;
        double scale = 1.0 / (1L << _sh);
        double z = m3 / 4096.0;
        double x = h * (m1 * scale) / z + Cr(24) / 65536.0;
        double y = h * (m2 * scale) / z + Cr(25) / 65536.0;
        // the hardware's integer SZ3 and divide differ from the exact ones by a few pixels at most (near the camera); further
        // off means a case this formula does not describe: keep the integer vertex
        if (Math.Abs(x - ox) > 8 || Math.Abs(y - oy) > 8) return 0;
        return pg.Add(D[14], (float)x, (float)y, (float)z, (float)(Cr(24) / 65536.0));
    }
}
