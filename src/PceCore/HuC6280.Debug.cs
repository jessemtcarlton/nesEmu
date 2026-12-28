using NesCore;
using NesCore.Inspect.Cpu;

namespace PceCore;

public sealed partial class HuC6280
{
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu); null when no debugger is open.</summary>
    [NonState] public CpuDebugHook? Debug;
    /// <summary>The Lua hook (NesCore.Scripting); null when no script hooks this processor.</summary>
    [NonState] public NesCore.Scripting.ScriptCpuHook? Script;

    /// <summary>CPU cycles run since the console was made, penalties included (the debugger's count; not console state).</summary>
    [NonState] public long Cycles;
}
