namespace NesCore.Mappers;

/// <summary>Mapper 18 (Jaleco SS 88006): nibble-split PRG/CHR registers, 16/12/8/4-bit CPU-cycle IRQ counter.</summary>
public sealed class Mapper018 : BankedMapper
{
    readonly int[] _prg = new int[3];
    readonly int[] _chr = new int[8];
    int _reload;          // 16-bit, written as four nibbles at $E000-$E003
    int _counter, _size;  // size: 0 = 16 bit, 1 = 12 bit, 2 = 8 bit, 3 = 4 bit
    bool _irqEnabled, _irq;

    public Mapper018(Nes nes, Cartridge cart) : base(nes, cart) { Update(); }
    public override string Name => "Jaleco SS 88006";
    public override bool Irq => _irq;

    static void SetNibble(ref int reg, int idx, int v) => reg = (reg & ~(0xF << (idx * 4))) | ((v & 0xF) << (idx * 4));

    protected override void WriteReg(ushort addr, byte v)
    {
        int idx = addr & 3;
        switch (addr & 0xF000)
        {
            case 0x8000: SetNibble(ref _prg[idx >> 1], idx & 1, v); break;
            case 0x9000: if (idx < 2) SetNibble(ref _prg[2], idx, v); break;
            case 0xA000: case 0xB000: case 0xC000: case 0xD000:
                {
                    int reg = ((addr >> 12) - 0xA) * 2 + (idx >> 1);
                    SetNibble(ref _chr[reg], idx & 1, v);
                    break;
                }
            case 0xE000: SetNibble(ref _reload, idx, v); break;
            case 0xF000:
                switch (idx)
                {
                    case 0: _counter = _reload; _irq = false; break;
                    case 1:
                        _irq = false; _irqEnabled = (v & 1) != 0;
                        _size = (v & 8) != 0 ? 3 : (v & 4) != 0 ? 2 : (v & 2) != 0 ? 1 : 0;
                        break;
                    case 2: if (!FourScreen) Mirroring = (v & 3) switch { 0 => MirrorMode.Horizontal, 1 => MirrorMode.Vertical, 2 => MirrorMode.SingleScreenA, _ => MirrorMode.SingleScreenB }; break;
                }
                break;
        }
        Update();
    }

    void Update()
    {
        SetPrg8(0, _prg[0] & 0xFF); SetPrg8(1, _prg[1] & 0xFF); SetPrg8(2, _prg[2] & 0xFF); SetPrg8(3, LastPrg8);
        for (int i = 0; i < 8; i++) SetChr1(i, _chr[i] & 0xFF);
    }

    public override void CpuCycle()
    {
        if (!_irqEnabled) return;
        int mask = _size switch { 0 => 0xFFFF, 1 => 0x0FFF, 2 => 0x00FF, _ => 0x000F };
        int low = (_counter - 1) & mask;
        _counter = (_counter & ~mask) | low;
        if (low == 0) _irq = true;
    }
}

/// <summary>Mapper 32 (Irem G-101): two 8KB PRG registers with a swap mode, eight 1KB CHR registers.</summary>
public sealed class Mapper032 : BankedMapper
{
    readonly int[] _chr = new int[8];
    int _prg0, _prg1, _mode;
    readonly bool _majorLeague;

    public Mapper032(Nes nes, Cartridge cart) : base(nes, cart) { _majorLeague = cart.SubMapper == 1; Update(); }
    public override string Name => "Irem G-101";

    protected override void WriteReg(ushort addr, byte v)
    {
        switch (addr & 0xF000)
        {
            case 0x8000: _prg0 = v & 0x1F; break;
            case 0x9000:
                _mode = (v >> 1) & 1;
                if (!_majorLeague) MirrorHv((v & 1) != 0);
                break;
            case 0xA000: _prg1 = v & 0x1F; break;
            case 0xB000: _chr[addr & 7] = v; break;
        }
        Update();
    }

    void Update()
    {
        if (_mode == 0 || _majorLeague) { SetPrg8(0, _prg0); SetPrg8(2, LastPrg8 - 1); }
        else { SetPrg8(0, LastPrg8 - 1); SetPrg8(2, _prg0); }
        SetPrg8(1, _prg1); SetPrg8(3, LastPrg8);
        for (int i = 0; i < 8; i++) SetChr1(i, _chr[i]);
    }
}

