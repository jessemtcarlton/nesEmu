using System.Globalization;

namespace Feasibility;

/// <summary>Hand-written instruction sequences with results worked out from the CPU manuals, run on the interpreter and
/// the recompiler: the decoders' semantics where the engines alone cannot tell (they could agree and both be wrong).</summary>
public static class KnownAnswers
{
    sealed record Case(string Name, Isa Isa, uint Base, uint[] Words, bool Half, (int Reg, ulong Value)[] Expect);

    static IEnumerable<Case> Cases()
    {
        yield return new Case("mips", new MipsIsa(MipsVariant.R3000A), 0x80010000,
        [
            0x3C088000, // lui t0, 0x8000
            0x35080001, // ori t0, t0, 1
            0x2409FFFF, // addiu t1, zero, -1
            0x0128502B, // sltu t2, t1, t0
            0x0109582A, // slt t3, t0, t1
            0x00086103, // sra t4, t0, 4
            0x01090018, // mult t0, t1
            0x00006812, // mflo t5
            0x08004008, // j 0x80010020 (itself)
            0x00000000,
        ], false,
        [(8, 0xFFFFFFFF80000001), (9, ulong.MaxValue), (10, 0), (11, 1), (12, 0xFFFFFFFFF8000000), (13, 0x7FFFFFFF)]);

        yield return new Case("arm", new ArmIsa(), 0x00010000,
        [
            0xE3A00001, // mov r0, #1
            0xE2501002, // subs r1, r0, #2
            0x43A02005, // movmi r2, #5
            0x03A03007, // moveq r3, #7
            0xE2914001, // adds r4, r1, #1
            0x02855009, // addeq r5, r5, #9
            0xE1A06101, // mov r6, r1, lsl #2
            0xEAFFFFFE, // b .
        ], false,
        [(1, 0xFFFFFFFF), (2, 5), (3, 0), (4, 0), (5, 9), (6, 0xFFFFFFFC), (Reg.Z, 1), (Reg.C, 1)]);

        yield return new Case("ppc", new PpcIsa(), 0x80010000,
        [
            0x38600005, // li r3, 5
            0x38800007, // li r4, 7
            0x7C032000, // cmpw r3, r4
            0x41800008, // blt +8
            0x38A00001, // li r5, 1
            0x38C00002, // li r6, 2
            0x54872036, // rlwinm r7, r4, 4, 0, 27
            0x7D034850, // subf r8, r3, r9 (r9 = 0)
            0x48000000, // b .
        ], false,
        [(5, 0), (6, 2), (7, 0x70), (8, 0xFFFFFFFB), (Reg.Cr, 0x80000000)]);

        yield return new Case("jaguar", new JaguarIsa(), 0x00030000,
        [
            35u << 10 | 5u << 5 | 0, // moveq #5, r0
            35u << 10 | 7u << 5 | 1, // moveq #7, r1
            4u << 10 | 1u << 5 | 0,  // sub r1, r0: r0 = -2, N, C (borrow)
            53u << 10 | 2u << 5 | 0x18, // jr n set, +2 (over the delay slot and the moveq #1)
            57u << 10,               // nop (delay slot)
            35u << 10 | 1u << 5 | 2, // moveq #1, r2 (skipped)
            35u << 10 | 3u << 5 | 3, // moveq #3, r3
            53u << 10 | 31u << 5,    // jr t, . (itself)
            57u << 10,
        ], true,
        [(0, 0xFFFFFFFE), (2, 0), (3, 3), (Reg.N, 1), (Reg.C, 1), (Reg.Z, 0)]);
    }

    public static int Run(Action<string> log)
    {
        int failures = 0;
        foreach (var c in Cases())
        {
            foreach (var engine in new[] { Engine.Interpreter, Engine.Recompiler })
            {
                var bus = new GuestBus(c.Isa.BigEndian);
                var ram = new byte[1 << 20];
                bus.Map(c.Base & 0xFFF00000, ram.Length, ram);
                for (int i = 0; i < c.Words.Length; i++)
                {
                    if (c.Half) bus.Write16(c.Base + (uint)i * 2, (ushort)c.Words[i]);
                    else bus.Write32(c.Base + (uint)i * 4, c.Words[i]);
                }
                var s = new CpuState { Pc = c.Base };
                if (engine == Engine.Interpreter) new Interpreter(c.Isa, s, bus).Run(200);
                else new Recompiler(c.Isa, s, bus).Run(200);
                var bad = new List<string>();
                foreach (var (reg, value) in c.Expect)
                {
                    ulong got = s.R[reg];
                    if (got != value) bad.Add(string.Create(CultureInfo.InvariantCulture, $"r{reg} {got:X}, expected {value:X}"));
                }
                if (c.Isa.Unknown != 0) bad.Add("unknown instructions");
                log((bad.Count == 0 ? "ok   " : "FAIL ") + $"known answers {c.Name,-7} {engine}" + (bad.Count == 0 ? "" : ": " + string.Join("; ", bad)));
                if (bad.Count != 0) failures++;
            }
        }
        return failures;
    }
}
