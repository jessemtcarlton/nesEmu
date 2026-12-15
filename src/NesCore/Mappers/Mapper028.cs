namespace NesCore.Mappers;

/// <summary>Action 53 (mapper 28): registers selected via $5000-$5FFF, written via $8000-$FFFF.</summary>
public sealed class Mapper028 : BankedMapper
{
    int _select;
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
        // In the single-screen modes (M = 0/1), writes to the CHR and inner PRG registers also set M bit 0 to D4 (nesdev wiki).
        if (_select < 2 && (_reg[2] & 2) == 0)
            _reg[2] = (_reg[2] & ~1) | ((value >> 4) & 1);
        Update();
    }

    void Update()
    {
        int mode = _reg[2];
        // mode bits 0-1: 0 = one-screen lower, 1 = one-screen upper, 2 = vertical, 3 = horizontal
        Mirroring = (mode & 3) switch { 0 => MirrorMode.SingleScreenA, 1 => MirrorMode.SingleScreenB, 2 => MirrorMode.Vertical, _ => MirrorMode.Horizontal };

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
            // UNROM modes: the fixed half always uses the whole outer register (the bank size is forced to 32 KiB for it, nesdev wiki)
            case 2:
                SetPrg16(0, _reg[3] << 1);
                SetPrg16(2, outer | (inner & mask));
                break;
            default:
                SetPrg16(0, outer | (inner & mask));
                SetPrg16(2, (_reg[3] << 1) | 1);
                break;
        }
        SetChr8(_reg[0] & 3);
    }
}
