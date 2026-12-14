namespace NesCore.Mappers;

/// <summary>
/// Small discrete-logic latch boards: 70, 72, 78, 86, 89, 92, 93, 94, 97, 152, 185.
/// </summary>
public sealed class MapperDiscrete : BankedMapper
{
    readonly int _m, _sub;
    bool _prgFlag, _chrFlag;     // 72/92 edge detection
    bool _chrOn = true;          // 185

    public MapperDiscrete(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _m = cart.MapperNumber; _sub = cart.SubMapper;
        PrgRamEnabled = false;
        int last16 = Prg8Count / 2 - 1;
        switch (_m)
        {
            case 86: case 185: SetPrg32(0); break;
            case 92: SetPrg16(0, 0); SetPrg16(2, 0); break;
            case 97: SetPrg16(0, last16); SetPrg16(2, 0); break;
            default: SetPrg16(0, 0); SetPrg16(2, last16); break;
        }
        SetChr8(0);
    }

    public override string Name => _m switch
    {
        70 => "Bandai 74161 (70)", 72 => "Jaleco JF-17 (72)", 78 => "Irem 74161 (78)", 86 => "Jaleco JF-13 (86)",
        89 => "Sunsoft-2 (89)", 92 => "Jaleco JF-19 (92)", 93 => "Sunsoft-2 (93)", 94 => "UN1ROM (94)",
        97 => "Irem TAM-S1 (97)", 152 => "Bandai 74161 (152)", _ => "CNROM + protection (185)",
    };

    protected override void WriteReg(ushort addr, byte v)
    {
        switch (_m)
        {
            case 70: SetPrg16(0, v >> 4); SetChr8(v & 0xF); break;
            case 152: SetPrg16(0, (v >> 4) & 7); SetChr8(v & 0xF); MirrorOne((v & 0x80) != 0); break;
            case 78:
                SetPrg16(0, v & 7); SetChr8(v >> 4);
                if (_sub == 1) MirrorOne((v & 8) != 0); else MirrorHv((v & 8) == 0);
                break;
            case 89: SetPrg16(0, (v >> 4) & 7); SetChr8(((v >> 4) & 8) | (v & 7)); MirrorOne((v & 8) != 0); break;
            case 93: SetPrg16(0, (v >> 4) & 7); break;
            case 94: SetPrg16(0, (v >> 2) & 7); break;
            case 97:
                SetPrg16(2, v & 0xF);
                if (!FourScreen)
                    Mirroring = (v >> 6) switch { 0 => MirrorMode.SingleScreenA, 1 => MirrorMode.Horizontal, 2 => MirrorMode.Vertical, _ => MirrorMode.SingleScreenB };
                break;
            case 72: case 92:
                if ((v & 0x80) != 0 && !_prgFlag) { if (_m == 72) SetPrg16(0, v & 0xF); else SetPrg16(2, v & 0xF); }
                if ((v & 0x40) != 0 && !_chrFlag) SetChr8(v & 0xF);
                _prgFlag = (v & 0x80) != 0; _chrFlag = (v & 0x40) != 0;
                break;
            case 185:
                _chrOn = _sub >= 4 ? (v & 3) == _sub - 4 : (v & 0x0F) != 0 && v != 0x13;
                break;
        }
    }

    protected override void WriteLowReg(ushort addr, byte v)
    {
        if (_m == 86 && addr < 0x7000) { SetPrg32((v >> 4) & 3); SetChr8((v & 3) | ((v >> 4) & 4)); }
    }

    public override byte ChrRead(ushort addr) => _chrOn ? base.ChrRead(addr) : (byte)0xFF;
    public override byte ChrPeek(ushort addr) => ChrRead(addr);
}

