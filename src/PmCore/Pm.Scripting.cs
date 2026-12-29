using NesCore;
using NesCore.Scripting;

namespace PmCore;

// Lua on the Pokémon Mini (NesCore.Scripting.IScriptCore): the S1C88 (cpuType "pokemonMini") with its registers and bus hooks at
// 24-bit physical addresses (exec hooks: the physical address of the instruction, bank 0 below 8000h, CB above); the ROM.
public sealed partial class Pm : IScriptCore
{
    [NonState] ScriptCpu[]? _scriptCpus;

    static readonly string[] MinxRegisters = ["A", "B", "H", "L", "BA", "HL", "IX", "IY", "SP", "PC", "BR", "EP", "XP", "YP", "CB", "NB", "SC"];

    /// <inheritdoc/>
    public IReadOnlyList<ScriptCpu> ScriptCpus => _scriptCpus ??=
    [
        new ScriptCpu("S1C88", "pokemonMini", 24, MinxRegisters,
            i => i switch
            {
                0 => Cpu.A, 1 => Cpu.B, 2 => Cpu.H, 3 => Cpu.L, 4 => Cpu.BA, 5 => Cpu.HL, 6 => Cpu.IX, 7 => Cpu.IY, 8 => Cpu.SP, 9 => Cpu.PC,
                10 => Cpu.BR, 11 => Cpu.EP, 12 => Cpu.XP, 13 => Cpu.YP, 14 => Cpu.CB, 15 => Cpu.NB, _ => Cpu.SC,
            },
            () => Cpu.PhysicalPC, h => Cpu.Script = h,
            set: (i, v) =>
            {
                switch (i)
                {
                    case 0: Cpu.A = (byte)v; break;
                    case 1: Cpu.B = (byte)v; break;
                    case 2: Cpu.H = (byte)v; break;
                    case 3: Cpu.L = (byte)v; break;
                    case 6: Cpu.IX = (ushort)v; break;
                    case 7: Cpu.IY = (ushort)v; break;
                    case 8: Cpu.SP = (ushort)v; break;
                    default: return false;
                }
                return true;
            },
            peek: a => Peek((uint)a), cycles: () => Cpu.Cycles),
    ];

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> ScriptRom => _rom;

    /// <inheritdoc/>
    public IEnumerable<(string Name, long Value)> ScriptVideoState() => [("frameCount", FrameCount)];
}
