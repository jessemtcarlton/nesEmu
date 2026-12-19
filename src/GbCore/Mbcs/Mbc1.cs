namespace GbCore.Mbcs;

/// <summary>
/// MBC1 (Pan Docs "MBC1", GBCTR chapter 14): a 5-bit ROM bank register (0 reads as 1), a 2-bit register that is either the RAM
/// bank or bits 5-6 of the ROM bank, and a mode bit that lets the 2-bit register also bank 0x0000-0x3FFF and the RAM.
/// MBC1M multicarts wire the 2-bit register to bits 4-5 and use only 4 bits of the first register.
/// </summary>
public sealed class Mbc1 : Mbc
{
    byte _bank1 = 1, _bank2;
    bool _mode;
    readonly bool _multicart;

    public Mbc1(byte[] rom, int ramSize, bool battery, bool multicart) : base(rom, ramSize, battery)
    {
        _multicart = multicart;
        Update();
    }

    /// <summary>GBCTR 14.4: a 1 MiB MBC1 cart is a multicart when "bank 0" of most of the four games (ROM offsets 0x00000,
    /// 0x40000, 0x80000, 0xC0000) holds the boot logo.</summary>
    public static bool IsMulticart(byte[] rom)
    {
        if (rom.Length != 1 << 20) return false;
        int found = 0;
        for (int g = 0; g < 4; g++)
        {
            int at = g * 0x40000 + 0x104;
            if (rom.AsSpan(at, 0x30).SequenceEqual(rom.AsSpan(0x104, 0x30))) found++;
        }
        return found >= 3 && IsLogo(rom.AsSpan(0x104, 0x30));
    }

    static bool IsLogo(ReadOnlySpan<byte> s) => s[0] == 0xCE && s[1] == 0xED && s[2] == 0x66 && s[3] == 0x66;

    public override void WriteRom(ushort addr, byte value)
    {
        switch (addr >> 13)
        {
            case 0: RamEnabled = (value & 0x0F) == 0x0A; break;
            case 1: _bank1 = (byte)(value & 0x1F); if (_bank1 == 0) _bank1 = 1; break;
            case 2: _bank2 = (byte)(value & 3); break;
            default: _mode = (value & 1) != 0; break;
        }
        Update();
    }

    void Update()
    {
        int shift = _multicart ? 4 : 5;
        int low = _multicart ? _bank1 & 0x0F : _bank1;
        int high = _bank2 << shift;
        Bank0Offset = (_mode ? high : 0) & RomBankMask;
        Bank0Offset *= 0x4000;
        BankXOffset = ((high | low) & RomBankMask) * 0x4000;
        RamOffset = _mode && Ram.Length > 0x2000 ? _bank2 * 0x2000 : 0;
    }

    public override void PowerOn()
    {
        base.PowerOn();
        _bank1 = 1; _bank2 = 0; _mode = false;
        Update();
    }

    public override bool StateIsConsistent() => _bank1 is >= 1 and <= 0x1F && _bank2 <= 3 && base.StateIsConsistent();
}
