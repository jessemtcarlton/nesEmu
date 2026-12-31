using NesCore.Inspect.Cpu;
using NesCore.Systems;
using VbCore;

static partial class CpuDebugTest
{
    /// <summary>The V810's program starts at the ROM's first byte, which the reset vector's JR reaches at 07FF0000h (the 64 KB ROM
    /// mirrors through 07000000h-07FFFFFFh): MOVHI 0700h,r0,r1 / MOVEA 1000h,r1,r1 / loop: LD.B 0[r1],r2 / ADD 1,r3 / JAL sub /
    /// BR loop / sub: ADD 1,r4 / ST.B r4,0[r1] (a write the ROM ignores, for the write breakpoint) / JMP [r31].</summary>
    const uint VbBase = 0x07FF0000;

    internal static byte[] V810Rom()
    {
        var rom = new byte[0x10000];
        ushort[] code = [0xBC20, 0x0700, 0xA021, 0x1000, 0xC041, 0x0000, 0x4461, 0xAC00, 0x0006, 0x8BF6, 0x4481, 0xD081, 0x0000, 0x181F];
        for (int i = 0; i < code.Length; i++) { rom[i * 2] = (byte)code[i]; rom[i * 2 + 1] = (byte)(code[i] >> 8); }
        // the reset vector at FFFFFFF0h: JR -FFF0h, to FFFF0000h, the ROM's first byte
        rom[0xFFF0] = 0xFF; rom[0xFFF1] = 0xAB; rom[0xFFF2] = 0x10; rom[0xFFF3] = 0x00;
        rom[0x1000] = 0x5A; // the table
        return rom;
    }

    static void MoreV810()
    {
        (IConsoleCore, ICpuDebugger, Action) Make()
        {
            var vb = new Vb();
            vb.Load(V810Rom());
            return (vb, vb, vb.RunFrame);
        }
        var (_, dbg, frame) = Make();
        Extras(new Probe("Virtual Boy", 0, VbBase + 8, VbBase + 0x13, "R3 == 9", c => c.GetRegister(3) == 9, 8, 0x1000, 0x2000), dbg, frame);
        LinkSteps("Virtual Boy", Make, 0, VbBase + 0x0E, VbBase + 0x12, VbBase + 0x14, 4);
        AccessSteps(new AccessProbe("Virtual Boy", 0, VbBase + 8, 0x07001000, VbBase + 0x0C, _ => (0x07001000, 0x07001000), VbBase + 0x1A, VbBase + 0x12), Make);
        IdleTwin("Virtual Boy (V810)", Make, 0, 0x06FFFFFF, 0x05000000, 0x0500FFFF, "PC == $1");
    }

    /// <summary>Step into, step over and step out (on the processors whose calls keep the return address in a register, and the
    /// others): a breakpoint
    /// on the call at <paramref name="call"/>; step over runs the subroutine whole (register <paramref name="counter"/>, which it
    /// increments, goes up by one) and stops at <paramref name="after"/>; at the next call step into stops at the subroutine's
    /// first instruction <paramref name="sub"/>, and step out comes back to <paramref name="after"/>.</summary>
    static void LinkSteps(string sys, Func<(IConsoleCore Core, ICpuDebugger Debugger, Action Frame)> make, int cpuIndex, long call, long after, long sub, int counter)
    {
        var (_, dbg, frame) = make();
        var s = new CpuDebugSession(dbg, null);
        var hook = s.Hooks[cpuIndex];
        var cpu = hook.Cpu;
        string who = $"{sys} ({cpu.Name})";
        bool stop = false;
        var thread = new Thread(() => { while (!Volatile.Read(ref stop)) frame(); }) { IsBackground = true, Name = "cpudebugtest steps" };
        bool Stopped() => s.WaitForStop(20000);
        var bp = hook.Add(CpuBreakKind.Exec, call, call);
        thread.Start();
        try
        {
            bool st = Stopped();
            Check(st && cpu.Pc == call && (cpu.Disassemble(call).Flow & DisasmFlow.Call) != 0, $"{who}: stopped on the call at ${call:X} (at ${cpu.Pc:X})");
            hook.Remove(bp);
            long n0 = cpu.GetRegister(counter);
            s.StepOver(hook);
            st = Stopped();
            Check(st && cpu.Pc == after && cpu.GetRegister(counter) == n0 + 1, $"{who}: step over runs the call whole and stops after it (at ${cpu.Pc:X}, counter {n0} -> {cpu.GetRegister(counter)})");
            hook.Add(CpuBreakKind.Exec, call, call);
            s.Continue();
            st = Stopped();
            hook.Remove(hook.Breakpoints[0]);
            s.StepInto(hook);
            st &= Stopped();
            Check(st && cpu.Pc == sub, $"{who}: step into a call stops at the subroutine (at ${cpu.Pc:X})");
            s.StepOut(hook);
            st = Stopped();
            Check(st && cpu.Pc == after, $"{who}: step out runs to the instruction after the call (at ${cpu.Pc:X})");
        }
        finally
        {
            Volatile.Write(ref stop, true);
            s.Release();
            thread.Join(20000);
        }
    }
}
