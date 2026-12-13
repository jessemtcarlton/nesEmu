namespace NesCore.Mappers;

/// <summary>Mapper 189 (Thunder Warrior / Street Fighter II): MMC3 with 32KB PRG switching via writes to $4120-$7FFF.</summary>
public sealed class Mapper189 : Mapper004
{
    int _prg32;
    public Mapper189(Nes nes, Cartridge cart) : base(nes, cart) { UpdatePrg(); }
    public override string Name => "MMC3 PRG32 (189)";

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x4120 && addr < 0x8000) { _prg32 = (value & 0xF) | (value >> 4); UpdatePrg(); }
        base.CpuWrite(addr, value);
    }

    protected override void UpdatePrg() => SetPrg32(_prg32);
}

/// <summary>Mapper 250 (Nitra): MMC3 whose register address comes from A15-A13 and A10, with the data in A7-A0.</summary>
public sealed class Mapper250 : Mapper004
{
    public Mapper250(Nes nes, Cartridge cart) : base(nes, cart) { }
    public override string Name => "MMC3 (250)";
    protected override void WriteReg(ushort addr, byte value)
        => base.WriteReg((ushort)((addr & 0xE000) | ((addr & 0x400) >> 10)), (byte)(addr & 0xFF));
}

/// <summary>MMC3 clones where certain CHR banks select on-board CHR-RAM: 191 (bit 7, 2KB), 192 ($08-$0B, 4KB), 194 ($00-$01, 2KB).</summary>
public sealed class MapperMmc3ChrRam : Mapper004
{
    readonly int _m;
    readonly byte[] _ram = new byte[0x1000];
    public MapperMmc3ChrRam(Nes nes, Cartridge cart) : base(nes, cart) { _m = cart.MapperNumber; }
    public override string Name => $"MMC3 + CHR-RAM ({_m})";

    bool IsRam(int raw, out int off)
    {
        off = 0;
        switch (_m)
        {
            case 191: if ((raw & 0x80) == 0) return false; off = (raw & 1) << 10; return true;
            case 192: if (raw < 8 || raw > 11) return false; off = (raw & 3) << 10; return true;
            default: if (raw > 1) return false; off = (raw & 1) << 10; return true;
        }
    }

    public override byte ChrRead(ushort addr)
    {
        if (IsRam(RawChrBank((addr >> 10) & 7), out int off)) return _ram[off | (addr & 0x3FF)];
        return base.ChrRead(addr);
    }
    public override byte ChrPeek(ushort addr) => ChrRead(addr);
    public override void ChrWrite(ushort addr, byte value)
    {
        if (IsRam(RawChrBank((addr >> 10) & 7), out int off)) _ram[off | (addr & 0x3FF)] = value;
        else base.ChrWrite(addr, value);
    }
}

/// <summary>Mapper 205: MMC3 multicart with an outer block register at $6000-$7FFF.</summary>
public sealed class Mapper205 : Mapper004
{
    public Mapper205(Nes nes, Cartridge cart) : base(nes, cart) { Multicart = true; SetBlock(0); }
    public override string Name => "MMC3 multicart (205)";

    void SetBlock(int b)
    {
        switch (b & 3)
        {
            case 0: PrgAnd = 0x1F; PrgOr = 0x00; ChrAnd = 0xFF; ChrOr = 0x000; break;
            case 1: PrgAnd = 0x1F; PrgOr = 0x10; ChrAnd = 0xFF; ChrOr = 0x080; break;
            case 2: PrgAnd = 0x0F; PrgOr = 0x20; ChrAnd = 0x7F; ChrOr = 0x100; break;
            default: PrgAnd = 0x0F; PrgOr = 0x30; ChrAnd = 0x7F; ChrOr = 0x180; break;
        }
        Update();
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x8000) SetBlock(value);
        base.CpuWrite(addr, value);
    }
}
