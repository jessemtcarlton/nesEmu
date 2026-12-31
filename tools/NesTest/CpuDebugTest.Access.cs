using NesCore.Inspect.Cpu;
using NesCore.Systems;

static partial class CpuDebugTest
{
    /// <summary>Where one processor's program reads and writes, for <see cref="AccessSteps"/>: the loop's first instruction (the
    /// first stop), the address it reads and the instruction it stops before after that read, the range it writes (worked out
    /// from the processor at the first stop, for a stack push; null: the program writes nothing the debugger can see) and the
    /// instruction after that write, and the address run to cursor goes to.</summary>
    sealed record AccessProbe(string Sys, int Cpu, long Loop, long Read, long AfterRead, Func<DebugCpu, (long Start, long End)>? Write,
        long AfterWrite, long RunTo);

    /// <summary>The register view, read and write breakpoints and run to cursor on a processor's own program: every register the
    /// view names reads; a read breakpoint on the table stops before the instruction after the read, a write breakpoint before the
    /// one after the write, each with its reason and one hit; run to cursor stops at its address.</summary>
    static void AccessSteps(AccessProbe p, Func<(IConsoleCore Core, ICpuDebugger Debugger, Action Frame)> make)
    {
        var (_, dbg, frame) = make();
        var s = new CpuDebugSession(dbg, null);
        var hook = s.Hooks[p.Cpu];
        var cpu = hook.Cpu;
        string who = $"{p.Sys} ({cpu.Name})";
        bool stop = false;
        var thread = new Thread(() => { while (!Volatile.Read(ref stop)) frame(); }) { IsBackground = true, Name = "cpudebugtest access" };
        bool Stopped() => s.WaitForStop(20000);
        var first = hook.Add(CpuBreakKind.Exec, p.Loop, p.Loop);
        thread.Start();
        try
        {
            bool st = Stopped();
            hook.Remove(first);
            int regs = cpu.RegisterNames.Count;
            bool readable = true;
            try { for (int i = 0; i < regs; i++) _ = cpu.GetRegister(i); }
            catch (ArgumentOutOfRangeException) { readable = false; }
            catch (IndexOutOfRangeException) { readable = false; }
            Check(st && cpu.Pc == p.Loop && regs > 0 && readable && cpu.RegisterDigits(0) > 0,
                $"{who}: stopped at the loop (${cpu.Pc:X}), and the register view reads all {regs} registers");
            if (p.Read >= 0)
            {
                var r = hook.Add(CpuBreakKind.Read, p.Read, p.Read);
                s.Continue();
                st = Stopped();
                string want = $"read of ${p.Read:X}";
                Check(st && s.StoppedOn == hook && cpu.Pc == p.AfterRead && s.Reason.StartsWith(want, StringComparison.Ordinal) && r.Hits == 1,
                    $"{who}: a read breakpoint on ${p.Read:X} stops before the instruction after the read (at ${cpu.Pc:X}, \"{s.Reason}\", {r.Hits} hit)");
                hook.Remove(r);
            }
            if (p.Write is { } range)
            {
                var (ws, we) = range(cpu);
                var w = hook.Add(CpuBreakKind.Write, ws, we);
                s.Continue();
                st = Stopped();
                Check(st && s.StoppedOn == hook && cpu.Pc == p.AfterWrite && s.Reason.StartsWith("write of $", StringComparison.Ordinal) && w.Hits == 1,
                    $"{who}: a write breakpoint on ${ws:X}-${we:X} stops before the instruction after the write (at ${cpu.Pc:X}, \"{s.Reason}\", {w.Hits} hit)");
                hook.Remove(w);
            }
            s.RunTo(hook, p.RunTo);
            st = Stopped();
            Check(st && s.StoppedOn == hook && cpu.Pc == p.RunTo && s.Reason == "step", $"{who}: run to cursor stops at ${p.RunTo:X} (at ${cpu.Pc:X}, \"{s.Reason}\")");
        }
        finally
        {
            Volatile.Write(ref stop, true);
            s.Release();
            thread.Join(20000);
        }
        Check(!thread.IsAlive, $"{who}: releasing the session after the access checks lets the console run on");
    }

    /// <summary>The four bytes below the stack pointer: a call's push of its return address.</summary>
    static (long, long) BelowStack(DebugCpu c) => (c.StackPointer - 4, c.StackPointer - 1);
}
