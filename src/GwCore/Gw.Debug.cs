using NesCore;
using NesCore.Inspect.Cpu;

namespace GwCore;

// The processor debugger's view of a Game & Watch unit (NesCore.Inspect.Cpu): the SM510 or SM-5A at addresses in execution order
// (page x 64 + the step's place in the polynomial counter's sequence, DisasmSm510), the program ROM for the code/data logger
// (offset page x 64 + step, as the image is dumped) and the frames (the LCD shows the segment latches as a whole: frame steps
// only). The data memory is inside the chip: no read or write breakpoints stop (the RAM viewer shows it). Reading these changes
// nothing.
public sealed partial class Gw : ICpuDebugger, ICodeDataMap, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;
    [NonState] GwChip _debugChip;

    /// <summary>The chip, named for the one the loaded program runs on (made again when that changes).</summary>
    public IReadOnlyList<DebugCpu> DebugCpus
    {
        get
        {
            if (_debugCpus == null || _debugChip != Cpu.Chip) { _debugChip = Cpu.Chip; _debugCpus = [MakeDebugCpu()]; }
            return _debugCpus;
        }
    }

    DebugCpu MakeDebugCpu() =>
        new DebugCpuOf(Cpu.Chip == GwChip.Sm5a ? "SM-5A" : "SM510", DisasmSm510.Instance, 12, GwRegisters,
            i => i switch { 0 => Cpu.DebugAddress, 1 => Cpu.Pu, 2 => Cpu.Pm, 3 => Cpu.Pl, 4 => Cpu.Acc, 5 => Cpu.Bm, 6 => Cpu.Bl, _ => Cpu.Carry ? 1 : 0 },
            () => Cpu.DebugAddress, () => 0, () => Cpu.Cycles, a => RomByte(DisasmSm510.RomOffset(a & 0xFFF)), h => Cpu.Debug = h,
            mode: () => Cpu.Chip == GwChip.Sm5a ? DisasmSm510.ModeSm5a | (Cpu.InSubroutine ? DisasmSm510.ModeInSubroutine : 0) : 0,
            flags: () => (Cpu.Carry ? "C" : "c") + (Cpu.Skip ? " skip" : ""),
            digits: [3, 1, 1, 2, 1, 1, 1, 1],
            // the data registers; the program counter steps in the counter's own order
            setRegister: (i, v) =>
            {
                switch (i)
                {
                    case 4: Cpu.Acc = (int)v & 15; return true;
                    case 5: Cpu.Bm = (int)v & 7; return true;
                    case 6: Cpu.Bl = (int)v & 15; return true;
                    case 7: Cpu.Carry = (v & 1) != 0; return true;
                    default: return false;
                }
            },
            // the subroutine stack is inside the chip (S / R, or CS / SU / SL): Step Out counts the calls and returns
            linkRegister: true);

    byte RomByte(long offset) => _rom.Length == 0 ? (byte)0 : _rom[(int)(offset % _rom.Length)];

    long ICodeDataMap.CdlRomLength => _rom.Length;

    long ICodeDataMap.CdlOffsetOf(int cpu, long address) => _rom.Length == 0 ? -1 : DisasmSm510.RomOffset(address & 0xFFF) % _rom.Length;

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => 0;
    bool IDebugRaster.DebugHasLines => false;
}
