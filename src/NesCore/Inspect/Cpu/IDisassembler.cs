namespace NesCore.Inspect.Cpu;

/// <summary>How an instruction changes the flow of a program, for stepping over and out and for the debugger's listing.</summary>
[Flags]
public enum DisasmFlow
{
    /// <summary>Falls through to the next instruction.</summary>
    None = 0,
    /// <summary>Always goes to <see cref="DisasmLine.Target"/> (or an address in a register or memory when the target is -1).</summary>
    Jump = 1,
    /// <summary>Calls a subroutine and comes back after the instruction (step over runs it whole).</summary>
    Call = 2,
    /// <summary>Returns from a subroutine or an interrupt (step out stops after it).</summary>
    Return = 4,
    /// <summary>Goes to the target only when its condition holds.</summary>
    Conditional = 8,
}

/// <summary>One decoded instruction.</summary>
public readonly record struct DisasmLine(int Length, string Text, DisasmFlow Flow, long Target);

/// <summary>
/// A disassembler for one instruction set, shared by every core with that processor (the 65816 of the Super NES and the SA-1, the
/// Z80 of the Master System, the Mega Drive and the MSX). Stateless: <see cref="Decode"/> reads only the bytes it is given.
/// </summary>
public interface IDisassembler
{
    /// <summary>The instruction set's name ("65816", "SPC700", "ARM7TDMI").</summary>
    string Name { get; }

    /// <summary>The most bytes one instruction can take: give <see cref="Decode"/> at least this many.</summary>
    int MaxLength { get; }

    /// <summary>Decodes the instruction at <paramref name="pc"/> from <paramref name="code"/> (its first bytes, in memory order).
    /// <paramref name="mode"/> is the processor's decoding state where the set has one (the 65816's M and X flags, ARM or Thumb);
    /// each disassembler documents its bits. An undefined opcode decodes to a one-unit "db" line, never an exception.</summary>
    DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode);
}
