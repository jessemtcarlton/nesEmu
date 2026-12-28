using GbaCore;

/// <summary>
/// gbatest's BIOS part: the built-in BIOS's functions called through a real SWI instruction (synthetic ROM, code in IWRAM),
/// checked against the GBATEK formulas, and the decompressors against compressors written here (round trips). With
/// <c>--bios &lt;file&gt;</c> the same calls also run on the user's BIOS image (black box: only the results are compared, the
/// image is never read or printed) and every difference is listed.
/// </summary>
static partial class GbaTest
{
    /// <summary>A minimal cartridge: header fixed byte, an ARM branch to an idle loop at 0xC0.</summary>
    internal static byte[] SyntheticRom(string? idString = null, int size = 0x1000)
    {
        var rom = new byte[size];
        BitConverter.GetBytes(0xEA00002Eu).CopyTo(rom, 0);      // B 0xC0
        "TEST"u8.CopyTo(rom.AsSpan(0xAC));
        rom[0xB2] = 0x96;
        BitConverter.GetBytes(0xEAFFFFFEu).CopyTo(rom, 0xC0);   // B .
        if (idString != null) System.Text.Encoding.ASCII.GetBytes(idString).CopyTo(rom, 0x200);
        return rom;
    }

    sealed record SwiResult(uint R0, uint R1, uint R2, uint R3, long Cycles, bool Done);

    /// <summary>Executes SWI <paramref name="n"/> (ARM) from IWRAM with the given registers; returns when it has returned.</summary>
    static SwiResult CallSwi(Gba g, int n, uint r0, uint r1 = 0, uint r2 = 0, uint r3 = 0, uint code = 0x03007000)
    {
        g.Write32(code, 0xEF000000 | (uint)n << 16, false);
        g.Write32(code + 4, 0xEAFFFFFE, false); // B .
        var c = g.Cpu;
        c.T = false;
        c.R[0] = r0; c.R[1] = r1; c.R[2] = r2; c.R[3] = r3;
        c.Jump(code);
        long start = g.Cycles;
        bool done = false;
        for (int i = 0; i < 20_000_000 && !done; i++)
        {
            g.StepInstruction();
            done = c.NextPc == code + 4 && c.Mode == Arm7.ModeSys;
        }
        return new SwiResult(c.R[0], c.R[1], c.R[2], c.R[3], g.Cycles - start, done);
    }

    static Gba NewBiosGba(byte[]? bios, byte[] plain)
    {
        var g = NewBiosGba(bios);
        WriteBytes(g, 0x02010000, Lz77Compress(plain));
        WriteBytes(g, 0x02018000, HuffCompress4(plain));
        WriteBytes(g, 0x0201C000, RlCompress(plain));
        WriteBytes(g, 0x02030000, Diff16Filter(plain));
        WriteBytes(g, 0x0201FF00, [0xB8, 0x0B, 1, 4, 1, 0, 0, 0]);
        return g;
    }

    /// <summary>Calls long BIOS functions with a timer interrupt due every 1024 cycles and counts the interrupts the game's handler
    /// saw before each call returned (none: the function keeps interrupts off).</summary>
    static List<(string Name, int Count)> IrqsDuringSwis(Gba g)
    {
        uint[] handler = [0xE3A00403, 0xE2800C61, 0xE5901000, 0xE2811001, 0xE5801000, 0xE3A00301, 0xE2800C02, 0xE3A01008, 0xE1C010B2, 0xE12FFF1E];
        for (int i = 0; i < handler.Length; i++) g.Write32(0x03006000 + (uint)i * 4, handler[i], false);
        g.Write32(0x03007FFC, 0x03006000, false);
        var list = new List<(string, int)>();
        void Run(string name, int swi, uint r0, uint r1, uint r2)
        {
            g.Write32(0x03006100, 0, false);
            g.Write16(0x04000208, 0, false);
            g.Write32(0x04000100, 0x00C0FC00, false);
            g.Write16(0x04000200, 8, false);
            g.Write16(0x04000202, 0xFFFF, false);
            g.Write16(0x04000208, 1, false);
            CallSwi(g, swi, r0, r1, r2);
            g.Write16(0x04000208, 0, false);
            g.Write32(0x04000100, 0, false);
            list.Add((name, (int)g.Read32(0x03006100, false)));
        }
        Run("CpuSet", 0x0B, 0x02000000, 0x02020000, 0x2000 | 1u << 26);
        Run("CpuFastSet", 0x0C, 0x02000000, 0x02020000, 0x2000);
        Run("LZ77", 0x11, 0x02010000, 0x02020000, 0);
        Run("LZ77vram", 0x12, 0x02010000, 0x06000000, 0);
        Run("Huffman", 0x13, 0x02018000, 0x02020000, 0);
        Run("RL", 0x14, 0x0201C000, 0x02020000, 0);
        Run("Diff16", 0x18, 0x02030000, 0x02020000, 0);
        Run("BitUnPack", 0x10, 0x02000000, 0x02020000, 0x0201FF00);
        Run("BgAffineSet", 0x0E, 0x02000000, 0x02020000, 200);
        Run("ObjAffineSet", 0x0F, 0x02000000, 0x02020000, 200);
        Run("Div", 0x06, 0x7FFFFFFF, 3, 0);
        Run("Sqrt", 0x08, 0xFFFFFFF0, 0, 0);
        Run("Checksum", 0x0D, 0, 0, 0);
        return list;
    }

