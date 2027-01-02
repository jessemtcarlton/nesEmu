using System.Buffers.Binary;
using N64Core;

// n64test's checks on small programs and command lists this test writes itself (no Nintendo code): each expected value is
// worked by hand from the public documentation named beside it.
static partial class N64Test
{
    static void Units()
    {
        CpuChecks();
        FpuChecks();
        TlbChecks();
        RspChecks();
        SimdChecks();
        RdpChecks();
        RdpFastChecks();
        FenceChecks();
        FreezeChecks();
        IdleChecks();
        DmaInterruptChecks();
        JoybusChecks();
        SaveTypeChecks();
        CartridgeChecks();
        StateChecks();
        DisasmChecks();
        Ipl3HandOverChecks();
    }

    /// <summary>The IPL3 leaves osMemSize (80000318h) at 0 because the RDRAM modules' calibration is not modelled: the boot puts
    /// the RDRAM size there when the IPL3 jumps to the game, and leaves a size the IPL3 did write alone.</summary>
    static void Ipl3HandOverChecks()
    {
        // a stand-in for the IPL3 in SP memory: it jumps to the game at 80001000h
        var m = Machine(Loop, Nop);
        m.Rsp.WriteMem(0x04000040, Lui(T1, 0x8000), ~0u);
        m.Rsp.WriteMem(0x04000044, I(0x0D, T1, T1, 0x1000), ~0u); // ori t1, t1, 1000h
        m.Rsp.WriteMem(0x04000048, R(T1, 0, 0, 0, 0x08), ~0u);   // jr t1
        m.Rsp.WriteMem(0x0400004C, Nop, ~0u);
        m.Cpu.Jump(0xA4000040);
        m.Ipl3Running = true;
        m.RunFrame();
        Check(!m.Ipl3Running && BinaryPrimitives.ReadUInt32BigEndian(m.Rdram.AsSpan(0x318)) == m.RdramSize,
            $"Boot: when the IPL3 hands over, osMemSize holds the RDRAM size ({BinaryPrimitives.ReadUInt32BigEndian(m.Rdram.AsSpan(0x318)):X8})");
        var k = Machine(Loop, Nop);
        k.Rsp.WriteMem(0x04000040, Lui(T1, 0x8000), ~0u);
        k.Rsp.WriteMem(0x04000044, I(0x0D, T1, T1, 0x1000), ~0u);
        k.Rsp.WriteMem(0x04000048, R(T1, 0, 0, 0, 0x08), ~0u);
        k.Rsp.WriteMem(0x0400004C, Nop, ~0u);
        BinaryPrimitives.WriteUInt32BigEndian(k.Rdram.AsSpan(0x318), 0x00400000);
        k.Cpu.Jump(0xA4000040);
        k.Ipl3Running = true;
        k.RunFrame();
        Check(BinaryPrimitives.ReadUInt32BigEndian(k.Rdram.AsSpan(0x318)) == 0x00400000, "Boot: a memory size the IPL3 wrote is kept");
    }

    // ------------------------------------------------------------------ a tiny MIPS assembler

    static uint R(int rs, int rt, int rd, int sh, int fn) => (uint)(rs << 21 | rt << 16 | rd << 11 | sh << 6 | fn);
    static uint I(int op, int rs, int rt, int imm) => (uint)(op << 26 | rs << 21 | rt << 16 | (imm & 0xFFFF));
    static uint Lui(int rt, int imm) => I(0xF, 0, rt, imm);
    static uint Ori(int rt, int rs, int imm) => I(0xD, rs, rt, imm);
    static uint Addiu(int rt, int rs, int imm) => I(9, rs, rt, imm);
    static uint Daddiu(int rt, int rs, int imm) => I(0x19, rs, rt, imm);
    static uint Lw(int rt, int off, int rs) => I(0x23, rs, rt, off);
    static uint Sw(int rt, int off, int rs) => I(0x2B, rs, rt, off);
    static uint Ld(int rt, int off, int rs) => I(0x37, rs, rt, off);
    static uint Sd(int rt, int off, int rs) => I(0x3F, rs, rt, off);
    static uint Mtc0(int rt, int rd) => (uint)(0x10 << 26 | 4 << 21 | rt << 16 | rd << 11);
    static uint Mfc0(int rt, int rd) => (uint)(0x10 << 26 | rt << 16 | rd << 11);
    static uint Mtc1(int rt, int fs) => (uint)(0x11 << 26 | 4 << 21 | rt << 16 | fs << 11);
    static uint Mfc1(int rt, int fs) => (uint)(0x11 << 26 | 0 << 21 | rt << 16 | fs << 11);
    static uint Dmfc1(int rt, int fs) => (uint)(0x11 << 26 | 1 << 21 | rt << 16 | fs << 11);
    static uint Ctc1(int rt, int fs) => (uint)(0x11 << 26 | 6 << 21 | rt << 16 | fs << 11);
    static uint Cfc1(int rt, int fs) => (uint)(0x11 << 26 | 2 << 21 | rt << 16 | fs << 11);
    static uint Fop(int fmt, int ft, int fs, int fd, int fn) => (uint)(0x11 << 26 | fmt << 21 | ft << 16 | fs << 11 | fd << 6 | fn);
    const int FmtS = 16, FmtD = 17, FmtW = 20;
    const uint Nop = 0, Eret = 0x42000018, Tlbwi = 0x42000002, Tlbp = 0x42000008;
    const uint Loop = 0x1000FFFF; // beq zero, zero, -1
    const int T0 = 8, T1 = 9, T2 = 10, T3 = 11, T4 = 12, A0 = 4;

    /// <summary>A machine with <paramref name="code"/> at 80001000h (big-endian, as RDRAM holds it), loops at the exception
    /// vectors, the CPU in kernel mode with CU0 / CU1 / FR set and the boot vectors off.</summary>
    static N64 Machine(params uint[] code)
    {
        var m = new N64();
        m.Rdp.Threaded = false;
        m.PowerOn();
        Put(m, 0x1000, code);
        Put(m, 0x000, [Loop, Nop]);
        Put(m, 0x180, [Loop, Nop]);
        m.Cpu.Status = 0x34000000;
        m.Cpu.Jump(0x80001000);
        return m;
    }

    static void Put(N64 m, uint at, uint[] words)
    {
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(m.Rdram.AsSpan((int)at + i * 4), words[i]);
        m.Cpu.InvalidateDecode();
    }

    /// <summary>Runs until the CPU reaches <paramref name="pc"/> (true) or <paramref name="max"/> instructions pass.</summary>
    static bool RunTo(N64 m, uint pc, int max = 2000)
    {
        for (int i = 0; i < max; i++)
        {
            if (m.Cpu.Pc == pc) return true;
            m.Cpu.Step();
            if (m.Cycles >= m.NextEvent) m.RunEvents();
        }
        return m.Cpu.Pc == pc;
    }

    static uint End(int words) => 0x80001000u + (uint)words * 4;

    // ------------------------------------------------------------------ the VR4300 (NEC VR4300 user's manual)

