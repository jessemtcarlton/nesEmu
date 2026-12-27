using NesCore;
using NesCore.Inspect.Cpu;

namespace SnesCore;

public sealed partial class Cpu65816
{
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu); null when no debugger is open.</summary>
    [NonState] internal CpuDebugHook? Debug;
}