    static Gba NewBiosGba(byte[]? bios)
    {
        var g = new Gba { RtcStartTime = 1700000000 };
        g.Apu.DiscardOutput = true;
        g.Load(SyntheticRom(), bios);
        return g;
    }

    static void WriteBytes(Gba g, uint a, ReadOnlySpan<byte> d) { for (int i = 0; i < d.Length; i++) g.PokeByte(a + (uint)i, d[i]); }
    static byte[] ReadBytes(Gba g, uint a, int n) { var r = new byte[n]; for (int i = 0; i < n; i++) r[i] = g.PeekByte(a + (uint)i); return r; }

    static int _biosFail;
    static void BiosCheck(bool ok, string what)
    {
        if (!ok) { _biosFail++; Console.WriteLine($"   FAIL {what}"); }
    }

    static int RunBios(string? userBios, bool verbose)
    {
        _biosFail = 0;
        var g = NewBiosGba(null);
        var rng = new Random(1234);

        // Div / DivArm (GBATEK: -1234 / 10 = -123 rem -4, abs 123)
        var d = CallSwi(g, 6, unchecked((uint)-1234), 10);
        BiosCheck(d.Done && (int)d.R0 == -123 && (int)d.R1 == -4 && d.R3 == 123, $"Div -1234/10 = {(int)d.R0},{(int)d.R1},{d.R3}");
        int divOk = 0;
        for (int i = 0; i < 200; i++)
        {
            int a = rng.Next(int.MinValue, int.MaxValue), b = rng.Next(-70000, 70000);
            if (b == 0) b = 7;
            var r = CallSwi(g, i % 2 == 0 ? 6 : 7, (uint)(i % 2 == 0 ? a : b), (uint)(i % 2 == 0 ? b : a));
            if ((int)r.R0 == a / b && (int)r.R1 == a % b && r.R3 == (uint)Math.Abs((long)a / b)) divOk++;
        }
        BiosCheck(divOk == 200, $"Div/DivArm random: {divOk}/200");

        // Sqrt
        int sqOk = 0;
        for (int i = 0; i < 300; i++)
        {
            uint v = i < 20 ? (uint)i : (uint)rng.NextInt64(0, 0x100000000);
            var r = CallSwi(g, 8, v);
            if (r.R0 == (uint)Math.Floor(Math.Sqrt(v))) sqOk++;
        }
        BiosCheck(sqOk == 300, $"Sqrt: {sqOk}/300 = floor(sqrt(x))");

        // ArcTan2 against the formula (0x4000 = 90 degrees), within 1 unit
        int atOk = 0;
        for (int i = 0; i < 100; i++)
        {
            short x = (short)rng.Next(-16384, 16384), y = (short)rng.Next(-16384, 16384);
            var r = CallSwi(g, 10, (uint)x, (uint)y);
            double want = Math.Atan2(y, x); if (want < 0) want += 2 * Math.PI;
            int w = (int)Math.Round(want / (2 * Math.PI) * 65536) & 0xFFFF;
            int diff = Math.Abs((int)(r.R0 & 0xFFFF) - w); diff = Math.Min(diff, 65536 - diff);
            if (diff <= 1) atOk++;
        }
        BiosCheck(atOk == 100, $"ArcTan2: {atOk}/100 within 1/65536 turn");

        // CpuSet / CpuFastSet copy and fill; refusal of a BIOS source
        var src = new byte[256]; rng.NextBytes(src);
        WriteBytes(g, 0x02000000, src);
        CallSwi(g, 0x0B, 0x02000000, 0x02001000, 64 | 1u << 26);
        BiosCheck(ReadBytes(g, 0x02001000, 256).SequenceEqual(src), "CpuSet 32-bit copy");
        CallSwi(g, 0x0B, 0x02000000, 0x02002000, 128);
        BiosCheck(ReadBytes(g, 0x02002000, 256).SequenceEqual(src), "CpuSet 16-bit copy");
        CallSwi(g, 0x0B, 0x02000000, 0x02003000, 64 | 1u << 24 | 1u << 26);
        BiosCheck(Enumerable.Range(0, 64).All(i => g.Read32(0x02003000 + (uint)i * 4, false) == g.Read32(0x02000000, false)), "CpuSet 32-bit fill");
        CallSwi(g, 0x0C, 0x02000000, 0x02004000, 60);
        BiosCheck(ReadBytes(g, 0x02004000, 256).SequenceEqual(src), "CpuFastSet copy (60 words rounded up to 64)");
        WriteBytes(g, 0x02005000, new byte[64]);
        CallSwi(g, 0x0B, 0x00000100, 0x02005000, 16 | 1u << 26);
        BiosCheck(ReadBytes(g, 0x02005000, 64).All(b => b == 0), "CpuSet from the BIOS area does nothing");

        // decompression round trips with our own compressors
        var plain = new byte[3000];
        for (int i = 0; i < plain.Length; i++) plain[i] = (byte)(i % 37 < 20 ? i / 50 : rng.Next(8));
        void RoundTrip(string name, byte[] packed, int swi, int len, uint dst)
        {
            WriteBytes(g, 0x02010000, packed);
            CallSwi(g, swi, 0x02010000, dst);
            BiosCheck(ReadBytes(g, dst, len).SequenceEqual(plain.AsSpan(0, len).ToArray()), $"{name} round trip ({packed.Length} bytes packed)");
        }
        RoundTrip("LZ77 (WRAM)", Lz77Compress(plain), 0x11, plain.Length, 0x02020000);
        RoundTrip("LZ77 (VRAM)", Lz77Compress(plain), 0x12, plain.Length, 0x06000000);
        RoundTrip("RL (WRAM)", RlCompress(plain), 0x14, plain.Length, 0x02021000);
        RoundTrip("RL (VRAM)", RlCompress(plain), 0x15, plain.Length, 0x06002000);
        RoundTrip("Diff8 (WRAM)", Diff8Filter(plain), 0x16, plain.Length, 0x02022000);
        RoundTrip("Diff16", Diff16Filter(plain), 0x18, plain.Length, 0x02023000);
        var nib = new byte[2048];
        for (int i = 0; i < nib.Length; i++) nib[i] = (byte)(rng.Next(3) == 0 ? rng.Next(256) : 0x11 * rng.Next(4));
        WriteBytes(g, 0x02010000, HuffCompress4(nib));
        CallSwi(g, 0x13, 0x02010000, 0x02024000);
        BiosCheck(ReadBytes(g, 0x02024000, nib.Length).SequenceEqual(nib), "Huffman (4-bit) round trip");

        // BitUnPack 1 bit -> 4 bits with offset 2 for non-zero units
        WriteBytes(g, 0x02010000, [0b10100101, 0xFF]);
        WriteBytes(g, 0x02010100, [2, 0, 1, 4, 2, 0, 0, 0]);
        CallSwi(g, 0x10, 0x02010000, 0x02025000, 0x02010100);
        BiosCheck(g.Read32(0x02025000, false) == 0x30300303u && g.Read32(0x02025004, false) == 0x33333333u,
            $"BitUnPack 1->4 bits: {g.Read32(0x02025000, false):X8} {g.Read32(0x02025004, false):X8}");

        // ObjAffineSet / BgAffineSet: scale 1.0, angle 0 gives the identity; angle 90 degrees a rotation
        WriteBytes(g, 0x02010000, [0x00, 0x01, 0x00, 0x01, 0x00, 0x40, 0, 0]);
        CallSwi(g, 0x0F, 0x02010000, 0x02026000, 1, 2);
        var aff = ReadBytes(g, 0x02026000, 8);
        BiosCheck(BitConverter.ToInt16(aff, 0) == 0 && BitConverter.ToInt16(aff, 2) == -256 && BitConverter.ToInt16(aff, 4) == 256 && BitConverter.ToInt16(aff, 6) == 0,
            $"ObjAffineSet 90 degrees: {BitConverter.ToInt16(aff, 0)},{BitConverter.ToInt16(aff, 2)},{BitConverter.ToInt16(aff, 4)},{BitConverter.ToInt16(aff, 6)}");
        var bgSrc = new byte[20];
        BitConverter.GetBytes(100 << 8).CopyTo(bgSrc, 0); BitConverter.GetBytes(50 << 8).CopyTo(bgSrc, 4);
        BitConverter.GetBytes((short)120).CopyTo(bgSrc, 8); BitConverter.GetBytes((short)80).CopyTo(bgSrc, 10);
        BitConverter.GetBytes((short)0x100).CopyTo(bgSrc, 12); BitConverter.GetBytes((short)0x100).CopyTo(bgSrc, 14);
        WriteBytes(g, 0x02010000, bgSrc);
        CallSwi(g, 0x0E, 0x02010000, 0x02027000, 1);
        BiosCheck(g.Read16(0x02027000, false) == 0x100 && (int)g.Read32(0x02027008, false) == (100 - 120) << 8 && (int)g.Read32(0x0202700C, false) == (50 - 80) << 8,
            "BgAffineSet identity: start = centre - display centre");

        // GetBiosChecksum, MidiKey2Freq, RegisterRamReset
        BiosCheck(CallSwi(g, 0x0D, 0).R0 == 0xBAAE187F, "GetBiosChecksum = BAAE187Fh");
        WriteBytes(g, 0x02010000, [0, 0, 0, 0, 0x00, 0x00, 0x20, 0x00]); // freq 0x200000
        var mk = CallSwi(g, 0x1F, 0x02010000, 60, 0);
        uint mkWant = (uint)(0x200000 / Math.Pow(2, (180 - 60) / 12.0));
        BiosCheck(Math.Abs((long)mk.R0 - mkWant) <= 1, $"MidiKey2Freq(key 60) = {mk.R0} (formula {mkWant})");
        g.Write32(0x02030000, 0x12345678, false);
        CallSwi(g, 0x01, 0x01);
        BiosCheck(g.Read32(0x02030000, false) == 0 && (g.Read16(0x04000000, false) & 0x80) != 0, "RegisterRamReset clears EWRAM and forces blank");

        if (userBios != null) RunBiosAb(userBios, verbose);
        Console.WriteLine($"BIOS functions: {(_biosFail == 0 ? "all passed" : _biosFail + " FAILED")}");
        return _biosFail;
    }

