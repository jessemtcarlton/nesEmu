using NesCore.Inspect.Cpu;
using PceCore;

// cpudebugtest on the PC Engine: the HuC6280's hook, on a HuCard program built with Asm6502 (HuC6280 mode). Logical addresses
// throughout (the disassembly's); the cycle counts are the HuC6280's own, from the archaicpixels instruction reference (INY, NOP 2
// cycles; BRA 4).
static partial class CpuDebugTest
{
    const string PceSource = """
            .org $E000
        reset:
            sei
            csh
            lda #$F8
            tam #$02
            ldx #$FF
            txs
            lda #0
        call1:
            jsr sub
        after1:
            jsr sub
        after2:
            lda #1
            sta $3010
        read:
            lda $3010
            ldy #0
        loop:
            iny
        mid:
            nop
            bra loop
        sub:
            inc $3000
            rts
            .org $FFF6
            .word reset, reset, reset, reset, reset
        """;

    static (byte[] Rom, IReadOnlyDictionary<string, int> Labels) PceProgram()
    {
        string dir = Path.Combine(Path.GetTempPath(), "cpudebugtest-" + Environment.ProcessId);
        Directory.CreateDirectory(dir);
        try
        {
            string f = Path.Combine(dir, "prog.s");
            File.WriteAllText(f, PceSource);
            var asm = new Asm6502(huc6280: true);
            var rom = asm.Assemble(f, 0xE000, 0x2000);
            return (rom, asm.Symbols);
        }
        finally { Directory.Delete(dir, true); }
    }

    static void Pce()
    {
        var (rom, at) = PceProgram();
        var pce = new Pce { SampleRate = 48000 };
        pce.Load(rom, false);
        var dbg = (ICpuDebugger)pce;
        Check(dbg.DebugCpus.Count == 1 && dbg.DebugCpus[0].Name == "HuC6280", "pc engine: the debugger lists the HuC6280");
        var s = new CpuDebugSession(dbg, null);
        var hook = s.Hooks[0];
        var cpu = hook.Cpu;
        Check(cpu.Disassemble(at["call1"]).Text == $"JSR ${at["sub"]:X4}", $"huc6280: the disassembly reads the program through the MPRs ({cpu.Disassemble(at["call1"]).Text})");
        hook.Add(CpuBreakKind.Exec, at["call1"], at["call1"]);
        bool stop = false;
        var thread = new Thread(() => { while (!Volatile.Read(ref stop)) pce.RunFrame(); }) { IsBackground = true, Name = "cpudebugtest pce" };
        thread.Start();
        try
        {
            bool Stopped() => s.WaitForStop(10000);
            long Reg(int n) => cpu.GetRegister(n);
            Check(Stopped() && cpu.Pc == at["call1"], $"huc6280: an execute breakpoint stops before its instruction (at ${cpu.Pc:X4})");
            hook.Remove(hook.Breakpoints[0]);
            long sp = cpu.StackPointer;
            s.StepInto(hook);
            Check(Stopped() && cpu.Pc == at["sub"] && cpu.StackPointer == sp - 2, $"huc6280: step into a JSR stops at the subroutine, two bytes pushed (now ${cpu.Pc:X4})");
            s.StepOut(hook);
            Check(Stopped() && cpu.Pc == at["after1"] && cpu.Peek(0x3000) == 1 && cpu.StackPointer == sp,
                $"huc6280: step out runs to the instruction after the call (now ${cpu.Pc:X4}, [$3000] = {cpu.Peek(0x3000)})");
            s.StepOver(hook);
            Check(Stopped() && cpu.Pc == at["after2"] && cpu.Peek(0x3000) == 2, $"huc6280: step over runs the call whole (now ${cpu.Pc:X4})");
            var w = hook.Add(CpuBreakKind.Write, 0x3010, 0x3010);
            s.Continue();
            Check(Stopped() && cpu.Pc == at["read"] && cpu.Peek(0x3010) == 1, $"huc6280: a write breakpoint on a logical address stops after the write ({s.Reason}, now ${cpu.Pc:X4})");
            hook.Remove(w);
            var r = hook.Add(CpuBreakKind.Read, 0x3010, 0x3010);
            s.Continue();
            Check(Stopped() && cpu.Pc == at["read"] + 3, $"huc6280: a read breakpoint stops after the reading instruction (now ${cpu.Pc:X4})");
            hook.Remove(r);
            s.StepInto(hook); // LDY #0
            Check(Stopped() && cpu.Pc == at["loop"], "huc6280: at the loop");
            long c0 = cpu.Cycles;
            hook.Add(CpuBreakKind.Exec, at["mid"], at["mid"], "Y == 5");
            s.Continue();
            bool cond = Stopped();
            long clocks = cpu.Cycles - c0;
            Check(cond && cpu.Pc == at["mid"] && Reg(2) == 5 && clocks == 5 * 2 + 4 * (2 + 4),
                $"huc6280: a conditional breakpoint (Y == 5) stops at its fifth pass, {clocks} cycles on (5 INY, 4 NOP, 4 BRA: {5 * 2 + 4 * 6})");
            hook.Remove(hook.Breakpoints[0]);
            s.StartTrace(null);
            for (int i = 0; i < 2; i++) { s.StepInto(hook); Stopped(); }
            s.StopTrace();
            var tail = s.TraceTail();
            Check(tail.Length == 2 && tail[0].StartsWith($"HuC6280  {at["mid"]:X4}  NOP", StringComparison.Ordinal) && tail[1].Contains("BRA", StringComparison.Ordinal),
                $"huc6280: the trace starts with the instruction stopped at (\"{(tail.Length > 0 ? tail[0][..Math.Min(50, tail[0].Length)] : "")}\")");
        }
        finally
        {
            Volatile.Write(ref stop, true);
            s.Release();
            thread.Join(10000);
        }
        Check(!thread.IsAlive && pce.Cpu.Debug == null, "pc engine: releasing the session lets the console run on, with no hook left");
        var plain = new Pce { SampleRate = 48000 };
        plain.Load(rom, false);
        var used = new Pce { SampleRate = 48000 };
        used.Load(rom, false);
        var u = new CpuDebugSession(used, null);
        u.Hooks[0].Add(CpuBreakKind.Exec, 0x1234, 0x1234);
        u.Hooks[0].Add(CpuBreakKind.Write, 0x3010, 0x3010, "A == 99");
        for (int f = 0; f < 30; f++) { plain.RunFrame(); used.RunFrame(); }
        u.Release();
        Check(((NesCore.Systems.IConsoleCore)plain).StateHash() == ((NesCore.Systems.IConsoleCore)used).StateHash(),
            "pc engine: 30 frames with breakpoints that never stop leave the console exactly as without the debugger");
    }
}
