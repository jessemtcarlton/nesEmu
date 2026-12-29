using CommodoreCore;
using GbaCore;
using GbCore;
using MdCore;
using MsxCore;
using NesCore.Inspect.Cpu;
using NesCore.Systems;
using PceCore;
using SmsCore;
using SnesCore;

/// <summary>
/// cpudebugtest, the extras: on every processor the debugger has, a program (or the built-in firmware) that loops over a table
/// read, and the shared engine's breakpoint on a range, a condition, a hit count, a logpoint, the trace filter (by processor and
/// address), the code/data logger (the loop's bytes code, the table's data, an unused byte untouched, the loop's start a jump
/// target, through the core's ROM mapping) and the frame and line steps (<see cref="IDebugRaster"/>).
/// </summary>
static partial class CpuDebugTest
{
    /// <summary>What one processor's check knows about its program: the loop's addresses, a condition that comes true there and
    /// how to tell, and (when the core logs code/data) the ROM offsets of the loop's start, the table and an unused byte. Ahead
    /// tells that the condition is still to come at the first stop, for a count that does not wrap within a few hundred passes
    /// (null: the condition does not hold yet).</summary>
    sealed record Probe(string Sys, int Cpu, long LoopStart, long LoopEnd, string Condition, Func<DebugCpu, bool> Holds,
        long CodeOffset = -1, long DataOffset = -1, long UnusedOffset = -1, Func<DebugCpu, bool>? Ahead = null, int Line = 100);