    // ---------------------------------------------------------------- A/B against the user's BIOS (black box)

    static void RunBiosAb(string path, bool verbose)
    {
        byte[] img = File.ReadAllBytes(path);
        if (img.Length != GbaBios.Size) { Console.WriteLine($"   {path}: not a 16 KiB BIOS image"); return; }
        var a = NewBiosGba(null);
        var b = NewBiosGba(img);
        var rng = new Random(99);
        int calls = 0, valueDiff = 0, regDiff = 0;
        var regNotes = new List<string>();
        var notes = new List<string>();
        long cyclesA = 0, cyclesB = 0;
        var perName = new Dictionary<string, (long A, long B, int N, int Diff)>();
        void Cmp(string name, int swi, uint r0, uint r1 = 0, uint r2 = 0, uint r3 = 0xA5A50000, uint memAt = 0, int memLen = 0)
        {
            var ra = CallSwi(a, swi, r0, r1, r2, r3);
            var rb = CallSwi(b, swi, r0, r1, r2, r3);
            calls++;
            cyclesA += ra.Cycles; cyclesB += rb.Cycles;
            // the documented results: r0 (and r1, r3 for Div), or the memory written; other registers are scratch
            bool same = ra.Done == rb.Done && (memLen > 0 ? ReadBytes(a, memAt, memLen).SequenceEqual(ReadBytes(b, memAt, memLen))
                : ra.R0 == rb.R0 && (swi != 6 || (ra.R1 == rb.R1 && ra.R3 == rb.R3)));
            // r2 / r3 on return (games may read what the functions leave)
            if (swi != 0x1F && (ra.R2 != rb.R2 || (swi != 8 && swi != 9 && ra.R3 != rb.R3) || (swi == 8 && ra.R1 != rb.R1)))
            {
                regDiff++;
                if (regNotes.Count(x => x.StartsWith(name + " r2", StringComparison.Ordinal)) < 2)
                    regNotes.Add($"{name} r2/r3: built-in {ra.R2:X8} {ra.R3:X8} / original {rb.R2:X8} {rb.R3:X8} (r3 in {r3:X})");
            }
            // memory functions leave r0 / r1 at the end of the source / destination (games use that)
            if (memLen > 0 && (ra.R0 != rb.R0 || ra.R1 != rb.R1))
            {
                regDiff++;
                regNotes.Add($"{name}: built-in r0 {ra.R0:X8} r1 {ra.R1:X8} / original r0 {rb.R0:X8} r1 {rb.R1:X8}");
            }
            var pn = perName.GetValueOrDefault(name);
            perName[name] = (pn.A + ra.Cycles, pn.B + rb.Cycles, pn.N + 1, pn.Diff + (same ? 0 : 1));
            if (!same)
            {
                valueDiff++;
                if (verbose || notes.Count(s => s.StartsWith(name, StringComparison.Ordinal)) < 3)
                    notes.Add(memLen > 0
                        ? $"{name}({r0:X},{r1:X},{r2:X}): built-in {Convert.ToHexString(ReadBytes(a, memAt, Math.Min(memLen, 16)))} / original {Convert.ToHexString(ReadBytes(b, memAt, Math.Min(memLen, 16)))}"
                        : $"{name}({r0:X},{r1:X},{r2:X}): built-in r0 {ra.R0:X8} r1 {ra.R1:X8} r3 {ra.R3:X8} / original r0 {rb.R0:X8} r1 {rb.R1:X8} r3 {rb.R3:X8}");
            }
        }
        for (int i = 0; i < 50; i++) { int x = rng.Next(), y = rng.Next(-1000, 1000); if (y == 0) y = 3; Cmp("Div", 6, (uint)x, (uint)y); }
        for (int i = 0; i < 50; i++) Cmp("Sqrt", 8, (uint)rng.NextInt64(0, 0x100000000));
        for (int i = 0; i < 100; i++) Cmp("ArcTan", 9, (uint)(short)rng.Next(-0x4000, 0x4000));
        for (int i = 0; i < 100; i++) Cmp("ArcTan2", 10, (uint)(short)rng.Next(-0x4000, 0x4000), (uint)(short)rng.Next(-0x4000, 0x4000));
        for (int i = 0; i < 20; i++)
        {
            var s = new byte[8];
            BitConverter.GetBytes((short)rng.Next(0x40, 0x400)).CopyTo(s, 0); BitConverter.GetBytes((short)rng.Next(0x40, 0x400)).CopyTo(s, 2);
            BitConverter.GetBytes((ushort)rng.Next(0, 0x10000)).CopyTo(s, 4);
            WriteBytes(a, 0x02010000, s); WriteBytes(b, 0x02010000, s);
            Cmp("ObjAffineSet", 0x0F, 0x02010000, 0x02026000, 1, 2, 0x02026000, 8);
        }
        for (int i = 0; i < 20; i++)
        {
            var s = new byte[8];
            BitConverter.GetBytes(rng.Next(0x1000, 0x10000000)).CopyTo(s, 4);
            WriteBytes(a, 0x02010000, s); WriteBytes(b, 0x02010000, s);
            Cmp("MidiKey2Freq", 0x1F, 0x02010000, (uint)rng.Next(0, 128), (uint)rng.Next(0, 256));
        }
        var plain = new byte[2000];
        for (int i = 0; i < plain.Length; i++) plain[i] = (byte)(i % 29 < 10 ? i / 40 : rng.Next(6));
        foreach (var (name, packed, swi, dst) in new (string, byte[], int, uint)[]
        {
            ("LZ77", Lz77Compress(plain), 0x11, 0x02020000), ("LZ77vram", Lz77Compress(plain), 0x12, 0x06000000),
            ("RL", RlCompress(plain), 0x14, 0x02021000), ("Diff8", Diff8Filter(plain), 0x16, 0x02022000),
            ("Diff16", Diff16Filter(plain), 0x18, 0x02023000), ("Huffman", HuffCompress4(plain), 0x13, 0x02024000),
        })
        {
            WriteBytes(a, 0x02010000, packed); WriteBytes(b, 0x02010000, packed);
            Cmp(name, swi, 0x02010000, dst, 0, 0xA5A50000, dst, plain.Length);
        }
        var cs = new byte[512]; rng.NextBytes(cs);
        WriteBytes(a, 0x02000000, cs); WriteBytes(b, 0x02000000, cs);
        Cmp("CpuSet", 0x0B, 0x02000000, 0x02001000, 128 | 1u << 26, 0xA5A50000, 0x02001000, 512);
        Cmp("CpuFastSet", 0x0C, 0x02000000, 0x02002000, 128, 0xA5A50000, 0x02002000, 512);
        Cmp("CpuSet16", 0x0B, 0x02000001, 0x02004003, 77, 0xA5A50000, 0x02004000, 160);
        Cmp("CpuSet32odd", 0x0B, 0x02000003, 0x02004802, 20 | 1u << 26, 0xA5A50000, 0x02004800, 88);
        Cmp("CpuSetFill32odd", 0x0B, 0x02000005, 0x02004902, 6 | 1u << 26 | 1u << 24, 0xA5A50000, 0x02004900, 32);
        Cmp("CpuFastSetOdd", 0x0C, 0x02000006, 0x02004A03, 8, 0xA5A50000, 0x02004A00, 40);
        Cmp("CpuSetFill", 0x0B, 0x02000000, 0x02005000, 50 | 1u << 26 | 1u << 24, 0xA5A50000, 0x02005000, 200);
        Cmp("CpuSetFill16", 0x0B, 0x02000002, 0x02005400, 33 | 1u << 24, 0xA5A50000, 0x02005400, 70);
        Cmp("CpuFastSet13", 0x0C, 0x02000000, 0x02006000, 13, 0xA5A50000, 0x02006000, 64);
        Cmp("CpuFastSetFill", 0x0C, 0x02000004, 0x02006400, 20 | 1u << 24, 0xA5A50000, 0x02006400, 96);
        var bgs = new byte[40];
        for (int i = 0; i < 2; i++)
        {
            BitConverter.GetBytes(rng.Next(0, 0x10000)).CopyTo(bgs, i * 20); BitConverter.GetBytes(rng.Next(0, 0x10000)).CopyTo(bgs, i * 20 + 4);
            BitConverter.GetBytes((short)rng.Next(0, 240)).CopyTo(bgs, i * 20 + 8); BitConverter.GetBytes((short)rng.Next(0, 160)).CopyTo(bgs, i * 20 + 10);
            BitConverter.GetBytes((short)rng.Next(0x80, 0x200)).CopyTo(bgs, i * 20 + 12); BitConverter.GetBytes((short)rng.Next(0x80, 0x200)).CopyTo(bgs, i * 20 + 14);
            BitConverter.GetBytes((ushort)rng.Next(0, 0x10000)).CopyTo(bgs, i * 20 + 16);
        }
        WriteBytes(a, 0x02010000, bgs); WriteBytes(b, 0x02010000, bgs);
        Cmp("BgAffineSet", 0x0E, 0x02010000, 0x02007000, 2, 0xA5A50000, 0x02007000, 32);
        WriteBytes(a, 0x02010100, [8, 0, 1, 4, 3, 0, 0, 0]); WriteBytes(b, 0x02010100, [8, 0, 1, 4, 3, 0, 0, 0]);
        Cmp("BitUnPack", 0x10, 0x02000000, 0x02007400, 0x02010100, 0xA5A50000, 0x02007400, 32);
        // decompression from the BIOS region (Super Mario Advance 3 does it), unused memory, addresses whose bits 25-27 are clear
        // and a source whose end wraps (Riviera - The Promised Land): refused
        foreach (int fn in new[] { 0x10, 0x11, 0x12, 0x13, 0x14, 0x15, 0x16, 0x17, 0x18 })
            foreach (uint at in new uint[] { 0, 0x1C0, 0x3FFC, 0x4000, 0x01000000, 0x10000000, 0xF0000000 })
                Cmp($"FromBios{fn:X2}", fn, at, 0x02007800, fn == 0x10 ? 0x02010100u : 0, 0xA5A50000, 0x02007800, 64);
        foreach (int fn in new[] { 0x10, 0x11, 0x12, 0x14, 0x15, 0x16, 0x17, 0x18 })
            Cmp($"FromEnd{fn:X2}", fn, 0xFFFFFFFF, 0x02007800, fn == 0x10 ? 0x02010100u : 0, 0xA5A50000, 0x02007800, 64);
        Cmp("CpuSetBios", 0x0B, 0x00000100, 0x02003000, 16 | 1u << 26, 0xA5A50000, 0x02003000, 64);
        Cmp("GetBiosChecksum", 0x0D, 0);
        Console.WriteLine($"   A/B against the original BIOS: {calls} calls, {valueDiff} with different results; cycles built-in {cyclesA}, original {cyclesB}");
        foreach (var (n, v) in perName)
            Console.WriteLine($"      {n,-16} {v.N,4} calls, {v.Diff,4} differ; cycles per call built-in {v.A / v.N,6}, original {v.B / v.N,6}");
        // RegisterRamReset: the registers it leaves (called from memory it does not clear)
        foreach (uint flags in new uint[] { 0x00, 0x01, 0x04, 0x08, 0x10, 0x20, 0x40, 0x80, 0x02, 0x03, 0x1D, 0xE0 })
        {
            uint at = (flags & 2) != 0 ? 0x02030000u : 0x03007000u;
            if ((flags & 3) == 3) at = 0x0E000000; // never happens: skip below
            if ((flags & 3) == 3) continue;
            var ra = CallSwi(a, 1, flags, 0x11111111, 0x22222222, 0x33333333, at);
            var rb = CallSwi(b, 1, flags, 0x11111111, 0x22222222, 0x33333333, at);
            calls++;
            if (ra.R0 != rb.R0 || ra.R1 != rb.R1 || ra.R3 != rb.R3 || ra.Done != rb.Done)
            {
                regDiff++;
                regNotes.Add($"RegisterRamReset({flags:X2}): built-in r0 {ra.R0:X8} r1 {ra.R1:X8} r3 {ra.R3:X8} / original r0 {rb.R0:X8} r1 {rb.R1:X8} r2 {rb.R2:X8} r3 {rb.R3:X8}{(rb.Done ? "" : " (did not return)")}");
            }
        }
        Console.WriteLine($"   registers left by the functions (r0 / r1 end pointers, r2, r3): {(regDiff == 0 ? "all the same" : regDiff + " differ")}");
        // interrupts during the functions: a timer IRQ every 1024 cycles, counted by a handler in IWRAM
        var ia = IrqsDuringSwis(NewBiosGba(null, plain));
        var ib = IrqsDuringSwis(NewBiosGba(img, plain));
        Console.WriteLine("   timer IRQs taken during a call (built-in / original): " + string.Join(", ", ia.Select((x, i) => $"{x.Name} {x.Count}/{ib[i].Count}")));
        foreach (var (x, y) in ia.Zip(ib))
            if ((x.Count == 0) != (y.Count == 0)) { valueDiff++; notes.Add($"{x.Name}: IRQs during the call built-in {x.Count}, original {y.Count}"); }
        foreach (var n in notes) Console.WriteLine("      " + n);
        foreach (var n in regNotes) Console.WriteLine("      " + n);
    }

