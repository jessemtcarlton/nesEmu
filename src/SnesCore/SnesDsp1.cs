namespace SnesCore;

/// <summary>
/// The DSP-1 math coprocessor (Pilotwings, Super Mario Kart and about 15 more games), as BeamRacer's own high-level replacement
/// of its firmware: the commands are computed from their definitions in the SNES Development Manual book II, section 3
/// ("Description of DSP1 Commands", "Math Functions and Equations"; docs/cleanroom/SNESCHIPS.md), not by running the chip's
/// program, which is Nintendo's and is not used. The command protocol (an 8-bit command, then 16-bit parameters and results
/// through DR, RQM in SR) follows the manual's chapter 4 and fullsnes "BIOS Functions". Results appear at once (SR always
/// shows ready). The manual gives the equations but not the chip's rounding, so results can differ from the chip's in the last
/// bit; the projection commands (Parameter, Raster, Project, Target) are given by the manual only as figures and are worked out
/// here from that geometry (see <see cref="Parameter"/>).
/// </summary>
public sealed class SnesDsp1 : SnesCoprocessor
{
    /// <summary>0 = waiting for a command byte, 1 = taking parameters, 2 = giving results.</summary>
    int _phase;
    int _command;
    /// <summary>The next DR access is the high byte of a 16-bit word (SR's DRS bit).</summary>
    bool _high;
    /// <summary>The data register.</summary>
    ushort _dr = 0x80;
    readonly short[] _in = new short[8];
    int _inCount, _inNeeded;
    readonly short[] _out = new short[4];
    int _outIndex, _outCount;
    /// <summary>Raster: the next raster number; data ROM transfer: the next word.</summary>
    int _next;

    // the projection parameters (Parameter command)
    short _fx, _fy, _fz, _aas, _azs;
    ushort _lfe, _les;
    short _vof;
    short _cx, _cy;
    /// <summary>Diagnostics: called with each command, its parameters and its first results when set.</summary>
    [NesCore.NonState] public Action<int, short[], short[]>? Log;

    /// <summary>Attitude matrices A, B and C (3x3 each, rows F, L, U, as 1.15 fractions).</summary>
    readonly short[] _matrix = new short[27];

    /// <inheritdoc/>
    public override void Reset()
    {
        _phase = 0; _command = 0; _high = false; _dr = 0x80;
        _inCount = _inNeeded = _outIndex = _outCount = _next = 0;
    }

    /// <summary>Register numbers from the cartridge map: below this DR, from it on SR.</summary>
    public const int StatusRegister = 0x1000;

    /// <summary>Diagnostics: called with every access of DR / SR (register, value, write) when set.</summary>
    [NesCore.NonState] public Action<int, byte, bool>? PortLog;

    /// <inheritdoc/>
    public override byte Read(int register, byte openBus)
    {
        if (PortLog == null) return ReadPort(register);
        byte v = ReadPort(register);
        PortLog(register, v, false);
        return v;
    }

    byte ReadPort(int register)
    {
        // SR, the upper byte: RQM (bit 7, always ready), DRS (bit 4, the next byte is the high one), DRC (bit 2, 8-bit mode)
        if (register >= StatusRegister) return (byte)(0x80 | (_high ? 0x10 : 0) | (_phase == 0 ? 0x04 : 0));
        if (_phase == 0) return (byte)_dr;
        if (_phase == 1)
        {
            // the chip cannot tell a read from a write while it waits for a parameter: a read hands it DR as it is (fullsnes)
            byte v = _high ? (byte)(_dr >> 8) : (byte)_dr;
            Write(0, v);
            return v;
        }
        if (!_high) { _high = true; return (byte)_dr; }
        byte hi = (byte)(_dr >> 8);
        _high = false;
        NextOutput();
        return hi;
    }

