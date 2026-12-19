namespace GbCore.Mbcs;

/// <summary>MBC2 (Pan Docs "MBC2"): up to 16 ROM banks and 512 half-bytes of RAM inside the controller, mirrored over
/// 0xA000-0xBFFF. Address bit 8 picks RAM enable or ROM bank for writes to 0x0000-0x3FFF.</summary>
public sealed class Mbc2 : Mbc
{
    byte _bank = 1;

    public Mbc2(byte[] rom, bool battery) : base(rom, 512, battery) { }

    public override void WriteRom(ushort addr, byte value)
    {
        if (addr >= 0x4000) return;
        if ((addr & 0x100) == 0) RamEnabled = (value & 0x0F) == 0x0A;
        else
        {
            _bank = (byte)(value & 0x0F);
            if (_bank == 0) _bank = 1;
            BankXOffset = (_bank & RomBankMask) * 0x4000;
        }
    }

    public override void PowerOn()
    {
        base.PowerOn();
        _bank = 1;
    }

    /// <summary>Only the low 4 bits exist; the upper ones read as 1 (undriven bits on the external bus).</summary>
    public override byte ReadRam(ushort addr) => RamEnabled ? (byte)(Ram[addr & 0x1FF] | 0xF0) : (byte)0xFF;

    public override void WriteRam(ushort addr, byte value)
    {
        if (RamEnabled) Ram[addr & 0x1FF] = (byte)(value & 0x0F);
    }

    public override bool StateIsConsistent() => Ram.Length == 512 && base.StateIsConsistent();
}