    // ---------------------------------------------------------------- our compressors (GBATEK "BIOS Decompression Functions")

    static byte[] Header(int type, int size) => BitConverter.GetBytes((uint)(type << 4 | size << 8));

    internal static byte[] Lz77Compress(byte[] d)
    {
        var o = new List<byte>(Header(1, d.Length));
        int i = 0;
        while (i < d.Length)
        {
            int flagPos = o.Count; o.Add(0);
            for (int k = 0; k < 8 && i < d.Length; k++)
            {
                int best = 0, bestDisp = 0;
                // distance at least 2, so the VRAM variant (halfword writes) decodes it too
                for (int dist = 2; dist <= Math.Min(4096, i); dist++)
                {
                    int n = 0;
                    while (n < 18 && i + n < d.Length && d[i + n] == d[i + n - dist]) n++;
                    if (n > best) { best = n; bestDisp = dist; if (n == 18) break; }
                }
                if (best >= 3)
                {
                    o[flagPos] |= (byte)(0x80 >> k);
                    int disp = bestDisp - 1;
                    o.Add((byte)((best - 3) << 4 | disp >> 8));
                    o.Add((byte)disp);
                    i += best;
                }
                else o.Add(d[i++]);
            }
        }
        while (o.Count % 4 != 0) o.Add(0);
        return [.. o];
    }

