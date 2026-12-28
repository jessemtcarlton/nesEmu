using NesCore;
using NesCore.Inspect.Cpu;
using Z80Core;

namespace SmsCore;

// The debugger's view of the Z80 (NesCore.Inspect.Cpu). Reading it changes nothing.
public sealed partial class Sms : ICpuDebugger
{
    [NonState] DebugCpu[]? _debugCpus;

    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??= [DebugCpusZ80.Of("Z80", Cpu, a => Peek((ushort)a), 16)];
}
