namespace NesCore.Mappers;

/// <summary>
/// Taito X1-005 (80), X1-005 with per-half CIRAM select (207) and X1-017 (82). Registers live at $7EF0-$7EFF.
/// </summary>
public sealed class MapperTaitoX1 : BankedMapper
{
    readonly int _m;
    readonly int[] _chr = new int[6];
    readonly int[] _prg = new int[3];
    readonly byte[] _ram = new byte[0x80];
    bool _ramOn, _chrInv;
    readonly bool[] _ramKey = new bool[3];
    bool _nt0, _nt1;

    public MapperTaitoX1(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _m = cart.MapperNumber;
        PrgRamEnabled = false;
        if (_m == 82) PrgRam = new byte[0x1400];
        _prg[1] = 1; _prg[2] = 2;
        Update();
    }
    public override string Name => _m switch { 82 => "Taito X1-017", 207 => "Taito X1-005 (207)", _ => "Taito X1-005" };

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x6000 && addr < 0x8000)
        {
            if (_m == 82) return RamKeyOk(addr) ? PrgRam[addr - 0x6000] : -1;
            if (addr >= 0x7F00 && _ramOn) return _ram[addr & 0x7F];
            return -1;
        }
        return base.CpuRead(addr);
    }

    bool RamKeyOk(ushort addr) => addr < 0x6800 ? _ramKey[0] : addr < 0x7000 ? _ramKey[1] : addr < 0x7400 && _ramKey[2];

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x8000)
        {
            if (_m == 82) { if (RamKeyOk(addr)) PrgRam[addr - 0x6000] = value; }
            else if (addr >= 0x7F00 && _ramOn) _ram[addr & 0x7F] = value;
            if (addr >= 0x7EF0 && addr <= 0x7EFF) Reg(addr, value);
            return;
        }
        base.CpuWrite(addr, value);
    }

    protected override void WriteReg(ushort addr, byte value) { }

    void Reg(ushort addr, byte v)
    {
        int n = addr - 0x7EF0;
        if (_m == 82)
        {
            switch (n)
            {
                case 0: case 1: case 2: case 3: case 4: case 5: _chr[n] = v; break;
                case 6: MirrorHv((v & 1) == 0); _chrInv = (v & 2) != 0; break;
                case 7: _ramKey[0] = v == 0xCA; break;
                case 8: _ramKey[1] = v == 0x69; break;
                case 9: _ramKey[2] = v == 0x84; break;
                case 0xA: _prg[0] = v >> 2; break;
                case 0xB: _prg[1] = v >> 2; break;
                case 0xC: _prg[2] = v >> 2; break;
            }
        }
        else
        {
            switch (n)
            {
                case 0: case 1: case 2: case 3: case 4: case 5:
                    _chr[n] = _m == 207 ? v & 0x7F : v;
                    if (_m == 207 && n < 2) { if (n == 0) _nt0 = (v & 0x80) != 0; else _nt1 = (v & 0x80) != 0; }
                    break;
                case 6: case 7: if (_m == 80) MirrorHv((v & 1) == 0); break;
                case 8: case 9: _ramOn = v == 0xA3; break;
                case 0xA: case 0xB: _prg[0] = v; break;
                case 0xC: case 0xD: _prg[1] = v; break;
                case 0xE: case 0xF: _prg[2] = v; break;
            }
        }
        Update();
    }

    protected override void WriteLowReg(ushort addr, byte value) { }

    void Update()
    {
        SetPrg8(0, _prg[0]); SetPrg8(1, _prg[1]); SetPrg8(2, _prg[2]); SetPrg8(3, LastPrg8);
        int a = _chr[0] & 0xFE, b = _chr[1] & 0xFE;
        if (_m != 82 || !_chrInv)
        {
            SetChr1(0, a); SetChr1(1, a | 1); SetChr1(2, b); SetChr1(3, b | 1);
            for (int i = 0; i < 4; i++) SetChr1(4 + i, _chr[2 + i]);
        }
        else
        {
            for (int i = 0; i < 4; i++) SetChr1(i, _chr[2 + i]);
            SetChr1(4, a); SetChr1(5, a | 1); SetChr1(6, b); SetChr1(7, b | 1);
        }
    }

    int Page(ushort addr) => ((addr >> 11) & 1) == 0 ? (_nt0 ? 1 : 0) : (_nt1 ? 1 : 0);
    protected override byte ReadNametable(ushort addr) => _m == 207 ? Ciram[Page(addr) * 0x400 + (addr & 0x3FF)] : base.ReadNametable(addr);
    protected override void WriteNametable(ushort addr, byte value)
    {
        if (_m == 207) Ciram[Page(addr) * 0x400 + (addr & 0x3FF)] = value; else base.WriteNametable(addr, value);
    }
}

