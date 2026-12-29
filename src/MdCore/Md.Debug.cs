using M68kCore;
using NesCore;
using NesCore.Inspect.Cpu;
using Z80Core;

namespace MdCore;

// The debugger's view of the Mega Drive's processors (NesCore.Inspect.Cpu): the main 68000 and the Z80. Reading these changes
// nothing.
public sealed partial class Md : ICpuDebugger
{
    [NonState] DebugCpu[]? _debugCpus;
    [NonState] MegaCd? _debugMcd;

    /// <summary>The main 68000 and the Z80, and the Sega CD's sub 68000 when a disc is loaded (made again when that changes).</summary>
    public IReadOnlyList<DebugCpu> DebugCpus
    {
        get
        {
            if (_debugCpus != null && ReferenceEquals(_debugMcd, Mcd)) return _debugCpus;
            _debugMcd = Mcd;
            var list = new List<DebugCpu>
            {
                DebugCpus68k.Of("Main 68000", Cpu, a => PeekBus((uint)a)),
                DebugCpusZ80.Of("Z80", Z80, a => PeekZ80((ushort)a), 16),
            };
            if (Mcd is { } mcd) list.Add(DebugCpus68k.Of("Sub 68000", mcd.Sub, a => mcd.SubPeek((uint)a)));
            return _debugCpus = [.. list];
        }
    }

    /// <summary>The Z80's view without side effects: its RAM, and the 68000 window at 8000h-FFFFh; the YM2612, VDP and bank
    /// ports read as FFh.</summary>
    byte PeekZ80(ushort a)
    {
        if (a < 0x4000) return _zram[a & 0x1FFF];
        if (a < 0x8000) return 0xFF;
        uint addr = (uint)(_z80Bank << 15 | (a & 0x7FFF));
        return addr is >= 0xA00000 and < 0xA10000 ? (byte)0xFF : PeekBus(addr);
    }
}
