namespace NesCore.Inspect.Cpu;

/// <summary>
/// A core whose program ROM is banked into the processor's address space (the NES's mappers, the Game Boy's MBCs): which ROM byte
/// an address shows now. Source lines and symbols of banked code are kept by ROM offset, so a line or a breakpoint in one bank
/// does not match another bank mapped at the same address. Reading it changes nothing.
/// </summary>
public interface IRomMapping
{
    /// <summary>The ROM offset processor <paramref name="cpu"/> (its index in <see cref="ICpuDebugger.DebugCpus"/>) reads at
    /// <paramref name="address"/> now, or -1 when the address is not banked ROM.</summary>
    long RomOffsetOf(int cpu, long address);
}
