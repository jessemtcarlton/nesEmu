namespace NesCore.Inspect.Cpu;

/// <summary>
/// The NES's 6502 as a <see cref="DebugCpu"/>, for the code shared with the other systems (the debug server, the stack walk, the
/// strict-hardware checks, the profiler). The NES keeps its own debugger (<see cref="Debugger"/>), which runs the instruction loop
/// and its breakpoints, so this processor takes no hook: <see cref="SetHook"/> does nothing. Reading it changes nothing.
/// </summary>
public sealed class NesDebugCpu(Nes nes) : DebugCpu
{
    static readonly string[] Names = ["A", "X", "Y", "SP", "P", "PC"];
    static readonly int[] Digits = [2, 2, 2, 2, 2, 4];

    public override string Name => "6502";
    public override IDisassembler Disassembler => Disasm6502.Nmos;
    public override int AddressBits => 16;
    public override IReadOnlyList<string> RegisterNames => Names;

    public override long GetRegister(int index)
    {
        InspectGuard.Index(index, Names.Length);
        var c = nes.Cpu;
        return index switch { 0 => c.A, 1 => c.X, 2 => c.Y, 3 => c.SP, 4 => c.P, _ => c.PC };
    }

    public override bool SetRegister(int index, long value)
    {
        InspectGuard.Index(index, Names.Length);
        var c = nes.Cpu;
        switch (index)
        {
            case 0: c.A = (byte)value; break;
            case 1: c.X = (byte)value; break;
            case 2: c.Y = (byte)value; break;
            case 3: c.SP = (byte)value; break;
            case 4: c.P = (byte)(value | 0x20); break; // bit 5 always reads as set
            default: c.PC = (ushort)value; break;
        }
        return true;
    }

    public override int RegisterDigits(int index) => (uint)index < (uint)Digits.Length ? Digits[index] : 4;
    public override long Pc => nes.Cpu.PC;
    public override long StackPointer => 0x100 | nes.Cpu.SP;
    public override long Cycles => nes.CycleCount;
    public override byte Peek(long address) => nes.Peek((ushort)address);
    public override string FlagsText => DebugCpuOf.Flags(nes.Cpu.P, "nv-bdizc");
    protected internal override void SetHook(CpuDebugHook? hook) { }
}
