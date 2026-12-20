namespace Sh2Core;

/// <summary>
/// What an <see cref="Sh2"/> is wired to outside the chip: the external address space (everything below the on-chip modules at
/// FFFFFE00h and outside the cache's address, data and purge spaces, which the CPU answers itself). Addresses are the full 32
/// bits the CPU issues; bits 31-29 say cached (000) or cache-through (001) and the device decodes the rest. Accesses are aligned
/// (the CPU raises an address error otherwise). A device adds its wait states to <see cref="Sh2.Cycles"/> itself.
/// </summary>
public interface ISh2Bus
{
    /// <summary>An instruction fetch (16 bits, even address).</summary>
    ushort Fetch16(uint address);
    byte Read8(uint address);
    ushort Read16(uint address);
    uint Read32(uint address);
    void Write8(uint address, byte value);
    void Write16(uint address, ushort value);
    void Write32(uint address, uint value);
}
