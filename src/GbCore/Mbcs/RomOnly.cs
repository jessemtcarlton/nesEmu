namespace GbCore.Mbcs;

/// <summary>32 KiB ROM with no bank controller, optionally with 8 KiB RAM (types 0x00, 0x08, 0x09; Pan Docs "No MBC").
/// The RAM of 0x08/0x09 has no enable register and is always accessible.</summary>
public sealed class RomOnly : Mbc
{
    public RomOnly(byte[] rom, int ramSize, bool battery) : base(rom, ramSize, battery) { RamEnabled = true; }

    /// <summary>No registers: the RAM stays mapped.</summary>
    public override void PowerOn()
    {
        base.PowerOn();
        RamEnabled = true;
    }

    public override void WriteRom(ushort addr, byte value) { }
}