    static void Extras()
    {
        // Mega Drive, 68000: lea-free: loop: move.b $1000,d1 / addq.l #1,d0 / bra loop
        {
            var a = new Asm68k(Entry);
            a.Label("loop").Move('b', Asm68k.Ea.AbsL(0x1000), Asm68k.Ea.D(1)).Addq('l', 1, Asm68k.Ea.D(0)).B("ra", "loop");
            var rom = MdRom(a.Build());
            rom[0x1000] = 0x5A;
            var md = new Md();
            md.Load(rom, "extras.bin");
            long loop = a.AddressOf("loop");
            Extras(new Probe("Mega Drive", 0, loop, loop + 9, "D0 == 7", c => c.GetRegister(0) == 7, loop, 0x1000, 0x3000, c => c.GetRegister(0) < 7), md, md.RunFrame);
        }
        // Master System, Z80: ld hl,$1000 / loop: ld a,(hl) / inc b / jr loop
        {
            var rom = new byte[0x8000];
            byte[] code = [0x21, 0x00, 0x10, 0x7E, 0x04, 0x18, 0xFC];
            code.CopyTo(rom, 0);
            var sms = new Sms();
            sms.Load(rom, SmsModel.MasterSystem, "extras.sms");
            Extras(new Probe("Master System", 0, 3, 6, "(BC >> 8) == 9", c => c.GetRegister(1) >> 8 == 9, 3, 0x1000, 0x2000), sms, sms.RunFrame);
        }
        // MSX, Z80: a plain cartridge at 4000h, INIT at 4010h: ld hl,$4800 / loop: ld a,(hl) / inc b / jr loop
        {
            var rom = new byte[0x4000];
            rom[0] = (byte)'A'; rom[1] = (byte)'B'; rom[2] = 0x10; rom[3] = 0x40;
            byte[] code = [0xF3, 0x21, 0x00, 0x48, 0x7E, 0x04, 0x18, 0xFC];
            code.CopyTo(rom, 0x10);
            var msx = new Msx(MsxModel.Msx1, MsxRegion.Japan, false) { SampleRate = 48000, FirmwareChoice = MsxFirmwareChoice.BuiltIn };
            msx.Load("extras.rom", rom);
            Extras(new Probe("MSX", 0, 0x4014, 0x4017, "(BC >> 8) == 9", c => c.GetRegister(1) >> 8 == 9, 0x14, 0x800, 0x2000), msx, () => msx.RunFrame());
        }
        // Game Boy, SM83: ld hl,$0200 / loop: ld a,[hl] / inc b / jr loop (the fetches go through the same funnel as the reads)
        {
            var rom = GbBootTest.TestCart(0, 0, "00", "EXTRAS");
            rom[0x100] = 0x00; rom[0x101] = 0xC3; rom[0x102] = 0x50; rom[0x103] = 0x01;
            byte[] code = [0x21, 0x00, 0x02, 0x7E, 0x04, 0x18, 0xFC];
            code.CopyTo(rom, 0x150);
            var gb = new GameBoy();
            gb.Load(rom, null);
            Extras(new Probe("Game Boy", 0, 0x153, 0x156, "B == 9", c => c.GetRegister(2) == 9, 0x153, 0x200, 0x4000), gb, gb.RunFrame);
        }
        // Super NES, 65816 (LoROM at 8000h): loop: lda $9000 / inx / bra loop
        {
            byte[] program = [0xAD, 0x00, 0x90, 0xE8, 0x80, 0xFA];
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(SnesTest.TimingRom(program));
            Extras(new Probe("Super NES", 0, 0x8000, 0x8005, "X == 9", c => (c.GetRegister(1) & 0xFF) == 9, 0, 0x1000, 0x2000), s, s.RunFrame);
            // the SPC700 runs the boot program (no cartridge ROM: no code/data log) from power-on: its loop at $FFC5 clears $01-$EF,
            // X counting down from $EF (239 passes, enough for every check)
            var s2 = new Snes();
            s2.Apu.DiscardOutput = true;
            s2.Load(SnesTest.TimingRom(program));
            Extras(new Probe("Super NES", 1, 0xFFC5, 0xFFC8, "X == $80", c => c.GetRegister(1) == 0x80, Ahead: c => c.GetRegister(1) > 0x80), s2, s2.RunFrame);
        }
        // Game Boy Advance, ARM7 (ROM at 08000000h): mov r1,#08000000h / add r1,r1,#400h / loop: ldrb r2,[r1] / add r3,r3,#1 / b loop
        {
            var rom = GbaTest.SyntheticRom();
            uint[] code = [0xE3A01302, 0xE2811B01, 0xE5D12000, 0xE2833001, 0xEAFFFFFC];
            for (int i = 0; i < code.Length; i++) BitConverter.GetBytes(code[i]).CopyTo(rom, 0xC0 + i * 4);
            var g = new Gba { RtcStartTime = 1700000000 };
            g.Apu.DiscardOutput = true;
            g.Load(rom);
            Extras(new Probe("GBA", 0, 0x080000C8, 0x080000D3, "R3 == 9", c => c.GetRegister(3) == 9, 0xC8, 0x400, 0x800, c => c.GetRegister(3) < 9), g, g.RunFrame);
        }
        // PC Engine, HuC6280 (the HuCard at E000h through MPR7): loop: lda $F000 / inx / bra loop
        {
            var rom = new byte[0x2000];
            byte[] code = [0x78, 0xD8, 0xA2, 0x00, 0xAD, 0x00, 0xF0, 0xE8, 0x80, 0xFA];
            code.CopyTo(rom, 0);
            rom[0x1FFE] = 0x00; rom[0x1FFF] = 0xE0;
            var pce = new Pce { SampleRate = 48000 };
            pce.Load(rom, false);
            Extras(new Probe("PC Engine", 0, 0xE004, 0xE009, "X == 9", c => c.GetRegister(1) == 9, 4, 0x1000, 0x1800), pce, pce.RunFrame);
        }
        // Atari 2600, 6507 (a plugin core: the debugger reaches its inner core): loop: lda $F800 / inx / jmp loop
        {
            var rom = new byte[0x1000];
            byte[] code = [0x78, 0xD8, 0xA2, 0x00, 0xAD, 0x00, 0xF8, 0xE8, 0x4C, 0x04, 0xF0];
            code.CopyTo(rom, 0);
            rom[0xFFC] = 0x00; rom[0xFFD] = 0xF0;
            var c = Make2600Plain(rom);
            Extras(new Probe("Atari 2600", 0, 0xF004, 0xF00A, "X == 9", c2 => c2.GetRegister(1) == 9, 4, 0x800, 0xC00), CpuDebugOwner.DebuggerOf(c)!, () => c.RunFrame());
        }
        // Commodore 64 and VIC-20: a loop put in RAM after the built-in KERNAL has started (no code/data log: programs run from RAM):
        // sei / ldx #0 / loop: lda $E000 / inx / jmp loop
        foreach (var kind in new[] { CbmKind.C64, CbmKind.Vic20 })
        {
            CbmMachine m = kind == CbmKind.C64 ? new C64() : new Vic20();
            m.SampleRate = 48000;
            m.FirmwareChoice = CbmFirmwareChoice.BuiltIn;
            int start = kind == CbmKind.C64 ? 0x0801 : 0x1001;
            m.Load("empty.prg", [(byte)start, (byte)(start >> 8), 0, 0]);
            for (int i = 0; i < 30; i++) m.RunFrame();
            ushort at = kind == CbmKind.C64 ? (ushort)0xC000 : (ushort)0x1800;
            byte[] code = [0x78, 0xA2, 0x00, 0xAD, 0x00, 0xE0, 0xE8, 0x4C, (byte)(at + 3), (byte)((at + 3) >> 8)];
            for (int i = 0; i < code.Length; i++) m.RamPoke((ushort)(at + i), code[i]);
            m.Cpu.Jump(at);
            Extras(new Probe(kind == CbmKind.C64 ? "C64" : "VIC-20", 0, at + 3, at + 9, "X == 9", c => c.GetRegister(1) == 9), m, () => m.RunFrame());
        }
        More(); // CpuDebugTest.More.cs: the Super FX, V810, S1C88, SH-2s, 386, SM510 / SM-5A and the Jaguar's processors
    }