    static void CpuChecks()
    {
        // 32-bit results are sign-extended to 64 bits (manual 3.1): LUI 8000h gives FFFFFFFF80000000h, ADDIU wraps in 32 bits
        uint[] p =
        [
            Lui(T0, 0x8000), Addiu(T1, T0, -1), Ori(T2, 0, 1), R(0, T2, T2, 0, 0x3C) /* dsll32 t2,t2,0 */, Daddiu(T3, T2, -1),
            R(0, T3, T4, 4, 0x3B) /* dsra t4,t3,4 */, Loop,
        ];
        var m = Machine(p);
        RunTo(m, End(6));
        Check(m.Cpu.R[T0] == 0xFFFFFFFF80000000 && m.Cpu.R[T1] == 0x000000007FFFFFFF,
            $"VR4300: LUI sign-extends, ADDIU wraps in 32 bits (t0 {m.Cpu.R[T0]:X16}, t1 {m.Cpu.R[T1]:X16})");
        Check(m.Cpu.R[T2] == 0x100000000 && m.Cpu.R[T3] == 0xFFFFFFFF && m.Cpu.R[T4] == 0x0FFFFFFF,
            $"VR4300: DSLL32, DADDIU and DSRA work on 64 bits (t3 {m.Cpu.R[T3]:X16}, t4 {m.Cpu.R[T4]:X16})");

        // the delay slot runs after a taken branch; a branch-likely not taken skips its slot (manual 3.3)
        p =
        [
            I(4, 0, 0, 2) /* beq zero,zero,+2 */, Addiu(T0, 0, 5), Addiu(T0, 0, 7), I(0x15, 0, 0, 2) /* bnel zero,zero */, Addiu(T1, 0, 9),
            Addiu(T2, 0, 3), Loop,
        ];
        m = Machine(p);
        RunTo(m, End(6));
        Check(m.Cpu.R[T0] == 5 && m.Cpu.R[T1] == 0 && m.Cpu.R[T2] == 3,
            $"VR4300: the delay slot runs, a branch-likely not taken skips it (t0 {m.Cpu.R[T0]}, t1 {m.Cpu.R[T1]}, t2 {m.Cpu.R[T2]})");

        // JAL links 8 bytes on (past its slot)
        p = [I(3, 0, 0, 0) | ((0x80001010u >> 2) & 0x3FFFFFF), Nop, Loop, Nop, Loop];
        m = Machine(p);
        RunTo(m, 0x80001010);
        Check(m.Cpu.R[31] == 0xFFFFFFFF80001008, $"VR4300: JAL links past the delay slot (ra {m.Cpu.R[31]:X16})");

        // ADD's overflow: exception 12, EPC at the ADD; in a delay slot EPC at the branch and Cause.BD (manual 6.4)
        p = [Lui(T0, 0x7FFF), Ori(T0, T0, 0xFFFF), Addiu(T1, 0, 1), R(T0, T1, T2, 0, 0x20) /* add t2,t0,t1 */, Loop];
        m = Machine(p);
        RunTo(m, 0x80000180);
        Check(((m.Cpu.Cause >> 2) & 31) == 12 && (uint)m.Cpu.Epc == 0x8000100C && m.Cpu.R[T2] == 0 && (m.Cpu.Cause & 0x80000000) == 0 && (m.Cpu.Status & 2) != 0,
            $"VR4300: ADD overflow traps (code {(m.Cpu.Cause >> 2) & 31}, EPC {m.Cpu.Epc:X}, t2 unchanged, EXL set)");
        p = [Lui(T0, 0x7FFF), Ori(T0, T0, 0xFFFF), Addiu(T1, 0, 1), I(4, 0, 0, 4), R(T0, T1, T2, 0, 0x20), Loop];
        m = Machine(p);
        RunTo(m, 0x80000180);
        Check((uint)m.Cpu.Epc == 0x8000100C && (m.Cpu.Cause & 0x80000000) != 0, $"VR4300: an exception in a delay slot sets BD, EPC at the branch (EPC {m.Cpu.Epc:X})");

        // ERET returns to EPC and clears EXL
        p = [Lui(T0, 0x8000), Ori(T0, T0, 0x1010), Mtc0(T0, 14), Eret, Loop, Addiu(T3, 0, 42), Loop];
        m = Machine(p);
        m.Cpu.Status |= 2;
        RunTo(m, End(6));
        Check(m.Cpu.R[T3] == 42 && (m.Cpu.Status & 2) == 0, "VR4300: ERET returns to EPC with EXL cleared and no delay slot");

        // DMULTU, DDIV: 64-bit products and quotients in HI / LO
        p =
        [
            Addiu(T0, 0, -1), Addiu(T1, 0, 3), R(T0, T1, 0, 0, 0x1D) /* dmultu */, R(0, 0, T2, 0, 0x10) /* mfhi */, R(0, 0, T3, 0, 0x12) /* mflo */,
            Addiu(T0, 0, -7), Addiu(T1, 0, 2), R(T0, T1, 0, 0, 0x1E) /* ddiv */, R(0, 0, T4, 0, 0x12), R(0, 0, A0, 0, 0x10), Loop,
        ];
        m = Machine(p);
        RunTo(m, End(10), 4000);
        Check(m.Cpu.R[T2] == 2 && m.Cpu.R[T3] == 0xFFFFFFFFFFFFFFFD, $"VR4300: DMULTU (2^64-1) x 3 = 2:FFFF...FFFD (hi {m.Cpu.R[T2]:X}, lo {m.Cpu.R[T3]:X16})");
        Check((long)m.Cpu.R[T4] == -3 && (long)m.Cpu.R[A0] == -1, $"VR4300: DDIV -7 / 2 = -3 remainder -1 (lo {(long)m.Cpu.R[T4]}, hi {(long)m.Cpu.R[A0]})");

        // SD / LD round trip, LW sign-extends, LWU does not
        p = [Lui(T0, 0x8000), Ori(T0, T0, 0x4000), Lui(T1, 0x8123), Sd(T1, 0, T0), Ld(T2, 0, T0), Lw(T3, 0, T0), I(0x27, T0, T4, 0) /* lwu */, Loop];
        m = Machine(p);
        RunTo(m, End(7));
        Check(m.Cpu.R[T2] == 0xFFFFFFFF81230000 && m.Cpu.R[T3] == 0xFFFFFFFFFFFFFFFF && m.Cpu.R[T4] == 0xFFFFFFFF,
            $"VR4300: SD / LD keep 64 bits, LW sign-extends the high word, LWU does not (t2 {m.Cpu.R[T2]:X16}, t3 {m.Cpu.R[T3]:X16})");

        // Count / Compare: Count runs at half the CPU clock; reaching Compare sets IP7 (manual 6.3.4)
        p = [Addiu(T0, 0, 100), Mtc0(T0, 11), Mtc0(0, 9), Loop];
        m = Machine(p);
        RunTo(m, End(3));
        long start = m.Cycles;
        while (m.Cycles - start < 190) { m.Cpu.Step(); if (m.Cycles >= m.NextEvent) m.RunEvents(); }
        bool early = (m.Cpu.Cause & 0x8000) != 0;
        while (m.Cycles - start < 220) { m.Cpu.Step(); if (m.Cycles >= m.NextEvent) m.RunEvents(); }
        Check(!early && (m.Cpu.Cause & 0x8000) != 0, $"VR4300: Compare 100 sets IP7 after 200 CPU cycles, not before (Count {m.Cpu.Count})");

        // Count read back: 20 instructions after it was cleared it has counted about 10
        p = [Mtc0(0, 9), .. Enumerable.Repeat(Nop, 19), Mfc0(T1, 9), Loop];
        m = Machine(p);
        RunTo(m, End(21));
        Check(m.Cpu.R[T1] is >= 9 and <= 11, $"VR4300: Count reads half the CPU cycles (after 20 instructions: {m.Cpu.R[T1]})");

        // the timer interrupt is taken when IE and IM7 are set: exception 0 at 80000180h
        p = [Addiu(T0, 0, 20), Mtc0(T0, 11), Mtc0(0, 9), Lui(T1, 0x3400), Ori(T1, T1, 0x8001), Mtc0(T1, 12), Loop];
        m = Machine(p);
        bool taken = RunTo(m, 0x80000180, 200);
        Check(taken && ((m.Cpu.Cause >> 2) & 31) == 0, "VR4300: the Compare interrupt is taken with IE and IM7 set");

        // an address error: LW from an odd address, exception 4 with BadVAddr
        p = [Lui(T0, 0x8000), Ori(T0, T0, 0x4002), Lw(T1, 0, T0), Loop];
        m = Machine(p);
        RunTo(m, 0x80000180);
        Check(((m.Cpu.Cause >> 2) & 31) == 4 && (uint)m.Cpu.BadVAddr == 0x80004002, $"VR4300: a misaligned LW is an address error (BadVAddr {m.Cpu.BadVAddr:X})");
    }

    // ------------------------------------------------------------------ the FPU (manual chapter 7)

    static void FpuChecks()
    {
        // CVT.W.S of 2.5 and -2.5 under each rounding mode: nearest-even 2 / -2, toward zero 2 / -2, up 3 / -2, down 2 / -3
        int[][] want = [[2, -2], [2, -2], [3, -2], [2, -3]];
        bool ok = true;
        string got = "";
        for (int rm = 0; rm < 4; rm++)
        {
            uint[] p =
            [
                Addiu(T0, 0, rm), Ctc1(T0, 31), Lui(T1, 0x4020), Mtc1(T1, 0), Lui(T1, 0xC020), Mtc1(T1, 2),
                Fop(FmtS, 0, 0, 4, 36) /* cvt.w.s f4,f0 */, Fop(FmtS, 0, 2, 6, 36), Mfc1(T2, 4), Mfc1(T3, 6), Loop,
            ];
            var m = Machine(p);
            RunTo(m, End(10));
            int a = (int)m.Cpu.R[T2], b = (int)m.Cpu.R[T3];
            got += $" {a}/{b}";
            ok &= a == want[rm][0] && b == want[rm][1];
        }
        Check(ok, $"FPU: CVT.W.S rounds 2.5 and -2.5 by the FCR31 mode (got{got})");

        // 1 / 0: the Z flag and cause; with the Z enable set, a floating-point exception (code 15)
        uint[] q = [Lui(T0, 0x3F80), Mtc1(T0, 0), Mtc1(0, 2), Fop(FmtS, 2, 0, 4, 3) /* div.s f4,f0,f2 */, Cfc1(T1, 31), Mfc1(T2, 4), Loop];
        var mm = Machine(q);
        RunTo(mm, End(6));
        Check((mm.Cpu.R[T1] & 0x8020) == 0x8020 && (uint)mm.Cpu.R[T2] == 0x7F800000,
            $"FPU: 1 / 0 gives +infinity with the Z cause and flag (FCR31 {mm.Cpu.R[T1]:X8}, f4 {(uint)mm.Cpu.R[T2]:X8})");
        q = [Addiu(T0, 0, 0x400), Ctc1(T0, 31), Lui(T0, 0x3F80), Mtc1(T0, 0), Mtc1(0, 2), Fop(FmtS, 2, 0, 4, 3), Loop];
        mm = Machine(q);
        bool trap = RunTo(mm, 0x80000180);
        Check(trap && ((mm.Cpu.Cause >> 2) & 31) == 15, "FPU: with the Z enable, 1 / 0 raises the floating-point exception");

        // 1/3 in single: inexact; in double, the exact bits of the nearest double (3FD5555555555555h)
        q =
        [
            Lui(T0, 0x3F80), Mtc1(T0, 0), Fop(FmtS, 0, 0, 0, 33) /* cvt.d.s f0,f0 */, Lui(T0, 0x4008), Nop,
            Mtc1(0, 2), Mtc1(T0, 3) /* f2:f3 hold 3.0 in FR=0 pairs: high word in f3 */, Fop(FmtD, 2, 0, 4, 3) /* div.d */, Dmfc1(T2, 4), Loop,
        ];
        mm = Machine(q);
        mm.Cpu.Status = 0x30000000; // FR = 0: the 32 registers pair into 16 doubles
        RunTo(mm, End(9));
        Check(mm.Cpu.R[T2] == 0x3FD5555555555555, $"FPU: FR = 0 pairs f2 / f3 into one double; 1.0 / 3.0 = 3FD5555555555555h (got {mm.Cpu.R[T2]:X16})");

        // FR = 1: a double in one register, f3 is its own register
        q = [Addiu(T0, 0, 7), Mtc1(T0, 3), Fop(FmtW, 0, 3, 4, 33) /* cvt.d.w f4,f3 */, Dmfc1(T1, 4), Loop];
        mm = Machine(q);
        RunTo(mm, End(4));
        Check(mm.Cpu.R[T1] == 0x401C000000000000, $"FPU: FR = 1, CVT.D.W of 7 in odd f3 = 401C000000000000h (got {mm.Cpu.R[T1]:X16})");

        // the FPU unusable: COP1 with CU1 clear is exception 11, CE = 1
        q = [Mtc1(0, 0), Loop];
        mm = Machine(q);
        mm.Cpu.Status = 0x10000000;
        RunTo(mm, 0x80000180);
        Check(((mm.Cpu.Cause >> 2) & 31) == 11 && ((mm.Cpu.Cause >> 28) & 3) == 1, "FPU: COP1 with CU1 clear is coprocessor-unusable, CE 1");
    }

