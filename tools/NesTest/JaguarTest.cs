using AtariCore;
using NesCore.Systems;

/// <summary>
/// jaguartest [--part risc|video|cart]: the Jaguar core's checks, each built from the Technical Reference Manual's
/// descriptions (docs/cleanroom/JAGUAR.md): the GPU and DSP instruction set (risc), the Object Processor and the colour
/// conversions (video), the program file formats (cart).
/// </summary>
static class JaguarTest
{
    static int _checks, _failed;

    public static int Run(string[] a)
    {
        string part = "all";
        for (int i = 1; i < a.Length; i++) if (a[i] == "--part") part = a[++i];
        _checks = _failed = 0;
        if (part is "all" or "risc") Risc();
        if (part is "all" or "video") Video();
        if (part is "all" or "cart") Cart();
        if (part is "all" or "core") Core(a.Contains("--write-fixtures"));
        if (part is "all" or "bus") { Bus(); Scoreboard(); }
        Console.WriteLine($"jaguartest: {_checks - _failed}/{_checks} checks passed");
        return _failed == 0 ? 0 : 1;
    }

    static void Check(string name, bool ok, string detail = "")
    {
        _checks++;
        if (ok) return;
        _failed++;
        Console.WriteLine($"  FAIL {name} {detail}");
    }

    static void Eq(string name, uint got, uint want) => Check(name, got == want, $"got {got:X8} want {want:X8}");

    // ---------------------------------------------------------------- the RISC processors

    static ushort Op(int n, int s, int d) => (ushort)(n << 10 | (s & 31) << 5 | (d & 31));

    /// <summary>A machine with the program in the processor's RAM, its registers set, run for the program's instructions.</summary>
    sealed class Rig : IDisposable
    {
        public void Dispose() => J.Dispose();

        public readonly Jaguar J = new();
        public readonly JaguarRisc Cpu;

        public Rig(bool dsp)
        {
            J.MemoryConfigured = true;
            Cpu = dsp ? J.Dsp : J.Gpu;
            Cpu.PowerOn();
        }

        public uint Base => Cpu.IsDsp ? 0xF1B000u : 0xF03000u;

        public void Load(params ushort[] words)
        {
            for (int i = 0; i < words.Length; i++)
            {
                ref uint l = ref Cpu.Ram[i >> 1];
                l = (i & 1) == 0 ? (l & 0xFFFF) | (uint)words[i] << 16 : (l & 0xFFFF0000) | words[i];
            }
            Cpu.Pc = Base;
        }

        public void Steps(int n) { for (int i = 0; i < n; i++) Cpu.Step(); }

        public uint this[int r] { get => Cpu.R[r]; set => Cpu.R[r] = value; }
    }

    /// <summary>One instruction on r1 (source) and r2 (destination); returns the rig after it ran.</summary>
    static Rig One(int op, uint src, uint dst, bool dsp = false, int s = 1, uint carry = 0)
    {
        var g = new Rig(dsp);
        g[1] = src;
        g[2] = dst;
        g.Cpu.C = carry;
        g.Load(Op(op, s, 2));
        g.Steps(1);
        return g;
    }

