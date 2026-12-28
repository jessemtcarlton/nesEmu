using NesCore;
using NesCore.Scripting;

namespace VbCore;

// Lua on the Virtual Boy (NesCore.Scripting.IScriptCore): the V810 (cpuType "vb") with its registers and bus hooks (its loads and
// stores, 8, 16 or 32 bits, at 27-bit bus addresses, and the instructions it runs); the ROM; the VIP's state.
public sealed partial class Vb : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;

    static readonly string[] V810Registers = [.. Enumerable.Range(0, 32).Select(i => "R" + i), "PC", "PSW"];

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??=
    [
        new ScriptCpu("V810", "vb", 27, V810Registers, i => i < 32 ? Cpu.R[i] : i == 32 ? Cpu.PC : Cpu.Psw, () => Cpu.PC & 0x07FFFFFF,
            h => Cpu.Script = h, set: (i, v) => { if (i is < 1 or >= 32) return false; Cpu.R[i] = (uint)v; return true; },
            peek: a => Peek((uint)a), cycles: () => Cpu.Cycles),
    ];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => _rom;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() =>
    [
        ("frameCount", FrameCount), ("dpctrl", Vip.DpCtrl), ("intpnd", Vip.IntPnd), ("intenb", Vip.IntEnb), ("frmcyc", Vip.FrmCyc),
        ("brta", Vip.BrtA), ("brtb", Vip.BrtB), ("brtc", Vip.BrtC), ("bkcol", Vip.Bkcol),
    ];
}