    internal static byte[] RlCompress(byte[] d)
    {
        var o = new List<byte>(Header(3, d.Length));
        int i = 0;
        while (i < d.Length)
        {
            int run = 1;
            while (run < 130 && i + run < d.Length && d[i + run] == d[i]) run++;
            if (run >= 3) { o.Add((byte)(0x80 | (run - 3))); o.Add(d[i]); i += run; continue; }
            int start = i, n = 0;
            while (n < 128 && i < d.Length)
            {
                if (i + 2 < d.Length && d[i] == d[i + 1] && d[i] == d[i + 2]) break;
                i++; n++;
            }
            o.Add((byte)(n - 1));
            for (int k = 0; k < n; k++) o.Add(d[start + k]);
        }
        while (o.Count % 4 != 0) o.Add(0);
        return [.. o];
    }

    internal static byte[] Diff8Filter(byte[] d)
    {
        var o = new List<byte>(BitConverter.GetBytes((uint)(0x81 | d.Length << 8)));
        byte prev = 0;
        foreach (byte b in d) { o.Add((byte)(b - prev)); prev = b; }
        while (o.Count % 4 != 0) o.Add(0);
        return [.. o];
    }

    internal static byte[] Diff16Filter(byte[] d)
    {
        var o = new List<byte>(BitConverter.GetBytes((uint)(0x82 | d.Length << 8)));
        ushort prev = 0;
        for (int i = 0; i + 1 < d.Length; i += 2)
        {
            ushort v = (ushort)(d[i] | d[i + 1] << 8);
            ushort f = (ushort)(v - prev);
            o.Add((byte)f); o.Add((byte)(f >> 8));
            prev = v;
        }
        while (o.Count % 4 != 0) o.Add(0);
        return [.. o];
    }