    // ------------------------------------------------------------------ the TLB (manual chapter 5)

    static void TlbChecks()
    {
        // map the 4 KB pages at 2000h / 3000h (VPN2 2000h) to physical 100000h / 101000h, global, valid, dirty
        uint lo0 = (0x100000 >> 12) << 6 | 0x7, lo1 = (0x101000 >> 12) << 6 | 0x7;
        uint[] p =
        [
            Lui(T0, (int)(lo0 >> 16)), Ori(T0, T0, (int)(lo0 & 0xFFFF)), Mtc0(T0, 2), Lui(T0, (int)(lo1 >> 16)), Ori(T0, T0, (int)(lo1 & 0xFFFF)), Mtc0(T0, 3),
            Ori(T0, 0, 0x2000), Mtc0(T0, 10), Mtc0(0, 5), Mtc0(0, 0), Tlbwi,
            Ori(T1, 0, 0x3004), Lw(T2, 0, T1), Ori(T1, 0, 0x2000), Mtc0(T1, 10), Tlbp, Mfc0(T3, 0), Loop,
        ];
        var m = Machine(p);
        BinaryPrimitives.WriteUInt32BigEndian(m.Rdram.AsSpan(0x101004), 0xCAFEF00D);
        RunTo(m, End(17));
        Check((uint)m.Cpu.R[T2] == 0xCAFEF00D, $"TLB: a load from 3004h maps through the odd page to 101004h (got {(uint)m.Cpu.R[T2]:X8})");
        Check(m.Cpu.R[T3] == 0, $"TLB: TLBP finds the entry at index 0 (Index {m.Cpu.R[T3]:X})");

        // a miss: the refill vector 80000000h, code 2 (TLBL), BadVAddr, Context's BadVPN2
        p = [Ori(T1, 0, 0x6008), Lw(T2, 0, T1), Loop];
        m = Machine(p);
        bool refill = RunTo(m, 0x80000000);
        Check(refill && ((m.Cpu.Cause >> 2) & 31) == 2 && (uint)m.Cpu.BadVAddr == 0x6008 && ((m.Cpu.Context >> 4) & 0x7FFFF) == 3,
            $"TLB: a miss goes to the refill vector with TLBL, BadVAddr 6008h, BadVPN2 3 (code {(m.Cpu.Cause >> 2) & 31})");

        // a store to a clean page (D = 0): TLB modification, code 1
        uint clean = (0x100000 >> 12) << 6 | 0x3;
        p =
        [
            Lui(T0, 0), Ori(T0, T0, (int)clean), Mtc0(T0, 2), Mtc0(T0, 3), Ori(T0, 0, 0x2000), Mtc0(T0, 10), Mtc0(0, 5), Mtc0(0, 0), Tlbwi,
            Ori(T1, 0, 0x2000), Sw(T1, 0, T1), Loop,
        ];
        m = Machine(p);
        RunTo(m, 0x80000180);
        Check(((m.Cpu.Cause >> 2) & 31) == 1, $"TLB: a store to a page without D is a TLB modification (code {(m.Cpu.Cause >> 2) & 31})");
    }

    // ------------------------------------------------------------------ the RSP's vector unit (n64brew "RSP CPU Core")

    static uint Lqv(int vt, int off, int rs) => (uint)(0x32 << 26 | rs << 21 | vt << 16 | 4 << 11 | (off & 0x7F));
    static uint Sqv(int vt, int off, int rs) => (uint)(0x3A << 26 | rs << 21 | vt << 16 | 4 << 11 | (off & 0x7F));
    static uint Vop(int fn, int vd, int vs, int vt, int e = 0) => (uint)(0x12 << 26 | 1 << 25 | e << 21 | vt << 16 | vs << 11 | vd << 6 | fn);
    static uint Cfc2(int rt, int rd) => (uint)(0x12 << 26 | 2 << 21 | rt << 16 | rd << 11);
    const uint Break = 0x0D;

    /// <summary>Runs an RSP vector operation on lanes <paramref name="a"/> and <paramref name="b"/> (v1 = a, v2 = b, v3 = the
    /// result): returns v3's lanes and VCC / VCO.</summary>
    static (short[] Res, uint Vco, uint Vcc) Vector(int fn, short[] a, short[] b, int e = 0, Action<Rsp>? before = null)
    {
        var m = new N64();
        m.PowerOn();
        var rsp = m.Rsp;
        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteInt16BigEndian(rsp.Mem.AsSpan(i * 2), a[i]);
            BinaryPrimitives.WriteInt16BigEndian(rsp.Mem.AsSpan(16 + i * 2), b[i]);
        }
        uint[] code = [Lqv(1, 0, 0), Lqv(2, 1, 0), Vop(fn, 3, 1, 2, e), Sqv(3, 2, 0), Cfc2(T0, 0), Cfc2(T1, 1), Break];
        for (int i = 0; i < code.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(rsp.Mem.AsSpan(0x1000 + i * 4), code[i]);
        before?.Invoke(rsp);
        rsp.Pc = 0; rsp.NextPc = 4;
        rsp.Status &= ~1u;
        rsp.RunUntilHalt(100);
        var res = new short[8];
        for (int i = 0; i < 8; i++) res[i] = BinaryPrimitives.ReadInt16BigEndian(rsp.Mem.AsSpan(32 + i * 2));
        return (res, rsp.R[T0], rsp.R[T1]);
    }

    /// <summary>VRCP or VRSQ (<paramref name="fn"/>) of <paramref name="input"/>, then VRCPH to read DIV_OUT: the 32-bit result.</summary>
    static uint Reciprocal(int fn, short input)
    {
        var m = new N64();
        m.PowerOn();
        var rsp = m.Rsp;
        BinaryPrimitives.WriteInt16BigEndian(rsp.Mem.AsSpan(16), input);
        // v3[1] = low half, then VRCPH puts DIV_OUT in v4[1]
        uint[] code = [Lqv(2, 1, 0), Vop(fn, 3, 1, 2, 8), Vop(0x32, 4, 1, 2, 8), Sqv(3, 2, 0), Sqv(4, 3, 0), Break];
        for (int i = 0; i < code.Length; i++) BinaryPrimitives.WriteUInt32BigEndian(rsp.Mem.AsSpan(0x1000 + i * 4), code[i]);
        rsp.Pc = 0; rsp.NextPc = 4;
        rsp.Status &= ~1u;
        rsp.RunUntilHalt(100);
        uint lo = BinaryPrimitives.ReadUInt16BigEndian(rsp.Mem.AsSpan(32 + 2)), hi = BinaryPrimitives.ReadUInt16BigEndian(rsp.Mem.AsSpan(48 + 2));
        return hi << 16 | lo;
    }

    static string Lanes(short[] v) => string.Join(",", v.Select(x => ((ushort)x).ToString("X4", Inv)));