    static void Risc()
    {
        // arithmetic: the destination is the second operand
        var g = One(0, 5, 7); Eq("ADD", g[2], 12); Eq("ADD C", g.Cpu.C, 0);
        g = One(0, 1, 0xFFFFFFFF); Eq("ADD wrap", g[2], 0); Eq("ADD carry", g.Cpu.C, 1); Eq("ADD Z", g.Cpu.Z, 1);
        g = One(1, 2, 1, carry: 1); Eq("ADDC", g[2], 4);
        g = One(2, 0, 1, s: 0); Eq("ADDQ 32", g[2], 33);
        g = One(2, 0, 10, s: 5); Eq("ADDQ 5", g[2], 15);
        g = One(3, 0, 0xFFFFFFFF, s: 1); Eq("ADDQT", g[2], 0); Eq("ADDQT keeps Z", g.Cpu.Z, 0);
        g = One(4, 5, 3); Eq("SUB", g[2], 0xFFFFFFFE); Eq("SUB borrow", g.Cpu.C, 1); Eq("SUB N", g.Cpu.N, 1);
        g = One(5, 1, 5, carry: 1); Eq("SUBC", g[2], 3);
        g = One(6, 0, 40, s: 0); Eq("SUBQ 32", g[2], 8);
        g = One(7, 0, 0, s: 1); Eq("SUBQT", g[2], 0xFFFFFFFF); Eq("SUBQT flags", g.Cpu.N, 0);
        g = One(8, 0, 5); Eq("NEG", g[2], 0xFFFFFFFB);
        g = One(9, 0xF0F0, 0xFF00); Eq("AND", g[2], 0xF000);
        g = One(10, 0xF0F0, 0xFF00); Eq("OR", g[2], 0xFFF0);
        g = One(11, 0xF0F0, 0xFF00); Eq("XOR", g[2], 0x0FF0);
        g = One(12, 0, 0x0F0F0F0F); Eq("NOT", g[2], 0xF0F0F0F0);
        g = One(13, 0, 8, s: 3); Eq("BTST set", g.Cpu.Z, 0);
        g = One(13, 0, 8, s: 2); Eq("BTST clear", g.Cpu.Z, 1);
        g = One(14, 0, 0, s: 31); Eq("BSET", g[2], 0x80000000);
        g = One(15, 0, 0xFF, s: 0); Eq("BCLR", g[2], 0xFE);
        g = One(16, 0x10003, 0x20004); Eq("MULT low words", g[2], 12);
        g = One(16, 0xFFFF, 0xFFFF); Eq("MULT unsigned", g[2], 0xFFFE0001);
        g = One(17, 0xFFFE, 3); Eq("IMULT signed", g[2], unchecked((uint)-6));
        // IMULTN then IMACN then RESMAC: 2*3 + 4*5
        g = new Rig(false);
        g[1] = 2; g[2] = 3; g[3] = 4; g[4] = 5;
        g.Load(Op(18, 1, 2), Op(20, 3, 4), Op(19, 0, 5));
        g.Steps(3);
        Eq("IMACN / RESMAC", g[5], 26);
        g = One(21, 7, 100); Eq("DIV", g[2], 14); Eq("DIV remainder", g.Cpu.Remain, 2);
        g = new Rig(false);
        g.Cpu.WriteRegister(0xF0211C, 1); // DIV_OFFSET: 16.16 dividend
        g[1] = 2; g[2] = 3;
        g.Load(Op(21, 1, 2));
        g.Steps(1);
        Eq("DIV offset", g[2], 0x18000);
        g = One(22, 0, unchecked((uint)-5)); Eq("ABS", g[2], 5); Eq("ABS C = sign", g.Cpu.C, 1);
        // shifts: SH right for a positive count, left for a negative one
        g = One(23, 4, 0x80); Eq("SH right", g[2], 8);
        g = One(23, unchecked((uint)-4), 0x80); Eq("SH left", g[2], 0x800);
        g = One(24, 0, 1, s: 32 - 4); Eq("SHLQ 4", g[2], 16);
        g = One(25, 0, 0x100, s: 4); Eq("SHRQ 4", g[2], 0x10);
        g = One(26, 4, 0x80000000); Eq("SHA", g[2], 0xF8000000);
        g = One(27, 0, 0x80000000, s: 4); Eq("SHARQ", g[2], 0xF8000000);
        g = One(28, 8, 0x12345678); Eq("ROR", g[2], 0x78123456);
        g = One(29, 0, 0x12345678, s: 4); Eq("RORQ", g[2], 0x81234567);
        g = One(30, 9, 9); Eq("CMP equal", g.Cpu.Z, 1); Eq("CMP keeps", g[2], 9);
        g = One(31, 0, 0xFFFFFFFF, s: 31); Eq("CMPQ -1", g.Cpu.Z, 1);
        g = One(32, 0, 300); Eq("SAT8 high", g[2], 255);
        g = One(32, 0, unchecked((uint)-5)); Eq("SAT8 low", g[2], 0);
        g = One(33, 0, 70000); Eq("SAT16", g[2], 65535);
        g = One(62, 0, 0x1000000); Eq("SAT24", g[2], 0xFFFFFF);
        g = One(34, 0xABCD, 0); Eq("MOVE", g[2], 0xABCD);
        g = One(35, 0, 0, s: 31); Eq("MOVEQ", g[2], 31);
        // MOVEI: the low word first
        g = new Rig(false);
        g.Load(Op(38, 0, 3), 0x5678, 0x1234, Op(57, 0, 0));
        g.Steps(1);
        Eq("MOVEI", g[3], 0x12345678); Eq("MOVEI length", g.Cpu.Pc, g.Base + 6);
        // the alternate bank
        g = new Rig(false);
        g[1] = 77;
        g.Load(Op(36, 1, 4), Op(37, 4, 5));
        g.Steps(2);
        Eq("MOVETA", g.Cpu.R[32 + 4], 77); Eq("MOVEFA", g[5], 77);
        // loads and stores in local RAM and in DRAM
        g = new Rig(false);
        g[1] = 0xF03100; g[2] = 0xCAFEF00D; g[3] = 0x1000; g[4] = 0xA5;
        g.Load(Op(47, 1, 2), Op(41, 1, 5), Op(45, 3, 4), Op(39, 3, 6), Op(46, 3, 2), Op(40, 3, 7));
        g.Steps(6);
        Eq("STORE / LOAD", g[5], 0xCAFEF00D); Eq("STOREB / LOADB", g[6], 0xA5); Eq("STOREW / LOADW", g[7], 0xF00D);
        Eq("STOREW big-endian", g.J.Dram[0x1000], 0xF0);
        g = new Rig(false);
        g[14] = 0xF03100; g[2] = 0x55;
        g.Load(Op(49, 2, 2), Op(43, 2, 8)); // STORE r2,(r14+2); LOAD (r14+2),r8
        g.Steps(2);
        Eq("STORE (R14+n) longs", g.Cpu.Ram[(0x108) >> 2], 0x55); Eq("LOAD (R14+n)", g[8], 0x55);
        g = new Rig(false);
        g[15] = 0xF03100; g[1] = 8; g[2] = 0x66;
        g.Load(Op(61, 1, 2), Op(59, 1, 9));
        g.Steps(2);
        Eq("STORE / LOAD (R15+Rn)", g[9], 0x66);
        // phrases (GPU): the high long in G_HIDATA
        g = new Rig(false);
        g[1] = 0x2000; g[2] = 0x22222222;
        g.Cpu.HiData = 0x11111111;
        g.Load(Op(48, 1, 2), Op(42, 1, 3));
        g.Cpu.HiData = 0x11111111;
        g.Steps(1);
        g.Cpu.HiData = 0;
        g.Steps(1);
        Eq("STOREP / LOADP low", g[3], 0x22222222); Eq("LOADP high", g.Cpu.HiData, 0x11111111);
        // MOVE PC: the instruction's own address
        g = new Rig(false);
        g.Load(Op(57, 0, 0), Op(51, 0, 3));
        g.Steps(2);
        Eq("MOVE PC", g[3], g.Base + 2);
        // JR taken: the delay slot runs, the next is skipped; target = the next instruction + offset words
        g = new Rig(false);
        g.Load(Op(53, 2, 0), Op(35, 1, 3), Op(35, 2, 4), Op(35, 3, 5), Op(35, 4, 6));
        g.Steps(2);
        Eq("JR delay slot", g[3], 1); Eq("JR skips", g[4], 0); Eq("JR target", g[5], 3); Eq("JR target skips nothing before", g[6], 0);
        Eq("JR target pc", g.Cpu.Pc, g.Base + 8);
        // JR not taken (Z set required, Z clear)
        g = new Rig(false);
        g.Load(Op(53, 2, 2), Op(35, 1, 3), Op(35, 2, 4));
        g.Steps(3);
        Eq("JR not taken", g[4], 2);
        // JUMP through a register, condition N set (bits 4 and 3)
        g = new Rig(false);
        g[1] = g.Base + 8;
        g.Cpu.N = 1;
        g.Load(Op(52, 1, 0x18), Op(57, 0, 0), Op(35, 7, 3), Op(57, 0, 0), Op(35, 9, 4));
        g.Steps(3);
        Eq("JUMP N set", g[4], 9); Eq("JUMP skips", g[3], 0);
        // NORMI and MTOI
        g = One(56, 0x800000, 0); Eq("NORMI 1.0", g[2], 0);
        g = One(56, 0x1000000, 0); Eq("NORMI 2.0", g[2], 1);
        g = One(56, 1, 0); Eq("NORMI 1", g[2], unchecked((uint)-23));
        g = One(55, 0x80000001, 0); Eq("MTOI negative", g[2], unchecked(0u - 0x800001));
        // PACK / UNPACK (GPU only): CRY fields to and from a 10-bit spacing
        // (the manual: intensity in bits 0-7, the colour nibbles in bits 13-16 and 22-25)
        g = One(63, 0, 0xABCD, s: 1); Eq("UNPACK", g[2], 0xAu << 22 | 0xBu << 13 | 0xCD);
        g = One(63, 0, 0xAu << 22 | 0xBu << 13 | 0xCD | 0x1000, s: 0); Eq("PACK", g[2], 0xABCD);
        // DSP-only
        g = One(33, 0, 40000, dsp: true); Eq("SAT16S", g[2], 32767);
        g = One(33, 0, unchecked((uint)-40000), dsp: true); Eq("SAT16S low", g[2], unchecked((uint)-32768));
        g = One(48, 0, 1, dsp: true); Eq("MIRROR", g[2], 0x80000000);
        g = new Rig(true);
        g.Cpu.Modulo = 0xFFFFFF00; // a 256-byte circular buffer
        g[2] = 0x1FC;
        g.Load(Op(63, 8, 2));
        g.Steps(1);
        Eq("ADDQMOD wraps", g[2], 0x104);
        g = new Rig(true);
        g.Cpu.Modulo = 0xFFFFFF00;
        g[2] = 0x104;
        g.Load(Op(32, 8, 2));
        g.Steps(1);
        Eq("SUBQMOD wraps", g[2], 0x1FC);
        g = new Rig(true);
        g[1] = 0x10000; g[2] = 0x10000; g[3] = 0;
        g.Load(Op(18, 1, 2), Op(20, 1, 2), Op(42, 0, 3)); // 0 * 0 ... then saturate from the accumulator
        g.Cpu.Acc = 0x80_0000_0000; // a large negative 40-bit value
        g.Cpu.Pc = g.Base + 4;
        g.Steps(1);
        Eq("SAT32S negative", g[3], 0x80000000);
        // the register bank select
        g = new Rig(false);
        g.Cpu.WriteFlags(1u << 14);
        g[32 + 1] = 0; g.Load(Op(35, 5, 1)); g.Steps(1);
        Eq("REGPAGE bank 1", g.Cpu.R[33], 5);
        // interrupts: an enabled source with IMASK clear: the return address minus 2 pushed on R31, IMASK set, bank 0,
        // the vector at RAM + 16n
        g = new Rig(false);
        g[31] = 0xF03F00;
        g.Load(Op(57, 0, 0), Op(57, 0, 0), Op(57, 0, 0));
        g.Cpu.WriteFlags(1u << 4 | 1u << 14); // CPU interrupt enabled, bank 1
        g.Steps(1);
        g.Cpu.WriteControl(4); // FORCEINT0
        g.Steps(1);
        Eq("interrupt vector", g.Cpu.Pc, g.Base + 2);
        Eq("interrupt stack", g[31], 0xF03EFC);
        Eq("interrupt pushed", g.Cpu.Ram[(0xF03EFC - 0xF03000) >> 2], g.Base);
        Check("interrupt IMASK", g.Cpu.Imask);
        Eq("interrupt latch", (uint)g.Cpu.IrqLatch, 1);
        // MMULT: a three-element row (register pairs in the other bank, high word first) times a column of RAM
        g = new Rig(false);
        g.Cpu.R[32 + 4] = 1 << 16 | 2; g.Cpu.R[32 + 5] = 3 << 16;
        g.Cpu.Ram[0x40] = 4; g.Cpu.Ram[0x41] = 5; g.Cpu.Ram[0x42] = 6;
        g.Cpu.WriteRegister(0xF02104, 3);
        g.Cpu.WriteRegister(0xF02108, 0x100);
        g.Load(Op(54, 4, 7));
        g.Steps(1);
        Eq("MMULT", g[7], 1 * 4 + 2 * 5 + 3 * 6);
        // G_PC reads back and the version is in G_CTRL bits 12-15
        Check("G_CTRL version", (g.Cpu.Control >> 12 & 15) != 0);
    }

