using NesCore;
using NesCore.Scripting;

namespace SmsCore;

// Lua on the Master System, Game Gear and SG-1000 (NesCore.Scripting.IScriptCore): the Z80 (cpuType "sms", Mesen 2's name) with
// its registers and bus hooks (memory reads and writes; I/O ports are not reported); the ROM; the VDP's state.
public sealed partial class Sms : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpu.Of(DebugCpus[0], "sms", h => Cpu.Script = h)];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => _rom;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() =>
    [
        ("frameCount", FrameCount), ("scanline", Vdp.Line), ("displayOn", Vdp.DisplayOn ? 1 : 0), ("reg0", Vdp.Regs[0]), ("reg1", Vdp.Regs[1]),
        ("scrollX", Vdp.Regs[8]), ("scrollY", Vdp.Regs[9]),
    ];
}
