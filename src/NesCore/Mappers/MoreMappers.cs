namespace NesCore.Mappers;

/// <summary>Mapper 13 (CPROM): 32KB PRG fixed, 16KB CHR-RAM with the upper 4KB window ($1000) switchable by $8000-$FFFF bits 0-1 (bus conflicts).</summary>
public sealed class Mapper013 : BankedMapper
{
    static Cartridge Ram16(Cartridge c)
    {
        if (c.ChrIsRam && c.Chr.Length < 0x4000) c.Chr = new byte[0x4000];
        return c;
    }
    public Mapper013(Nes nes, Cartridge cart) : base(nes, Ram16(cart)) { SetPrg32(0); Apply(0); }
    public override string Name => "CPROM";
    void Apply(int bank) { SetChr4(0, 0); SetChr4(4, bank); }
    protected override void WriteReg(ushort addr, byte value)
    {
        int rom = Cart.Prg[PrgMap[(addr >> 13) & 3] + (addr & 0x1FFF)];
        Apply((value & rom) & 3);
    }
}

/// <summary>Mapper 47 (NES-QJ: Super Spike V'Ball + Nintendo World Cup): MMC3 with a 128KB/128KB outer block selected by bit 0 of $6000-$7FFF.</summary>
public sealed class Mapper047 : Mapper004
{
    public Mapper047(Nes nes, Cartridge cart) : base(nes, cart) { Multicart = true; SetBlock(0); }
    public override string Name => "MMC3 multicart (47)";
    void SetBlock(int b)
    {
        PrgAnd = 0x0F; PrgOr = (b & 1) * 0x10; ChrAnd = 0x7F; ChrOr = (b & 1) * 0x80;
        Update();
    }
    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x8000 && PrgRamEnabled && PrgRamWritable) SetBlock(value);
        base.CpuWrite(addr, value);
    }
    public override void Reset(bool hard) { base.Reset(hard); if (hard) SetBlock(0); }
}

/// <summary>Mapper 193 (NTDEC TC-112, Deep Dungeon IV): registers at $6000-$7FFF (A2-A0), 4KB+2KB+2KB CHR, one switchable 8KB PRG bank, last three fixed.</summary>
public sealed class Mapper193 : BankedMapper
{
    public Mapper193(Nes nes, Cartridge cart) : base(nes, cart)
    {
        PrgRamEnabled = false;
        SetPrg8(0, 0); SetPrg8(1, Prg8Count - 3); SetPrg8(2, Prg8Count - 2); SetPrg8(3, Prg8Count - 1);
        SetChr8(0);
    }
    public override string Name => "NTDEC TC-112 (193)";
    protected override void WriteReg(ushort addr, byte value) { }
    protected override void WriteLowReg(ushort addr, byte v)
    {
        switch (addr & 7)
        {
            case 0: SetChr4(0, v >> 2); break;
            case 1: SetChr2(4, v >> 1); break;
            case 2: SetChr2(6, v >> 1); break;
            case 3: SetPrg8(0, v & 0x0F); break;
            case 4: MirrorHv((v & 1) != 0); break;
        }
    }
}

/// <summary>Mapper 91 (J.Y. Company / Hummer, Street Fighter III): 2KB CHR regs at $6000-$6003, 8KB PRG at $7000/$7001, A12-clocked IRQ (64 unfiltered rises).</summary>
public sealed class Mapper091 : BankedMapper
{
    int _outerPrg, _outerChr;
    readonly int[] _chrReg = new int[4];
    readonly int[] _prgReg = new int[2];
    bool _irqEnabled, _irq, _a12;
    int _irqCount;

    public Mapper091(Nes nes, Cartridge cart) : base(nes, cart) { PrgRamEnabled = false; Apply(); }
    public override string Name => "J.Y. Company (91)";
    public override bool Irq => _irq;

    void Apply()
    {
        int po = Prg8Count > 16 ? _outerPrg * 16 : 0;
        SetPrg8(0, po + (_prgReg[0] & 0x0F)); SetPrg8(1, po + (_prgReg[1] & 0x0F));
        SetPrg8(2, Prg8Count > 16 ? po + 14 : Prg8Count - 2); SetPrg8(3, Prg8Count > 16 ? po + 15 : Prg8Count - 1);
        for (int i = 0; i < 4; i++) SetChr2(i * 2, _chrReg[i] + (_outerChr << 8));
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        if (addr < 0xA000) { _outerChr = value & 1; _outerPrg = (value >> 1) & 3; Apply(); }
    }

    protected override void WriteLowReg(ushort addr, byte v)
    {
        if (addr >= 0x8000) return;
        int r = addr & 7;
        if ((addr & 0xF000) == 0x6000)
        {
            if (r < 4) _chrReg[r] = v;
            else if (r == 4) MirrorHv(true);
            else if (r == 5) MirrorHv(false);
        }
        else if ((addr & 0xF000) == 0x7000)
        {
            if (r < 2) _prgReg[r] = v;
            else if (r == 6) { _irqEnabled = false; _irq = false; }
            else if (r == 7) { _irqEnabled = true; _irqCount = 0; _irq = false; }
        }
        Apply();
    }

    public override void PpuAddressChanged(ushort addr)
    {
        bool high = (addr & 0x1000) != 0;
        if (high && !_a12 && _irqEnabled && ++_irqCount >= 64) { _irq = true; _irqEnabled = false; }
        _a12 = high;
    }
}