    /// <inheritdoc/>
    public override void Write(int register, byte value)
    {
        PortLog?.Invoke(register, value, true);
        if (register >= StatusRegister) return;
        switch (_phase)
        {
            case 0:
                Command(value);
                break;
            case 1:
                if (!_high) { _dr = (ushort)((_dr & 0xFF00) | value); _high = true; break; }
                _dr = (ushort)((_dr & 0x00FF) | value << 8);
                _high = false;
                _in[_inCount++] = (short)_dr;
                if (_inCount == _inNeeded) Execute();
                break;
            default:
                // the chip cannot tell a write from a read while it hands out results (fullsnes): the written word takes the
                // result's place. Raster checks DR after element D and ends on 8000h (manual 5.4.2); Super Mario Kart writes
                // 8000h four times so that one of them lands on D wherever the chip is.
                if (!_high) { _dr = (ushort)((_dr & 0xFF00) | value); _high = true; break; }
                _dr = (ushort)((_dr & 0x00FF) | value << 8);
                _high = false;
                if (_command is 0x0A or 0x1A && _outIndex == 3 && _dr == 0x8000) { Finish(); break; }
                NextOutput();
                break;
        }
    }

    void Command(byte code)
    {
        _command = code;
        _inNeeded = _command switch
        {
            0x00 or 0x20 or 0x10 or 0x04 or 0x0E => 2,
            0x08 or 0x28 or 0x0C or 0x06 or 0x0D or 0x1D or 0x2D or 0x03 or 0x13 or 0x23 or 0x0B or 0x1B or 0x2B => 3,
            0x18 or 0x38 or 0x01 or 0x11 or 0x21 => 4,
            0x1C or 0x14 => 6,
            0x02 => 7,
            0x0A or 0x1A or 0x0F or 0x1F or 0x2F => 1,
            _ => 0,
        };
        if (_inNeeded == 0) return; // not a command (80h, written to resynchronise, among them): stay in command mode
        _inCount = 0;
        _high = false;
        _phase = 1;
    }

    void Result(params ReadOnlySpan<int> values)
    {
        for (int i = 0; i < values.Length; i++) _out[i] = (short)values[i];
        _outCount = values.Length;
        _outIndex = 0;
        if (_outCount == 0) { Finish(); return; }
        _phase = 2;
        _high = false;
        _dr = (ushort)_out[0];
    }

    void NextOutput()
    {
        if (++_outIndex < _outCount) { _dr = (ushort)_out[_outIndex]; return; }
        if (_command is 0x0A or 0x1A) { RasterLine(); return; }
        if (_command == 0x1F && _next < 1024) { _next++; _outIndex = 0; _dr = 0; if (_next < 1024) return; }
        Finish();
    }

    /// <summary>End of a command: back to the 8-bit command mode with DR = 80h, so that reading past the results does not start a
    /// command (fullsnes "DSP1 Commands").</summary>
    void Finish()
    {
        _phase = 0;
        _high = false;
        _dr = 0x80;
    }

    // ---------------------------------------------------------------- commands

    void Execute()
    {
        var p = _in;
        Run();
        Log?.Invoke(_command, p[.._inNeeded], _phase == 2 ? _out[.._outCount] : []);
    }

