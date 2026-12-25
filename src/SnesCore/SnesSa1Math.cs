namespace SnesCore;

/// <summary>
/// The SA-1's arithmetic unit (registers 2250h-2254h and 2306h-230Bh, fullsnes "SNES Cart SA-1 Arithmetic Maths"): a signed
/// 16 x 16 multiply, a division of a signed 16-bit dividend by an unsigned 16-bit divisor, and the cumulative multiply-sum into
/// a 40-bit accumulator. Writing 2254h starts the operation, which is done at once here; <see cref="CyclesMultiply"/> and the
/// other cycle counts are the chip's times, for the timing that the chip's wiring adds later.
/// </summary>
public sealed class SnesSa1Math
{
    /// <summary>MCNT bits 0-1: 0 multiply, 1 divide, 2 multiply-sum (3 is reserved; it is kept and does nothing).</summary>
    public const byte ModeMultiply = 0, ModeDivide = 1, ModeMultiplySum = 2;

    /// <summary>Execution time in 10.74 MHz cycles (fullsnes): 5 for multiply and divide, 6 for multiply-sum.</summary>
    public const int CyclesMultiply = 5, CyclesDivide = 5, CyclesMultiplySum = 6;

    byte _mode;
    ushort _a, _b;
    // the accumulator of the multiply-sum: 40 bits, kept sign-extended in a long
    long _sum;
    // the result register MR (2306h-230Ah): the product, the quotient and remainder, or the sum; 40 bits, sign-extended
    long _mr;
    bool _overflow;

    /// <summary>The reset: MCNT = 0 (fullsnes); the parameters, the sum and the result start at zero here.</summary>
    public void Reset()
    {
        _mode = 0;
        _a = _b = 0;
        _sum = _mr = 0;
        _overflow = false;
    }

    /// <summary>Writes MCNT (2250h). Bit 1 set resets the cumulative sum to zero (fullsnes), and with it the overflow flag.</summary>
    public void WriteControl(byte value)
    {
        _mode = (byte)(value & 3);
        if ((value & 2) != 0)
        {
            _sum = 0;
            _overflow = false;
        }
    }

    /// <summary>Writes parameter A (2251h: index 0, the low byte; 2252h: index 1, the high byte). The value is signed.</summary>
    public void WriteA(int index, byte value) => _a = index == 0 ? (ushort)((_a & 0xFF00) | value) : (ushort)((_a & 0x00FF) | value << 8);

    /// <summary>Writes parameter B (2253h: index 0; 2254h: index 1). Writing the high byte (2254h) starts the operation.</summary>
    public void WriteB(int index, byte value)
    {
        if (index == 0)
        {
            _b = (ushort)((_b & 0xFF00) | value);
            return;
        }
        _b = (ushort)((_b & 0x00FF) | value << 8);
        Start();
    }

    /// <summary>Reads byte <paramref name="index"/> (0-4) of the result (2306h-230Ah); the other indexes read 0.</summary>
    public byte ReadResult(int index) => index is >= 0 and < 5 ? (byte)(_mr >> (8 * index)) : (byte)0;

    /// <summary>The overflow flag (230Bh bit 7): the multiply-sum's 40-bit accumulator left its range.</summary>
    public byte ReadOverflow() => _overflow ? (byte)0x80 : (byte)0;

    void Start()
    {
        int a = (short)_a;
        switch (_mode)
        {
            case ModeMultiply:
                _mr = (long)a * (short)_b;
                break;
            case ModeDivide:
                // division by zero gives 0 and 0 (fullsnes); the quotient is 16-bit signed and the remainder 16-bit unsigned
                if (_b == 0) _mr = 0;
                else
                {
                    int quotient = a / _b, remainder = a % _b;
                    _mr = (ushort)quotient | (long)(ushort)remainder << 16;
                }
                break;
            case ModeMultiplySum:
                long sum = _sum + (long)a * (short)_b;
                // the flag is set when the 40-bit sum overflows (fullsnes: this is what the chip reports, not a 32-bit overflow)
                if (sum < -(1L << 39) || sum >= 1L << 39) _overflow = true;
                _sum = (sum << 24) >> 24;
                _mr = _sum;
                break;
        }
    }

    /// <summary>Cycles one operation takes in <paramref name="mode"/> (the mode's execution time, fullsnes).</summary>
    public static int CyclesFor(byte mode) => mode == ModeMultiplySum ? CyclesMultiplySum : mode == ModeDivide ? CyclesDivide : CyclesMultiply;
}
