using Mos6502Core;
using NesCore;
using NesCore.Inspect.Cpu;

namespace AtariCore;

// The debugger's view of the Lynx (NesCore.Inspect.Cpu): the 65SC02 through the side-effect-free peek (RAM, the boot ROM where
// MAPCTL shows it). No code/data logger: the cartridge is read through Suzy's port into RAM, not run in place. Reading this
// changes nothing.
public sealed partial class Lynx : ICpuDebugger
{
    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??= [DebugCpus6502.Of("65SC02", Cpu, a => Peek((int)a))];
}