    void Run()
    {
        var p = _in;
        switch (_command)
        {
            case 0x00: case 0x20: Result(p[0] * p[1] >> 15); break;              // Multiply: k * l, 1.15 or integer -> H2
            case 0x10: Inverse(p[0], p[1]); break;
            case 0x04: Triangle(p[0], p[1]); break;
            case 0x08: Radius(p[0], p[1], p[2]); break;
            case 0x18: case 0x38: Result(Clamp(((long)p[0] * p[0] + (long)p[1] * p[1] + (long)p[2] * p[2] - (long)p[3] * p[3]) >> 15)); break;
            case 0x28: Result((int)Math.Min(0x7FFF, ISqrt((long)p[0] * p[0] + (long)p[1] * p[1] + (long)p[2] * p[2]))); break;
            case 0x0C: Rotate(p[0], p[1], p[2]); break;
            case 0x1C: Polar(p[0], p[1], p[2], p[3], p[4], p[5]); break;
            case 0x02: Parameter(); break;
            case 0x0A: case 0x1A: _next = p[0]; RasterLine(); break;
            case 0x06: Project(p[0], p[1], p[2]); break;
            case 0x0E: Target(p[0], p[1]); break;
            case 0x01: case 0x11: case 0x21: Attitude(_command >> 4, p[0], p[1], p[2], p[3]); break;
            case 0x0D: case 0x1D: case 0x2D: Objective(_command >> 4, p[0], p[1], p[2]); break;
            case 0x03: case 0x13: case 0x23: Subjective(_command >> 4, p[0], p[1], p[2]); break;
            case 0x0B: case 0x1B: case 0x2B: Scalar(_command >> 4, p[0], p[1], p[2]); break;
            case 0x14: Gyrate(p[0], p[1], p[2], p[3], p[4], p[5]); break;
            case 0x0F: Result(0); break;                                         // memory test: passed
            case 0x1F: _next = 0; Result(0); break;                              // data ROM transfer: Nintendo's table is not included
            case 0x2F: Result(0x0101); break;                                    // ROM version: DSP-1B (the Distance fix)
            default: Finish(); break;
        }
    }

    static int Clamp(double v) => v >= 32767 ? 32767 : v <= -32768 ? -32768 : (int)Math.Round(v, MidpointRounding.AwayFromZero);
    static int Clamp(long v) => v > 32767 ? 32767 : v < -32768 ? -32768 : (int)v;

    static long ISqrt(long n)
    {
        if (n <= 0) return 0;
        long x = (long)Math.Sqrt(n);
        while (x * x > n) x--;
        while ((x + 1) * (x + 1) <= n) x++;
        return x;
    }

    /// <summary>Inverse (10h): 1 / (a * 2^b) = A * 2^B with A normalised to 0.5 &lt;= |A| &lt; 1 (1.15). A zero coefficient gives
    /// the largest value.</summary>
    void Inverse(short a, short b)
    {
        if (a == 0) { Result(0x7FFF, 0x002F); return; }
        int m = a, s = 0;
        while (m is > -0x4000 and < 0x4000) { m <<= 1; s++; }
        if (m == -0x4000) { m <<= 1; s++; } // -0.5 normalises to -1.0 * 2^-1 so that the inverse stays below 1 in size
        // 1 / (m / 2^15) = 2^15 / m; as A * 2^B with A in 1.15: A = 2^29 / m, B = s - b + 1
        long q = (1L << 29) / m;
        int e = s - b + 1;
        if (q >= 0x8000) { q >>= 1; e++; }
        Result((int)q, Clamp((long)e));
    }

    void Triangle(short angle, short r)
    {
        double s = Sin(angle), c = Cos(angle);
        Result(Clamp(r * s), Clamp(r * c));
    }

    /// <summary>Radius (08h): x² + y² + z² as a double precision half integer (D2: twice the value, manual table 3-3-1).</summary>
    void Radius(short x, short y, short z)
    {
        long l = ((long)x * x + (long)y * y + (long)z * z) << 1;
        Result((int)(l & 0xFFFF), (int)(l >> 16 & 0xFFFF));
    }

    /// <summary>Rotate (0Ch): (x, y) turned counterclockwise by the angle (manual figure 3-5-5).</summary>
    void Rotate(short angle, short x, short y)
    {
        double s = Sin(angle), c = Cos(angle);
        Result(Clamp(x * c - y * s), Clamp(x * s + y * c));
    }