    // ---------------------------------------------------------------- video

    static void Video()
    {
        // CRY: the colour byte 0 is blue, F0h red, 0Fh cyan-ish, intensity scales
        Eq("CRY blue", JaguarColour.CryTable[0x00FF], 0xFF0000FF);
        Eq("CRY red", JaguarColour.CryTable[0xF0FF], 0xFFFF0000);
        Eq("CRY black", JaguarColour.CryTable[0x8800], 0xFF000000);
        Eq("RGB16 white", JaguarColour.Rgb16(0xFFFF), 0xFFFFFFFF);
        Eq("RGB16 red", JaguarColour.Rgb16(0xF800), 0xFFFF0000);
        Eq("RGB16 green", JaguarColour.Rgb16(0x003F), 0xFF00FF00);

        // an 8 bpp bitmap object, 8 pixels wide, at x = 4, its palette indices drawn through the CLUT, then a stop object
        var j = new Jaguar();
        j.MemoryConfigured = true;
        for (int i = 0; i < 8; i++) j.Dram[0x10000 + i] = (byte)(i + 1);
        j.Dram[0x10003] = 0; // transparent
        ulong p0 = 0 | 10UL << 3 | 4UL << 14 | (0x20020UL >> 3) << 24 | (0x10000UL >> 3) << 43;
        ulong p1 = 4 | 3UL << 12 | 1UL << 15 | 1UL << 18 | 1UL << 28 | 1UL << 47;
        j.Write64(0x20000, p0);
        j.Write64(0x20008, p1);
        j.Write64(0x20020, 4);
        j.Tom.Write16(0xF00020, 0x0000);
        j.Tom.Write16(0xF00022, 0x0002);
        for (int i = 0; i < 256; i++) j.Tom.Clut[i] = (ushort)(0x1000 + i);
        j.Tom.LineBuffer.AsSpan().Fill(0xEEEE);
        j.Tom.Vc = 10;
        j.Tom.RunObjectList();
        var lb = j.Tom.LineBuffer;
        Eq("OP pixel 0", lb[4], 0x1001);
        Eq("OP pixel 2", lb[6], 0x1003);
        Eq("OP transparent", lb[7], 0xEEEE);
        Eq("OP pixel 7", lb[11], 0x1008);
        Eq("OP left of object", lb[3], 0xEEEE);
        Eq("OP height written back", (uint)(j.Read64(0x20000) >> 14 & 0x3FF), 3);
        Eq("OP data written back", (uint)(j.Read64(0x20000) >> 43) << 3, 0x10008);
        // above YPOS: not drawn
        j.Tom.LineBuffer.AsSpan().Clear();
        j.Tom.Vc = 8;
        j.Tom.RunObjectList();
        Eq("OP above YPOS", lb[4], 0);
        // a 16 bpp object reflected: drawn right to left from XPOS
        j = new Jaguar();
        j.MemoryConfigured = true;
        for (int i = 0; i < 4; i++) { j.Dram[0x10000 + 2 * i] = 0x12; j.Dram[0x10001 + 2 * i] = (byte)i; }
        p0 = 0 | 0UL << 3 | 1UL << 14 | (0x20020UL >> 3) << 24 | (0x10000UL >> 3) << 43;
        p1 = 20 | 4UL << 12 | 1UL << 15 | 1UL << 18 | 1UL << 28 | 1UL << 45;
        j.Write64(0x20000, p0);
        j.Write64(0x20008, p1);
        j.Write64(0x20020, 4);
        j.Tom.Write16(0xF00022, 0x0002);
        j.Tom.Vc = 0;
        j.Tom.RunObjectList();
        Eq("OP reflect first", j.Tom.LineBuffer[20], 0x1200);
        Eq("OP reflect last", j.Tom.LineBuffer[17], 0x1203);
        // a branch object (VC < YPOS) skipping the bitmap
        j = new Jaguar();
        j.MemoryConfigured = true;
        j.Write64(0x20000, 3 | 100UL << 3 | 1UL << 14 | (0x20020UL >> 3) << 24);
        j.Write64(0x20008, 4 | 1UL << 3); // a stop object with its interrupt flag
        j.Write64(0x20020, 4);
        j.Tom.Write16(0xF000E0, 0x04); // the object interrupt enabled
        j.Tom.Write16(0xF00022, 0x0002);
        j.Tom.Vc = 50;
        j.Tom.RunObjectList();
        Eq("OP branch taken", (uint)j.Tom.IntPending, 0);
        j.Tom.Vc = 150;
        j.Tom.RunObjectList();
        Eq("OP branch falls through to stop interrupt", (uint)j.Tom.IntPending, 4);

        // the blitter: a 16 bpp pixel-mode fill of 4 x 2 with the pattern, then a copy with the LFU
        j = new Jaguar();
        j.MemoryConfigured = true;
        var b = j.Blitter;
        uint flags16 = 4u << 3 | 1u << 16 | (4u << 2) << 9; // 16 bpp, pixel X add, width 16 (exponent 4, mantissa 0)
        Eq("window width 16", (uint)Blitter.WindowWidth(flags16), 16);
        b.WriteRegister(0x00, 0x30000);
        b.WriteRegister(0x04, flags16);
        b.WriteRegister(0x0C, 0x00010002); // y 1, x 2
        b.WriteRegister(0x10, 0x0001FFFC); // step: y + 1, x - 4
        b.WriteRegister(0x68, 0xABCDABCD); b.WriteRegister(0x6C, 0xABCDABCD);
        b.WriteRegister(0x3C, 0x00020004);
        b.WriteRegister(0x38, 1u << 9 | 1u << 16); // UPDA1, PATDSEL
        Eq("blit fill first", (uint)(j.Dram[0x30000 + (16 + 2) * 2] << 8 | j.Dram[0x30001 + (16 + 2) * 2]), 0xABCD);
        Eq("blit fill row 2 last", (uint)(j.Dram[0x30000 + (32 + 5) * 2] << 8 | j.Dram[0x30001 + (32 + 5) * 2]), 0xABCD);
        Eq("blit fill outside", j.Dram[0x30000 + (16 + 6) * 2], 0);
        Eq("blit status busy for its time", b.ReadRegister(0x38) & 1, 0);
        j.Clock = b.BusyUntil;
        Eq("blit status idle after it", b.ReadRegister(0x38) & 1, 1);
        // copy: A2 source (8 bpp, 4 pixels) to A1 destination with LFU = source (minterms 0xC)
        j = new Jaguar();
        j.MemoryConfigured = true;
        b = j.Blitter;
        for (int i = 0; i < 4; i++) j.Dram[0x40000 + i] = (byte)(0x10 + i);
        uint flags8 = 3u << 3 | 1u << 16 | (4u << 2) << 9;
        b.WriteRegister(0x00, 0x50000); b.WriteRegister(0x04, flags8); b.WriteRegister(0x0C, 0);
        b.WriteRegister(0x24, 0x40000); b.WriteRegister(0x28, flags8); b.WriteRegister(0x30, 0);
        b.WriteRegister(0x3C, 0x00010004);
        b.WriteRegister(0x38, 1u | 0xCu << 21);
        Eq("blit copy", (uint)(j.Dram[0x50000] << 24 | j.Dram[0x50001] << 16 | j.Dram[0x50002] << 8 | j.Dram[0x50003]), 0x10111213);
        // the same with LFU = NOT source (minterms 0x3)
        b.WriteRegister(0x0C, 0); b.WriteRegister(0x30, 0);
        b.WriteRegister(0x38, 1u | 0x3u << 21);
        Eq("blit LFU not", j.Dram[0x50000], 0xEF);
    }

