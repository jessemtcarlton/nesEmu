using Mos6502Core;
using NesCore;
using NesCore.Inspect.Cpu;

namespace AtariCore;

// The debugger's view of the Atari 8-bit computers and the 5200 (NesCore.Inspect.Cpu): the 6502 ("Sally") through the
// side-effect-free bus peek, ANTIC's line. No code/data logger yet. Reading these changes nothing.
public abstract partial class AnticMachine : ICpuDebugger, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??= [DebugCpus6502.Of("6502", Cpu, a => PeekBus((int)(a & 0xFFFF)))];

    /// <summary>The frame count, for the debugger's Frame step.</summary>
    public long DebugFrame => FrameCount;
    /// <summary>The raster line, for the debugger's Scanline step.</summary>
    public int DebugScanline => Line;
}