    static void RspChecks()
    {
        short[] z = new short[8];
        // VADD saturates to signed 16 bits: 7FFF + 1 = 7FFF, -8000 + -1 = -8000, 1 + 2 = 3
        var r = Vector(0x10, [0x7FFF, -0x8000, 1, 0, 0, 0, 0, 0], [1, -1, 2, 0, 0, 0, 0, 0]);
        Check(r.Res[0] == 0x7FFF && r.Res[1] == -0x8000 && r.Res[2] == 3, $"RSP: VADD clamps to signed 16 bits ({Lanes(r.Res)})");
        // VADDC: unsigned carry into VCO; the result wraps: FFFF + 1 = 0 carry, 1 + 1 = 2 no carry
        r = Vector(0x14, [-1, 1, 0, 0, 0, 0, 0, 0], [1, 1, 0, 0, 0, 0, 0, 0]);
        Check(r.Res[0] == 0 && r.Res[1] == 2 && r.Vco == 0x0001, $"RSP: VADDC wraps and sets the carry in VCO (VCO {r.Vco:X4})");
        // VSUBC: borrow and not-equal flags: 1 - 2 borrows (VCO bit 0 and bit 8), 5 - 5 neither, 7 - 3 not equal (bit 10)
        r = Vector(0x15, [1, 5, 7, 0, 0, 0, 0, 0], [2, 5, 3, 0, 0, 0, 0, 0]);
        Check(r.Vco == 0x0501 && r.Res[0] == -1 && r.Res[2] == 4, $"RSP: VSUBC sets borrow and not-equal (VCO {r.Vco:X4})");
        // VMULF: (s * t * 2 + 8000h) >> 16, clamped: 4000h x 4000h = 2000h; -8000h x -8000h overflows to 7FFFh; 1 x 1 rounds to 0
        r = Vector(0x00, [0x4000, -0x8000, 1, -0x4000, 0, 0, 0, 0], [0x4000, -0x8000, 1, 0x4000, 0, 0, 0, 0]);
        Check(r.Res[0] == 0x2000 && r.Res[1] == 0x7FFF && r.Res[2] == 0 && r.Res[3] == -0x2000, $"RSP: VMULF rounds and clamps ({Lanes(r.Res)})");
        // VMULU: as VMULF, but negative results clamp to 0 and overflow to FFFFh
        r = Vector(0x01, [0x4000, -0x4000, -0x8000, 0, 0, 0, 0, 0], [0x4000, 0x4000, -0x8000, 0, 0, 0, 0, 0]);
        Check(r.Res[0] == 0x2000 && r.Res[1] == 0 && (ushort)r.Res[2] == 0xFFFF, $"RSP: VMULU clamps to unsigned ({Lanes(r.Res)})");
        // VMUDH then VSAR: s x t in the accumulator's high and middle parts: 3 x 4 = 12; 300h x 300h = 90000h clamps to 7FFFh
        r = Vector(0x07, [3, 0x300, -2, 0, 0, 0, 0, 0], [4, 0x300, 5, 0, 0, 0, 0, 0]);
        Check(r.Res[0] == 12 && r.Res[1] == 0x7FFF && r.Res[2] == -10, $"RSP: VMUDH multiplies and clamps the accumulator ({Lanes(r.Res)})");
        // VMUDN: unsigned s x signed t into the low and middle parts; the result is the low part: FFFFh x 2 = 1FFFEh -> FFFEh
        r = Vector(0x06, [-1, 3, 0, 0, 0, 0, 0, 0], [2, -1, 0, 0, 0, 0, 0, 0]);
        Check((ushort)r.Res[0] == 0xFFFE && (ushort)r.Res[1] == 0xFFFD, $"RSP: VMUDN gives the accumulator's low part ({Lanes(r.Res)})");
        // the element field: e = 8 (lane 0 of vt) broadcast to all lanes
        r = Vector(0x10, [1, 2, 3, 4, 5, 6, 7, 8], [10, 20, 30, 40, 50, 60, 70, 80], 8);
        Check(r.Res[0] == 11 && r.Res[7] == 18, $"RSP: element 8 broadcasts vt's lane 0 ({Lanes(r.Res)})");
        // e = 2 (0q): lanes 0,0,2,2,4,4,6,6
        r = Vector(0x10, z, [1, 2, 3, 4, 5, 6, 7, 8], 2);
        Check(r.Res[1] == 1 && r.Res[3] == 3 && r.Res[7] == 7, $"RSP: element 0q picks the even lanes in pairs ({Lanes(r.Res)})");
        // VLT: lanes where s < t set VCC; the result is the smaller
        r = Vector(0x20, [1, 5, -3, 4, 0, 0, 0, 0], [2, 5, -4, 9, 0, 0, 0, 0]);
        Check(r.Vcc == 0x09 && r.Res[0] == 1 && r.Res[2] == -4 && r.Res[3] == 4, $"RSP: VLT sets VCC where less and selects (VCC {r.Vcc:X4}, {Lanes(r.Res)})");
        // VEQ: equal lanes; VNE the others; VGE greater or equal
        r = Vector(0x21, [1, 5, 7, 4, 0, 0, 0, 0], [1, 6, 7, 3, 1, 1, 1, 1]);
        Check(r.Vcc == 0x05, $"RSP: VEQ sets VCC where equal (VCC {r.Vcc:X4})");
        r = Vector(0x23, [1, 5, 7, 4, 0, 0, 0, 0], [1, 6, 7, 3, 1, 1, 1, 1]);
        Check(r.Vcc == 0x0D, $"RSP: VGE sets VCC where greater or equal (VCC {r.Vcc:X4})");
        // VMRG: VCC picks s (set) or t
        r = Vector(0x27, [1, 2, 3, 4, 5, 6, 7, 8], [-1, -2, -3, -4, -5, -6, -7, -8], 0, rsp => { rsp.Vcc = 0x00AA; });
        Check(r.Res[0] == -1 && r.Res[1] == 2 && r.Res[6] == -7 && r.Res[7] == 8, $"RSP: VMRG selects by VCC ({Lanes(r.Res)})");
        // VCH: s = 5, t = 3 (same signs): s >= t sets the GE bit (VCC bits 8-15), result t; s = -5, t = 3: s + t <= 0 sets LE, result -t
        // lane 3: s = -5, t = 0 (signs differ): GE is t < 0 (clear), LE is s + t <= 0 (set), the result -t = 0
        r = Vector(0x25, [5, -5, 2, -5, 0, 0, 0, 0], [3, 3, 3, 0, 0, 0, 0, 0]);
        Check(r.Res[0] == 3 && r.Res[1] == -3 && r.Res[2] == 2 && r.Res[3] == 0 && (r.Vcc & 0x0101) == 0x0100 && (r.Vcc & 0x0002) == 0x0002 && (r.Vcc & 0x0808) == 0x0008,
            $"RSP: VCH clips to +/- t (VCC {r.Vcc:X4}, {Lanes(r.Res)})");
        // VAND / VXOR
        r = Vector(0x28, [0x0F0F, -1, 0, 0, 0, 0, 0, 0], [0x00FF, 0x1234, 0, 0, 0, 0, 0, 0]);
        Check(r.Res[0] == 0x000F && r.Res[1] == 0x1234, "RSP: VAND");
        // VABS: the sign of s applied to t; s = 0 gives 0; t = -8000h with s negative gives 7FFFh
        r = Vector(0x13, [-1, 0, 1, -1, 0, 0, 0, 0], [5, 5, 5, -0x8000, 0, 0, 0, 0]);
        Check(r.Res[0] == -5 && r.Res[1] == 0 && r.Res[2] == 5 && r.Res[3] == 0x7FFF, $"RSP: VABS ({Lanes(r.Res)})");
        // VRCP of 0: 7FFFFFFFh (the low half in the result lane)
        r = Vector(0x30, z, z);
        Check((ushort)r.Res[1] == 0xFFFF && r.Res[0] == 0, $"RSP: VRCP of 0 gives 7FFFFFFFh, its low half FFFFh in vd's lane de = 1 ({Lanes(r.Res)})");
        // the reciprocal and inverse square root ROMs as the n64-resources "rsp.md" document lists them: a power of two reads
        // entry 0 (FFFFh, not 0000h), and the square root's table half follows the parity of the leading one's position
        // (Mario Kart 64's clipped road triangles were lost with entry 0 as 0000h)
        (int In, int Fn, uint Want)[] divs = [(1, 0x30, 0x7FFFC000), (4, 0x30, 0x1FFFF000), (3, 0x30, 0x2AAAA000), (0x4000, 0x30, 0x0001FFFF),
            (4, 0x34, 0x3FFFE000), (2, 0x34, 0x5A824000), (3, 0x34, 0x49E68000), (16, 0x34, 0x1FFFF000), (-4, 0x30, ~0x1FFFF000u)];
        var badDiv = divs.Select(d => (d, Got: Reciprocal(d.Fn, (short)d.In))).Where(x => x.Got != x.d.Want)
            .Select(x => $"{(x.d.Fn == 0x30 ? "VRCP" : "VRSQ")}({x.d.In}) {x.Got:X8} want {x.d.Want:X8}").ToList();
        Check(badDiv.Count == 0, $"RSP: VRCP and VRSQ of powers of two and their neighbours give the ROM's values, DIV_OUT and the low half "
            + $"({divs.Length} inputs{(badDiv.Count == 0 ? "" : ": " + string.Join("; ", badDiv))})");

        // scalar: the decode cache is invalidated when IMEM is written by the CPU
        var m = new N64();
        m.PowerOn();
        m.Rsp.DecodeCache = true;
        uint[] code = [Addiu(T0, 0, 1), Break];
        for (int i = 0; i < 2; i++) BinaryPrimitives.WriteUInt32BigEndian(m.Rsp.Mem.AsSpan(0x1000 + i * 4), code[i]);
        m.Rsp.Pc = 0; m.Rsp.NextPc = 4; m.Rsp.Status &= ~1u;
        m.Rsp.RunUntilHalt(10);
        m.Write32(0x04001000, Ori(T0, 0, 2), ~0u); // another operation: the cache holds decoded operations
        m.Rsp.Pc = 0; m.Rsp.NextPc = 4; m.Rsp.Status &= ~1u;
        m.Rsp.RunUntilHalt(10);
        Check(m.Rsp.R[T0] == 2, $"RSP: a CPU write to IMEM replaces the cached decode (t0 {m.Rsp.R[T0]})");
        // and so does a DMA into IMEM: RDRAM 1000h (lui t0,3; break) to IMEM 0
        BinaryPrimitives.WriteUInt32BigEndian(m.Rdram.AsSpan(0x1000), Lui(T0, 3));
        BinaryPrimitives.WriteUInt32BigEndian(m.Rdram.AsSpan(0x1004), Break);
        m.Write32(0x04040000, 0x1000, ~0u);
        m.Write32(0x04040004, 0x1000, ~0u);
        m.Write32(0x04040008, 7, ~0u);
        m.Rsp.Pc = 0; m.Rsp.NextPc = 4; m.Rsp.Status &= ~1u;
        m.Rsp.RunUntilHalt(10);
        Check(m.Rsp.R[T0] == 0x30000, $"RSP: a DMA into IMEM replaces the cached decode (t0 {m.Rsp.R[T0]})");
        Check((m.Rsp.Status & 2) != 0, "RSP: BREAK halts and sets the broke bit");
    }