    // ---------------------------------------------------------------- the whole machine

    const uint OList = 0x8000, Counter = 0x20000, GpuMark = 0x20004, PadWord = 0x20008;

    /// <summary>The test program (a .abs at 4000h): a 68000 program that builds an object list with an 8 x 8 red CRY bitmap
    /// and rebuilds it in its video interrupt (vector 64), counts the interrupts, starts the GPU (which writes a mark to DRAM)
    /// and the DSP (which writes the two DAC registers), unmutes the sound, and copies JOYSTICK (row 0) to DRAM.</summary>
    internal static byte[] BoxJaguar()
    {
        ushort[] gpu =
        [
            Op(38, 0, 1), unchecked((ushort)GpuMark), (ushort)(GpuMark >> 16), // MOVEI #mark address, r1
            Op(38, 0, 2), 0x5678, 0x1234, // MOVEI #12345678h, r2
            Op(47, 1, 2), // STORE r2, (r1)
            Op(53, 31, 0), Op(57, 0, 0), // JR T, self; NOP
            Op(57, 0, 0),
        ];
        ushort[] dsp =
        [
            Op(38, 0, 1), 0xA148, 0x00F1, // MOVEI #F1A148h, r1
            Op(38, 0, 2), 0x3000, 0, // MOVEI #3000h, r2
            Op(47, 1, 2), Op(2, 4, 1), Op(47, 1, 2), // STORE r2, (r1); ADDQ #4, r1; STORE r2, (r1)
            Op(53, 31, 0), Op(57, 0, 0), Op(57, 0, 0), // JR T, self; NOP
        ];
        var asm = new Asm68k(0x4000);
        asm.Move('l', Asm68k.Ea.ImmAt("vbl"), Asm68k.Ea.AbsL(0x100))
            .Jsr(Asm68k.Ea.At("build"))
            .Move('w', Asm68k.Ea.Imm(OList & 0xFFFF), Asm68k.Ea.AbsL(0xF00020))
            .Move('w', Asm68k.Ea.Imm(OList >> 16), Asm68k.Ea.AbsL(0xF00022))
            .Move('w', Asm68k.Ea.Imm(0x6C1), Asm68k.Ea.AbsL(0xF00028))
            .Move('w', Asm68k.Ea.Imm(0x20A), Asm68k.Ea.AbsL(0xF0004E)) // VI after VDE (the last line the Object Processor runs)
            .Move('w', Asm68k.Ea.Imm(1), Asm68k.Ea.AbsL(0xF000E0))
            // the GPU's and the DSP's programs into their RAM, then their PCs and GO
            .Lea(Asm68k.Ea.At("gpucode"), 0).Lea(Asm68k.Ea.AbsL(0xF03000), 1).Moveq(gpu.Length / 2 - 1, 7)
            .Label("g").Move('l', Asm68k.Ea.PostInc(0), Asm68k.Ea.PostInc(1)).Dbra(7, "g")
            .Lea(Asm68k.Ea.At("dspcode"), 0).Lea(Asm68k.Ea.AbsL(0xF1B000), 1).Moveq(dsp.Length / 2 - 1, 7)
            .Label("d").Move('l', Asm68k.Ea.PostInc(0), Asm68k.Ea.PostInc(1)).Dbra(7, "d")
            .Move('l', Asm68k.Ea.Imm(0xF03000), Asm68k.Ea.AbsL(0xF02110)).Move('l', Asm68k.Ea.Imm(1), Asm68k.Ea.AbsL(0xF02114))
            .Move('l', Asm68k.Ea.Imm(0xF1B000), Asm68k.Ea.AbsL(0xF1A110)).Move('l', Asm68k.Ea.Imm(1), Asm68k.Ea.AbsL(0xF1A114))
            .Move('w', Asm68k.Ea.Imm(0x810E), Asm68k.Ea.AbsL(0xF14000)) // outputs and sound on, row 0
            .MoveToSr(0x2000)
            .Label("loop")
            .Move('w', Asm68k.Ea.AbsL(0xF14000), Asm68k.Ea.AbsL(PadWord))
            .Move('w', Asm68k.Ea.AbsL(0xF14002), Asm68k.Ea.AbsL(PadWord + 2))
            .B("ra", "loop")
            // the video interrupt: rebuild the list (the Object Processor writes HEIGHT and DATA back), count, acknowledge
            .Label("vbl")
            .Jsr(Asm68k.Ea.At("build"))
            .Addq('l', 1, Asm68k.Ea.AbsL(Counter))
            .Move('w', Asm68k.Ea.Imm(0x101), Asm68k.Ea.AbsL(0xF000E0))
            .Move('w', Asm68k.Ea.Imm(0), Asm68k.Ea.AbsL(0xF000E2))
            .Rte()
            .Label("build")
            .Lea(Asm68k.Ea.At("template"), 0).Lea(Asm68k.Ea.AbsL(OList), 1).Moveq(5, 7)
            .Label("b").Move('l', Asm68k.Ea.PostInc(0), Asm68k.Ea.PostInc(1)).Dbra(7, "b")
            .Rts();
        asm.Label("gpucode");
        foreach (var w in gpu) asm.Dc(w);
        asm.Label("dspcode");
        foreach (var w in dsp) asm.Dc(w);
        while ((asm.Pc & 7) != 0) asm.Dc(0);
        uint pixels = asm.Pc;
        for (int i = 0; i < 64; i++) asm.Dc(0xF0FF); // red at full intensity
        // the list: a bit-mapped object at x 10, y = half line 4Eh (VDB 26h + 40), 8 lines, 16 bits a pixel, two phrases a
        // line, linked to the stop object after it
        ulong p0 = 0 | 0x4EUL << 3 | 8UL << 14 | (ulong)((OList + 16) >> 3) << 24 | (ulong)(pixels >> 3) << 43;
        ulong p1 = 10 | 4UL << 12 | 1UL << 15 | 2UL << 18 | 2UL << 28;
        asm.Label("template").DcL((uint)(p0 >> 32)).DcL((uint)p0).DcL((uint)(p1 >> 32)).DcL((uint)p1).DcL(0).DcL(4);
        byte[] code = asm.Build();
        // the DRI header with load addresses (601Bh)
        var abs = new byte[0x24 + code.Length];
        abs[0] = 0x60; abs[1] = 0x1B;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(abs.AsSpan(2), (uint)code.Length);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(abs.AsSpan(0x16), 0x4000);
        code.CopyTo(abs, 0x24);
        return abs;
    }