/// <summary>
/// Address/data-latched multicarts: 15, 41, 46, 58/213, 61, 200, 201, 202, 203, 204, 212, 225, 226, 227, 228, 229, 230,
/// 231, 233, 235, 242.
/// </summary>
public sealed class MapperMulti : BankedMapper
{
    readonly int _m;
    int _addr, _val;         // last latched address / data
    int _r0, _r1;            // two-register boards (41, 46, 226)
    bool _flip;              // reset toggled outer state (230, 233)
    bool _openBus;           // 235: the selected PRG chip is not populated
    readonly byte[] _ram = new byte[4];

    public MapperMulti(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _m = cart.MapperNumber == 213 ? 58 : cart.MapperNumber;
        PrgRamEnabled = false;
        Apply();
    }

    public override string Name => $"Multicart ({Cart.MapperNumber})";

    public override void Reset(bool hard)
    {
        if (hard) { _addr = _val = _r0 = _r1 = 0; _flip = false; }
        else if (_m == 230 || _m == 233) { _flip = !_flip; _addr = _val = 0; }
        else if (_m == 226 || _m == 225 || _m == 228 || _m == 15) { _addr = _val = _r0 = _r1 = 0; }
        Apply();
    }

    public override int CpuRead(ushort addr)
    {
        if (_openBus && addr >= 0x8000) return -1;
        if ((_m == 225 || _m == 228) && addr >= 0x5000 && addr < 0x6000) return (_ram[addr & 3] & 0xF) | (Nes.OpenBus & 0xF0); // 4-bit RAM: D4-D7 float
        return base.CpuRead(addr);
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if ((_m == 225 || _m == 228) && addr >= 0x4020 && addr < 0x6000) { _ram[addr & 3] = (byte)(value & 0xF); return; }
        base.CpuWrite(addr, value);
    }

    protected override void WriteLowReg(ushort addr, byte value)
    {
        switch (_m)
        {
            case 41: if (addr < 0x6800) { _r0 = addr & 7; _r1 = (_r1 & 3) | ((addr >> 1) & 0xC); MirrorHv((addr & 0x20) != 0); Apply(); } break;
            case 46: _r0 = value; Apply(); break;
        }
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        _addr = addr; _val = value;
        switch (_m)
        {
            case 41: if ((_r0 & 4) != 0) _r1 = (_r1 & 0xC) | (value & 3); break;
            case 46: _r1 = value; break;
            case 226: if ((addr & 1) == 0) _r0 = value; else _r1 = value; break;
        }
        Apply();
    }

    void Prg16Both(int b) { SetPrg16(0, b); SetPrg16(2, b); }