    // ------------------------------------------------------------------ the RDP (n64brew "Reality Display Processor/Commands")

    const uint Cbuf = 0x200000, Image = 0x100000, Tex = 0x180000;

    static N64 RdpMachine(params ulong[] commands)
    {
        var m = new N64();
        m.Rdp.Threaded = false;
        m.PowerOn();
        RunRdp(m, commands);
        return m;
    }

    static void RunRdp(N64 m, ulong[] commands)
    {
        for (int i = 0; i < commands.Length; i++) BinaryPrimitives.WriteUInt64BigEndian(m.Rdram.AsSpan((int)Cbuf + i * 8), commands[i]);
        m.Write32(0x04100000, Cbuf, ~0u);
        m.Write32(0x04100004, Cbuf + (uint)commands.Length * 8, ~0u);
        m.Rdp.WaitIdle();
    }

    static ushort Px(N64 m, int x, int y, int width = 64) => BinaryPrimitives.ReadUInt16BigEndian(m.Rdram.AsSpan((int)Image + (y * width + x) * 2));

    static ulong ColorImage16(int width) => 0x3FUL << 56 | 0UL << 53 | 2UL << 51 | (ulong)(uint)(width - 1) << 32 | Image;
    static ulong Scissor(int x0, int y0, int x1, int y1) => 0x2DUL << 56 | (ulong)(uint)(x0 * 4) << 44 | (ulong)(uint)(y0 * 4) << 32 | (ulong)(uint)(x1 * 4) << 12 | (ulong)(uint)(y1 * 4);
    static ulong OtherModes(int cycle, ulong extra = 0) => 0x2FUL << 56 | (ulong)(uint)cycle << 52 | extra;
    /// <summary>The combiner set to give the primitive colour and alpha in both cycles: (0 - 0) x 0 + PRIM.</summary>
    const ulong CombinePrim = 0x3CUL << 56 | 15UL << 52 | 31UL << 47 | 7UL << 44 | 7UL << 41 | 15UL << 37 | 31UL << 32 | 15UL << 28 | 15UL << 24
        | 7UL << 21 | 7UL << 18 | 3UL << 15 | 7UL << 12 | 3UL << 9 | 3UL << 6 | 7UL << 3 | 3UL;
    const ulong FullSync = 0x29UL << 56;

    static void RdpChecks()
    {
        // fill mode: a 16-bit fill colour alternates halves by x; the rectangle includes its lower-right edge in fill mode
        var m = RdpMachine(ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(3), 0x37UL << 56 | 0xF801_07C1UL, 0x36UL << 56 | (8UL * 4) << 44 | (4UL * 4) << 32 | (2UL * 4) << 12 | 1UL * 4, FullSync);
        Check(Px(m, 2, 1) == 0xF801 && Px(m, 3, 1) == 0x07C1 && Px(m, 9, 4) == 0 && Px(m, 1, 1) == 0 && Px(m, 2, 5) == 0,
            $"RDP: fill rectangle (2,1)-(8,4) inclusive, halves by x (got {Px(m, 2, 1):X4} {Px(m, 3, 1):X4} {Px(m, 8, 4):X4} {Px(m, 9, 4):X4})");
        Check(Px(m, 8, 4) == 0xF801, $"RDP: the fill colour's high half at even x (8,4) {Px(m, 8, 4):X4}");
        // the scissor clips the fill
        m = RdpMachine(ColorImage16(64), Scissor(0, 0, 4, 4), OtherModes(3), 0x37UL << 56 | 0xFFFF_FFFF, 0x36UL << 56 | (20UL * 4) << 44 | (20UL * 4) << 32, FullSync);
        Check(Px(m, 3, 3) == 0xFFFF && Px(m, 4, 3) == 0 && Px(m, 3, 4) == 0, "RDP: the scissor clips a fill at its right and bottom edges");

        // 1-cycle flat triangle (4,4)-(4,20)-(20,20) in the primitive colour: inside at (5,10), outside at (15,10); the major
        // edge on the left (lft = 1) runs down x = 4; the middle edge x = 4 + (y - 4)
        ulong prim = 0x3AUL << 56 | 0xFF00_00FFUL; // red, alpha FFh
        ulong tri0 = 0x08UL << 56 | 1UL << 55 | (ulong)(20 * 4) << 32 | (ulong)(20 * 4) << 16 | 4 * 4;
        ulong tri1 = 20UL << 48 | 0;                     // XL = 20.0, DxLDy = 0
        ulong tri2 = 4UL << 48 | 0;                      // XH = 4.0, DxHDy = 0
        ulong tri3 = 4UL << 48 | 1UL << 16;              // XM = 4.0, DxMDy = 1.0
        m = RdpMachine(ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(0), CombinePrim, prim, tri0, tri1, tri2, tri3, FullSync);
        ushort red = 0xF801;
        Check(Px(m, 5, 10) == red && Px(m, 9, 12) == red, $"RDP: a flat triangle covers its inside in the primitive colour ({Px(m, 5, 10):X4})");
        Check(Px(m, 15, 10) == 0 && Px(m, 3, 10) == 0 && Px(m, 5, 2) == 0 && Px(m, 5, 21) == 0, "RDP: the triangle leaves its outside untouched");

        // copy mode texture rectangle: a 4x4 RGBA16 texture (texel = 1000h + 10h * t + s), LOAD_TILE into TMEM, then drawn at
        // (10,20) with copy mode's dsdx = 4.0: pixel (10 + s, 20 + t) = texel (s, t)
        m = new N64();
        m.Rdp.Threaded = false;
        m.PowerOn();
        for (int t = 0; t < 4; t++)
            for (int s = 0; s < 4; s++) BinaryPrimitives.WriteUInt16BigEndian(m.Rdram.AsSpan((int)Tex + (t * 4 + s) * 2), (ushort)(0x1000 + 0x10 * t + s));
        ulong setTexImage = 0x3DUL << 56 | 0UL << 53 | 2UL << 51 | 3UL << 32 | Tex;
        ulong setTile = 0x35UL << 56 | 0UL << 53 | 2UL << 51 | 1UL << 41 | 0UL << 32 | 0UL << 24;
        ulong loadTile = 0x34UL << 56 | 0UL << 44 | 0UL << 32 | 0UL << 24 | (3UL * 4) << 12 | 3UL * 4;
        ulong texRect0 = 0x24UL << 56 | (13UL * 4) << 44 | (23UL * 4) << 32 | 0UL << 24 | (10UL * 4) << 12 | 20UL * 4;
        ulong texRect1 = 0UL << 48 | 0UL << 32 | (4UL << 10) << 16 | 1UL << 10;
        RunRdp(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(2), setTexImage, setTile, loadTile, 0x26UL << 56, texRect0, texRect1, FullSync]);
        Check(Px(m, 10, 20) == 0x1000 && Px(m, 13, 20) == 0x1003 && Px(m, 10, 23) == 0x1030 && Px(m, 12, 21) == 0x1012 && Px(m, 14, 20) == 0 && Px(m, 9, 20) == 0,
            $"RDP: LOAD_TILE and a copy-mode texture rectangle copy texels (got {Px(m, 10, 20):X4} {Px(m, 13, 20):X4} {Px(m, 10, 23):X4} {Px(m, 12, 21):X4})");

