namespace NesCore.Inspect.Cpu;

/// <summary>
/// One processor of a console as the debugger sees it ("Main 68000", "Z80", "SPC700", "SA-1"): its registers, its program counter,
/// side-effect-free reads of its address space, its instruction set, and the hook through which breakpoints, stepping and the
/// trace log see each instruction. A core makes one per processor (<see cref="ICpuDebugger"/>). Every member is read under the
/// host's emulation lock; none changes the console.
/// </summary>
public abstract class DebugCpu
{
    /// <summary>The processor's name in the console ("Main 68000").</summary>
    public abstract string Name { get; }

    /// <summary>The instruction set (one shared disassembler per set).</summary>
    public abstract IDisassembler Disassembler { get; }

    /// <summary>The decoding state <see cref="IDisassembler.Decode"/> needs now (see the disassembler).</summary>
    public virtual int DisasmMode => 0;

    /// <summary>Width of the address space in bits (16 for the Z80, 24 for the 65816 and the 68000, 32 for the ARM).</summary>
    public abstract int AddressBits { get; }

    /// <summary>The registers' names, in the order <see cref="GetRegister"/> numbers them.</summary>
    public abstract IReadOnlyList<string> RegisterNames { get; }

    /// <summary>Register <paramref name="index"/>'s value.</summary>
    public abstract long GetRegister(int index);

    /// <summary>Sets register <paramref name="index"/> while the console is stopped (an IDE's register edit); false when the
    /// processor does not allow it (a register a pipeline or a prefetch has already used, such as the ARM's and the 68000's PC).
    /// The value is cut to the register's width.</summary>
    public virtual bool SetRegister(int index, long value) => false;

    /// <summary>Hex digits the debugger shows register <paramref name="index"/> with.</summary>
    public virtual int RegisterDigits(int index) => (AddressBits + 3) / 4;

    /// <summary>The address of the next instruction (in the space <see cref="Peek"/> reads).</summary>
    public abstract long Pc { get; }

    /// <summary>The stack pointer, for step over and step out (a stack that grows down is assumed).</summary>
    public abstract long StackPointer { get; }

    /// <summary>The processor's own cycle count since power on (its clocks, not the console's master clock).</summary>
    public abstract long Cycles { get; }

    /// <summary>A byte of the processor's address space as it would read it, without side effects (no register reads, no open
    /// bus changes).</summary>
    public abstract byte Peek(long address);

    /// <summary>The flags register in words ("nvmxdizc" with set flags in capitals), for the register panel; empty when none.</summary>
    public virtual string FlagsText => "";

    /// <summary>Gives the processor its hook (null: none). The processor calls <see cref="CpuDebugHook.Exec"/> before each
    /// instruction while it has one, and nothing else is spent while it has none.</summary>
    protected internal abstract void SetHook(CpuDebugHook? hook);

    /// <summary>Decodes the instruction at <paramref name="address"/> through <see cref="Peek"/>.</summary>
    public DisasmLine Disassemble(long address)
    {
        var d = Disassembler;
        Span<byte> code = stackalloc byte[Math.Min(16, d.MaxLength)];
        long mask = AddressBits >= 63 ? -1 : (1L << AddressBits) - 1;
        for (int i = 0; i < code.Length; i++) code[i] = Peek((address + i) & mask);
        return d.Decode(code, address, DisasmMode);
    }
}

/// <summary>A core whose processors the debugger can stop and step (<see cref="DebugCpu"/>).</summary>
public interface ICpuDebugger
{
    /// <summary>The console's processors, the main one first. The list does not change while a game runs.</summary>
    IReadOnlyList<DebugCpu> DebugCpus { get; }
}
