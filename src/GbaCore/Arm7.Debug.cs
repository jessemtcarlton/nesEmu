using NesCore;
using NesCore.Inspect.Cpu;

namespace GbaCore;

public sealed partial class Arm7
{
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu); null when no debugger is open.</summary>
    [NonState] internal CpuDebugHook? Debug;

    /// <summary>The address of the instruction about to run (R15 is two instructions ahead: the pipeline).</summary>
    public uint ExecutingPc => R[15] - (T ? 4u : 8u);
}
