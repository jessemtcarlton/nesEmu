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

/// <summary>Mapper 91 (J.Y. Company / Hummer, Street Fighter III): 2KB CHR regs at $6000-$6003, 8KB PRG at $7000/$7001, A12-clocked IRQ
/// (64 unfiltered rises after $7007, NESdev wiki "INES Mapper 091": the 8th sprite-fetch rise of the 8th line; Mesen 2 / MesenCE use an
/// MMC3 filtered counter reloaded with 7 and fire on the 1st rise of that line, ~56 dots earlier).</summary>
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

/// <summary>
/// Mapper 105 (NES-EVENT, Nintendo World Championships 1990): MMC1 with a 256KB PRG made of two 128KB chips and a 30-bit CPU-cycle timer.
/// CHR reg 0 (written at $A000) is repurposed: bit 4 = I (1 resets/holds the timer and acknowledges the IRQ, 0 runs it), bit 3 = O
/// (0: 32KB banks from the first chip chosen by bits 1-2; 1: normal MMC1 banking inside the second chip). After power-on / reset the first
/// 32KB stays mapped until I has been written 0 then 1. The IRQ fires when the counter reaches $20000000 | dip &lt;&lt; 25.
/// </summary>
public sealed class Mapper105 : Mapper001
{
    /// <summary>Four DIP switches (bit 0 = A ... bit 3 = D, 1 = closed); the tournament setting closes only C (value 4: 6:15 on NTSC).</summary>
    [NonState] int _dip = 4;
    public int DipSwitches { get => _dip; set => _dip = value & 15; }
    /// <summary>0 = locked, 1 = saw I=0, 2 = unlocked (timer armed).</summary>
    int _init;
    int _counter;
    bool _irq;

    public Mapper105(Nes nes, Cartridge cart) : base(nes, cart) { Update(); }
    public override string Name => "NES-EVENT (105)";
    public override bool Irq => _irq;

    public override void Reset(bool hard)
    {
        base.Reset(hard);
        _init = 0; _counter = 0; _irq = false;
        Update();
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        base.WriteReg(addr, value);
        int before = _init;
        bool i = (_chr0 & 0x10) != 0;
        if (_init == 0 && !i) _init = 1;
        else if (_init == 1 && i) _init = 2;
        if (_init != before) Update();
    }

    protected override void Update()
    {
        base.Update();
        bool i = (_chr0 & 0x10) != 0;
        if (i) { _counter = 0; _irq = false; }
        // CHR is fixed 8KB RAM
        SetChr8(0);
        if (_init != 2) { SetPrg32(0); return; }
        if ((_chr0 & 0x08) == 0) { SetPrg32((_chr0 >> 1) & 3); return; }
        // second chip: MMC1 PRG banking over the upper 128KB (16KB units 8..15)
        switch ((_control >> 2) & 3)
        {
            case 0:
            case 1: SetPrg16(0, 8 | (_prg & 6)); SetPrg16(2, 8 | (_prg & 6) | 1); break;
            case 2: SetPrg16(0, 8); SetPrg16(2, 8 | (_prg & 7)); break;
            default: SetPrg16(0, 8 | (_prg & 7)); SetPrg16(2, 15); break;
        }
    }

    public override void CpuCycle()
    {
        if (_init != 2 || (_chr0 & 0x10) != 0) return;
        _counter = (_counter + 1) & 0x3FFFFFFF;
        if (_counter == (0x20000000 | (_dip << 25))) _irq = true;
    }
}

/// <summary>Mapper 37 (Super Mario Bros. + Tetris + Nintendo World Cup, PAL): MMC3 with a 3-bit outer register at $6000-$7FFF (written like WRAM), cleared by reset.</summary>
public sealed class Mapper037 : Mapper004
{
    int _outer;
    public Mapper037(Nes nes, Cartridge cart) : base(nes, cart) { Multicart = true; SetOuter(0); }
    public override string Name => "MMC3 multicart (37)";
    void SetOuter(int v)
    {
        _outer = v & 7;
        switch (_outer)
        {
            case 0: case 1: case 2: PrgAnd = 0x07; PrgOr = 0x00; break;
            case 3: PrgAnd = 0x07; PrgOr = 0x08; break;
            case 7: PrgAnd = 0x07; PrgOr = 0x18; break;
            default: PrgAnd = 0x0F; PrgOr = 0x10; break;
        }
        ChrAnd = 0x7F; ChrOr = (_outer & 4) != 0 ? 0x80 : 0;
        Update();
    }
    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x8000 && PrgRamEnabled && PrgRamWritable) SetOuter(value);
        base.CpuWrite(addr, value);
    }
    public override void Reset(bool hard) { base.Reset(hard); SetOuter(0); }
}
