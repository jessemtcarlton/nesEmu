using System.Globalization;
using NesCore.Inspect.Cpu;

namespace N64Core;

// The processor debugger's view of the Nintendo 64 (NesCore.Inspect.Cpu): the VR4300 at its CPU addresses (reads through the
// debugger's bus view, N64.Peek8: KSEG0 / KSEG1 and the physical addresses; TLB-mapped addresses are read as if unmapped), one
// delay slot after every jump, the return address in RA, its 64-bit registers, HI / LO, the coprocessor 0 registers the games use
// and the FPU's control register; and the RSP at its IMEM addresses (1000h-1FFFh of SP memory) with its 32 scalar registers.
// No code/data logger: the games run from RDRAM, loaded from the cartridge by DMA (the RSP from IMEM, loaded the same way).
public sealed partial class Nintendo64 : ICpuDebugger, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    const int RegPc = 32, RegHi = 33, RegLo = 34, RegCop0 = 35;
    static readonly string[] Cop0Names = ["Status", "Cause", "EPC", "BadVAddr", "Count", "Compare", "EntryHi", "ErrorEPC"];

    /// <summary>The VR4300 registers the debugger shows: the 32 general ones, PC, HI, LO, coprocessor 0's and the FPU's FCR31.</summary>
    public static readonly string[] DebugRegisterNames = [.. DisasmVr4300.Registers, "pc", "hi", "lo", .. Cop0Names, "fcr31"];

    /// <summary>The RSP's registers: the 32 scalar ones and PC.</summary>
    public static readonly string[] RspRegisterNames = [.. DisasmVr4300.Registers, "pc"];

    long DebugRegister(int i)
    {
        var c = Machine.Cpu;
        return i switch
        {
            < 32 => (long)c.R[i],
            RegPc => c.Pc,
            RegHi => (long)c.Hi,
            RegLo => (long)c.Lo,
            RegCop0 => c.Status,
            RegCop0 + 1 => c.Cause,
            RegCop0 + 2 => (long)c.Epc,
            RegCop0 + 3 => (long)c.BadVAddr,
            RegCop0 + 4 => c.Count,
            RegCop0 + 5 => c.Compare,
            RegCop0 + 6 => (long)c.EntryHi,
            RegCop0 + 7 => (long)c.ErrorEpc,
            _ => c.Fcr31,
        };
    }

    /// <summary>The debugger writes the general registers, HI and LO (PC and coprocessor 0 follow the processor's own rules).</summary>
    bool SetDebugRegister(int i, long value)
    {
        var c = Machine.Cpu;
        switch (i)
        {
            case 0: return false; // r0 is always zero
            case < 32: c.R[i] = (ulong)value; return true;
            case RegHi: c.Hi = (ulong)value; return true;
            case RegLo: c.Lo = (ulong)value; return true;
            default: return false;
        }
    }

    bool SetRspRegister(int i, long value)
    {
        if (i is <= 0 or >= 32) return false;
        Machine.Rsp.R[i] = (uint)value;
        return true;
    }

    /// <inheritdoc/>
    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("VR4300", DisasmVr4300.Instance, 32, DebugRegisterNames, DebugRegister,
            () => Machine.Cpu.Pc, () => (long)(uint)Machine.Cpu.R[29], () => Machine.Cycles,
            a => Machine.Peek8((uint)a), h => Machine.Cpu.Debug = h,
            flags: () => FlagsText(Machine.Cpu.Status),
            digits: [.. Enumerable.Repeat(16, 32), 8, 16, 16, 8, 8, 16, 16, 8, 8, 16, 16, 8],
            setRegister: SetDebugRegister,
            linkRegister: true, delaySlots: 1, returnAddress: DisasmVr4300.ReturnAddress, stepsOverDelaySlots: true),
        new DebugCpuOf("RSP", DisasmVr4300.Rsp, 13, RspRegisterNames, i => i < 32 ? Machine.Rsp.R[i] : 0x1000 | (Machine.Rsp.Pc & 0xFFC),
            () => 0x1000 | (Machine.Rsp.Pc & 0xFFC), () => Machine.Rsp.R[29], () => Machine.Rsp.Instructions,
            a => Machine.Rsp.Mem[(int)(a & 0x1FFF)], h => Machine.Rsp.Debug = h,
            flags: () => RspFlagsText(Machine.Rsp.Status),
            digits: [.. Enumerable.Repeat(8, 32), 4],
            setRegister: SetRspRegister,
            linkRegister: true, delaySlots: 1, returnAddress: DisasmVr4300.ReturnAddress, stepsOverDelaySlots: true),
    ];

    /// <summary>The status register's state: interrupts on (IE), exception and error levels (EXL, ERL), the boot vectors (BEV), the
    /// FPU on (CU1) and the interrupt mask.</summary>
    static string FlagsText(uint sr) =>
        ((sr & Vr4300.StatusIe) != 0 ? "IE " : "ie ") + ((sr & Vr4300.StatusExl) != 0 ? "EXL " : "") + ((sr & Vr4300.StatusErl) != 0 ? "ERL " : "")
        + ((sr & Vr4300.StatusBev) != 0 ? "BEV " : "") + ((sr & Vr4300.StatusCu1) != 0 ? "CU1 " : "") + "IM" + ((sr >> 8) & 0xFF).ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>SP_STATUS: halted, stopped by BREAK, single step.</summary>
    static string RspFlagsText(uint st) =>
        ((st & Rsp.StHalt) != 0 ? "HALT " : "run ") + ((st & Rsp.StBroke) != 0 ? "BROKE " : "") + ((st & Rsp.StSstep) != 0 ? "SSTEP" : "");

    long IDebugRaster.DebugFrame => Frames;
    int IDebugRaster.DebugScanline => Machine.Vi.Line;
}
