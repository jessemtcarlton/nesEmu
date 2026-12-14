namespace NesCore.Mappers;

/// <summary>UxROM: 16KB switchable at $8000, last bank fixed at $C000.</summary>
public sealed class Mapper002 : BankedMapper
{
    public Mapper002(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg16(0, 0); SetPrg16(2, Prg8Count / 2 - 1); SetChr8(0); }
    public override string Name => "UxROM";
    protected override void WriteReg(ushort addr, byte value) => SetPrg16(0, BusConflict(addr, value));
}

/// <summary>CNROM: 8KB CHR switching.</summary>
public sealed class Mapper003 : BankedMapper
{
    public Mapper003(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg32(0); SetChr8(0); }
    public override string Name => "CNROM";
    protected override void WriteReg(ushort addr, byte value) => SetChr8(BusConflict(addr, value));
}

/// <summary>AxROM: 32KB PRG, single-screen select.</summary>
public sealed class Mapper007 : BankedMapper
{
    public Mapper007(Nes nes, Cartridge cart) : base(nes, cart) { Init(); }
    public override string Name => "AxROM";
    void Init() { SetPrg32(0); SetChr8(0); Mirroring = MirrorMode.SingleScreenA; }
    public override void Reset(bool hard) { if (hard) Init(); }
    protected override void WriteReg(ushort addr, byte value)
    {
        value = BusConflict(addr, value);
        SetPrg32(value & 7);
        Mirroring = (value & 0x10) != 0 ? MirrorMode.SingleScreenB : MirrorMode.SingleScreenA;
    }
}

/// <summary>Color Dreams.</summary>
public sealed class Mapper011 : BankedMapper
{
    readonly bool _m144;
    public Mapper011(Nes nes, Cartridge cart) : base(nes, cart) { _m144 = cart.MapperNumber == 144; SetPrg32(0); SetChr8(0); }
    public override string Name => _m144 ? "Color Dreams (Death Race, 144)" : "Color Dreams";
    protected override void WriteReg(ushort addr, byte value)
    {
        if (_m144 && addr == 0x8000) return; // mapper 144: writes to $8000 are ignored (Death Race's bus conflict trick)
        SetPrg32(value & 3); SetChr8(value >> 4);
    }
}

/// <summary>BNROM (32KB PRG at $8000-$FFFF) / NINA-001 (registers at $7FFD-$7FFF) when CHR is more than 8KB.</summary>
public sealed class Mapper034 : BankedMapper
{
    readonly bool _nina;
    public Mapper034(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _nina = !cart.ChrIsRam && cart.Chr.Length > 0x2000;
        SetPrg32(0);
        if (_nina) { SetChr4(0, 0); SetChr4(4, 1); } else SetChr8(0);
    }
    public override string Name => _nina ? "NINA-001" : "BNROM";
    protected override void WriteReg(ushort addr, byte value) { if (!_nina) SetPrg32(value); }
    protected override void WriteLowReg(ushort addr, byte value)
    {
        if (!_nina) return;
        if (addr == 0x7FFD) SetPrg32(value);
        else if (addr == 0x7FFE) SetChr4(0, value);
        else if (addr == 0x7FFF) SetChr4(4, value);
    }
}

/// <summary>GxROM.</summary>
public sealed class Mapper066 : BankedMapper
{
    public Mapper066(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg32(0); SetChr8(0); }
    public override string Name => "GxROM";
    protected override void WriteReg(ushort addr, byte value) { SetPrg32((value >> 4) & 3); SetChr8(value & 3); }
}

/// <summary>Camerica / Codemasters (BF9093; $9000 single-screen select for BF9097 / Fire Hawk).</summary>
public sealed class Mapper071 : BankedMapper
{
    public Mapper071(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg16(0, 0); SetPrg16(2, Prg8Count / 2 - 1); SetChr8(0); }
    public override string Name => "Camerica";
    protected override void WriteReg(ushort addr, byte value)
    {
        if (addr >= 0xC000) SetPrg16(0, value);
        else if (addr >= 0x9000 && addr < 0xA000)
            Mirroring = (value & 0x10) != 0 ? MirrorMode.SingleScreenB : MirrorMode.SingleScreenA;
    }
}