        // the Z buffer: a fill rectangle in 1-cycle mode with prim depth and z compare draws only where nearer than the buffer
        m = new N64();
        m.Rdp.Threaded = false;
        m.PowerOn();
        const uint zbuf = 0x140000;
        for (int x = 0; x < 64; x++) BinaryPrimitives.WriteUInt16BigEndian(m.Rdram.AsSpan((int)zbuf + x * 2), x < 8 ? (ushort)0x0000 : (ushort)0xFFFC);
        ulong zModes = 1UL << 2 /* z source prim */ | 1UL << 4 /* z compare */ | 1UL << 5 /* z update */;
        RunRdp(m, [ColorImage16(64), 0x3EUL << 56 | zbuf, Scissor(0, 0, 64, 64), OtherModes(0, zModes), CombinePrim, prim, 0x2EUL << 56 | 0x1000UL << 16,
            0x36UL << 56 | (16UL * 4) << 44 | (1UL * 4) << 32, FullSync]);
        Check(Px(m, 4, 0) == 0 && Px(m, 12, 0) == red, $"RDP: Z compare draws where the primitive depth is nearer only ({Px(m, 4, 0):X4} {Px(m, 12, 0):X4})");
        ushort zAfter = BinaryPrimitives.ReadUInt16BigEndian(m.Rdram.AsSpan((int)zbuf + 12 * 2));
        Check(zAfter != 0xFFFC, $"RDP: Z update writes the nearer depth ({zAfter:X4})");

