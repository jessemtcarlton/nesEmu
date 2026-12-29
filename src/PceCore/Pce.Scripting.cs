using NesCore;
using NesCore.Scripting;

namespace PceCore;

// Lua on the PC Engine, SuperGrafx and PC Engine CD (NesCore.Scripting.IScriptCore): the HuC6280 (cpuType "pce") with its
// registers and bus hooks at its logical (16-bit) addresses; the HuCard ROM; the VDC's state.
public sealed partial class Pce : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpu.Of(DebugCpus[0], "pce", h => Cpu.Script = h)];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => _rom;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() =>
    [
        ("frameCount", FrameCount), ("scanline", Vdc1.Line), ("backgroundOn", Vdc1.BackgroundOn ? 1 : 0), ("spritesOn", Vdc1.SpritesOn ? 1 : 0),
        ("status", Vdc1.Status), ("control", Vdc1.Regs[5]), ("scrollX", Vdc1.Regs[7]), ("scrollY", Vdc1.Regs[8]),
    ];
}