    void Apply()
    {
        int a = _addr, v = _val;
        switch (_m)
        {
            case 15:
            {
                int b = v & 0x3F, s = v >> 7;
                MirrorHv((v & 0x40) != 0);
                switch (a & 3)
                {
                    case 0: for (int i = 0; i < 4; i++) SetPrg8(i, ((b << 1) + i) ^ s); break;
                    case 1:
                        SetPrg8(0, (b << 1) ^ s); SetPrg8(1, ((b << 1) + 1) ^ s);
                        SetPrg8(2, (((b | 7) << 1)) ^ s); SetPrg8(3, (((b | 7) << 1) + 1) ^ s);
                        break;
                    case 2: for (int i = 0; i < 4; i++) SetPrg8(i, (b << 1) ^ s); break;
                    default:
                        SetPrg8(0, (b << 1) ^ s); SetPrg8(1, ((b << 1) + 1) ^ s);
                        SetPrg8(2, (b << 1) ^ s); SetPrg8(3, ((b << 1) + 1) ^ s);
                        break;
                }
                SetChr8(0);
                break;
            }
            case 41: SetPrg32(_r0); SetChr8(_r1); break;
            case 46: SetPrg32(((_r0 & 0xF) << 1) | (_r1 & 1)); SetChr8(((_r0 >> 4) << 3) | ((_r1 >> 4) & 7)); break;
            case 58:
                if ((a & 0x40) != 0) Prg16Both(a & 7); else SetPrg32((a & 7) >> 1);
                SetChr8((a >> 3) & 7); MirrorHv((a & 0x80) != 0);
                break;
            case 61:
                if ((a & 0x10) != 0) Prg16Both(((a & 0xF) << 1) | ((a >> 5) & 1)); else SetPrg32(a & 0xF);
                SetChr8(0); MirrorHv((a & 0x80) != 0);
                break;
            case 200: Prg16Both(a & 7); SetChr8(a & 7); MirrorHv((a & 8) != 0); break;
            case 201: SetPrg32(a & 0xFF); SetChr8(a & 0xFF); break;
            case 202:
            {
                int b = (a >> 1) & 7;
                if ((a & 9) == 9) SetPrg32(b >> 1); else Prg16Both(b);
                SetChr8(b); MirrorHv((a & 1) != 0);
                break;
            }
            case 203: Prg16Both(v >> 2); SetChr8(v & 3); break;
            case 204:
            {
                int mask = a & 6;
                int p0 = mask | (mask == 6 ? 0 : (a & 1)), p1 = mask | (mask == 6 ? 1 : (a & 1));
                SetPrg16(0, p0); SetPrg16(2, p1); SetChr8(p0);
                MirrorHv((a & 0x10) != 0);
                break;
            }
            case 212:
                if ((a & 0x4000) != 0) SetPrg32((a >> 1) & 3); else Prg16Both(a & 7);
                SetChr8(a & 7); MirrorHv((a & 8) != 0);
                break;
            case 225:
            {
                int hi = (a >> 14) & 1, p = ((a >> 6) & 0x3F) | (hi << 6);
                if ((a & 0x1000) != 0) Prg16Both(p); else { SetPrg16(0, p & ~1); SetPrg16(2, p | 1); }
                SetChr8((a & 0x3F) | (hi << 6)); MirrorHv((a & 0x2000) != 0);
                break;
            }
            case 226:
            {
                int p = (_r0 & 0x1F) | ((_r0 & 0x80) >> 2) | ((_r1 & 1) << 6);
                if ((_r0 & 0x20) != 0) Prg16Both(p); else { SetPrg16(0, p & ~1); SetPrg16(2, p | 1); }
                SetChr8(0); MirrorHv((_r0 & 0x40) == 0);
                break;
            }
            case 227:
            {
                int p = ((a >> 2) & 0x1F) + ((a & 0x100) >> 3);
                bool s = (a & 1) != 0, l = (a & 0x200) != 0;
                if ((a & 0x80) != 0)
                {
                    if (s) SetPrg32(p >> 1); else Prg16Both(p);
                }
                else
                {
                    int first = s ? p & 0x3E : p;
                    SetPrg16(0, first); SetPrg16(2, l ? p | 7 : p & 0x38);
                }
                SetChr8(0); MirrorHv((a & 2) != 0);
                break;
            }
            case 228:
            {
                int chip = (a >> 11) & 3; if (chip == 3) chip = 2;
                int p = ((a >> 6) & 0x1F) | (chip << 5);
                if ((a & 0x20) != 0) Prg16Both(p); else { SetPrg16(0, p & ~1); SetPrg16(2, p | 1); }
                SetChr8(((a & 0xF) << 2) | (v & 3)); MirrorHv((a & 0x2000) != 0);
                break;
            }
            case 229:
                if ((a & 0x1E) == 0) SetPrg32(0); else Prg16Both(a & 0x1F);
                SetChr8(a & 0xFF); MirrorHv((a & 0x20) != 0);
                break;
            case 230:
                if (!_flip) { SetPrg16(0, v & 7); SetPrg16(2, 7); MirrorHv(false); }
                else
                {
                    int p = (v & 0x1F) + 8;
                    if ((v & 0x20) != 0) Prg16Both(p); else { SetPrg16(0, p & ~1); SetPrg16(2, p | 1); }
                    MirrorHv((v & 0x40) == 0);
                }
                SetChr8(0);
                break;
            case 231:
                SetPrg16(0, a & 0x1E); SetPrg16(2, (a & 0x1E) | ((a >> 5) & 1));
                SetChr8(0); MirrorHv((a & 0x80) != 0);
                break;
            case 233:
            {
                int p = (v & 0x1F) | (_flip ? 0x20 : 0);
                if ((v & 0x20) != 0) Prg16Both(p); else { SetPrg16(0, p & ~1); SetPrg16(2, p | 1); }
                SetChr8(0);
                if (!FourScreen) Mirroring = (v >> 6) switch { 0 => MirrorMode.SingleScreenA, 1 => MirrorMode.Vertical, 2 => MirrorMode.Horizontal, _ => MirrorMode.SingleScreenB };
                break;
            }
            case 235:
            {
                // A0-A4 select the 32 KiB bank inside a 1 MiB chip, A8-A9 the chip; chips a smaller cart lacks read as open bus
                // (the menus probe for them). Chip -> bank bits per PRG size (1/2/4 MiB, else 3 MiB style), as Mesen 2 / FCEUX.
                int sz = (Cart.Prg.Length >> 14) switch { 64 => 0, 128 => 1, 256 => 2, _ => 3 }, chip = (a >> 8) & 3;
                int hi = sz switch { 0 => 0, 1 => chip == 2 ? 0x20 : 0, 2 => chip == 2 ? 0x20 : chip == 3 ? 0x40 : 0, _ => chip << 5 };
                _openBus = chip != 0 && (sz == 0 || (sz == 1 && chip != 2) || (sz == 2 && chip == 1));
                int p = hi | (a & 0x1F);
                if ((a & 0x800) != 0) Prg16Both((p << 1) | ((a >> 12) & 1)); else SetPrg32(p);
                SetChr8(0);
                if ((a & 0x400) != 0) MirrorOne(false); else MirrorHv((a & 0x2000) != 0);
                break;
            }
            case 242: SetPrg32((a >> 3) & 0xF); SetChr8(0); MirrorHv((a & 2) != 0); break;
            default: SetPrg32(0); SetChr8(0); break;
        }
    }
}

