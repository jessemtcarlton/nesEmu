using NesCore;
using NesCore.Inspect.Cpu;

namespace VbCore;

// The processor debugger's view of the Virtual Boy (NesCore.Inspect.Cpu): the V810 at 27-bit bus addresses (the address the bus
// decodes; the CPU's own 32-bit addresses mirror it), the cartridge ROM at 07000000h-07FFFFFFh (mirrored by its size) for the
// code/data logger, and the display frames (the picture is scanned by mirrors, not drawn line by line: frame steps only). Reading
// these changes nothing.
public sealed partial class Vb : ICpuDebugger, ICodeDataMap, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    static readonly string[] DebugRegisters =
        [.. Enumerable.Range(0, 32).Select(i => "R" + i), "PC", "PSW", "EIPC", "EIPSW", "FEPC", "FEPSW", "ECR", "ADTRE", "CHCW"];

    /// <inheritdoc/>
    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("V810", DisasmV810.Instance, 27, DebugRegisters,
            i => i switch
            {
                < 32 => Cpu.R[i], 32 => Cpu.PC & 0x07FFFFFF, 33 => Cpu.Psw, 34 => Cpu.Eipc, 35 => Cpu.Eipsw, 36 => Cpu.Fepc, 37 => Cpu.Fepsw,
                38 => Cpu.Ecr, 39 => Cpu.Adtre, _ => Cpu.Chcw,
            },
            () => Cpu.PC & 0x07FFFFFF, () => Cpu.R[3], () => Cpu.Cycles, a => Peek((uint)a), h => Cpu.Debug = h,
            flags: () => DebugCpuOf.Flags((int)(Cpu.Psw >> 12 & 0xF), "neai") + " I" + (Cpu.Psw >> 16 & 15) + " "
                + DebugCpuOf.Flags((int)(Cpu.Psw & 0xF), "cosz"),
            digits: [.. Enumerable.Repeat(8, 41)],
            // r1-r31; r0 is always zero, and PC and the system registers are the CPU's own state machine
            setRegister: (i, v) =>
            {
                if (i is < 1 or >= 32) return false;
                Cpu.R[i] = (uint)v;
                return true;
            },
            linkRegister: true),
    ];

    long ICodeDataMap.CdlRomLength => _rom.Length;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        uint a = (uint)address & 0x07FFFFFF;
        return a >> 24 == 7 && _rom.Length > 0 ? (long)(a & _romMask) : -1;
    }

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => 0;
    bool IDebugRaster.DebugHasLines => false;
}
