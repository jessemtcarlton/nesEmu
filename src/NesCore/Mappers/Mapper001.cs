namespace NesCore.Mappers;

/// <summary>MMC1 (SxROM), including SUROM 512KB PRG and SOROM/SXROM RAM banking; mapper 155 is the MMC1A, whose PRG RAM is always
/// enabled (NESdev "iNES Mapper 155").</summary>
public class Mapper001 : BankedMapper
{
    int _shift, _count;
    protected int _control, _chr0, _chr1, _prg;
    long _lastWriteCycle = -10;

    public Mapper001(Nes nes, Cartridge cart) : base(nes, cart) { Init(); }
    public override string Name => "MMC1 (SxROM)";

    void Init()
    {
        _shift = 0; _count = 0;
        _control = 0x0C; _chr0 = 0; _chr1 = 0; _prg = 0;
        _lastWriteCycle = -10;
        Update();
    }

    public override void Reset(bool hard)
    {
        if (hard) Init();
        else { _shift = 0; _count = 0; _control |= 0x0C; Update(); }
    }

    protected override void WriteReg(ushort addr, byte value)
    {
        long cyc = Nes.CycleCount;
        bool ignore = cyc - _lastWriteCycle < 2;
        _lastWriteCycle = cyc;
        if (ignore) return;

        if ((value & 0x80) != 0)
        {
            _shift = 0; _count = 0;
            _control |= 0x0C;
            Update();
            return;
        }
        _shift = (_shift >> 1) | ((value & 1) << 4);
        if (++_count < 5) return;
        switch ((addr >> 13) & 3)
        {
            case 0: _control = _shift; break;
            case 1: _chr0 = _shift; break;
            case 2: _chr1 = _shift; break;
            default: _prg = _shift; break;
        }
        _shift = 0; _count = 0;
        Update();
    }

    protected virtual void Update()
    {
        if (!FourScreen)
            Mirroring = (_control & 3) switch
            {
                0 => MirrorMode.SingleScreenA,
                1 => MirrorMode.SingleScreenB,
                2 => MirrorMode.Vertical,
                _ => MirrorMode.Horizontal,
            };

        // SUROM: CHR0 bit 4 selects the 256KB PRG half
        bool big = Cart.Prg.Length > 0x40000;
        int outer = big ? (_chr0 & 0x10) : 0;
        switch ((_control >> 2) & 3)
        {
            case 0:
            case 1:
                SetPrg16(0, outer | (_prg & 0xE));
                SetPrg16(2, outer | (_prg & 0xE) | 1);
                break;
            case 2:
                SetPrg16(0, outer);
                SetPrg16(2, outer | (_prg & 0xF));
                break;
            default:
                SetPrg16(0, outer | (_prg & 0xF));
                SetPrg16(2, big ? (outer | 0xF) : Prg8Count / 2 - 1);
                break;
        }
        if (Cart.SubMapper == 5) SetPrg32(0); // SEROM/SHROM/SH1ROM: PRG A14 wired to CPU A14, 32KB fixed

        if ((_control & 0x10) == 0)
        {
            SetChr4(0, _chr0 & 0x1E);
            SetChr4(4, (_chr0 & 0x1E) | 1);
        }
        else
        {
            SetChr4(0, _chr0);
            SetChr4(4, _chr1);
        }

        PrgRamEnabled = (_prg & 0x10) == 0 || Cart.MapperNumber == 155; // MMC1A (mapper 155): $E000 bit 4 does not disable PRG RAM
        PrgRamBase = PrgRam.Length > 0x2000 ? ((_chr0 >> 2) & 3) * 0x2000 : 0;
    }
}
