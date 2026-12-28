using NesCore;
using NesCore.Scripting;

namespace GbaCore;

// Lua on the Game Boy Advance (NesCore.Scripting.IScriptCore): the ARM7TDMI (cpuType "gba") with its registers and bus hooks
// (its data reads and writes, 8, 16 or 32 bits wide, and the instructions it runs); the ROM; the PPU's state.
public sealed partial class Gba : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??= [ScriptCpu.Of(DebugCpus[0], "gba", h => Cpu.Script = h)];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => Cart?.Rom ?? [];

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() =>
    [
        ("frameCount", FrameCount), ("scanline", Ppu.VCount), ("bitmapMode", Ppu.BitmapMode ? 1 : 0), ("forcedBlank", Ppu.ForcedBlank ? 1 : 0),
    ];
}
