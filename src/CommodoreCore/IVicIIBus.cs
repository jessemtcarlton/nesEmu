namespace CommodoreCore;

/// <summary>
/// The VIC-II's view of memory. The chip has 14 address lines (a 16 KB bank) and 12 data lines: the low 8 come from RAM (or
/// the character ROM, which the C64's PLA puts at 1000h-1FFFh of banks 0 and 2 for the VIC only), the high 4 from the colour
/// RAM, which sees only the low 10 address bits.
/// </summary>
public interface IVicIIBus
{
    /// <summary>One read of the VIC's 16 KB bank; <paramref name="address"/> is 0-3FFFh. The machine adds the bank bits (CIA 2
    /// port A bits 0-1, inverted) and maps the character ROM.</summary>
    byte VicRead(int address);

    /// <summary>One read of the colour RAM at <paramref name="address"/> (0-3FFh); only the low 4 bits are used.</summary>
    byte ColorRead(int address);
}
