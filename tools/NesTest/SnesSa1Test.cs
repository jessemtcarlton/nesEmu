using SnesCore;

/// <summary>
/// The SA-1's checks: the unit checks (<see cref="SnesSa1Math"/>, <see cref="SnesSa1BitReader"/>) on values built here, against
/// the fullsnes register descriptions and pseudo-code, and the wired chip (<see cref="SnesSa1"/>, SnesSa1Test.Wired.cs) on
/// synthetic cartridges the test builds (no commercial ROM bytes).
/// </summary>
static partial class SnesSa1Test
{
    static int _pass, _fail;

    static void Check(bool ok, string what)
    {
        if (ok) _pass++; else _fail++;
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
    }

    /// <summary>Runs every SA-1 unit check; exit code 1 when one fails.</summary>
    public static int Run(string[] args)
    {
        Arithmetic();
        BitReader();
        Wired(); // SnesSa1Test.Wired.cs
        Console.WriteLine($"sa1test: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static void SetA(SnesSa1Math m, int v) { m.WriteA(0, (byte)v); m.WriteA(1, (byte)(v >> 8)); }

    // writing the high byte of B (2254h) starts the operation, so it is written last
    static void SetB(SnesSa1Math m, int v) { m.WriteB(0, (byte)v); m.WriteB(1, (byte)(v >> 8)); }

    static int Low32(SnesSa1Math m) => m.ReadResult(0) | m.ReadResult(1) << 8 | m.ReadResult(2) << 16 | m.ReadResult(3) << 24;

    static long Sum40(SnesSa1Math m)
    {
        long v = 0;
        for (int i = 0; i < 5; i++) v |= (long)m.ReadResult(i) << (8 * i);
        return (v << 24) >> 24;
    }

    static void Arithmetic()
    {
        var m = new SnesSa1Math();
        m.WriteControl(0);
        SetA(m, 0x1234); SetB(m, -2);
        Check(Low32(m) == 0x1234 * -2, $"multiply: 1234h x -2 is signed ({Low32(m)})");

        SetA(m, -2); SetB(m, 3);
        Check(Low32(m) == -6, $"multiply: a negative A times a positive B is signed ({Low32(m)}), not 16-bit unsigned");

        SetA(m, -32768); SetB(m, -32768);
        Check(Low32(m) == 1 << 30, $"multiply: -32768 x -32768 = 2^30 ({Low32(m)})");

        m.WriteControl(1);
        SetA(m, 1000); SetB(m, 7);
        Check(Low32(m) == (142 | 6 << 16), $"divide: 1000 / 7 = 142 remainder 6 ({Low32(m):X8})");

        SetA(m, 0x7FFF); SetB(m, 40000);
        Check(Low32(m) == (0 | 0x7FFF << 16), $"divide: the divisor is unsigned (32767 / 40000 = 0 remainder 32767) ({Low32(m):X8})");

        SetA(m, -1000); SetB(m, 7);
        Check((short)(m.ReadResult(0) | m.ReadResult(1) << 8) == -142, "divide: a negative dividend gives a signed quotient (-142)");

        SetA(m, 1234); SetB(m, 0);
        Check(Low32(m) == 0, "divide: division by zero gives 0 and 0");

        // the multiply-sum: the sum of products is checked against a running reference, including the 40-bit overflow flag
        m.WriteControl(2 | 0);
        // 1100 products of 32767 x 32767 push the sum past 2^39 (the flag), then products of -32768 x 32767 pull it back down
        long reference = 0;
        bool expectedOverflow = false;
        bool sumOk = true, flagOk = true;
        for (int i = 0; i < 2200; i++)
        {
            int a = i < 1100 ? 0x7FFF : -32768, b = 0x7FFF;
            SetA(m, a); SetB(m, b);
            reference += (long)a * b;
            if (reference < -(1L << 39) || reference >= 1L << 39) expectedOverflow = true;
            long wrapped = (reference << 24) >> 24;
            sumOk &= Sum40(m) == wrapped;
            flagOk &= (m.ReadOverflow() != 0) == expectedOverflow;
            reference = wrapped;
        }
        Check(sumOk, "multiply-sum: the 40-bit sum matches the reference after every product");
        Check(flagOk, "multiply-sum: the overflow flag (230Bh bit 7) follows the 40-bit range");
        Check(expectedOverflow, "multiply-sum: the run leaves the 40-bit range (so the flag is tested)");

        // the reset takes effect on the next product: the sum restarts from zero and the overflow flag clears
        m.WriteControl(2);
        Check(m.ReadOverflow() == 0, "MCNT bit 1 clears the overflow flag");
        SetA(m, 5); SetB(m, 5);
        Check(Sum40(m) == 25 && m.ReadOverflow() == 0, "after the reset the sum restarts: 5 x 5 gives 25");
    }

    static void BitReader()
    {
        var rom = new byte[64];
        for (int i = 0; i < rom.Length; i++) rom[i] = (byte)(i * 37 + 11);
        var r = new SnesSa1BitReader();

        r.WriteControl(0x00);
        Check(!r.AutoIncrement && r.BitPosition == 0, "VBD: bit 7 clear is fixed mode; the position starts at 0");

        r.WriteControl(0x80 | 0x00);
        Check(r.AutoIncrement, "VBD: bit 7 set is auto-increment");

        r.WriteControl(0x00);
        r.Kick(0);
        int word0 = rom[0] | rom[1] << 8;
        Check(r.Window(rom) == word0, $"window at bit 0 is the little-endian word at ROM offset 0 ({r.Window(rom):X4})");

        r.Kick(2);
        Check(r.BitPosition == 16 && r.Window(rom) == (rom[2] | rom[3] << 8), "VDA 2 is bit 16; the window is the word at ROM offset 2");

        r.Kick(0);
        r.WriteControl(0x04);
        r.Advance();
        int dword0 = rom[0] | rom[1] << 8 | rom[2] << 16 | rom[3] << 24;
        Check(r.BitPosition == 4 && r.Window(rom) == (dword0 >> 4 & 0xFFFF), $"a 4-bit advance moves the window to bit 4 ({r.Window(rom):X4})");

        int[] codes = [0, 1, 8, 15];
        int[] steps = [16, 1, 8, 15];
        bool stepsOk = true;
        for (int k = 0; k < codes.Length; k++)
        {
            r.WriteControl((byte)codes[k]);
            r.Kick(0);
            r.Advance();
            stepsOk &= r.BitPosition == steps[k];
        }
        Check(stepsOk, "the advance is the data length: 0 is 16 bits, 1-15 are their own bits");

        r.WriteControl(0x0F);
        r.Kick(0x1000000 + 5);
        Check(r.BitPosition == 40, "VDA is 24 bits: the ROM address 1000005h is 5");

        r.WriteControl(0x00);
        r.Kick((uint)rom.Length);
        ushort past = r.Window(rom);
        Check(past == 0, "a window past the end of the ROM reads as zero without an exception");
    }
}
