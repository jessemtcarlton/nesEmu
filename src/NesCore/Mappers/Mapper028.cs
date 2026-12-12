namespace NesCore.Mappers;

/// <summary>Action 53 (mapper 28): registers selected via $5000-$5FFF, written via $8000-$FFFF.</summary>
public sealed class Mapper028 : BankedMapper
{
    int _select;
    bool _nt;
    readonly int[] _reg = new int[4]; // 0 = CHR, 1 = inner PRG, 2 = mode ($80), 3 = outer PRG ($81)

    public Mapper028(Nes nes, Cartridge cart) : base(nes, cart) { Init(); }
    public override string Name => "Action 53";

    void Init()
    {
        _select = 0;
        _reg[0] = 0; _reg[1] = 0; _reg[2] = 0x0F; _reg[3] = 0xFF;
        Update();
    }
    public override void Reset(bool hard) { if (hard) Init(); }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x5000 && addr < 0x6000)
        {
            _select = ((value & 0x80) != 0 ? 2 : 0) | (value & 1);
            return;
        }
        base.CpuWrite(addr, value);
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        _reg[_select] = value;
        // In single-screen modes, bit 4 of CHR/inner PRG writes selects the nametable
        if (_select < 2)
            _nt = (value & 0x10) != 0;
        if (_select < 2 && (_reg[2] & 2) == 0)
            Mirroring = (value & 0x10) != 0 ? MirrorMode.SingleScreenB : MirrorMode.SingleScreenA;
        Update();
    }

    void Update()
    {
        int mode = _reg[2];
        if ((mode & 2) != 0) Mirroring = (mode & 1) != 0 ? MirrorMode.Horizontal : MirrorMode.Vertical;
        else Mirroring = _nt ? MirrorMode.SingleScreenB : MirrorMode.SingleScreenA;

        int prgMode = (mode >> 2) & 3;
        int mask = (2 << ((mode >> 4) & 3)) - 1;
        int outer = (_reg[3] << 1) & ~mask;
        int inner = _reg[1];
        switch (prgMode)
        {
            case 0:
            case 1:
                SetPrg16(0, outer | ((inner << 1) & mask));
                SetPrg16(2, outer | ((inner << 1) & mask) | 1);
                break;
            case 2:
                SetPrg16(0, outer);
                SetPrg16(2, outer | (inner & mask));
                break;
            default:
                SetPrg16(0, outer | (inner & mask));
                SetPrg16(2, outer | mask);
                break;
        }
        SetChr8(_reg[0] & 3);
    }
}
