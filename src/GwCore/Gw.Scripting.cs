using NesCore;
using NesCore.Scripting;

namespace GwCore;

// Lua on Game & Watch (NesCore.Scripting.IScriptCore): the SM510 / SM-5A (cpuType "gameAndWatch") with its registers and exec
// hooks at ROM offsets (page * 64 + step); its data memory is inside the chip, so there are no read or write hooks (the "ram"
// domain has it). The ROM.
public sealed partial class Gw : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;

    static readonly string[] GwRegisters = ["PC", "PU", "PM", "PL", "ACC", "BM", "BL", "C"];

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??=
    [
        new ScriptCpu("SM510 / SM-5A", "gameAndWatch", 12, GwRegisters,
            i => i switch { 0 => Cpu.ProgramOffset, 1 => Cpu.Pu, 2 => Cpu.Pm, 3 => Cpu.Pl, 4 => Cpu.Acc, 5 => Cpu.Bm, 6 => Cpu.Bl, _ => Cpu.Carry ? 1 : 0 },
            () => Cpu.ProgramOffset, h => Cpu.Script = h, peek: a => _rom.Length == 0 ? (byte)0 : _rom[(int)(a % _rom.Length)], hasBus: false),
    ];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => _rom;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", FrameCount)];
}
