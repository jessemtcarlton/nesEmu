namespace Mos6502Core;

/// <summary>
/// What a <see cref="Mos6502"/> is wired to. Every call is exactly one CPU cycle: the CPU makes one read or one write in every
/// cycle, dummy accesses included, in the order the chip makes them, so a device that runs behind the CPU (a video chip, a timer)
/// can step one cycle per call. The CPU puts its whole 16-bit address on the bus: a 6507 (13 address lines) masks it in the bus,
/// and the 6510's I/O port at addresses 0 and 1 is the bus's to decode.
/// </summary>
public interface IMos6502Bus
{
    /// <summary>A read cycle (opcode fetch, operand, data or a dummy read).</summary>
    byte Read(ushort address);
    /// <summary>A write cycle (data, a push, or the dummy write of a read-modify-write instruction).</summary>
    void Write(ushort address, byte value);
}