/// <summary>Mapper 67 (Sunsoft-3): four 2KB CHR banks, 16KB PRG, 16-bit CPU-cycle IRQ counter.</summary>
public sealed class Mapper067 : BankedMapper
{
    readonly int[] _chr = new int[4];
    int _prg, _counter;
    bool _toggle, _irqEnabled, _irq;

    public Mapper067(Nes nes, Cartridge cart) : base(nes, cart) { Update(); }
    public override string Name => "Sunsoft-3";
    public override bool Irq => _irq;

    protected override void WriteReg(ushort addr, byte v)
    {
        switch (addr & 0xF800)
        {
            case 0x8800: _chr[0] = v; break;
            case 0x9800: _chr[1] = v; break;
            case 0xA800: _chr[2] = v; break;
            case 0xB800: _chr[3] = v; break;
            case 0xC800:
                if (!_toggle) _counter = (_counter & 0x00FF) | (v << 8); else _counter = (_counter & 0xFF00) | v;
                _toggle = !_toggle;
                break;
            case 0xD800: _toggle = false; _irq = false; _irqEnabled = (v & 0x10) != 0; break;
            case 0xE800:
                if (!FourScreen) Mirroring = (v & 3) switch { 0 => MirrorMode.Vertical, 1 => MirrorMode.Horizontal, 2 => MirrorMode.SingleScreenA, _ => MirrorMode.SingleScreenB };
                break;
            case 0xF800: _prg = v; break;
        }
        Update();
    }

    void Update()
    {
        SetPrg16(0, _prg & 0xF); SetPrg16(2, Prg8Count / 2 - 1);
        for (int i = 0; i < 4; i++) SetChr2(i * 2, _chr[i]);
    }

    public override void CpuCycle()
    {
        if (!_irqEnabled) return;
        if (--_counter < 0) { _counter = 0xFFFF; _irq = true; _irqEnabled = false; }
    }
}

/// <summary>Mapper 148 (Sachen SA-008-A / Tengen): 32KB PRG bit 3, 8KB CHR bits 0-2 at $8000-$FFFF (bus conflicts).</summary>
public sealed class Mapper148 : BankedMapper
{
    public Mapper148(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg32(0); SetChr8(0); }
    public override string Name => "Sachen SA-008-A (148)";
    protected override void WriteReg(ushort addr, byte v)
    {
        v &= Cart.Prg[PrgMap[(addr >> 13) & 3] + (addr & 0x1FFF)];
        SetPrg32((v >> 3) & 1); SetChr8(v & 7);
    }
}

/// <summary>Mapper 133 (Sachen SA72008): $4100-$5FFF (A8 set, A14 clear) selects 32KB PRG (bit 2) and 8KB CHR (bits 0-1).</summary>
public sealed class Mapper133 : BankedMapper
{
    public Mapper133(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg32(0); SetChr8(0); }
    public override string Name => "Sachen SA72008 (133)";
    protected override void WriteReg(ushort addr, byte v) { }
    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x4100 && addr < 0x6000 && (addr & 0x6100) == 0x4100) { SetPrg32((value >> 2) & 1); SetChr8(value & 3); return; }
        base.CpuWrite(addr, value);
    }
}

/// <summary>Mapper 45 (GA23C multicarts): MMC3 with four sequentially written outer registers at $6000-$7FFF.</summary>
public sealed class Mapper045 : Mapper004
{
    readonly int[] _x = new int[4];
    int _idx;

    public Mapper045(Nes nes, Cartridge cart) : base(nes, cart) { Multicart = true; Recalc(); }
    public override string Name => "MMC3 multicart (45)";

    void Recalc()
    {
        PrgAnd = (_x[3] & 0x3F) ^ 0x3F;
        PrgOr = _x[1];
        ChrAnd = (_x[2] & 8) != 0 ? (1 << ((_x[2] & 7) + 1)) - 1 : _x[2] != 0 ? 0 : 0xFF;
        ChrOr = _x[0] | ((_x[2] & 0xF0) << 4);
        Update();
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x8000 && (_x[3] & 0x40) == 0)
        {
            _x[_idx] = value; _idx = (_idx + 1) & 3;
            Recalc();
            return;
        }
        base.CpuWrite(addr, value);
    }

    public override void Reset(bool hard) { Array.Clear(_x); _idx = 0; base.Reset(true); Recalc(); }
}
