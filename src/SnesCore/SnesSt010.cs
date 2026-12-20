namespace SnesCore;

/// <summary>
/// The Seta ST010 (F1 ROC II): a uPD96050 with a program of Seta's for the race's arithmetic, worked here from the public
/// command descriptions (the "ST-0010" page of the Snes9x DSP team's chip documents, fullsnes "ST010 Commands";
/// docs/cleanroom/SNESCHIPS.md), not by running the program. The game talks to the chip through its 4 KiB battery-backed RAM
/// (68-6F:0000-0FFF, the cartridge's save RAM): it stores the parameters, the command number at 0020h, and sets bit 7 of 0021h;
/// the chip clears that bit when the results are in the RAM (here at once). The sine and perspective tables are built from
/// formulas. Command 05 (the computer-driven cars' positions) is not described anywhere public and does nothing here.
/// </summary>
public sealed class SnesSt010 : SnesCoprocessor
{
    /// <summary>Register numbers: 0000-0FFF the RAM, <see cref="PortBase"/> + 0 / 1 the data and status ports at 60:0000/0001.</summary>
    public const int PortBase = 0x2000;

    /// <summary>The chip's RAM, which is the cartridge's battery-backed RAM (saved with it).</summary>
    [NesCore.NonState] readonly byte[] _ram;

    /// <summary>The ST010 on <paramref name="cart"/>, whose save RAM (4 KiB) is the chip's RAM.</summary>
    public SnesSt010(SnesCartridge cart)
    {
        ArgumentNullException.ThrowIfNull(cart);
        _ram = cart.Sram;
    }

    /// <inheritdoc/>
    public override void Reset() { }

    /// <inheritdoc/>
    public override byte Read(int register, byte openBus)
    {
        if (register >= PortBase) return (register & 1) == 0 ? (byte)0 : (byte)0x80; // DR; SR with RQM (ready)
        return _ram[register & 0xFFF];
    }

    /// <inheritdoc/>
    public override void Write(int register, byte value)
    {
        if (register >= PortBase) return;
        int a = register & 0xFFF;
        _ram[a] = value;
        if (a == 0x21 && (value & 0x80) != 0)
        {
            Execute(_ram[0x20]);
            _ram[0x21] &= 0x7F;
        }
    }

    short Get(int a) => (short)(_ram[a] | _ram[a + 1] << 8);
    void Put(int a, int v) { _ram[a] = (byte)v; _ram[a + 1] = (byte)(v >> 8); }
    void Put32(int a, int v) { Put(a, v); Put(a + 2, v >> 16); }

    /// <summary>Runs command <paramref name="command"/> on the parameters in the RAM.</summary>
    public void Execute(int command)
    {
        switch (command)
        {
            case 0x00: Put(0x10, 0); break;
            case 0x01: Angle(); break;
            case 0x02: SortDrivers(); break;
            case 0x03: { int m = Get(4); Put32(0x10, Get(0) * m << 1); Put32(0x14, Get(2) * m << 1); break; }
            case 0x04: { int x = Math.Abs((int)Get(0)); Put(0x10, (x * 0x7AF0 + 0x4000) >> 15); break; }
            case 0x06: Put32(0x10, Get(0) * Get(2) << 1); break;
            case 0x07: Raster(); break;
            case 0x08: Rotate(); break;
        }
    }

    /// <summary>01: the direction of (X, Y) as an angle (65536 to a turn, 0 along +Y, growing towards +X): the point is turned
    /// into the first quadrant, halved until both coordinates are below 32, and the angle in that quadrant read from a
    /// 32 x 32 arctangent table (1/256 turn steps). Returns the turned point, the quadrant's angle and the angle.</summary>
    void Angle()
    {
        int x0 = Get(0), y0 = Get(2), x, y, quadrant;
        if (x0 < 0 && y0 < 0) { x = -x0; y = -y0; quadrant = -0x8000; }
        else if (x0 < 0) { x = y0; y = -x0; quadrant = -0x4000; }
        else if (y0 < 0) { x = -y0; y = x0; quadrant = 0x4000; }
        else { x = x0; y = y0; quadrant = 0; }
        x = (short)x; y = (short)y;
        while (x > 0x1F || y > 0x1F)
        {
            if (x > 1) x >>= 1;
            if (y > 1) y >>= 1;
        }
        int steps = y == 0 ? 0 : (int)Math.Round(Math.Atan2(Math.Max(x, 0), y) * 128 / Math.PI);
        if (y == 0) quadrant += 0x4000;
        Put(0, x); Put(2, y); Put(4, quadrant); Put(6, y0);
        Put(0x10, (steps << 8) + quadrant);
    }

    /// <summary>02: the first n places (words at 0040h) sorted from high to low, the drivers (words at 0080h) moved with them.</summary>
    void SortDrivers()
    {
        int n = Math.Clamp((int)Get(0x24), 0, 32);
        for (int end = n - 1; end > 0; end--)
        {
            bool swapped = false;
            for (int i = 0; i < end; i++)
            {
                if (Get(0x40 + i * 2) >= Get(0x42 + i * 2)) continue;
                short p = Get(0x40 + i * 2), d = Get(0x80 + i * 2);
                Put(0x40 + i * 2, Get(0x42 + i * 2)); Put(0x42 + i * 2, p);
                Put(0x80 + i * 2, Get(0x82 + i * 2)); Put(0x82 + i * 2, d);
                swapped = true;
            }
            if (!swapped) break;
        }
    }

    /// <summary>07: the mode 7 matrix for each of 176 lines of the road at angle θ: a perspective scale for the line times
    /// cos θ (stored twice, at 00F0h and 0510h), times sin θ (0250h) and its one's complement (03B0h).</summary>
    void Raster()
    {
        int theta = Get(0);
        int c = Cos(theta), s = Sin(theta);
        for (int i = 0; i < 176; i++)
        {
            int scale = (2 * 39424 + (5 * i + 44)) / (2 * (5 * i + 44)); // 896 * 8.8 / (i + 8.8), rounded
            short cos = (short)(scale * c >> 15), sin = (short)(scale * s >> 15);
            Put(0x00F0 + i * 2, cos);
            Put(0x0510 + i * 2, cos);
            Put(0x0250 + i * 2, sin);
            Put(0x03B0 + i * 2, sin == 0 ? 0 : ~sin);
        }
    }

    /// <summary>08: (X, Y) turned by θ.</summary>
    void Rotate()
    {
        int x = Get(0), y = Get(2), theta = Get(4);
        int s = Sin(theta), c = Cos(theta);
        Put(0x10, (y * s >> 15) + (x * c >> 15));
        Put(0x12, (y * c >> 15) - (x * s >> 15));
    }

    static int Sin(int theta) => SineTable[(theta >> 8) & 0xFF];
    static int Cos(int theta) => SineTable[((theta + 0x4000) >> 8) & 0xFF];

    /// <summary>32767 sin(2πk / 256), rounded.</summary>
    static readonly short[] SineTable = BuildSine();

    static short[] BuildSine()
    {
        var t = new short[256];
        for (int k = 0; k < 256; k++) t[k] = (short)Math.Round(32767 * Math.Sin(k * Math.PI / 128));
        return t;
    }
}
