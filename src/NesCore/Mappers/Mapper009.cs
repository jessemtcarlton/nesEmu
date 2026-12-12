namespace NesCore.Mappers;

/// <summary>MMC2 (PNROM; 8KB PRG switch) and MMC4 (FxROM; 16KB PRG switch) with CHR latches.</summary>
public sealed class Mapper009 : BankedMapper
{
    readonly bool _mmc4;
    readonly int[] _chrReg = new int[4]; // L FD, L FE, R FD, R FE
    readonly int[] _latch = new int[2];  // 0 = FD, 1 = FE
    int _prg;

    public Mapper009(Nes nes, Cartridge cart, bool mmc4) : base(nes, cart) { _mmc4 = mmc4; Init(); }
    public override string Name => _mmc4 ? "MMC4" : "MMC2";

    void Init()
    {
        Array.Clear(_chrReg); _latch[0] = _latch[1] = 1; _prg = 0;
        Update();
    }
    public override void Reset(bool hard) { if (hard) Init(); }

    protected override void WriteReg(ushort addr, byte value)
    {
        switch ((addr >> 12) & 0xF)
        {
            case 0xA: _prg = value & 0xF; break;
            case 0xB: _chrReg[0] = value & 0x1F; break;
            case 0xC: _chrReg[1] = value & 0x1F; break;
            case 0xD: _chrReg[2] = value & 0x1F; break;
            case 0xE: _chrReg[3] = value & 0x1F; break;
            case 0xF:
                if (!FourScreen) Mirroring = (value & 1) != 0 ? MirrorMode.Horizontal : MirrorMode.Vertical;
                break;
        }
        Update();
    }

    void Update()
    {
        if (_mmc4)
        {
            SetPrg16(0, _prg);
            SetPrg16(2, Prg8Count / 2 - 1);
        }
        else
        {
            SetPrg8(0, _prg);
            SetPrg8(1, LastPrg8 - 2);
            SetPrg8(2, LastPrg8 - 1);
            SetPrg8(3, LastPrg8);
        }
        SetChr4(0, _chrReg[_latch[0]]);
        SetChr4(4, _chrReg[2 + _latch[1]]);
    }

    /// <summary>Tile fetches of $FD8/$FE8 switch the CHR bank for subsequent fetches (not the current one).</summary>
    public override byte ChrRead(ushort addr)
    {
        byte v = ChrRaw(addr);
        int lo = addr & 0x0FFF;
        if (lo < 0xFD8) return v;
        int side = (addr >> 12) & 1;
        int newLatch = -1;
        if (_mmc4 || side == 1)
        {
            if (lo <= 0xFDF) newLatch = 0;
            else if (lo >= 0xFE8 && lo <= 0xFEF) newLatch = 1;
        }
        else if (lo == 0xFD8) newLatch = 0;
        else if (lo == 0xFE8) newLatch = 1;

        if (newLatch >= 0 && _latch[side] != newLatch)
        {
            _latch[side] = newLatch;
            if (side == 0) SetChr4(0, _chrReg[newLatch]);
            else SetChr4(4, _chrReg[2 + newLatch]);
        }
        return v;
    }
}