    static void Core(bool writeFixture)
    {
        byte[] prog = BoxJaguar();
        string fixture = Path.Combine("tools", "NesTest", "fixtures", "atari", "box_jaguar.abs");
        if (writeFixture) File.WriteAllBytes(fixture, prog);
        Check("box_jaguar.abs matches its source (jaguartest --part core --write-fixtures)", File.Exists(fixture) && File.ReadAllBytes(fixture).AsSpan().SequenceEqual(prog));
        var entry = CoreTest.AtariEntry(JaguarPlatform.Id);
        Check(".abs programs are the Jaguar's", RomFiles.Detect(prog, "box_jaguar.abs") == entry.System);
        var c = new PluginConsoleCore(entry) { SampleRate = 48000 };
        c.Load(prog, "box_jaguar.abs", PluginSettings.Defaults(entry), null, 48000);
        var j = (Jaguar)c.Inner!;
        var audio = new float[16384];
        float peak = 0;
        for (int k = 0; k < 60; k++)
        {
            c.ApplyInput(default); c.RunFrame();
            int got;
            while ((got = c.ReadSamples(audio)) > 0) for (int i = 0; i < got; i++) peak = Math.Max(peak, Math.Abs(audio[i]));
        }
        uint red = JaguarColour.CryTable[0xF0FF];
        int redPixels = c.FrameBuffer.Take(c.FrameWidth * c.FrameHeight).Count(p => p == red);
        Check("Object Processor draws the 8 x 8 bitmap", redPixels == 64, $"({redPixels} red pixels in {c.FrameWidth}x{c.FrameHeight}; rows {string.Join(",", Enumerable.Range(0, c.FrameHeight).Where(y => c.FrameBuffer.AsSpan(y * c.FrameWidth, c.FrameWidth).Contains(red)))})");
        int at = Array.IndexOf(c.FrameBuffer, red);
        // the 4:3 screen is 1424 clocks centred on the middle of the line (356 four-clock pixels): HDB1 CBh is 70 clocks into it,
        // so line buffer pixel 10 is column 27
        Check("bitmap at x 10 (column 27), line 20", at % c.FrameWidth == 27 && at / c.FrameWidth == 20, $"(first at {at % c.FrameWidth},{at / c.FrameWidth})");
        Check("the picture is 356 wide (four-clock pixels across the 4:3 screen)", c.FrameWidth == 356, $"({c.FrameWidth})");
        Check("left of HDB1 is the border colour (black)", c.FrameBuffer[20 * c.FrameWidth + 5] == 0xFF000000, $"({c.FrameBuffer[20 * c.FrameWidth + 5]:X8})");
        uint count = (uint)(j.Dram[Counter] << 24 | j.Dram[Counter + 1] << 16 | j.Dram[Counter + 2] << 8 | j.Dram[Counter + 3]);
        Check("one video interrupt a frame through vector 64", count is >= 59 and <= 60, $"({count})");
        Eq("the GPU's store to DRAM", j.Read32(GpuMark), 0x12345678);
        Check("the DSP's DAC writes are heard", peak is > 0.3f and < 0.45f, $"(peak {peak:F2})");
        Check("frame rate", Math.Abs(c.FrameRate - 60.05) < 0.05, $"({c.FrameRate:F2})");
        var up = new InputFrame(); up[0] = 1 << JaguarPlatform.BitUp;
        c.ApplyInput(up); c.RunFrame(); c.RunFrame();
        Check("Up reads low on J8 (row 0)", (j.Read16(PadWord) & 0x100) == 0 && (j.Read16(PadWord) & 0xE00) == 0xE00, $"({j.Read16(PadWord):X4})");
        c.ApplyInput(default); c.RunFrame(); c.RunFrame();
        Check("released", (j.Read16(PadWord) & 0xF00) == 0xF00, $"({j.Read16(PadWord):X4})");
        var b = new InputFrame(); b[0] = 1 << JaguarPlatform.BitA;
        c.ApplyInput(b); c.RunFrame(); c.RunFrame();
        Check("A reads low on B1 (row 0)", (j.Read16(PadWord + 2) & 2) == 0, $"({j.Read16(PadWord + 2):X4})");
        // states: a round trip restores the machine, and runs from it are the same
        var st = c.SaveState();
        uint h = c.StateHash();
        for (int k = 0; k < 20; k++) { c.ApplyInput(default); c.RunFrame(); }
        uint after = c.StateHash();
        c.LoadState(st);
        Check("state round trip", c.StateHash() == h);
        for (int k = 0; k < 20; k++) { c.ApplyInput(default); c.RunFrame(); }
        Check("deterministic after a load", c.StateHash() == after);
        // PWIDTH is the line's own: eight-clock pixels from line 1 to 99 (as Doom's view), four below; the bitmap's lines (39-46)
        // then show each pixel in two columns
        j.Gpu.Trace = (_, _) =>
        {
            if (j.Line == 1 && j.Tom.Vmode != 0xEC1) j.Write16(0xF00028, 0xEC1);
            if (j.Line == 100 && j.Tom.Vmode != 0x6C1) j.Write16(0xF00028, 0x6C1);
        };
        c.ApplyInput(default); c.RunFrame(); c.RunFrame();
        j.Gpu.Trace = null;
        int wide = c.FrameBuffer.Take(c.FrameWidth * c.FrameHeight).Count(p => p == red);
        Check("a VMODE written within the field changes the pixel width from the next line", wide == 128 && c.FrameWidth == 356, $"({wide} red pixels, {c.FrameWidth} wide)");
        // the built-in boot with a cartridge image: the 68000 starts at the start address with the boot ROM's state
        var cart = new byte[0x100000];
        cart[0x404] = 0x00; cart[0x405] = 0x80; cart[0x406] = 0x20; cart[0x407] = 0x00;
        cart[0x2000] = 0x60; cart[0x2001] = 0xFE; // BRA *
        var g = new Jaguar();
        g.Load(new BeamRacer.Sdk.LoadRequest { Image = cart, FileName = "t.j64", Settings = PluginSettings.Defaults(entry) });
        g.RunFrame(); g.RunFrame();
        // the picture spans the 4:3 screen's 1424 clocks whatever the display window: its width follows the pixel's clocks
        Check("the boot's picture is 356 wide (its 320 pixels inside the screen)", g.VideoWidth == 356 && PluginConsoleCore.SupportedSize(g.VideoWidth, g.VideoHeight), $"({g.VideoWidth}x{g.VideoHeight})");
        g.Write16(0xF0003C, (ushort)(g.Tom.Hde + 72)); // HDE 18 pixels later: the window is wider, the screen the same
        g.RunFrame();
        Check("a wider display window keeps the screen's width", g.VideoWidth == 356, $"({g.VideoWidth}x{g.VideoHeight})");
        g.Write16(0xF00028, (ushort)(g.Tom.Vmode & ~0xE00 | 1 << 9)); // PWIDTH 2 clocks a pixel: 712 across the screen
        g.RunFrame(); g.RunFrame();
        Check("two-clock pixels are resampled to 512", g.VideoWidth == 512 && PluginConsoleCore.SupportedSize(g.VideoWidth, g.VideoHeight), $"({g.VideoWidth}x{g.VideoHeight})");
        Eq("screen columns, 4-clock pixels", (uint)Jaguar.ScreenColumns(4), 356);
        Eq("screen columns, 5-clock pixels", (uint)Jaguar.ScreenColumns(5), 285);
        Eq("screen columns, 8-clock pixels (doubled)", (uint)Jaguar.ScreenColumns(8), 356);
        Eq("screen columns, 1-clock pixels", (uint)Jaguar.ScreenColumns(1), 512);
        Check("built-in boot starts the cartridge", g.Cpu.PC == 0x802000 && g.Cpu.SR == 0x2000 && g.Tom.Vp == 0x20B && g.MemoryConfigured, $"(pc {g.Cpu.PC:X6} sr {g.Cpu.SR:X4})");
    }

