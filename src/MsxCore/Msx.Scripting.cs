using NesCore;
using NesCore.Scripting;
using Z80Core;

namespace MsxCore;

// Lua on the MSX and MSX2 (NesCore.Scripting.IScriptCore): the Z80 (cpuType "msx") with its registers and bus hooks (memory
// reads and writes through the slots; I/O ports are not reported). No ROM image.
public sealed partial class Msx : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpu.Of(DebugCpusZ80.Of("Z80", Cpu, a => Peek((ushort)a), 16), "msx", h => Cpu.Script = h)];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => ReadOnlyMemory<byte>.Empty;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", Frames)];
}
