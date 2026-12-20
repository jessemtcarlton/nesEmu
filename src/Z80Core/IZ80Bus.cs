namespace Z80Core;

/// <summary>
/// What a <see cref="Z80"/> is wired to: memory, the I/O space and the data bus during an interrupt acknowledge. The CPU adds the
/// T-states of each machine cycle to <see cref="Z80.Cycles"/> before it calls the bus, so a device that runs behind the CPU
/// (a video chip, a sound chip) can catch up to <see cref="Z80.Cycles"/> on the access that reads or changes it.
/// </summary>
public interface IZ80Bus
{
    /// <summary>A memory read (opcode fetch, operand or data).</summary>
    byte Read(ushort address);
    /// <summary>A memory write.</summary>
    void Write(ushort address, byte value);
    /// <summary>An I/O read; the address is the full 16 bits the CPU puts on the bus (A or B in the high byte, per instruction).</summary>
    byte In(ushort port);
    /// <summary>An I/O write.</summary>
    void Out(ushort port, byte value);
    /// <summary>The byte a device puts on the data bus when a maskable interrupt is acknowledged (interrupt modes 0 and 2);
    /// an idle bus reads 0xFF.</summary>
    byte InterruptData();
}
