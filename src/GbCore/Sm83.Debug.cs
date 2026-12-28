using NesCore;
using NesCore.Inspect.Cpu;

namespace GbCore;

public sealed partial class Sm83
{
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu); null when no debugger is open.</summary>
    [NonState] internal CpuDebugHook? Debug;
}
