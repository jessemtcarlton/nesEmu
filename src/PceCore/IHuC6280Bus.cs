namespace PceCore;

/// <summary>
/// What the HuC6280 sees outside its core: the 21-bit physical address space after its memory mapper (MPRs), and the three
/// store-immediate instructions (ST0 / ST1 / ST2), which reach the video controller's ports without going through the mapper.
/// The console implements it; tests implement it with plain memory.
/// </summary>
public interface IHuC6280Bus
{
    /// <summary>Reads physical address <paramref name="address"/> (0 - 1FFFFFh).</summary>
    byte Read(int address);

    /// <summary>Writes physical address <paramref name="address"/> (0 - 1FFFFFh).</summary>
    void Write(int address, byte value);

    /// <summary>ST0 / ST1 / ST2: <paramref name="port"/> 0 = the VDC's register select, 2 = data low, 3 = data high.</summary>
    void StoreVdc(int port, byte value);
}
