using NesCore;
using NesCore.Inspect.Cpu;

namespace PmCore;

// The processor debugger's view of the Pokémon mini (NesCore.Inspect.Cpu): the S1C88 at its 24-bit physical addresses (the code
// bank folded in: 8000h-FFFFh of bank n is n x 8000h), the cartridge from 2100h for the code/data logger (the bus mirrors it from
// 200000h) and the frames (the LCD is written by the PRC a frame at a time: frame steps only). Reading these changes nothing.
public sealed partial class Pm : ICpuDebugger, ICodeDataMap, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    /// <inheritdoc/>
    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("S1C88", DisasmS1c88.Instance, 24, MinxRegisters,
            i => i switch
            {
                0 => Cpu.A, 1 => Cpu.B, 2 => Cpu.H, 3 => Cpu.L, 4 => Cpu.BA, 5 => Cpu.HL, 6 => Cpu.IX, 7 => Cpu.IY, 8 => Cpu.SP, 9 => Cpu.PC,
                10 => Cpu.BR, 11 => Cpu.EP, 12 => Cpu.XP, 13 => Cpu.YP, 14 => Cpu.CB, 15 => Cpu.NB, _ => Cpu.SC,
            },
            () => Cpu.PhysicalPC, () => Cpu.SP, () => Cpu.Cycles, a => Peek((uint)a), h => Cpu.Debug = h,
            flags: () => "I" + (Cpu.SC >> 6) + " " + DebugCpuOf.Flags(Cpu.SC & 0x3F, "udnvcz"),
            digits: [2, 2, 2, 2, 4, 4, 4, 4, 4, 4, 2, 2, 2, 2, 2, 2, 2],
            // the data, index and stack registers and the page registers; PC, CB, NB and SC are the CPU's banking and interrupt state
            setRegister: (i, v) =>
            {
                switch (i)
                {
                    case 0: Cpu.A = (byte)v; return true;
                    case 1: Cpu.B = (byte)v; return true;
                    case 2: Cpu.H = (byte)v; return true;
                    case 3: Cpu.L = (byte)v; return true;
                    case 4: Cpu.BA = (ushort)v; return true;
                    case 5: Cpu.HL = (ushort)v; return true;
                    case 6: Cpu.IX = (ushort)v; return true;
                    case 7: Cpu.IY = (ushort)v; return true;
                    case 8: Cpu.SP = (ushort)v; return true;
                    case 10: Cpu.BR = (byte)v; return true;
                    case 11: Cpu.EP = (byte)v; return true;
                    case 12: Cpu.XP = (byte)v; return true;
                    case 13: Cpu.YP = (byte)v; return true;
                    default: return false;
                }
            }),
    ];

    long ICodeDataMap.CdlRomLength => _rom.Length;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address)
    {
        uint a = (uint)address & 0xFFFFFF;
        return a < 0x2100 || _rom.Length == 0 ? -1 : (int)(a & 0x1FFFFF) & _romMask;
    }

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => 0;
    bool IDebugRaster.DebugHasLines => false;
}
