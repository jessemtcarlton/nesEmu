namespace NesCore.Mappers;

/// <summary>NROM. PRG RAM is exposed at $6000-$7FFF (test ROMs use it for result output).</summary>
public sealed class Mapper000 : Mapper
{
    public Mapper000(Nes nes, Cartridge cart) : base(nes, cart) { }
    public override string Name => "NROM";

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x8000) return Cart.Prg[(addr - 0x8000) % Cart.Prg.Length];
        if (addr >= 0x6000) return Cart.HasPrgRam ? PrgRamRead(addr) : -1;
        return -1;
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x8000 && Cart.HasPrgRam) PrgRamWrite(addr, value);
    }

    public override byte ChrRead(ushort addr) => Cart.Chr[addr % Cart.Chr.Length];

    public override void ChrWrite(ushort addr, byte value)
    {
        if (Cart.ChrIsRam) Cart.Chr[addr % Cart.Chr.Length] = value;
    }
}
