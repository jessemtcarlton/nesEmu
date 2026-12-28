using NesCore;
using NesCore.Inspect.Cpu;

namespace GbaCore;

// The debugger's view of the ARM7TDMI (NesCore.Inspect.Cpu). Reading it changes nothing.
public sealed partial class Gba : ICpuDebugger
{
    [NonState] DebugCpu[]? _debugCpus;

    static readonly string[] ArmRegisters = ["R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8", "R9", "R10", "R11", "R12", "SP", "LR", "PC", "CPSR"];

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("ARM7TDMI", DisasmArm7.Instance, 32, ArmRegisters,
            i => i == 15 ? Cpu.ExecutingPc : i == 16 ? Cpu.Cpsr : Cpu.R[i],
            () => Cpu.ExecutingPc, () => Cpu.R[13], () => _now, a => PeekByte((uint)a), h => Cpu.Debug = h,
            mode: () => Cpu.T ? DisasmArm7.Thumb : 0,
            flags: () => (Cpu.N ? "N" : "n") + (Cpu.Z ? "Z" : "z") + (Cpu.C ? "C" : "c") + (Cpu.V ? "V" : "v") + (Cpu.I ? "I" : "i")
                         + (Cpu.F ? "F" : "f") + (Cpu.T ? "T" : "t") + " mode " + Cpu.Mode.ToString("X2", System.Globalization.CultureInfo.InvariantCulture),
            digits: [8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8, 8],
            // R0-R14 of the current mode only: the pipeline has fetched ahead of PC, and CPSR switches register banks
            setRegister: (i, v) => { if (i > 14) return false; Cpu.R[i] = (uint)v; return true; }),
    ];
}