    static PluginConsoleCore Make2600Plain(byte[] rom)
    {
        var entry = CoreTest.AtariEntry(AtariCore.Atari2600Platform.Id);
        var c = new PluginConsoleCore(entry) { SampleRate = 48000 };
        c.Load(rom, "extras.a26", PluginSettings.Defaults(entry), null, 48000);
        return c;
    }

    /// <summary>A Mega Drive ROM with the program at <see cref="Entry"/>.</summary>
    static byte[] MdRom(byte[] code)
    {
        var rom = new byte[0x10000];
        void L(int at, uint v) { rom[at] = (byte)(v >> 24); rom[at + 1] = (byte)(v >> 16); rom[at + 2] = (byte)(v >> 8); rom[at + 3] = (byte)v; }
        L(0, 0x00FFFE00);
        L(4, Entry);
        for (int v = 2; v < 64; v++) L(v * 4, Entry);
        System.Text.Encoding.ASCII.GetBytes("SEGA MEGA DRIVE ").CopyTo(rom, 0x100);
        code.CopyTo(rom, (int)Entry);
        return rom;
    }

    static void Extras(Probe p, ICpuDebugger core, Action frame)
    {
        var s = new CpuDebugSession(core, null);
        var hook = s.Hooks[p.Cpu];
        var cpu = hook.Cpu;
        string who = $"{p.Sys} ({cpu.Name})";
        bool stop = false;
        var thread = new Thread(() => { while (!Volatile.Read(ref stop)) frame(); }) { IsBackground = true, Name = "cpudebugtest extras" };
        bool Stopped() => s.WaitForStop(20000);
        // a range, armed before the console runs: the first instruction inside it stops the console on the loop's first pass. Armed
        // after the thread starts, a loaded machine let the console run thousands of passes first: the 68000's D0 and the ARM's R3
        // count in 32 bits and were already past the condition below, and the SPC700's boot loop had ended.
        var range = hook.Add(CpuBreakKind.Exec, p.LoopStart, p.LoopEnd);
        thread.Start();
        try
        {
            bool st = Stopped();
            long pc = cpu.Pc;
            Check(st && s.StoppedOn == hook && pc >= p.LoopStart && pc <= p.LoopEnd, $"{who}: an execute breakpoint on ${p.LoopStart:X}-${p.LoopEnd:X} stops inside it (at ${pc:X})");
            Check(st && (p.Ahead ?? (c => !p.Holds(c)))(cpu), $"{who}: the first stop comes before the condition ({p.Condition}) holds, so the next check has a pass to stop on");
            hook.Remove(range);
            // a condition over the registers
            hook.Add(CpuBreakKind.Exec, p.LoopStart, p.LoopEnd, p.Condition);
            s.Continue();
            st = Stopped();
            Check(st && p.Holds(cpu) && cpu.Pc >= p.LoopStart && cpu.Pc <= p.LoopEnd, $"{who}: the conditional breakpoint ({p.Condition}) stops when it holds ({(st ? "stopped" : "no stop")} at ${cpu.Pc:X})");
            hook.Remove(hook.Breakpoints[0]);
            // a hit count and a logpoint on the loop's first instruction: the logpoint writes each pass, the count stops at the 5th
            var log = hook.Add(CpuBreakKind.Exec, p.LoopStart, p.LoopStart);
            log.SetLogMessage("pc={PC:X4} at pass");
            var counted = hook.Add(CpuBreakKind.Exec, p.LoopStart, p.LoopStart);
            counted.BreakAfter = 5;
            s.ClearLog();
            s.Continue();
            st = Stopped();
            var lines = s.Log();
            string want = "pc=" + p.LoopStart.ToString("X4", System.Globalization.CultureInfo.InvariantCulture);
            Check(st && cpu.Pc == p.LoopStart && counted.Passes == 5 && lines.Length == 5 && lines.All(l => l.Contains(want, StringComparison.Ordinal)),
                $"{who}: a hit count of 5 stops at the 5th pass and a logpoint writes each pass without stopping ({counted.Passes} passes, {lines.Length} lines: \"{(lines.Length > 0 ? lines[^1] : "")}\")");
            hook.Remove(log);
            counted.Passes = 0;
            // the trace filter: this processor, the loop's first address only
            s.StartTrace(null, CpuTraceFilter.Parse(p.Cpu, $"{p.LoopStart:X}", null));
            s.Continue();
            st = Stopped();
            s.Continue();
            st &= Stopped(); // the lines up to the next stop are written
            s.StopTrace();
            hook.Remove(counted);
            var tail = s.TraceTail();
            string at = CpuDebugView.Address(cpu, p.LoopStart);
            Check(st && tail.Length >= 5 && tail.All(l => l.StartsWith(cpu.Name + "  " + at + "  ", StringComparison.Ordinal)),
                $"{who}: the trace filter keeps only this processor's instructions at ${p.LoopStart:X} ({tail.Length} lines, first \"{(tail.Length > 0 ? tail[0][..Math.Min(40, tail[0].Length)] : "")}\")");
            // the code/data logger
            if (p.CodeOffset >= 0)
            {
                Check(s.CanLogCodeData, $"{who}: the core offers the code/data logger");
                var cdl = s.StartCdl();
                var more = hook.Add(CpuBreakKind.Exec, p.LoopStart, p.LoopStart);
                more.BreakAfter = 10;
                s.Continue();
                st = Stopped();
                hook.Remove(more);
                s.StopCdl();
                // a processor with no data in the ROM (the Game & Watch's data memory is inside the chip) gives no table
                byte code = cdl.Flags[p.CodeOffset], data = p.DataOffset >= 0 ? cdl.Flags[p.DataOffset] : CodeDataLog.Data, none = cdl.Flags[p.UnusedOffset];
                Check(st && code == (CodeDataLog.Code | CodeDataLog.JumpTarget) && data == CodeDataLog.Data && none == 0,
                    $"{who}: the code/data log marks the loop as code and a jump target, the table as data only, an unused byte not at all (code {code:X2}, data {data:X2}, unused {none:X2})");
                var rows = CpuDebugView.Disassembly(hook, p.LoopStart, 3, null);
                Check(rows.Count == 3 && !rows[0].Instruction.StartsWith(".db", StringComparison.Ordinal), $"{who}: the disassembly still decodes the logged code (\"{rows[0].Instruction}\")");
                using var ms = new MemoryStream();
                cdl.Save(ms, 0x1234ABCD);
                var back = new CodeDataLog(cdl.Flags.Length);
                ms.Position = 0;
                back.Load(ms, 0x1234ABCD);
                bool other = false;
                ms.Position = 0;
                try { new CodeDataLog(cdl.Flags.Length).Load(ms, 0x11111111); }
                catch (InvalidDataException) { other = true; }
                Check(back.Flags.AsSpan().SequenceEqual(cdl.Flags) && other, $"{who}: the .cdl file loads back the same, and is refused for another game");
            }
            else Check(!s.CanLogCodeData || p.Cpu > 0, $"{who}: no code/data log is offered where the processor has no cartridge ROM");
            // the frame and line steps
            if (s.Raster is { } r)
            {
                long f0 = r.DebugFrame;
                s.RunToFrame(hook);
                st = Stopped();
                Check(st && r.DebugFrame == f0 + 1, $"{who}: Frame runs to the next frame ({f0} -> {r.DebugFrame})");
                if (!r.DebugHasLines)
                    Check(!s.RunToScanline(hook) && s.Broken, $"{who}: a picture without lines refuses the line step and stays stopped");
                else
                {
                    int l0 = r.DebugScanline;
                    s.RunToScanline(hook);
                    st = Stopped();
                    int l1 = r.DebugScanline;
                    Check(st && l1 != l0, $"{who}: Scanline runs to another line ({l0} -> {l1})");
                    int target = p.Line;
                    s.RunToScanline(hook, target);
                    st = Stopped();
                    Check(st && r.DebugScanline == target, $"{who}: Scanline {target} stops on line {target} (now {r.DebugScanline})");
                }
            }
            else Check(false, $"{who}: the core has frame and line steps");
        }
        finally
        {
            Volatile.Write(ref stop, true);
            s.Release();
            thread.Join(20000);
        }
        Check(!thread.IsAlive, $"{who}: releasing the session lets the console run on");
    }
}
