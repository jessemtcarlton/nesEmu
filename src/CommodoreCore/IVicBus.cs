namespace CommodoreCore;

/// <summary>
/// What the VIC 6560 / 6561 sees of the VIC-20's memory. The chip has 14 address lines (A0-A13, a 16K space) and a 12-bit data
/// bus: D0-D7 from the main memory and D8-D11 (VD8-VD11) from the 4-bit colour RAM, both read in the same Φ1 half cycle.
/// <para>The VIC-20 wires the VIC's A13 inverted to the CPU's A15 (the VIC-20 Programmer's Reference Guide memory map; the
/// MOS 6560 / 6561 data sheet): VIC 0000h-1FFFh is the CPU's 8000h-9FFFh (character ROM at 8000h-8FFFh, then the I/O and colour
/// RAM area) and VIC 2000h-3FFFh is the CPU's 0000h-1FFFh (the RAM). The machine does that translation.</para>
/// </summary>
public interface IVicBus
{
    /// <summary>Reads data bits D0-D7 at the VIC's 14-bit address (0000h-3FFFh, A13 not yet inverted): the machine maps it to
    /// the CPU address as described on <see cref="IVicBus"/>. Must not have side effects (the VIC only reads).</summary>
    byte VicRead(int address);

    /// <summary>Reads the colour nibble (D8-D11, returned in bits 0-3) that the 1K x 4 colour RAM puts on the bus at the same
    /// VIC address. The colour RAM sees only the VIC's A0-A9: the machine returns colour RAM cell <c>address &amp; 3FFh</c>,
    /// which the CPU sees at 9400h + that.</summary>
    byte ColorRead(int address);
}