    // ---------------------------------------------------------------- the UART, the cartridge window, the bus timing

    static void Bus()
    {
        // Jerry's UART with nothing connected (the manual's ASISTAT): the transmit buffer empty, nothing received, no errors
        var j = new Jaguar();
        j.MemoryConfigured = true;
        ushort st = j.Read16(0xF10032);
        Check("ASISTAT: TBE set, RBF and ERROR clear", (st & 0x100) != 0 && (st & 0x80) == 0 && (st & 0x8000) == 0, $"({st:X4})");
        j.Write16(0xF10034, 9); // ASICLK: a bit every 16 x 10 clocks
        j.Write16(0xF10032, 0x10); // TINTEN
        j.Write16(0xF10020, 0x10); // J_INT: the UART's interrupt
        j.Write16(0xF000E0, 0x10); // INT1: Jerry's
        j.Write16(0xF10030, 0x55); // a character out
        Check("ASISTAT: TBE clear while the character goes", (j.Read16(0xF10032) & 0x100) == 0);
        j.Clock += 11 * 16 * 10;
        j.Jerry.Tick(j.Clock);
        Check("ASISTAT: TBE set when it has gone", (j.Read16(0xF10032) & 0x100) != 0);
        Check("the transmit interrupt reaches J_INT and Tom", (j.Read16(0xF10020) & 0x10) != 0 && (j.Tom.IntPending & 0x10) != 0, $"(J_INT {j.Read16(0xF10020):X4}, INT1 {j.Tom.IntPending:X2})");

        // a 2 MB cartridge answers again 2 MB higher (Flip Out! reads A02000h for its 802000h)
        var cart = new byte[0x200000];
        cart[0x404] = 0x00; cart[0x405] = 0x80; cart[0x406] = 0x20; cart[0x407] = 0x00;
        cart[0x2000] = 0x60; cart[0x2001] = 0xFE;
        cart[0x2002] = 0x12; cart[0x2003] = 0x34;
        var entry = CoreTest.AtariEntry(JaguarPlatform.Id);
        var g = new Jaguar();
        g.Load(new BeamRacer.Sdk.LoadRequest { Image = cart, FileName = "t.j64", Settings = PluginSettings.Defaults(entry) });
        Eq("cartridge mirror (word)", g.Read16(0xA02002), 0x1234);
        Eq("cartridge mirror (phrase)", (uint)(g.Read64(0xA02000) >> 32), 0x60FE1234);

        // SRCSHADE: IINC's integer is signed in bits 16-23 (Doom's 00E84000h darkens by 23.75; the top byte stays 0)
        j = new Jaguar();
        j.MemoryConfigured = true;
        var b = j.Blitter;
        uint flags16 = 4u << 3 | 1u << 16 | (4u << 2) << 9;
        for (int i = 0; i < 4; i++) { j.Dram[0x40000 + 2 * i] = 0x88; j.Dram[0x40001 + 2 * i] = 0x80; }
        b.WriteRegister(0x00, 0x50000); b.WriteRegister(0x04, flags16); b.WriteRegister(0x0C, 0);
        b.WriteRegister(0x24, 0x40000); b.WriteRegister(0x28, flags16); b.WriteRegister(0x30, 0);
        b.WriteRegister(0x70, 0x00F00000); // -16
        b.WriteRegister(0x3C, 0x00010004);
        b.WriteRegister(0x38, 1u | 0x2000u | 0xCu << 21 | 0x40000000u); // SRCEN, GOURZ, LFU source, SRCSHADE
        Eq("SRCSHADE with a negative IINC darkens", (uint)(j.Dram[0x50000] << 8 | j.Dram[0x50001]), 0x8870);
        b.WriteRegister(0x70, 0x00100000); // +16
        b.WriteRegister(0x0C, 0); b.WriteRegister(0x30, 0);
        b.WriteRegister(0x38, 1u | 0x2000u | 0xCu << 21 | 0x40000000u);
        Eq("SRCSHADE with a positive IINC lightens", (uint)(j.Dram[0x50000] << 8 | j.Dram[0x50001]), 0x8890);
        // GOURD in pixel mode: the intensity steps by IINC each pixel, down with a negative one, saturating at 0
        b.WriteRegister(0x0C, 0);
        b.WriteRegister(0x68, 0x00000000); b.WriteRegister(0x6C, 0x00000000);
        for (int lane = 0; lane < 4; lane++) b.WriteRegister((uint)(0x7C + 4 * lane), 0x00200000); // all four lanes 20h
        b.WriteRegister(0x70, 0x00F80000); // -8
        b.WriteRegister(0x3C, 0x00010006);
        b.WriteRegister(0x38, 0x1000u | 0x10000u); // GOURD, PATDSEL
        Eq("Gouraud pixel 0", j.Dram[0x50001], 0x20);
        Eq("Gouraud pixel 1 (20h - 8)", j.Dram[0x50003], 0x18);
        Eq("Gouraud pixel 4 saturates at 0", j.Dram[0x50009], 0x00);

        // the blitter's time: a phrase-mode copy of 64 16-bit pixels (16 phrases), one read and one write a phrase at two
        // clocks each (DRAM page mode), and the row's overhead
        j = new Jaguar();
        j.MemoryConfigured = true;
        b = j.Blitter;
        uint phr16 = 4u << 3 | (6u << 2) << 9; // 16 bpp, phrase mode, width 64
        b.WriteRegister(0x00, 0x50000); b.WriteRegister(0x04, phr16); b.WriteRegister(0x0C, 0);
        b.WriteRegister(0x24, 0x40000); b.WriteRegister(0x28, phr16); b.WriteRegister(0x30, 0);
        b.WriteRegister(0x3C, 0x00010040);
        b.WriteRegister(0x38, 1u | 0xCu << 21);
        Eq("blit time: 16 phrases x (2 cycles x 2 clocks + 1 to turn round) + 5", (uint)(b.BusyUntil - j.Clock), 16 * 5 + 5);

        // B_CMD's diagnostic bit 7 "prevents writes to the command register starting the Blitter" (Double Dragon V and Troy Aikman
        // write 80h first)
        j.Dram[0x50001] = 0x55;
        b.BusyUntil = 0;
        b.WriteRegister(0x38, 0x80u | 1u | 0xCu << 21);
        Check("a B_CMD write with bit 7 set starts nothing", j.Dram[0x50001] == 0x55 && b.BusyUntil == 0);
        b.WriteRegister(0x3C, 0x00010040);
        b.WriteRegister(0x38, 1u | 0xCu << 21); // the copy again, for the bus checks below
        // the Object Processor's time on a line: two clocks a phrase it reads, so a 40-phrase object takes longer than a 2-phrase
        // one by 76 clocks (38 phrases) when the line buffer keeps up (16 bits a pixel, two pixels a clock); the 68000 waits for it
        int OpClocks(int phrases)
        {
            var o = new Jaguar();
            o.MemoryConfigured = true;
            o.Write64(0x20000, 0 | 1UL << 14 | (0x20020UL >> 3) << 24 | (0x10000UL >> 3) << 43);
            o.Write64(0x20008, 4UL << 12 | 1UL << 15 | (ulong)phrases << 18 | (ulong)phrases << 28);
            o.Write64(0x20020, 4);
            o.Tom.Write16(0xF00022, 0x0002);
            o.Tom.Vc = 0;
            o.Tom.RunObjectList();
            return o.Tom.ObjectBusClocks;
        }
        Check("Object Processor time grows two clocks a phrase", OpClocks(40) - OpClocks(2) == 76, $"({OpClocks(2)}, {OpClocks(40)})");
        j.Tom.ObjectBusUntil = j.Clock + 100;
        j.Tom.CpuPriority = true;
        Check("the 68000 waits for the Object Processor even under interrupt", j.CpuHeldUntil() == j.Clock + 100);
        j.Tom.ObjectBusUntil = 0;
        // the 68000 waits for the blit (it comes last on the bus) unless it is under interrupt
        j.Tom.CpuPriority = false;
        Check("the 68000 is held while a blit runs", JaguarHeldCpu(j));
        j.Tom.CpuPriority = true;
        Check("not while it is under interrupt", !JaguarHeldCpu(j));
        j.Tom.CpuPriority = true;
        j.Write16(0xF000E2, 0);
        Check("INT2 ends the 68000's priority", !j.Tom.CpuPriority);
    }

