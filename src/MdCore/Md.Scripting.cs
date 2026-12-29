using M68kCore;
using NesCore;
using NesCore.Scripting;

namespace MdCore;

// Lua on the Mega Drive, the Sega CD and the 32X (NesCore.Scripting.IScriptCore): the main 68000 (cpuType "md") and the Z80
// ("mdZ80"), the Sega CD's sub 68000 ("segaCd") and the 32X's master and slave SH-2 ("sh2Master", "sh2Slave") when they are
// there, each with its registers and bus hooks; the cartridge ROM; the VDP's state.
public sealed partial class Md : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;
    [NonState] object? _scriptCpusFor;

    static readonly string[] Sh2Registers =
        ["R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8", "R9", "R10", "R11", "R12", "R13", "R14", "R15", "PC", "SR", "GBR", "VBR", "MACH", "MACL", "PR"];

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus
    {
        get
        {
            object key = (object?)Mcd ?? (object?)Mars ?? this;
            if (_scriptCpus != null && ReferenceEquals(_scriptCpusFor, key)) return _scriptCpus;
            var debug = DebugCpus;
            var list = new List<ScriptCpu>
            {
                ScriptCpu.Of(debug[0], "md", h => Cpu.Script = h),
                ScriptCpu.Of(debug[1], "mdZ80", h => Z80.Script = h),
            };
            if (Mcd is { } mcd)
                list.Add(ScriptCpu.Of(DebugCpus68k.Of("Sub 68000", mcd.Sub, a => mcd.Peek((uint)a)), "segaCd", h => mcd.Sub.Script = h));
            if (Mars is { } mars)
            {
                list.Add(Sh2Cpu("Master SH-2", "sh2Master", mars.Master));
                list.Add(Sh2Cpu("Slave SH-2", "sh2Slave", mars.Slave));
            }
            _scriptCpusFor = key;
            return _scriptCpus = [.. list];
        }
    }

    static ScriptCpu Sh2Cpu(string name, string type, Sh2Core.Sh2 c) =>
        new(name, type, 32, Sh2Registers,
            i => i < 16 ? c.R[i] : i switch { 16 => c.PC, 17 => c.SR, 18 => c.GBR, 19 => c.VBR, 20 => c.MACH, 21 => c.MACL, _ => c.PR },
            () => c.PC, h => c.Script = h,
            set: (i, v) => { if (i >= 16) return false; c.R[i] = (uint)v; return true; }, cycles: () => c.Cycles);

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => _rom;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() =>
    [
        ("frameCount", FrameCount), ("scanline", Vdp.Line), ("displayOn", Vdp.DisplayOn ? 1 : 0), ("h40", Vdp.H40 ? 1 : 0),
        ("v30", Vdp.V30 ? 1 : 0), ("reg0", Vdp.Regs[0]), ("reg1", Vdp.Regs[1]), ("reg12", Vdp.Regs[12]),
    ];
}
