using NesCore;
using NesCore.Scripting;

namespace FmTownsCore;

// Lua on the FM Towns (NesCore.Scripting.IScriptCore): the 386 (cpuType "fmTowns") with its registers and bus hooks: reads and
// writes at physical addresses (page-table walks included), exec hooks at linear addresses (CS base + EIP). No ROM image (the
// software comes on discs and floppies).
public sealed partial class FmTowns : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;

    static readonly string[] X86Registers = ["EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI", "EIP", "EFLAGS", "ES", "CS", "SS", "DS", "FS", "GS", "CR0", "CR3"];

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??=
    [
        new ScriptCpu("i386", "fmTowns", 32, X86Registers,
            i =>
            {
                var c = Machine.Cpu;
                return i < 8 ? c.Regs[i] : i switch { 8 => c.Eip, 9 => c.Eflags, >= 10 and <= 15 => c.Sel[i - 10], 16 => c.Cr0, _ => c.Cr3 };
            },
            () => Machine.Cpu.SegBase[1] + Machine.Cpu.Eip, h => Machine.Cpu.Script = h,
            set: (i, v) => { if (i >= 8) return false; Machine.Cpu.Regs[i] = (uint)v; return true; },
            cycles: () => Machine.Cpu.Cycles),
    ];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => ReadOnlyMemory<byte>.Empty;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", Frames)];
}