    /// <summary>The scoreboard's wait states (the manual's "Register Score-Boarding", "Register Write-Back", "Divide Unit").</summary>
    static void Scoreboard()
    {
        long Clocks(Action<Rig> setup, params ushort[] code)
        {
            using var g = new Rig(false);
            setup(g);
            g.Load(code);
            g.Steps(code.Length);
            return g.Cpu.Clock;
        }
        Check("independent instructions: a tick each", Clocks(_ => { }, Op(35, 5, 1), Op(35, 6, 3)) == 2);
        Check("reading the register the instruction before computes: one wait", Clocks(_ => { }, Op(35, 5, 1), Op(2, 1, 1)) == 3);
        Check("two reads while a third register is written back: one wait", Clocks(_ => { }, Op(35, 5, 1), Op(0, 2, 3)) == 3);
        Check("a conditional jump right after a compare waits for the flags", Clocks(_ => { }, Op(30, 1, 2), Op(53, 0, 1)) == 3);
        Check("the quotient is ready sixteen ticks after DIV", Clocks(g => { g[1] = 3; g[2] = 100; }, Op(21, 1, 2), Op(34, 2, 4)) == 17);
    }

    /// <summary>The 68000 is held in the slice it runs now (its clock moved past the blit's time without instructions).</summary>
    static bool JaguarHeldCpu(Jaguar j) => j.CpuHeldUntil() > j.Clock;