    /// <summary>Polar (1Ch): (x, y, z) rotated about Y, then X, then Z, as equation 5-8 writes it (row vector times the three
    /// matrices; positive turns Y towards X, Z towards Y, X towards Z, as the parameter list says).</summary>
    void Polar(short az, short ax, short ay, short x, short y, short z)
    {
        double v0 = x, v1 = y, v2 = z;
        double c = Cos(ay), s = Sin(ay);       // [c 0 s; 0 1 0; -s 0 c]
        (v0, v2) = (v0 * c - v2 * s, v0 * s + v2 * c);
        c = Cos(ax); s = Sin(ax);              // [1 0 0; 0 c -s; 0 s c]
        (v1, v2) = (v1 * c + v2 * s, -v1 * s + v2 * c);
        c = Cos(az); s = Sin(az);              // [c -s 0; s c 0; 0 0 1]
        (v0, v1) = (v0 * c + v1 * s, -v0 * s + v1 * c);
        Result(Clamp(v0), Clamp(v1), Clamp(v2));
    }

    /// <summary>Attitude (01h/11h/21h): M = m * Ry(φ) * Rx(ψ) * Rz(θ) with the matrices of equation 5-9.</summary>
    void Attitude(int which, short m, short az, short ax, short ay)
    {
        double cz = Cos(az), sz = Sin(az), cx = Cos(ax), sx = Sin(ax), cy = Cos(ay), sy = Sin(ay);
        // Ry * Rx, then * Rz (no arrays: this runs many times a frame)
        Span<double> t =
        [
            cy, sy * sx, -sy * cx,
            0, cx, sx,
            sy, -cy * sx, cy * cx,
        ];
        int o = which * 9;
        for (int i = 0; i < 3; i++)
        {
            double r0 = t[i * 3], r1 = t[i * 3 + 1], r2 = t[i * 3 + 2];
            _matrix[o + i * 3] = (short)Clamp(m * (r0 * cz - r1 * sz));
            _matrix[o + i * 3 + 1] = (short)Clamp(m * (r0 * sz + r1 * cz));
            _matrix[o + i * 3 + 2] = (short)Clamp(m * r2);
        }
        Finish();
    }

    /// <summary>Objective (0Dh/1Dh/2Dh): (x, y, z) times the inverse (transpose) of the attitude matrix: F, L, U as double
    /// integers (2I: half the value).</summary>
    void Objective(int which, short x, short y, short z)
    {
        int o = which * 9;
        int Row(int r) => (int)(((long)x * _matrix[o + r * 3] + (long)y * _matrix[o + r * 3 + 1] + (long)z * _matrix[o + r * 3 + 2]) >> 16);
        Result(Clamp((long)Row(0)), Clamp((long)Row(1)), Clamp((long)Row(2)));
    }

    /// <summary>Subjective (03h/13h/23h): (F, L, U), double integers, times the attitude matrix.</summary>
    void Subjective(int which, short f, short l, short u)
    {
        int o = which * 9;
        long Col(int c) => ((long)f * _matrix[o + c] + (long)l * _matrix[o + 3 + c] + (long)u * _matrix[o + 6 + c]) >> 14;
        Result(Clamp(Col(0)), Clamp(Col(1)), Clamp(Col(2)));
    }

    /// <summary>Scalar (0Bh/1Bh/2Bh): the inner product of (x, y, z) with the matrix's first (forward) row.</summary>
    void Scalar(int which, short x, short y, short z)
    {
        int o = which * 9;
        Result(Clamp(((long)x * _matrix[o] + (long)y * _matrix[o + 1] + (long)z * _matrix[o + 2]) >> 15));
    }

    /// <summary>Gyrate (14h): the new attitude angles after a small turn, equation 5-13 as printed.</summary>
    void Gyrate(short az, short ax, short ay, short dz, short dx, short dy)
    {
        double ci = Cos(ax), si = Sin(ax), cp = Cos(ay), sp = Sin(ay);
        double dt = dz * AngleUnit, df = dx * AngleUnit, dp = dy * AngleUnit;
        if (Math.Abs(ci) < 1e-9) ci = ci < 0 ? -1e-9 : 1e-9;
        double z = az * AngleUnit + (dt * cp - df * sp) / ci;
        double x = ax * AngleUnit + (dt * sp + df * cp);
        double y = ay * AngleUnit - si / ci * (dt * cp + df * sp) + dp;
        Result(ToAngle(z), ToAngle(x), ToAngle(y));
    }