        // the blender: 50% blend of the primitive colour (alpha 80h) over a white background in 16 bits:
        // P = combined (0), A = combined alpha (0), M = memory (1), B = 1 - A (0): (31 x 128 + 31 x 127) / 255 ~ 31 red, others 31 x 127 / 255 = 15
        m = new N64();
        m.Rdp.Threaded = false;
        m.PowerOn();
        for (int x = 0; x < 64; x++) BinaryPrimitives.WriteUInt16BigEndian(m.Rdram.AsSpan((int)Image + x * 2), 0xFFFF);
        // P = combined (m1a 0), A = combined alpha (m1b 0), M = memory (m2a 1: bits 22-23 and 20-21), B = 1 - A (m2b 0)
        ulong blend = 1UL << 14 /* force blend */ | 1UL << 6 /* image read */ | 1UL << 22 | 1UL << 20;
        RunRdp(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(0, blend), CombinePrim, 0x3AUL << 56 | 0xFF00_0080UL, 0x36UL << 56 | (4UL * 4) << 44 | (1UL * 4) << 32, FullSync]);
        ushort b = Px(m, 1, 0);
        int br = b >> 11, bg = (b >> 6) & 31, bb = (b >> 1) & 31;
        Check(br == 31 && bg is >= 15 and <= 16 && bb is >= 15 and <= 16, $"RDP: the blender mixes the primitive and memory colours by alpha ({b:X4}: {br},{bg},{bb})");
        // cvg_x_alpha with alpha_cvg_sel: a primitive alpha of 0 leaves no coverage, so nothing is written
        m = new N64();
        m.Rdp.Threaded = false;
        m.PowerOn();
        RunRdp(m, [ColorImage16(64), Scissor(0, 0, 64, 64), OtherModes(0, 1UL << 12 | 1UL << 13), CombinePrim, 0x3AUL << 56 | 0xFF00_0000UL,
            0x36UL << 56 | (4UL * 4) << 44 | (1UL * 4) << 32, FullSync]);
        Check(Px(m, 1, 0) == 0, $"RDP: coverage times a zero alpha writes nothing ({Px(m, 1, 0):X4})");
        Check(m.Rdp.FullSyncs >= 1 && (m.MiIntr & (1u << 5)) != 0 || m.EventAt[N64.EvDp] != long.MaxValue, "RDP: SYNC_FULL raises (or schedules) the DP interrupt");
    }

    // ------------------------------------------------------------------ DMA and interrupt timing (n64brew "Peripheral Interface", "MIPS Interface")

    static void DmaInterruptChecks()
    {
        var core = new Nintendo64();
        core.Machine.Rdp.Threaded = false;
        core.LoadRom(TestRom());
        var m = core.Machine;
        // PI: the cartridge's 4 KB from 10001000h to RDRAM 200000h; busy until the transfer time has passed, then the PI interrupt
        m.Write32(0x0430000C, 1u << 9, ~0u); // MI mask: set PI (the pairs clear / set: n64brew "MIPS Interface")
        m.Write32(0x04600000, 0x200000, ~0u);
        m.Write32(0x04600004, 0x10001000, ~0u);
        long start = m.Cycles;
        m.Write32(0x0460000C, 0xFFF, ~0u);
        bool busy = (m.Read32(0x04600010) & 1) != 0;
        long at = m.EventAt[N64.EvPi];
        bool copied = m.Rdram.AsSpan(0x200000, 0x1000).SequenceEqual(m.Cart.Rom.AsSpan(0x1000, 0x1000));
        while (m.Cycles < at) { m.Cycles = at; m.RunEvents(); }
        bool irq = (m.MiIntr & (1u << 4)) != 0;
        bool done = (m.Read32(0x04600010) & 1) == 0;
        Check(busy && copied && irq && done, $"PI: a 4 KB DMA copies, is busy {at - start} cycles, then raises the PI interrupt");
        // the transfer time follows the domain's timings: (PWD + RLS + 2) per halfword... at least 4 KB x 1 cycle
        Check(at - start is > 2048 and < 200000, $"PI: the 4 KB transfer takes {at - start} CPU cycles (domain 1 timing)");
        m.Write32(0x04600010, 2, ~0u);
        Check((m.MiIntr & (1u << 4)) == 0, "PI: writing the status register's bit 1 clears the interrupt");
        // the MI mask: an unmasked interrupt raises the CPU's IP2, masking it lowers IP2
        Check((m.Cpu.Cause & 0x400) == 0, "MI: no pending interrupt, IP2 clear");
        m.Irq(4);
        bool ip2 = (m.Cpu.Cause & 0x400) != 0;
        m.Write32(0x0430000C, 1u << 8, ~0u); // clear the PI mask
        Check(ip2 && (m.Cpu.Cause & 0x400) == 0, "MI: an unmasked interrupt raises IP2; masking it lowers IP2");
        // SI: a PIF RAM read DMA (64 bytes) completes after its time with the SI interrupt
        m.Write32(0x0430000C, 1u << 3, ~0u);
        m.Write32(0x04800000, 0x210000, ~0u);
        m.Write32(0x04800004, 0x1FC007C0, ~0u);
        Check((m.Read32(0x04800018) & 1) != 0, "SI: a DMA from PIF RAM is busy at first");
        long siAt = m.EventAt[N64.EvSi];
        m.Cycles = siAt; m.RunEvents();
        Check((m.MiIntr & (1u << 1)) != 0 && (m.Read32(0x04800018) & 0x1000) != 0, "SI: the DMA's end raises the SI interrupt and the status bit");
        // VI: the interrupt at the line VI_INTR names
        m.Write32(0x0440000C, 0x100, ~0u);
        m.Write32(0x0430000C, 1u << 7, ~0u);
        int lines = 0;
        while ((m.MiIntr & (1u << 3)) == 0 && lines < 2000) { m.Cycles = m.EventAt[N64.EvVi]; m.RunEvents(); lines++; }
        Check((m.MiIntr & (1u << 3)) != 0 && (m.Vi.VCurrent & 0x3FE) == 0x100, $"VI: the interrupt comes at half-line 100h (VI_CURRENT {m.Vi.VCurrent:X})");
        // AI: a buffer of 1000 samples at 32 kHz is busy for samples x CPU clock / rate
        m.Write32(0x04500010, (uint)(m.Vi.Clock / 32000 - 1), ~0u);
        m.Write32(0x04500008, 1, ~0u);
        m.Write32(0x04500000, 0x300000, ~0u);
        m.Write32(0x04500004, 4000, ~0u);
        Check((m.Read32(0x0450000C) & 0x40000000) != 0, $"AI: a queued buffer makes the AI busy (rate {m.Ai.SampleRate} Hz)");
    }

    /// <summary>A cartridge image of this test's own (N64Core.N64TestCartridge): a header naming the game "N64TEST" with code
    /// "NT", an IPL3 area of zeros, a program that counts frames into RDRAM at 7000h.</summary>
    internal static byte[] TestRom(string code = "NT") => N64TestCartridge.Build(code);

    // ------------------------------------------------------------------ joybus (n64brew "Joybus Protocol", "Controller Pak")

    static byte DataCrcReference(ReadOnlySpan<byte> data)
    {
        // CRC-8, polynomial 85h, initial 0, the data's bits most significant first, then eight zero bits (n64brew "Controller Pak")
        int crc = 0;
        for (int i = 0; i <= data.Length; i++)
            for (int bit = 7; bit >= 0; bit--)
            {
                int inBit = i < data.Length ? (data[i] >> bit) & 1 : 0;
                int top = (crc >> 7) & 1;
                crc = ((crc << 1) | inBit) & 0xFF;
                if (top != 0) crc ^= 0x85;
            }
        return (byte)crc;
    }

    static void JoybusChecks()
    {
        var m = new N64();
        m.PowerOn();
        var pif = m.Pif;
        pif.Connected = 0x1;
        pif.Paks[0] = N64Pak.ControllerPak;
        pif.Buttons[0] = 0x9000; // A + Start
        pif.StickX[0] = 50; pif.StickY[0] = -20;
        // channel 0: info (1 tx, 3 rx); channel 1: state (nothing connected: rx | 80h); end
        byte[] frame = [0x01, 0x03, 0x00, 0, 0, 0, 0x01, 0x04, 0x01, 0, 0, 0, 0, 0xFE];
        Array.Clear(pif.Ram);
        frame.CopyTo(pif.Ram, 0);
        pif.Ram[0x3F] = 0x01;
        pif.WriteRam32(0x3C, 0x00000001, 0xFF);
        pif.JoybusPending = true;
        pif.RunJoybus();
        Check(pif.Ram[3] == 0x05 && pif.Ram[4] == 0x00 && pif.Ram[5] == 0x01, $"Joybus: info gives controller 0500h with a pak present ({pif.Ram[3]:X2}{pif.Ram[4]:X2} {pif.Ram[5]:X2})");
        Check(pif.Ram[7] == 0x84, $"Joybus: a channel with no controller sets the rx byte's 80h bit ({pif.Ram[7]:X2})");
        // state on channel 0
        Array.Clear(pif.Ram);
        byte[] state = [0x01, 0x04, 0x01, 0, 0, 0, 0, 0xFE];
        state.CopyTo(pif.Ram, 0);
        pif.JoybusPending = true;
        pif.RunJoybus();
        Check(pif.Ram[3] == 0x90 && pif.Ram[4] == 0x00 && (sbyte)pif.Ram[5] == 50 && (sbyte)pif.Ram[6] == -20, "Joybus: state gives the buttons and the stick");
        // the frame runs again at every read until a write clears the joybus bit (libultra writes its pad frame once, then reads)
        long before = pif.PadReads;
        state.CopyTo(pif.Ram, 0);
        pif.WriteRam32(0x3C, 0x01, 0xFF);
        pif.RunJoybus();
        pif.RunJoybus();
        long twice = pif.PadReads - before;
        pif.WriteRam32(0x3C, 0x00, 0xFF);
        pif.RunJoybus();
        Check(twice == 2 && pif.PadReads - before == 2, $"Joybus: the frame runs at each read while the joybus bit was last written set ({twice}, then {pif.PadReads - before})");
        // pak write at 0000h (address CRC 0) and read back; the data CRC follows the published CRC-8
        var data = new byte[32];
        for (int i = 0; i < 32; i++) data[i] = (byte)(i * 7 + 1);
        Array.Clear(pif.Ram);
        pif.Ram[0] = 35; pif.Ram[1] = 1; pif.Ram[2] = 0x03; pif.Ram[3] = 0x00; pif.Ram[4] = 0x00;
        data.CopyTo(pif.Ram, 5);
        pif.Ram[38] = 0xFE;
        pif.JoybusPending = true;
        pif.RunJoybus();
        byte wantCrc = DataCrcReference(data);
        Check(pif.Ram[37] == wantCrc && pif.PakData.AsSpan(0, 32).SequenceEqual(data), $"Joybus: a pak write stores 32 bytes and answers their CRC ({pif.Ram[37]:X2}, want {wantCrc:X2})");
        Array.Clear(pif.Ram);
        pif.Ram[0] = 3; pif.Ram[1] = 33; pif.Ram[2] = 0x02; pif.Ram[3] = 0x00; pif.Ram[4] = 0x00; pif.Ram[38] = 0xFE;
        pif.JoybusPending = true;
        pif.RunJoybus();
        Check(pif.Ram.AsSpan(5, 32).SequenceEqual(data) && pif.Ram[37] == wantCrc, "Joybus: a pak read gives the data back with its CRC");
        Check(DataCrcReference(new byte[32]) == 0, "Joybus: the CRC of 32 zero bytes is 0");
        // the address CRC: address 8000h's five check bits are 01h (bit 15's table entry): a read of 8001h is valid
        pif.Paks[0] = N64Pak.RumblePak;
        Array.Clear(pif.Ram);
        pif.Ram[0] = 3; pif.Ram[1] = 33; pif.Ram[2] = 0x02; pif.Ram[3] = 0x80; pif.Ram[4] = 0x01; pif.Ram[38] = 0xFE;
        pif.JoybusPending = true;
        pif.RunJoybus();
        var rumble = new byte[32];
        Array.Fill(rumble, (byte)0x80);
        Check(pif.Ram.AsSpan(5, 32).SequenceEqual(rumble) && pif.Ram[37] == DataCrcReference(rumble), "Joybus: the Rumble Pak's 8000h reads 80h with a good CRC");
        // a bad address CRC: zeros and the inverted CRC
        Array.Clear(pif.Ram);
        pif.Ram[0] = 3; pif.Ram[1] = 33; pif.Ram[2] = 0x02; pif.Ram[3] = 0x80; pif.Ram[4] = 0x00; pif.Ram[38] = 0xFE;
        pif.JoybusPending = true;
        pif.RunJoybus();
        Check(pif.Ram[37] == 0xFF, $"Joybus: a read with a bad address CRC answers the inverted CRC ({pif.Ram[37]:X2})");
        // the rumble motor: a write of 01h bytes to C000h (address CRC of C000h: 01h ^ 1Ah = 1Bh)
        Array.Clear(pif.Ram);
        pif.Ram[0] = 35; pif.Ram[1] = 1; pif.Ram[2] = 0x03; pif.Ram[3] = 0xC0; pif.Ram[4] = 0x1B;
        pif.Ram.AsSpan(5, 32).Fill(0x01);
        pif.Ram[38] = 0xFE;
        pif.JoybusPending = true;
        pif.RunJoybus();
        Check(pif.Rumble[0], "Joybus: writing 01h to the Rumble Pak's C000h starts the motor");

        // EEPROM on the cartridge channel (channel 4: four skipped channels first): info 0080h for 4 Kbit, write then read a block
        var core = new Nintendo64();
        core.Machine.Rdp.Threaded = false;
        core.LoadRom(TestRom("SM")); // the game list names SM as 4 Kbit EEPROM
        pif = core.Machine.Pif;
        Array.Clear(pif.Ram);
        byte[] eep = [0, 0, 0, 0, 0x01, 0x03, 0x00, 0, 0, 0, 0xFE];
        eep.CopyTo(pif.Ram, 0);
        pif.JoybusPending = true;
        pif.RunJoybus();
        Check(pif.Ram[7] == 0x00 && pif.Ram[8] == 0x80, $"Joybus: the 4 Kbit EEPROM answers 0080h ({pif.Ram[7]:X2}{pif.Ram[8]:X2})");
        Array.Clear(pif.Ram);
        byte[] wr = [0, 0, 0, 0, 10, 1, 0x05, 3, 1, 2, 3, 4, 5, 6, 7, 8, 0, 0xFE];
        wr.CopyTo(pif.Ram, 0);
        pif.JoybusPending = true;
        pif.RunJoybus();
        Array.Clear(pif.Ram);
        byte[] rd = [0, 0, 0, 0, 2, 8, 0x04, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0xFE];
        rd.CopyTo(pif.Ram, 0);
        pif.JoybusPending = true;
        pif.RunJoybus();
        Check(pif.Ram.AsSpan(8, 8).SequenceEqual(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }) && core.Machine.Cart.Eeprom.AsSpan(24, 8).SequenceEqual(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }),
            "Joybus: an EEPROM block written at block 3 reads back (bytes 24-31)");
    }

    // ------------------------------------------------------------------ save types

    static void SaveTypeChecks()
    {
        Check(SaveList.Lookup("NSME") == N64SaveType.Eeprom4K && SaveList.Lookup("NYSE") == N64SaveType.Eeprom16K && SaveList.Lookup("CZLE") == N64SaveType.Sram
            && SaveList.Lookup("NZSE") == N64SaveType.FlashRam && SaveList.Lookup("N??E") == N64SaveType.Auto, "Save type: the game list (SM 4K, YS 16K, ZL SRAM, ZS Flash, unknown Auto)");
        // an unknown game that writes SRAM space becomes SRAM; FlashRAM's command register makes it FlashRAM
        var core = new Nintendo64();
        core.Machine.Rdp.Threaded = false;
        core.LoadRom(TestRom("Q1"));
        var cart = core.Machine.Cart;
        Check(cart.SaveType == N64SaveType.Auto, $"Save type: an unknown game starts undecided ({cart.SaveType})");
        cart.WriteSave32(0x08000010, 0x12345678);
        Check(cart.SaveType == N64SaveType.Sram && cart.ReadSave32(0x08000010) == 0x12345678, $"Save type: a write to the SRAM space makes it SRAM ({cart.SaveType})");
        core.LoadRom(TestRom("Q2"));
        cart = core.Machine.Cart;
        cart.WriteSave32(0x08010000, 0xE1000000); // FlashRAM: status mode
        Check(cart.SaveType == N64SaveType.FlashRam, $"Save type: a FlashRAM command makes it FlashRAM ({cart.SaveType})");
        // FlashRAM: erase a sector, write a page through the page buffer, read it back in read mode
        cart.WriteSave32(0x08010000, 0x4B000000); // erase sector 0
        cart.WriteSave32(0x08010000, 0x78000000);
        cart.WriteSave32(0x08010000, 0xD2000000); // execute
        cart.WriteSave32(0x08010000, 0xB4000000); // page write mode
        var page = new byte[128];
        for (int i = 0; i < 128; i++) page[i] = (byte)(i ^ 0x5A);
        Array.Copy(page, cart.FlashPage, 128);
        cart.WriteSave32(0x08010000, 0xA5000001); // write to page 1
        cart.WriteSave32(0x08010000, 0xD2000000);
        Check(cart.Flash.AsSpan(128, 128).SequenceEqual(page), "FlashRAM: a page written through the buffer lands at page 1");
        // the save override wins over the game list
        core = new Nintendo64 { SaveOverride = N64SaveType.Eeprom16K };
        core.Machine.Rdp.Threaded = false;
        core.LoadRom(TestRom("SM"));
        Check(core.Machine.Cart.SaveType == N64SaveType.Eeprom16K, "Save type: the user's override wins over the game list");
    }

    // ------------------------------------------------------------------ cartridge byte orders and the CIC

    static void CartridgeChecks()
    {
        var z64 = TestRom();
        var v64 = (byte[])z64.Clone();
        for (int i = 0; i < v64.Length; i += 2) (v64[i], v64[i + 1]) = (v64[i + 1], v64[i]);
        var n64 = (byte[])z64.Clone();
        for (int i = 0; i < n64.Length; i += 4) { Array.Reverse(n64, i, 4); }
        var a = new Cartridge(); a.Load(z64);
        var b = new Cartridge(); b.Load(v64);
        var c = new Cartridge(); c.Load(n64);
        Check(a.Rom.AsSpan().SequenceEqual(b.Rom) && a.Rom.AsSpan().SequenceEqual(c.Rom) && a.Title.StartsWith("N64TEST", StringComparison.Ordinal),
            $"Cartridge: .z64, .v64 and .n64 byte orders convert to the same image (title \"{a.Title}\")");
        Check(Cartridge.IsN64Rom(v64) && !Cartridge.IsN64Rom(new byte[0x2000]), "Cartridge: detection by the header's first word");
        Check(a.Cic == N64Cic.Unknown && Cartridge.Seed(N64Cic.Cic6102) == 0x3F && Cartridge.Seed(N64Cic.Cic6105) == 0x91 && Cartridge.Seed(N64Cic.Cic6103) == 0x78,
            "Cartridge: an unknown IPL3 is no CIC; the seeds from n64brew \"PIF-NUS\" (6102 3Fh, 6103 78h, 6105 91h)");
        // a game whose IPL3 is unknown boots past it: the first megabyte at the entry point, osMemSize at 80000318h
        var core = new Nintendo64();
        core.Machine.Rdp.Threaded = false;
        core.LoadRom(z64);
        var m = core.Machine;
        Check(m.Cpu.Pc == 0x80001000 && BinaryPrimitives.ReadUInt32BigEndian(m.Rdram.AsSpan(0x318)) == m.RdramSize
            && m.Rdram.AsSpan(0x1000, 0x100).SequenceEqual(z64.AsSpan(0x1000, 0x100)), "Boot: with no known IPL3, the game is loaded at its entry with osMemSize set");
    }

    // ------------------------------------------------------------------ save states

    static void StateChecks()
    {
        var core = new Nintendo64();
        core.Machine.Rdp.Threaded = false;
        core.LoadRom(TestRom());
        for (int i = 0; i < 30; i++) core.RunFrame();
        var state = core.SaveState();
        uint h0 = core.StateHash();
        for (int i = 0; i < 30; i++) core.RunFrame();
        uint h30 = core.StateHash();
        core.LoadState(state);
        Check(core.StateHash() == h0, "States: a load gives back the saved state's hash");
        for (int i = 0; i < 30; i++) core.RunFrame();
        Check(core.StateHash() == h30, "States: running on from a loaded state is deterministic");
        uint counter = BinaryPrimitives.ReadUInt32BigEndian(core.Machine.Rdram.AsSpan(0x7000));
        Check(counter > 1000, $"States: the test program ran (its counter {counter})");
        // a corrupted state is refused and leaves the machine as it was
        var bad = (byte[])state.Clone();
        bad[^5] ^= 0xFF;
        bool refused = false;
        try { core.LoadState(bad); } catch (InvalidDataException) { refused = true; }
        Check(refused && core.StateHash() == h30, "States: a damaged state is refused and the machine left as it was");
        var other = new Nintendo64();
        other.Machine.Rdp.Threaded = false;
        other.LoadRom(TestRom("ZZ"));
        refused = false;
        try { other.LoadState(state); } catch (InvalidDataException) { refused = true; }
        Check(refused, "States: a state of another game is refused");
        // run-ahead: speculation keeps the picture and the sound out
        core.BeginSpeculation();
        core.RunFrame();
        core.EndSpeculation();
        Check(!core.Speculating, "States: speculation begins and ends");
        // the battery: a Controller Pak written comes back after the cartridge's save
        core.Machine.Pif.PakData[5] = 0x42;
        var battery = core.GetBatteryRam();
        Check(battery != null && battery.Length == Pif.PakSize + 16 && battery[5] == 0x42, $"Battery: a Controller Pak's data is saved ({battery?.Length} bytes)");
        core.Machine.Pif.PakData[5] = 0;
        core.LoadBatteryRam(battery);
        Check(core.Machine.Pif.PakData[5] == 0x42, "Battery: the Controller Pak loads back");
        PakFormatChecks();
    }

    /// <summary>A new Controller Pak comes formatted (n64brew "Controller Pak/Filesystem"): a blank pak made games stop at
    /// their "corrupt Controller Pak" screen (Army Men: Sarge's Heroes, Midway's Greatest Arcade Hits).</summary>
    static void PakFormatChecks()
    {
        var core = new Nintendo64();
        core.Machine.Rdp.Threaded = false;
        core.LoadRom(TestRom("ZY"));
        var paks = core.Machine.Pif.PakData;
        bool ids = true;
        for (int p = 0; p < 4; p++)
            foreach (int at in new[] { 0x20, 0x60, 0x80, 0xC0 })
            {
                var id = paks.AsSpan(p * Pif.PakSize + at, 32);
                int sum = 0;
                for (int i = 0; i < 0x1C; i += 2) sum += BinaryPrimitives.ReadUInt16BigEndian(id[i..]);
                ushort c1 = BinaryPrimitives.ReadUInt16BigEndian(id[0x1C..]), c2 = BinaryPrimitives.ReadUInt16BigEndian(id[0x1E..]);
                ids &= c1 == (ushort)sum && c2 == (ushort)(0xFFF2 - c1) && (id[0x19] & 1) == 1 && id[0x1A] == 1;
            }
        Check(ids, "Controller Pak: a new pak's four ID blocks have the device id, one bank and both checksums right");
        bool tables = true;
        for (int t = 1; t <= 2; t++)
        {
            var page = paks.AsSpan(t * 0x100, 0x100);
            int s = 0;
            for (int i = 2; i < 0x100; i++) s += page[i];
            tables &= page[1] == (byte)s && page[0] == 0;
            for (int pg = 1; pg < 128; pg++) tables &= BinaryPrimitives.ReadUInt16BigEndian(page[(pg * 2)..]) == (pg < 5 ? 0 : 3);
        }
        Check(tables, "Controller Pak: the page table and its copy have pages 1-4 reserved, 5-127 free and their sum in byte 1");
        Check(paks.AsSpan(0x300, 0x200).IndexOfAnyExcept((byte)0) < 0, "Controller Pak: the note table is empty");
        var battery = core.GetBatteryRam();
        Check(battery == null || battery.Length <= Cartridge.FlashSize, $"Controller Pak: an untouched pak is not written to the battery file ({battery?.Length} bytes)");
        core.LoadBatteryRam(new byte[512]);
        Check(paks.AsSpan(0, Pif.PakSize).SequenceEqual(ControllerPakFormat.Empty), "Controller Pak: a save without paks leaves them formatted");
    }

    // ------------------------------------------------------------------ disassembly

    static void DisasmChecks()
    {
        static string D(uint w, bool rsp = false, long pc = 0x80001000)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b, w);
            return (rsp ? DisasmVr4300.Rsp : DisasmVr4300.Instance).Decode(b, pc, 0).Text;
        }
        Check(D(Addiu(29, 29, -32)) == "addiu sp,sp,-$20" && D(Lui(T0, 0x8000)) == "lui t0,$8000" && D(Ld(T1, 16, 29)) == "ld t1,$10(sp)",
            $"Disassembly: VR4300 ({D(Addiu(29, 29, -32))}, {D(Ld(T1, 16, 29))})");
        Check(D(I(0x15, T0, 0, 2)) == "bnel t0,zero,$8000100C" && D(Eret) == "eret" && D(Fop(FmtD, 2, 0, 4, 3)) == "div.d f4,f0,f2",
            $"Disassembly: branch-likely, ERET, FPU ({D(I(0x15, T0, 0, 2))}, {D(Fop(FmtD, 2, 0, 4, 3))})");
        Check(D(Vop(0x00, 3, 1, 2, 8), true) == "vmulf $v3,$v1,$v2[0]" && D(Lqv(1, 1, 4), true) == "lqv $v1[0],$10(a0)",
            $"Disassembly: RSP vector ({D(Vop(0x00, 3, 1, 2, 8), true)}, {D(Lqv(1, 1, 4), true)})");
        Check(D(Ld(T1, 16, 29), true).StartsWith("dw", StringComparison.Ordinal), "Disassembly: the RSP has no LD");
    }
}