    sealed class HNode { public int Sym = -1; public HNode? L, R; public long W; }

    /// <summary>Huffman with 4-bit data units (low nibble first): a tree built from the nibble counts, laid out breadth first.</summary>
    internal static byte[] HuffCompress4(byte[] d)
    {
        var count = new long[16];
        foreach (byte b in d) { count[b & 15]++; count[b >> 4]++; }
        var nodes = new List<HNode>();
        for (int s = 0; s < 16; s++) if (count[s] > 0) nodes.Add(new HNode { Sym = s, W = count[s] });
        while (nodes.Count < 2) nodes.Add(new HNode { Sym = nodes.Count == 0 ? 0 : (nodes[0].Sym + 1) & 15, W = 0 });
        while (nodes.Count > 1)
        {
            nodes.Sort((x, y) => x.W.CompareTo(y.W));
            var p = new HNode { L = nodes[0], R = nodes[1], W = nodes[0].W + nodes[1].W };
            nodes.RemoveRange(0, 2);
            nodes.Add(p);
        }
        var root = nodes[0];
        var table = new List<byte> { 0, 0 };            // [0] tree size, [1] root
        var queue = new Queue<(HNode Node, int Index)>();
        queue.Enqueue((root, 1));
        var codes = new string[16];
        void Codes(HNode n, string c) { if (n.Sym >= 0) codes[n.Sym] = c; else { Codes(n.L!, c + "0"); Codes(n.R!, c + "1"); } }
        Codes(root, "");
        while (queue.Count > 0)
        {
            var (n, idx) = queue.Dequeue();
            if (n.Sym >= 0) { table[idx] = (byte)n.Sym; continue; }
            int pair = table.Count;
            table.Add(0); table.Add(0);
            int off = (pair - (idx & ~1) - 2) / 2;
            table[idx] = (byte)(off | (n.L!.Sym >= 0 ? 0x80 : 0) | (n.R!.Sym >= 0 ? 0x40 : 0));
            queue.Enqueue((n.L, pair));
            queue.Enqueue((n.R, pair + 1));
        }
        int treeSize = 1;
        while (treeSize * 2 + 2 < table.Count) treeSize += 2;
        while (table.Count < treeSize * 2 + 2) table.Add(0);
        table[0] = (byte)treeSize;
        var o = new List<byte>(BitConverter.GetBytes((uint)(0x24 | d.Length << 8)));
        o.AddRange(table);
        uint word = 0; int bits = 0;
        void Bit(int b)
        {
            word |= (uint)b << (31 - bits);
            if (++bits == 32) { o.AddRange(BitConverter.GetBytes(word)); word = 0; bits = 0; }
        }
        foreach (byte b in d)
        {
            foreach (char ch in codes[b & 15]) Bit(ch - '0');
            foreach (char ch in codes[b >> 4]) Bit(ch - '0');
        }
        if (bits > 0) o.AddRange(BitConverter.GetBytes(word));
        return [.. o];
    }
}
