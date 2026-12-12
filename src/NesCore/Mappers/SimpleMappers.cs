namespace NesCore.Mappers;

/// <summary>UxROM: 16KB switchable at $8000, last bank fixed at $C000.</summary>
public sealed class Mapper002 : BankedMapper
{
    public Mapper002(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg16(0, 0); SetPrg16(2, Prg8Count / 2 - 1); SetChr8(0); }
    public override string Name => "UxROM";
    protected override void WriteReg(ushort addr, byte value) => SetPrg16(0, value);
}

/// <summary>CNROM: 8KB CHR switching.</summary>
public sealed class Mapper003 : BankedMapper
{
    public Mapper003(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg32(0); SetChr8(0); }
    public override string Name => "CNROM";
    protected override void WriteReg(ushort addr, byte value) => SetChr8(value);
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
        SetPrg32(value & 7);
        Mirroring = (value & 0x10) != 0 ? MirrorMode.SingleScreenB : MirrorMode.SingleScreenA;
    }
}

/// <summary>Color Dreams.</summary>
public sealed class Mapper011 : BankedMapper
{
    public Mapper011(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg32(0); SetChr8(0); }
    public override string Name => "Color Dreams";
    protected override void WriteReg(ushort addr, byte value) { SetPrg32(value & 3); SetChr8(value >> 4); }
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

/// <summary>Namco 108 / DxROM (MMC3 subset, no IRQ, fixed mirroring).</summary>
public sealed class Mapper206 : BankedMapper
{
    int _sel;
    readonly int[] _r = new int[8];
    public Mapper206(Nes nes, Cartridge cart) : base(nes, cart) { Update(); }
    public override string Name => "Namco 108 (DxROM)";
    protected override void WriteReg(ushort addr, byte value)
    {
        if (addr >= 0xA000) return;
        if ((addr & 1) == 0) _sel = value & 7;
        else { _r[_sel] = value; Update(); }
    }
    void Update()
    {
        SetChr2(0, (_r[0] & 0x3E) >> 1);
        SetChr2(2, (_r[1] & 0x3E) >> 1);
        for (int i = 0; i < 4; i++) SetChr1(4 + i, _r[2 + i] & 0x3F);
        SetPrg8(0, _r[6] & 0xF);
        SetPrg8(1, _r[7] & 0xF);
        SetPrg8(2, LastPrg8 - 1);
        SetPrg8(3, LastPrg8);
    }
}
