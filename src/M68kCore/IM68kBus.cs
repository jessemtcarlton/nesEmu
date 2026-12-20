namespace M68kCore;

/// <summary>
/// What an <see cref="M68k"/> is wired to. Addresses are the 24 bits the CPU puts on the bus. The CPU adds the clocks of each
/// bus cycle to <see cref="M68k.Cycles"/> before it calls the bus, so a device that runs behind the CPU can catch up to
/// <see cref="M68k.Cycles"/> on the access that reads or changes it; a slow device adds its wait states to
/// <see cref="M68k.Cycles"/> itself.
/// </summary>
public interface IM68kBus
{
    /// <summary>A byte access (the upper or lower half of the data bus, by the address's lowest bit).</summary>
    byte Read8(uint address);
    /// <summary>A word access at an even address: operands and instruction fetches.</summary>
    ushort Read16(uint address);
    /// <summary>A byte write.</summary>
    void Write8(uint address, byte value);
    /// <summary>A word write at an even address.</summary>
    void Write16(uint address, ushort value);
    /// <summary>The interrupt acknowledge cycle for <paramref name="level"/> (1-7): a vector number 0-255 the device puts on the
    /// bus, or -1 for an autovector (vector 24 + level).</summary>
    int InterruptAck(int level);
    /// <summary>The RESET instruction asserted the reset line for the external devices (the CPU itself is not reset).</summary>
    void ResetDevices();
}
