namespace X86Core;

/// <summary>
/// What a <see cref="Cpu386"/> is wired to: physical memory that is not mapped straight into the CPU's page table
/// (<see cref="Cpu386.MapMemory"/>), the I/O ports and the interrupt controller. Addresses are physical (after segmentation and
/// paging). Multi-byte accesses may be unaligned; the CPU never passes one that crosses a 4 KB page. The CPU adds each
/// instruction's clocks to <see cref="Cpu386.Cycles"/>; a slow device adds its wait states there itself.
/// </summary>
public interface IX86Bus
{
    /// <summary>Byte read of unmapped physical memory.</summary>
    byte Read8(uint address);
    /// <summary>Word read of unmapped physical memory.</summary>
    ushort Read16(uint address);
    /// <summary>Doubleword read of unmapped physical memory.</summary>
    uint Read32(uint address);
    /// <summary>Byte write of physical memory that is not mapped writable.</summary>
    void Write8(uint address, byte value);
    /// <summary>Word write.</summary>
    void Write16(uint address, ushort value);
    /// <summary>Doubleword write.</summary>
    void Write32(uint address, uint value);
    /// <summary>IN of a byte.</summary>
    byte In8(ushort port);
    /// <summary>IN of a word.</summary>
    ushort In16(ushort port);
    /// <summary>IN of a doubleword.</summary>
    uint In32(ushort port);
    /// <summary>OUT of a byte.</summary>
    void Out8(ushort port, byte value);
    /// <summary>OUT of a word.</summary>
    void Out16(ushort port, ushort value);
    /// <summary>OUT of a doubleword.</summary>
    void Out32(ushort port, uint value);
    /// <summary>The interrupt acknowledge cycles for INTR: the vector the interrupt controller puts on the bus.</summary>
    byte InterruptAck();
    /// <summary>The CPU shut down (a triple fault). On a PC-class machine the board resets the CPU.</summary>
    void Shutdown();
}
