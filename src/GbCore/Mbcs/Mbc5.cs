namespace GbCore.Mbcs;

/// <summary>MBC5 (Pan Docs "MBC5"): 9-bit ROM bank (bank 0 is really bank 0), 4-bit RAM bank; on rumble carts bit 3 of the
/// RAM bank register drives the motor instead of the RAM.</summary>
public sealed class Mbc5 : Mbc
{
    ushort _romBank = 1;
    byte _ramBank;
    readonly bool _hasRumble;
    bool _motor;

    public Mbc5(byte[] rom, int ramSize, bool battery, bool rumble) : base(rom, ramSize, battery)
    {
        _hasRumble = rumble;
        BankXOffset = (1 & RomBankMask) * 0x4000;
    }

    public override bool Rumble => _motor;

    public override void PowerOn()
    {
        base.PowerOn();
        _romBank = 1; _ramBank = 0; _motor = false;
    }

    public override void WriteRom(ushort addr, byte value)
    {
        switch (addr >> 12)
        {
            case 0: case 1: RamEnabled = (value & 0x0F) == 0x0A; break;
            case 2: _romBank = (ushort)((_romBank & 0x100) | value); break;
            case 3: _romBank = (ushort)((_romBank & 0xFF) | (value & 1) << 8); break;
            case 4: case 5:
                if (_hasRumble) { _motor = (value & 0x08) != 0; _ramBank = (byte)(value & 0x07); }
                else _ramBank = (byte)(value & 0x0F);
                break;
            default: return;
        }
        BankXOffset = (_romBank & RomBankMask) * 0x4000;
        RamOffset = Ram.Length > 0 ? _ramBank * 0x2000 % Ram.Length : 0;
    }

    public override bool StateIsConsistent() => _romBank <= 0x1FF && _ramBank <= 0x0F && base.StateIsConsistent();
}
