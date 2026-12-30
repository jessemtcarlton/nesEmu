using NesCore.Inspect.Cpu;
using NesCore.Systems;
using Ps1Core;

static partial class CpuDebugTest
{
    // the stand-in boot ROM's addresses (BFC00000h is where the R3000A starts)
    const long Ps1Loop = 0xBFC00008, Ps1Call = 0xBFC00010, Ps1After = 0xBFC00018, Ps1Store = 0xBFC00018, Ps1Sub = 0xBFC00028;

    static uint Ps1I(int op, int rs, int rt, int imm) => (uint)(op << 26 | rs << 21 | rt << 16 | (imm & 0xFFFF));

    /// <summary>A stand-in PlayStation boot ROM (not the console's: a few instructions written here): lui t1,A000h / addiu v0,zero,0 /
    /// loop: lw at,100h(t1) / addiu v0,v0,1 / jal sub / nop / sw v0,104h(t1) / beq zero,zero,loop / nop / nop / sub: addiu v1,v1,1 /
    /// jr ra / nop.</summary>
    internal static Ps1Bios Ps1StandIn()
    {
        uint[] code =
        [
            Ps1I(0xF, 0, 9, 0xA000),           // 00 lui t1,A000h
            Ps1I(9, 0, 2, 0),                  // 04 addiu v0,zero,0
            Ps1I(0x23, 9, 1, 0x100),           // 08 loop: lw at,100h(t1)
            Ps1I(9, 2, 2, 1),                  // 0C addiu v0,v0,1
            3u << 26 | (0xBFC00028u >> 2 & 0x3FFFFFF), // 10 jal sub
            0,                                 // 14 nop (the delay slot)
            Ps1I(0x2B, 9, 2, 0x104),           // 18 sw v0,104h(t1)
            Ps1I(4, 0, 0, -6),                 // 1C beq zero,zero,loop
            0, 0,                              // 20, 24
            Ps1I(9, 3, 3, 1),                  // 28 sub: addiu v1,v1,1
            31u << 21 | 8,                     // 2C jr ra
            0,                                 // 30 nop
        ];
        var rom = new byte[Ps1Bios.Size];
        for (int i = 0; i < code.Length; i++) BitConverter.TryWriteBytes(rom.AsSpan(i * 4), code[i]);
        return Ps1Bios.FromImage(rom);
    }

    static void MorePs1()
    {
        var bios = Ps1StandIn();
        (IConsoleCore, ICpuDebugger, Action) Make()
        {
            var p = new Playstation { BiosFor = _ => bios };
            p.LoadBiosOnly();
            return (p, p, () => p.RunFrame());
        }
        var (_, dbg, frame) = Make();
        Extras(new Probe("PlayStation", 0, Ps1Loop, Ps1Loop + 0x14, "v0 == 9", c => c.GetRegister(2) == 9), dbg, frame);
        LinkSteps("PlayStation", Make, 0, Ps1Call, Ps1After, Ps1Sub, 3); // jal: the return address is past the delay slot
        Ps1Accesses(Make);
        IdleTwin("PlayStation (R3000A)", Make, 0, 0xBFC00100, 0xA0000100, 0xA0000107, "pc == $1", 10);
    }

    /// <summary>Read and write breakpoints at the RAM word the loop reads and the one it writes (through KSEG1, the address the
    /// program uses), and the registers past the general ones: COP0's status register and the GTE's, which the debugger also writes.</summary>
    static void Ps1Accesses(Func<(IConsoleCore Core, ICpuDebugger Debugger, Action Frame)> make)
    {
        var (_, dbg, frame) = make();
        var s = new CpuDebugSession(dbg, null);
        var hook = s.Hooks[0];
        var cpu = hook.Cpu;
        bool stop = false;
        var thread = new Thread(() => { while (!Volatile.Read(ref stop)) frame(); }) { IsBackground = true, Name = "cpudebugtest ps1" };
        bool Stopped() => s.WaitForStop(20000);
        var r = hook.Add(CpuBreakKind.Read, 0xA0000100, 0xA0000103);
        thread.Start();
        try
        {
            Check(Stopped() && cpu.Pc == Ps1Loop + 4, $"PlayStation (R3000A): a read breakpoint stops after the load (now ${cpu.Pc:X8})");
            hook.Remove(r);
            var w = hook.Add(CpuBreakKind.Write, 0xA0000104, 0xA0000107);
            s.Continue();
            Check(Stopped() && cpu.Pc == Ps1Store + 4 && cpu.Peek(0xA0000104) == (byte)cpu.GetRegister(2),
                $"PlayStation (R3000A): a write breakpoint stops after the store (now ${cpu.Pc:X8}, [A0000104h] = {cpu.Peek(0xA0000104)})");
            hook.Remove(w);
            var names = cpu.RegisterNames.ToList();
            int sr = names.IndexOf("SR"), vxy0 = names.IndexOf("VXY0"), flag = names.IndexOf("FLAG"), trx = names.IndexOf("TRX");
            Check(names.Count == 32 + 3 + 10 + 64 && sr > 0 && vxy0 > sr && flag == names.Count - 1 && cpu.GetRegister(sr) == ((Playstation)dbg).Machine.Cpu.Sr,
                $"PlayStation (R3000A): the registers are the 32 general ones, PC, HI, LO, COP0's and the GTE's 64 ({names.Count})");
            bool set = cpu.SetRegister(trx, 0x1234) && cpu.SetRegister(vxy0, 0x00050007) && !cpu.SetRegister(0, 5);
            Check(set && cpu.GetRegister(trx) == 0x1234 && cpu.GetRegister(vxy0) == 0x00050007 && cpu.GetRegister(0) == 0,
                "PlayStation (R3000A): the debugger writes the GTE's registers; r0 stays zero");
        }
        finally
        {
            Volatile.Write(ref stop, true);
            s.Release();
            thread.Join(20000);
        }
    }
}
