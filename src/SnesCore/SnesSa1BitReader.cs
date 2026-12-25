namespace SnesCore;

/// <summary>
/// The SA-1's variable-length bit reader (registers 2258h-225Bh and 230Ch-230Dh, fullsnes "SNES Cart SA-1 Variable-Length Bit
/// Processing"): a bit position in the cartridge ROM (a linear ROM offset, not a CPU address), the 16-bit window at that
/// position, and the advance by the data length. The fullsnes pseudo-code is followed: the position starts at the VDA address
/// times eight; the window is the dword at (position / 16) * 2, shifted right by (position and 15); the advance is
/// ((length - 1) and 15) + 1 bits, so a length of 0 means 16 bits.
/// The bus side (which access reads the window, and when the advance runs) is not decided by fullsnes and is wired by the chip.
/// </summary>
public sealed class SnesSa1BitReader
{
    int _length = 16;
    bool _autoIncrement;
    long _bitPosition;

    /// <summary>The bit position in the ROM (VDA times eight, moved on by the advances).</summary>
    public long BitPosition => _bitPosition;

    /// <summary>Data read mode (2258h bit 7): true = auto-increment; false = fixed (the program advances the position).</summary>
    public bool AutoIncrement => _autoIncrement;

    /// <summary>The reset: the registers' reset values are not documented (fullsnes: N/A); 16 bits, fixed mode, position 0.</summary>
    public void Reset()
    {
        _length = 16;
        _autoIncrement = false;
        _bitPosition = 0;
    }

    /// <summary>Writes VBD (2258h): bits 0-3 are the data length (1-15 bits, 0 = 16 bits), bit 7 the data read mode.</summary>
    public void WriteControl(byte value)
    {
        _length = (value & 0x0F) == 0 ? 16 : value & 0x0F;
        _autoIncrement = (value & 0x80) != 0;
    }

    /// <summary>Writes VDA (2259h-225Bh) and kicks the reader: the window starts at that ROM address (24 bits).</summary>
    public void Kick(uint romAddress) => _bitPosition = (long)(romAddress & 0xFFFFFF) * 8;

    /// <summary>Moves the position on by the data length (fullsnes: after a read in auto-increment mode, and by the program in
    /// fixed mode).</summary>
    public void Advance() => _bitPosition += ((_length - 1) & 0x0F) + 1;

    /// <summary>The 16-bit window at the current position (230Ch-230Dh read it). A ROM offset past the end of the ROM reads as
    /// zero; fullsnes does not say what the chip returns there (unverified). A negative position (only from a damaged state, which
    /// the chip's state check refuses) reads as zero too.</summary>
    public ushort Window(byte[] rom)
    {
        ArgumentNullException.ThrowIfNull(rom);
        long offset = (_bitPosition >> 4) << 1;
        uint dword = 0;
        for (int i = 0; i < 4; i++)
        {
            long at = offset + i;
            uint b = at >= 0 && at < rom.Length ? rom[at] : 0u;
            dword |= b << (8 * i);
        }
        return (ushort)(dword >> (int)(_bitPosition & 15));
    }
}