    // ---------------------------------------------------------------- projection

    /// <summary>The view set by Parameter, worked out from the manual's figures 3-5-7/8. Ground coordinates are the game's own
    /// (X east, Y south as on the BG map, so north is -Y; Z up, the ground is Z = 0). The viewpoint E is Lfe from the base point
    /// F, at zenith angle Azs (0 = straight above F, 90° = level with it) on the far side from the azimuth Aas. The line of sight
    /// d runs from E through F; the screen is Les in front of E, with r its right and u its down direction. Aas 0 looks up the
    /// map (-Y) and grows clockwise (90° looks towards +X): the manual's text says "east is 0° and positive toward the north",
    /// but the games disagree: Super Mario Kart builds its per-angle mode 7 tables at boot from Raster at Aas = 0, 100h, ...
    /// and drives towards +X with Aas near 90° (its track then lines up with its own kart positions and the sprites from
    /// Project only with this convention).</summary>
    readonly struct View
    {
        public readonly double Ex, Ey, Ez, Dx, Dy, Dz, Rx, Ry, Ux, Uy, Uz, Les;

        public View(SnesDsp1 p)
        {
            // the horizontal line of sight is (sin Aas, -cos Aas): 0 looks up the map (-Y), 90° towards +X
            double sa = Sin(p._aas), ca = Cos(p._aas), cz = Cos(p._azs), sz = Sin(p._azs);
            Dx = sz * sa; Dy = -sz * ca; Dz = -cz;
            Rx = ca; Ry = sa;
            Ux = -cz * sa; Uy = cz * ca; Uz = -sz;
            Ex = p._fx - p._lfe * Dx; Ey = p._fy - p._lfe * Dy; Ez = p._fz - p._lfe * Dz;
            Les = p._les;
        }

        /// <summary>The ground point seen at screen position (h, v) (right and down from the centre), or false where the ray
        /// does not reach the ground (above the horizon, or a viewpoint below the ground).</summary>
        public bool Ground(double h, double v, out double x, out double y)
        {
            double wx = Les * Dx + v * Ux + h * Rx, wy = Les * Dy + v * Uy + h * Ry, wz = Les * Dz + v * Uz;
            x = y = 0;
            if (wz >= -1e-9 || Ez <= 0) return false;
            double t = -Ez / wz;
            x = Ex + t * wx; y = Ey + t * wy;
            return true;
        }
    }

    /// <summary>Parameter (02h): stores the view and returns Vof (the raster of the point (Cx, Cy): 0, the screen centre, when
    /// the line of sight meets the ground, else the first raster below the horizon), Vva (the raster of the horizon, negative =
    /// above the centre), and Cx, Cy (that ground point).</summary>
    void Parameter()
    {
        var p = _in;
        _fx = p[0]; _fy = p[1]; _fz = p[2]; _lfe = (ushort)p[3]; _les = (ushort)p[4]; _aas = p[5]; _azs = p[6];
        var view = new View(this);
        double sz = Sin(_azs), cz = Cos(_azs);
        int vva = Math.Abs(sz) < 1e-6 ? (cz > 0 ? 32767 : -32768) : Clamp(-view.Les * cz / sz);
        int vof = 0;
        if (!view.Ground(0, 0, out double gx, out double gy))
        {
            vof = Math.Clamp(vva + 1, -32768, 32767);
            if (!view.Ground(0, vof, out gx, out gy)) gx = gy = 0;
        }
        _vof = (short)vof;
        _cx = (short)Clamp(gx); _cy = (short)Clamp(gy);
        Result(vof, vva, _cx, _cy);
    }