/// <summary>Namco 175 / 340 (mapper 210). Submapper 1 = 175 (header mirroring), 2 = 340 (mirroring in $E000 bits 6-7); 0 acts as 340.</summary>
public sealed class Mapper210 : BankedMapper
{
    readonly bool _has340;
    public Mapper210(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _has340 = cart.SubMapper != 1;
        SetPrg8(3, LastPrg8);
        for (int i = 0; i < 8; i++) SetChr1(i, i);
    }
    public override string Name => _has340 ? "Namco 340" : "Namco 175";

    protected override void WriteReg(ushort addr, byte value)
    {
        switch (addr & 0xF800)
        {
            case 0x8000: case 0x8800: case 0x9000: case 0x9800: case 0xA000: case 0xA800: case 0xB000: case 0xB800:
                SetChr1((addr - 0x8000) >> 11, value); break;
            case 0xE000:
                SetPrg8(0, value & 0x3F);
                if (_has340 && !FourScreen)
                    Mirroring = (value >> 6) switch { 0 => MirrorMode.SingleScreenA, 1 => MirrorMode.Vertical, 2 => MirrorMode.SingleScreenB, _ => MirrorMode.Horizontal };
                break;
            case 0xE800: SetPrg8(1, value & 0x3F); break;
            case 0xF000: SetPrg8(2, value & 0x3F); break;
        }
    }
}

/// <summary>Napoleon Senki (mapper 77): 32KB PRG, 2KB CHR-ROM at $0000, 6KB CHR-RAM above it, four-screen.</summary>
public sealed class Mapper077 : BankedMapper
{
    readonly byte[] _chrRam = new byte[0x1800];
    int _chr2;
    public Mapper077(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg32(0); Mirroring = MirrorMode.FourScreen; PrgRamEnabled = false; }
    public override string Name => "Napoleon Senki (77)";
    protected override void WriteReg(ushort addr, byte value)
    {
        SetPrg32(value & 0xF);
        _chr2 = (value >> 4) & 0xF;
    }
    public override byte ChrRead(ushort addr)
        => addr < 0x800 ? Cart.Chr[(_chr2 * 0x800 + addr) % Cart.Chr.Length] : _chrRam[addr - 0x800];
    public override byte ChrPeek(ushort addr) => ChrRead(addr);
    public override void ChrWrite(ushort addr, byte value) { if (addr >= 0x800) _chrRam[addr - 0x800] = value; }
}

/// <summary>Oeka Kids (mapper 96): 32KB PRG, 32KB CHR-RAM with the inner 4KB bank latched from nametable fetches.</summary>
public sealed class Mapper096 : BankedMapper
{
    int _outer, _inner;
    public Mapper096(Nes nes, Cartridge cart) : base(nes, cart)
    {
        if (cart.ChrIsRam && cart.Chr.Length < 0x8000) cart.Chr = new byte[0x8000];
        SetPrg32(0); PrgRamEnabled = false;
    }
    public override string Name => "Oeka Kids (96)";
    protected override void WriteReg(ushort addr, byte value) { SetPrg32(value & 3); _outer = (value >> 2) & 1; }

    int Off(ushort addr) => (((addr & 0x1000) == 0 ? _outer * 4 + _inner : _outer * 4 + 3) * 0x1000 + (addr & 0xFFF)) % Cart.Chr.Length;
    public override byte ChrRead(ushort addr) => Cart.Chr[Off(addr)];
    public override byte ChrPeek(ushort addr) => ChrRead(addr);
    public override void ChrWrite(ushort addr, byte value) { if (Cart.ChrIsRam) Cart.Chr[Off(addr)] = value; }

    public override void PpuAddressChanged(ushort addr)
    {
        if ((addr & 0x3000) == 0x2000 && (addr & 0x3FF) < 0x3C0) _inner = (addr >> 8) & 3;
    }
}
