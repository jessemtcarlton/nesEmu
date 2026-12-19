namespace GbCore.Mbcs;

/// <summary>
/// Hudson's HuC1 (type 0xFF, Pan Docs "HuC1"): a 6-bit ROM bank at 0x2000-0x3FFF, a 2-bit RAM bank at 0x4000-0x5FFF, and an infrared
/// port in place of a RAM enable: writing 0x0E to 0x0000-0x1FFF maps the IR register at 0xA000-0xBFFF, any other value maps the RAM
/// (which is never disabled). 0x6000-0x7FFF does nothing. With no link partner the receiver never sees light: the IR register reads
/// 0xC0, and the transmitter (bit 0 of a write) has nothing to light up.
/// </summary>
public sealed class HuC1 : Mbc
{
    byte _romBank = 1, _ramBank;
    bool _irMode;

    public HuC1(byte[] rom, int ramSize, bool battery) : base(rom, ramSize, battery)
    {
        RamEnabled = true;
        BankXOffset = (1 & RomBankMask) * 0x4000;
    }

    public override void PowerOn()
    {
        base.PowerOn();
        _romBank = 1; _ramBank = 0; _irMode = false;
        RamEnabled = true;
    }

    public override void WriteRom(ushort addr, byte value)
    {
        switch (addr >> 13)
        {
            case 0: _irMode = value == 0x0E; break;
            case 1:
                // Pan Docs does not say what bank 0 does here; it is taken as 1, as on the MBC1 the board otherwise follows
                _romBank = (byte)(value & 0x3F);
                if (_romBank == 0) _romBank = 1;
                BankXOffset = (_romBank & RomBankMask) * 0x4000;
                break;
            case 2:
                _ramBank = (byte)(value & 3);
                RamOffset = Ram.Length > 0 ? _ramBank * 0x2000 % Ram.Length : 0;
                break;
            default: break; // MBC1-style mode writes: no effect
        }
    }

    public override byte ReadRam(ushort addr) => _irMode ? (byte)0xC0 : base.ReadRam(addr);

    public override void WriteRam(ushort addr, byte value)
    {
        if (!_irMode) base.WriteRam(addr, value);
    }

    public override bool StateIsConsistent() => _romBank is >= 1 and <= 0x3F && _ramBank <= 3 && base.StateIsConsistent();
}