    /// <summary>One raster of Raster (0Ah/1Ah): the mode 7 matrix (A, B, C, D, 8.8) that shows the ground on raster v: A, C the
    /// ground step per pixel along the raster, B, D the step per raster from (Cx, Cy) at raster Vof to this raster's centre.</summary>
    void RasterLine()
    {
        int v = _next++;
        var view = new View(this);
        double a = 0, b = 0, c = 0, d = 0;
        if (view.Ground(0, v, out double x0, out double y0) && view.Ground(1, v, out double x1, out double y1))
        {
            a = x1 - x0; c = y1 - y0;
            double dv = v - _vof;
            if (Math.Abs(dv) >= 0.5) { b = (x0 - _cx) / dv; d = (y0 - _cy) / dv; }
            else if (view.Ground(0, v + 1, out double x2, out double y2)) { b = x2 - x0; d = y2 - y0; }
        }
        _out[0] = (short)Clamp(a * 256); _out[1] = (short)Clamp(b * 256); _out[2] = (short)Clamp(c * 256); _out[3] = (short)Clamp(d * 256);
        _outCount = 4; _outIndex = 0;
        _phase = 2; _high = false;
        _dr = (ushort)_out[0];
    }

    /// <summary>Project (06h): where a point appears on the screen (H right, V down from the centre) and its enlargement ratio
    /// M (8.8: how many pixels one unit at that distance covers, Les / depth).</summary>
    void Project(short x, short y, short z)
    {
        var view = new View(this);
        double wx = x - view.Ex, wy = y - view.Ey, wz = z - view.Ez;
        double depth = wx * view.Dx + wy * view.Dy + wz * view.Dz;
        if (depth < 1e-6) { Result(-32768, -32768, 0); return; }
        double h = view.Les * (wx * view.Rx + wy * view.Ry) / depth;
        double v = view.Les * (wx * view.Ux + wy * view.Uy + wz * view.Uz) / depth;
        Result(Clamp(h), Clamp(v), Clamp(view.Les / depth * 256));
    }

    /// <summary>Target (0Eh): the ground point seen at screen position (h, v).</summary>
    void Target(short h, short v)
    {
        var view = new View(this);
        if (!view.Ground(h, v, out double x, out double y)) { Result(-32768, -32768); return; }
        Result(Clamp(x), Clamp(y));
    }

    // ---------------------------------------------------------------- angles

    /// <summary>Radians per angle unit (2π / 2^16, manual table 3-3-1).</summary>
    const double AngleUnit = Math.PI / 32768;

    static int ToAngle(double radians)
    {
        double u = Math.Round(radians / AngleUnit, MidpointRounding.AwayFromZero);
        u -= Math.Floor(u / 65536) * 65536;
        return (short)(ushort)(int)u;
    }

    /// <summary>sin over a quarter turn in 2^14 steps. Built with a Taylor series from + - * / only, so that it is the same on every
    /// machine (Math.Sin may differ in the last bit between platforms, and netplay needs identical results).</summary>
    static readonly double[] QuarterSine = BuildSine();

    static double[] BuildSine()
    {
        var t = new double[16385];
        for (int i = 0; i <= 16384; i++)
        {
            double x = i * AngleUnit, term = x, sum = x;
            for (int k = 1; k < 14; k++) { term *= -x * x / ((2 * k) * (2 * k + 1)); sum += term; }
            t[i] = sum;
        }
        t[16384] = 1;
        return t;
    }

    static double Sin(int angle)
    {
        int a = angle & 0xFFFF;
        int q = a >> 14, i = a & 0x3FFF;
        return q switch
        {
            0 => QuarterSine[i],
            1 => QuarterSine[16384 - i],
            2 => -QuarterSine[i],
            _ => -QuarterSine[16384 - i],
        };
    }

    static double Cos(int angle) => Sin(angle + 0x4000);
}
