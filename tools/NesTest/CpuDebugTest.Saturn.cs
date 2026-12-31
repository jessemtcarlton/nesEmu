using NesCore.Inspect.Cpu;
using NesCore.Systems;
using SaturnCore;

static partial class CpuDebugTest
{
    /// <summary>The Saturn's program in high work RAM (no BIOS: <see cref="Saturn.LoadProgram"/>), run by the master and, once
    /// SSHON has started it from the same reset vector, by the slave: a table byte read through R1, a count in R3 and a call whose
    /// return writes the count through R5 in its delay slot.</summary>
    const string SaturnProgram = """
                .org 0x06004000
        start:
                mov.l tab_a,r1
                mov.l var_a,r5
                mov #0,r3
                mov #0,r4
        loop:
                mov.b @r1,r2
                add #1,r3
                bsr sub
                nop
                bra loop
                nop
        sub:
                add #1,r4
                rts
                mov.l r4,@r5
                .align 4
        tab_a:  .long 0x06005000
        var_a:  .long 0x06005100
        """;

    const uint SaturnBase = 0x06004000;

    static void MoreSaturn()
    {
        var code = new AsmSh2().AssembleText(SaturnProgram, ".", "cpudebugtest-saturn.s", SaturnBase, 0x40);
        (IConsoleCore, ICpuDebugger, Action) Make()
        {
            var core = new Saturn();
            core.LoadProgram(code, SaturnBase, SaturnBase, m =>
            {
                m.Poke8(0x06005000, 0x5A); // the table
                m.Smpc.Write(0x2010001F, SaturnCore.Smpc.Sshon); // the slave runs the same program
            });
            return (core, core, () => core.RunFrame());
        }
        var (_, dbg, frame) = Make();
        var names = dbg.DebugCpus.Select(c => c.Name).ToArray();
        Check(names is ["Master SH-2", "Slave SH-2"], $"Saturn: the debugger lists the master and the slave SH-2 ({string.Join(", ", names)})");
        const long loop = SaturnBase + 8, call = SaturnBase + 0x0C, after = SaturnBase + 0x10, sub = SaturnBase + 0x14;
        for (int cpu = 0; cpu < 2; cpu++)
        {
            (_, dbg, frame) = Make();
            Extras(new Probe("Saturn", cpu, loop, SaturnBase + 0x13, "R3 == 9", c => c.GetRegister(3) == 9), dbg, frame);
            LinkSteps("Saturn", Make, cpu, call, after, sub, 4);
            AccessSteps(new AccessProbe("Saturn", cpu, loop, 0x06005000, loop + 2, _ => (0x06005100, 0x06005103), after, after), Make);
        }
        IdleTwin("Saturn (master SH-2)", Make, 0, 0x0600FFFE, 0x06005000, 0x060051FF, "PC == $1", 10);
        IdleTwin("Saturn (slave SH-2)", Make, 1, 0x0600FFFE, 0x06005000, 0x060051FF, "PC == $1", 10);
    }
}