/// <summary>Sachen SA-020A (243): $4100 selects a register, $4101 writes it.</summary>
public sealed class Mapper243 : BankedMapper
{
    int _idx, _prg, _chr;
    public Mapper243(Nes nes, Cartridge cart) : base(nes, cart) { PrgRamEnabled = false; Update(); }
    public override string Name => "Sachen SA-020A (243)";
    protected override void WriteReg(ushort addr, byte value) { }
    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x4100 && addr < 0x6000 && (addr & 0x4100) == 0x4100)
        {
            if ((addr & 1) == 0) _idx = value & 7;
            else
            {
                switch (_idx)
                {
                    case 0: _prg = 0; _chr = 0; break;
                    case 2: _chr = (_chr & 7) | ((value & 1) << 3); break;
                    case 4: _chr = (_chr & 0xB) | ((value & 1) << 2); break;
                    case 5: _prg = value & 1; break;
                    case 6: _chr = (_chr & 0xC) | (value & 3); break;
                    case 7: MirrorHv((value & 1) == 0); break;
                }
                Update();
            }
            return;
        }
        base.CpuWrite(addr, value);
    }
    void Update() { SetPrg32(_prg); SetChr8(_chr); }
}

/// <summary>G0151-1 (246): registers at $6000-$6007.</summary>
public sealed class Mapper246 : BankedMapper
{
    public Mapper246(Nes nes, Cartridge cart) : base(nes, cart) { SetPrg8(3, LastPrg8); }
    public override string Name => "G0151-1 (246)";
    protected override void WriteReg(ushort addr, byte value) { }
    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x6800)
        {
            int n = addr & 7;
            if (n < 4) SetPrg8(n, value);
            else SetChr2((n - 4) * 2, value);
            return;
        }
        base.CpuWrite(addr, value);
    }
}
