using NesCore;
using NesCore.Inspect.Cpu;

namespace FmTownsCore;

// The processor debugger's view of the FM Towns (NesCore.Inspect.Cpu): the 386 at linear addresses (CS base + EIP; reads and
// writes at physical ones, Cpu386.Debug.cs), disassembled as 16- or 32-bit code by its code segment, and the CRTC's frame and
// line. No code/data logger: the software comes on discs and floppies and runs from RAM (the ROMs are the user's own).
public sealed partial class FmTowns : ICpuDebugger, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    /// <inheritdoc/>
    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("i386", DisasmX86.Instance, 32, X86Registers,
            i =>
            {
                var c = Machine.Cpu;
                return i < 8 ? c.Regs[i] : i switch { 8 => c.Eip, 9 => c.Eflags, >= 10 and <= 15 => c.Sel[i - 10], 16 => c.Cr0, _ => c.Cr3 };
            },
            () => Machine.Cpu.SegBase[1] + Machine.Cpu.Eip, () => Machine.Cpu.SegBase[2] + Machine.Cpu.Regs[4], () => Machine.Cpu.Cycles,
            a => Machine.Cpu.PeekLinear((uint)a), h => Machine.Cpu.Debug = h,
            mode: () => Machine.Cpu.CodeIs32 ? 1 : 0,
            flags: () => FlagsText(Machine.Cpu.Eflags),
            digits: [8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 4, 4, 4, 4, 4, 4, 8, 8],
            // the general registers; EIP, the flags, the segment and control registers go through the processor's own checks
            setRegister: (i, v) =>
            {
                if (i >= 8) return false;
                Machine.Cpu.Regs[i] = (uint)v;
                return true;
            }),
    ];

    /// <summary>OF DF IF TF SF ZF AF PF CF as "oditszapc" letters (capitals set) and the privilege level of I/O.</summary>
    static string FlagsText(uint f)
    {
        int v = (int)((f >> 11 & 1) << 8 | (f >> 10 & 1) << 7 | (f >> 9 & 1) << 6 | (f >> 8 & 1) << 5 | (f >> 7 & 1) << 4
            | (f >> 6 & 1) << 3 | (f >> 4 & 1) << 2 | (f >> 2 & 1) << 1 | (f & 1));
        return DebugCpuOf.Flags(v, "oditszapc") + " IOPL" + (f >> 12 & 3) + ((f & 0x20000) != 0 ? " VM" : "");
    }

    long IDebugRaster.DebugFrame => Frames;
    int IDebugRaster.DebugScanline => Machine.Line;
}
