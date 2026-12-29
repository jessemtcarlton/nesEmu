namespace NesCore.Inspect.Cpu;

/// <summary>
/// A core whose program ROM the code/data logger (<see cref="CodeDataLog"/>) can follow: how long the ROM is, and which ROM byte
/// each processor reaches at an address now (through the console's banking: the Super NES's LoROM / HiROM pages and the SA-1's
/// MMC, the Game Boy's MBC, the Master System's mapper, the HuC6280's MPRs). One log per ROM, shared by every processor that
/// reads it. Reading it changes nothing.
/// </summary>
public interface ICodeDataMap
{
    /// <summary>Bytes of program ROM the log covers (0: none, so no log).</summary>
    long CdlRomLength { get; }

    /// <summary>The ROM offset processor <paramref name="cpu"/> (its index in <see cref="ICpuDebugger.DebugCpus"/>) reads at
    /// <paramref name="address"/> now, or -1 when the address is not ROM (RAM, I/O, a BIOS, a processor that has no ROM).</summary>
    long CdlOffsetOf(int cpu, long address);
}
