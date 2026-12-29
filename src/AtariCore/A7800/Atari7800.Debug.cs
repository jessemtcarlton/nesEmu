using Mos6502Core;
using NesCore;
using NesCore.Inspect.Cpu;

namespace AtariCore;

// The debugger's view of the Atari 7800 (NesCore.Inspect.Cpu): the 6502 ("Sally") through the side-effect-free peek, the line
// MARIA is on. No code/data logger yet (the boards' bank schemes are not mapped for it). Reading these changes nothing.
public sealed partial class Atari7800 : ICpuDebugger, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??= [DebugCpus6502.Of("6502", Cpu, a => Peek((int)a))];

    long IDebugRaster.DebugFrame => FrameCount;
    int IDebugRaster.DebugScanline => Line;
}
