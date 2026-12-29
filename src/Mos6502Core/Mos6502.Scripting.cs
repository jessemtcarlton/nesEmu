using NesCore.Scripting;

namespace Mos6502Core;

/// <summary>A 6502 as Lua scripts see it (NesCore.Scripting.ScriptCpu), for every core that has one.</summary>
public static class ScriptCpus6502
{
    static readonly string[] Registers = ["A", "X", "Y", "S", "P", "PC"];

    /// <param name="name">The processor's name in the console.</param>
    /// <param name="type">Its cpuType name.</param>
    /// <param name="c">The processor.</param>
    /// <param name="peek">Its address space without side effects (null: the core's bus space).</param>
    public static ScriptCpu Of(string name, string type, Mos6502 c, Func<long, byte>? peek = null)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new ScriptCpu(name, type, 16, Registers, i => i switch { 0 => c.A, 1 => c.X, 2 => c.Y, 3 => c.S, 4 => c.P, _ => c.PC },
            () => c.PC, h => c.Script = h,
            set: (i, v) =>
            {
                switch (i)
                {
                    case 0: c.A = (byte)v; break;
                    case 1: c.X = (byte)v; break;
                    case 2: c.Y = (byte)v; break;
                    case 3: c.S = (byte)v; break;
                    case 4: c.P = (byte)v; break;
                    default: c.PC = (ushort)v; break;
                }
                return true;
            },
            peek: peek == null ? null : a => peek(a & 0xFFFF), cycles: () => c.Cycles);
    }
}
