using MdCore;
using NesCore.Inspect.Cpu;

/// <summary>
/// cpudebugtest: the processor debugger (src/NesCore/Inspect/Cpu) on a Mega Drive program built with <see cref="Asm68k"/>: an
/// execute breakpoint stops before its instruction, a step runs one instruction (its documented clocks), step into, step out
/// and step over, write and read breakpoints, a condition, the cycle count at a conditional stop against the 68000's documented
/// instruction times, the trace log, and that releasing the session leaves the console running as if it had never been there.
/// </summary>
static partial class CpuDebugTest
{
    static int _fail;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what);
        if (!ok) _fail++;
    }

    const uint Entry = 0x200;

    // entry: moveq #0,d0 / jsr sub / after1: jsr sub / after2: moveq #1,d1 / move.w d1,$FF0010 / move.w $FF0010,d3
    // loop: addq.l #1,d0 / mid: nop / bra.w loop / sub: addq.l #1,d2 / rts
    internal static (byte[] Rom, Asm68k Asm) Program()
    {
        var a = new Asm68k(Entry);
        a.Label("entry").Moveq(0, 0)
         .Jsr(Asm68k.Ea.At("sub")).Label("after1")
         .Jsr(Asm68k.Ea.At("sub")).Label("after2")
         .Moveq(1, 1)
         .Move('w', Asm68k.Ea.D(1), Asm68k.Ea.AbsL(0xFF0010)).Label("read")
         .Move('w', Asm68k.Ea.AbsL(0xFF0010), Asm68k.Ea.D(3))
         .Label("loop").Addq('l', 1, Asm68k.Ea.D(0))
         .Label("mid").Nop()
         .B("ra", "loop")
         .Label("sub").Addq('l', 1, Asm68k.Ea.D(2))
         .Rts();
        var code = a.Build();
        var rom = new byte[0x10000];
        void L(int at, uint v) { rom[at] = (byte)(v >> 24); rom[at + 1] = (byte)(v >> 16); rom[at + 2] = (byte)(v >> 8); rom[at + 3] = (byte)v; }
        L(0, 0x00FFFE00);
        L(4, Entry);
        for (int v = 2; v < 64; v++) L(v * 4, Entry); // every other vector: back to the start
        System.Text.Encoding.ASCII.GetBytes("SEGA MEGA DRIVE ").CopyTo(rom, 0x100);
        code.CopyTo(rom, (int)Entry);
        return (rom, a);
    }

    public static int Run(string[] args)
    {
        _fail = 0;
        if (args.Contains("--more"))
        {
            // the processors added last alone (CpuDebugTest.More.cs), or the ones named after --more ("--more gw,jaguar")
            int at = Array.IndexOf(args, "--more");
            More(at + 1 < args.Length && !args[at + 1].StartsWith('-') ? args[at + 1] : null);
            Console.WriteLine(_fail == 0 ? "cpudebugtest: all passed" : $"cpudebugtest: {_fail} check(s) FAILED");
            return _fail == 0 ? 0 : 1;
        }
        if (args.Contains("--extras"))
        {
            // the per-processor checks alone (a mutation that stops everything hangs the older checks before them)
            Extras();
            Console.WriteLine(_fail == 0 ? "cpudebugtest: all passed" : $"cpudebugtest: {_fail} check(s) FAILED");
            return _fail == 0 ? 0 : 1;
        }
        var (rom, asm) = Program();
        var md = new Md();
        md.Load(rom, "debugtest.bin");
        var dbg = (ICpuDebugger)md;
        Check(dbg.DebugCpus.Count == 2 && dbg.DebugCpus[0].Name == "Main 68000" && dbg.DebugCpus[1].Name == "Z80",
            "mega drive: the debugger lists the main 68000 and the Z80");
        var session = new CpuDebugSession(dbg, null);
        var hook = session.Hooks[0];
        var cpu = hook.Cpu;
        hook.Add(CpuBreakKind.Exec, Entry, Entry);
        bool stop = false;
        var thread = new Thread(() => { while (!Volatile.Read(ref stop)) md.RunFrame(); }) { IsBackground = true, Name = "cpudebugtest emulation" };
        thread.Start();
        try { Steps(session, hook, cpu, asm); }
        finally
        {
            Volatile.Write(ref stop, true);
            session.Release();
            thread.Join(10000);
        }
        Check(!thread.IsAlive, "mega drive: releasing the session lets the stopped console run on and finish");
        Check(md.Cpu.Debug == null && md.Z80.Debug == null, "mega drive: releasing the session takes every processor's hook away");
        Untouched(rom);
        Pce(); // CpuDebugTest.Pce.cs
        Extras(); // CpuDebugTest.Extras.cs
        Console.WriteLine(_fail == 0 ? "cpudebugtest: all passed" : $"cpudebugtest: {_fail} check(s) FAILED");
        return _fail == 0 ? 0 : 1;
    }

    static void Steps(CpuDebugSession s, CpuDebugHook hook, DebugCpu cpu, Asm68k asm)
    {
        bool Stopped() => s.WaitForStop(10000);
        long D(int n) => cpu.GetRegister(n);
        Check(Stopped() && cpu.Pc == Entry && s.StoppedOn == hook, $"68000: an execute breakpoint stops before the instruction at ${Entry:X} (stopped at ${cpu.Pc:X})");
        hook.Remove(hook.Breakpoints[0]);
        long c0 = cpu.Cycles;
        s.StepInto(hook);
        Check(Stopped() && cpu.Pc == Entry + 2 && cpu.Cycles - c0 == 4,
            $"68000: a step runs one instruction, MOVEQ in its 4 clocks (now ${cpu.Pc:X}, {cpu.Cycles - c0} clocks)");
        long sp = cpu.StackPointer;
        s.StepInto(hook);
        Check(Stopped() && cpu.Pc == asm.AddressOf("sub") && cpu.StackPointer == sp - 4,
            $"68000: step into a JSR stops at the subroutine with the return address pushed (now ${cpu.Pc:X})");
        s.StepOut(hook);
        Check(Stopped() && cpu.Pc == asm.AddressOf("after1") && D(2) == 1 && cpu.StackPointer == sp,
            $"68000: step out runs to the instruction after the call (now ${cpu.Pc:X}, D2 = {D(2)})");
        s.StepOver(hook);
        Check(Stopped() && cpu.Pc == asm.AddressOf("after2") && D(2) == 2,
            $"68000: step over runs the whole call and stops after it (now ${cpu.Pc:X}, D2 = {D(2)})");
        var w = hook.Add(CpuBreakKind.Write, 0xFF0010, 0xFF0011);
        s.Continue();
        Check(Stopped() && cpu.Pc == asm.AddressOf("read") && cpu.Peek(0xFF0011) == 1 && s.Reason.StartsWith("write of $FF0010", StringComparison.Ordinal),
            $"68000: a write breakpoint stops after the writing instruction ({s.Reason}, now ${cpu.Pc:X})");
        hook.Remove(w);
        var r = hook.Add(CpuBreakKind.Read, 0xFF0010, 0xFF0011);
        s.Continue();
        Check(Stopped() && cpu.Pc == asm.AddressOf("loop") && D(3) == 1,
            $"68000: a read breakpoint stops after the reading instruction (now ${cpu.Pc:X}, D3 = {D(3)})");
        hook.Remove(r);
        long atLoop = cpu.Cycles;
        hook.Add(CpuBreakKind.Exec, asm.AddressOf("mid"), asm.AddressOf("mid"), "D0 == 5");
        s.Continue();
        bool condStop = Stopped();
        // from loop: five ADDQ.L #1,Dn (8 clocks each), four NOP (4) and four taken BRA.W (10): M68000 PRM, table 8-4 / 8-9
        long clocks = cpu.Cycles - atLoop;
        Check(condStop && cpu.Pc == asm.AddressOf("mid") && D(0) == 5 && clocks == 5 * 8 + 4 * (4 + 10),
            $"68000: a conditional breakpoint (D0 == 5) stops at its fifth pass, {clocks} clocks on as the instruction times add up to {5 * 8 + 4 * 14}");
        Check(hook.Breakpoints[0].Hits == 1, "68000: the breakpoint counts its hit (the passes that failed the condition do not count)");
        hook.Remove(hook.Breakpoints[0]);
        s.StartTrace(null);
        for (int i = 0; i < 3; i++) { s.StepInto(hook); Stopped(); }
        s.StopTrace();
        var tail = s.TraceTail();
        Check(tail.Length == 3 && tail[0].StartsWith($"Main 68000  {asm.AddressOf("mid"):X6}  NOP", StringComparison.Ordinal) && tail[1].Contains("BRA.W", StringComparison.Ordinal),
            $"68000: the trace log has one line per instruction run (\"{(tail.Length > 0 ? tail[0][..Math.Min(60, tail[0].Length)] : "")}\")");
        s.RequestBreak();
        s.Continue();
        Check(Stopped() && s.Reason == "break", "68000: a break request stops the console at the next instruction");
    }

    // The same program run without a debugger and with a released one reach the same state.
    static void Untouched(byte[] rom)
    {
        var plain = new Md();
        plain.Load(rom, "debugtest.bin");
        var used = new Md();
        used.Load(rom, "debugtest.bin");
        var s = new CpuDebugSession(used, null);
        s.Hooks[0].Add(CpuBreakKind.Exec, 0xFFFFFF, 0xFFFFFF); // never reached
        s.Hooks[0].Add(CpuBreakKind.Write, 0xFF8000, 0xFF8000, "D0 == 99999"); // watched, never met
        for (int f = 0; f < 30; f++) { plain.RunFrame(); used.RunFrame(); }
        s.Release();
        Check(((NesCore.Systems.IConsoleCore)plain).StateHash() == ((NesCore.Systems.IConsoleCore)used).StateHash(),
            "mega drive: 30 frames with breakpoints set that never stop leave the console exactly as without the debugger");
    }
}