    // ---------------------------------------------------------------- program files

    static void Cart()
    {
        var cart = new byte[0x200000];
        cart[0x404] = 0x00; cart[0x405] = 0x80; cart[0x406] = 0x20; cart[0x407] = 0x00;
        var img = JaguarCart.Parse(cart, "game.j64");
        Eq("j64 entry", img.Entry, 0x802000); Check("j64 signed", img.Signed);
        var stripped = new byte[0x200000 - 0x2000];
        stripped[0] = 0x4E; stripped[1] = 0x71;
        img = JaguarCart.Parse(stripped, "game.rom");
        Eq("rom entry", img.Entry, 0x802000); Check("rom unsigned", !img.Signed);
        Eq("rom placed at 802000h", img.Cart[0x2000], 0x4E);
        Check("rom size probe", JaguarCart.IsStrippedSize(stripped.Length));
        var abs = new byte[0x24 + 8];
        abs[0] = 0x60; abs[1] = 0x1B; abs[5] = 8; abs[0x16] = 0x00; abs[0x17] = 0x00; abs[0x18] = 0x40; abs[0x19] = 0x00;
        abs[0x24] = 0x4E; abs[0x25] = 0x75;
        img = JaguarCart.Parse(abs, "demo.abs");
        Check("abs program", img.Program is { Address: 0x4000, Entry: 0x4000 } && img.Program.Data[0] == 0x4E);
        var p = new JaguarPlatform();
        Check("probe j64", p.Probe(cart.AsSpan(0, 0x408), "x.j64", cart.Length) == BeamRacer.Sdk.ProbeResult.ByName);
        Check("probe rom", p.Probe(stripped.AsSpan(0, 0x408), "x.rom", stripped.Length) == BeamRacer.Sdk.ProbeResult.ByContent);
        Check("probe msx rom", p.Probe("AB"u8, "x.rom", 0x8000) == BeamRacer.Sdk.ProbeResult.No);
    }
}
