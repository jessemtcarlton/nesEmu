using NesCore;
using NesCore.Inspect.Cpu;

namespace SnesCore;

// The debugger's view of the Super NES's processors (NesCore.Inspect.Cpu): the main 65816, the SPC700, and the SA-1's 65816 or the
// Super FX when the cartridge has one (SnesSuperFx.Debug.cs). Reading these changes nothing.
public sealed partial class Snes : ICpuDebugger
{
    [NonState] DebugCpu[]? _debugCpus;
    [NonState] SnesSa1? _debugSa1;
    [NonState] SnesSuperFx? _debugFx;

    /// <summary>Made again when the cartridge's SA-1 or Super FX changes (another game loaded into this console).</summary>
    public IReadOnlyList<DebugCpu> DebugCpus
    {
        get
        {
            if (_debugCpus == null || !ReferenceEquals(_debugSa1, _sa1) || !ReferenceEquals(_debugFx, _superFx))
            {
                _debugSa1 = _sa1;
                _debugFx = _superFx;
                _debugCpus = MakeDebugCpus();
            }
            return _debugCpus;
        }
    }

    DebugCpu[] MakeDebugCpus()
    {
        var list = new List<DebugCpu>
        {
            Of65816("Main 65816", Cpu, a => PeekBus((int)(a & 0xFFFFFF)), () => _clock),
            new DebugCpuOf("SPC700", DisasmSpc700.Instance, 16, ["A", "X", "Y", "SP", "PSW", "PC"],
                i => i switch { 0 => Apu.Smp.A, 1 => Apu.Smp.X, 2 => Apu.Smp.Y, 3 => 0x100 | Apu.Smp.SP, 4 => Apu.Smp.Psw, _ => Apu.Smp.PC },
                () => Apu.Smp.PC, () => 0x100 | Apu.Smp.SP, () => Apu.Cycles, a => Apu.PeekAram((int)(a & 0xFFFF)), h => Apu.Smp.Debug = h,
                flags: () => DebugCpuOf.Flags(Apu.Smp.Psw, "nvphbizc"), digits: [2, 2, 2, 4, 2, 4],
                setRegister: SetSpcRegister),
        };
        if (_sa1 != null)
        {
            var sa1 = _sa1;
            list.Add(Of65816("SA-1", sa1.Cpu, a => sa1.Peek((uint)(a & 0xFFFFFF), 0), () => _clock));
        }
        if (_superFx != null) list.Add(_superFx.DebugCpu());
        return [.. list];
    }

    static DebugCpuOf Of65816(string name, Cpu65816 c, Func<long, byte> peek, Func<long> cycles) =>
        new(name, Disasm65816.Instance, 24, ["A", "X", "Y", "S", "D", "DBR", "PBR", "P", "E", "PC"],
            i => i switch { 0 => c.A, 1 => c.X, 2 => c.Y, 3 => c.S, 4 => c.D, 5 => c.DBR, 6 => c.PBR, 7 => c.P, 8 => c.E ? 1 : 0, _ => c.PC },
            () => (long)c.PBR << 16 | c.PC, () => c.S, cycles, peek, h => c.Debug = h,
            mode: () => c.E ? 7 : (c.P & Cpu65816.FlagM) != 0 ? 1 | ((c.P & Cpu65816.FlagX) != 0 ? 2 : 0) : (c.P & Cpu65816.FlagX) != 0 ? 2 : 0,
            flags: () => (c.E ? "E " : "") + DebugCpuOf.Flags(c.P, "nvmxdizc"), digits: [4, 4, 4, 4, 4, 2, 2, 2, 1, 4],
            setRegister: (i, v) => Set65816(c, i, v));

    static bool Set65816(Cpu65816 c, int i, long v)
    {
        switch (i)
        {
            case 0: c.A = (ushort)v; break;
            case 1: c.X = (ushort)v; break;
            case 2: c.Y = (ushort)v; break;
            case 3: c.S = (ushort)v; break;
            case 4: c.D = (ushort)v; break;
            case 5: c.DBR = (byte)v; break;
            case 6: c.PBR = (byte)v; break;
            case 9: c.PC = (ushort)v; break;
            default: return false; // P and E change the register widths the core keeps in step with them
        }
        return true;
    }

    bool SetSpcRegister(int i, long v)
    {
        var s = Apu.Smp;
        switch (i)
        {
            case 0: s.A = (byte)v; break;
            case 1: s.X = (byte)v; break;
            case 2: s.Y = (byte)v; break;
            case 3: s.SP = (byte)v; break;
            case 4: s.Psw = (byte)v; break;
            default: s.PC = (ushort)v; break;
        }
        return true;
    }
}
