namespace NesCore.Mappers;

/// <summary>
/// Namco 108 family: 206 (DxROM), 88 (Namco 3433/3443: CHR A16 forced for the 1KB banks), 154 (88 + single-screen
/// select on bit 6 of any write), 76 (Namco 3446: four 2KB CHR banks), 95 (Namco 3425: CHR bit 5 selects the CIRAM page).
/// Mirroring is hard-wired (header, incl. four-screen boards) except for 154/95.
/// </summary>
public sealed class Mapper206 : BankedMapper
{
    readonly int _m;
    int _sel;
    readonly int[] _r = { 0, 2, 4, 5, 6, 7, 0, 1 }; // MMC3-like power-on banks (as Mesen; Toobin' renders before setting CHR)
    public Mapper206(Nes nes, Cartridge cart) : base(nes, cart)
    {
        _m = cart.MapperNumber;
        if (_m == 154) Mirroring = MirrorMode.SingleScreenA;
        Update();
    }
    public override string Name => _m switch { 88 => "Namco 3433 (88)", 154 => "Namco 3453 (154)", 76 => "Namco 3446 (76)", 95 => "Namco 3425 (95)", _ => "Namco 108 (DxROM)" };

    protected override void WriteReg(ushort addr, byte value)
    {
        if (_m == 154) MirrorOne((value & 0x40) != 0);
        if (addr >= 0xA000) return;
        if ((addr & 1) == 0) _sel = value & 7;
        else { _r[_sel] = value; Update(); }
    }

    void Update()
    {
        if (_m == 76)
        {
            SetChr2(0, _r[2] & 0x3F); SetChr2(2, _r[3] & 0x3F); SetChr2(4, _r[4] & 0x3F); SetChr2(6, _r[5] & 0x3F);
        }
        else
        {
            int mask = _m == 95 ? 0x1F : 0x3F, or1 = (_m == 88 || _m == 154) ? 0x40 : 0;
            SetChr2(0, (_r[0] & mask & 0x3E) >> 1);
            SetChr2(2, (_r[1] & mask & 0x3E) >> 1);
            for (int i = 0; i < 4; i++) SetChr1(4 + i, (_r[2 + i] & mask) | or1);
        }
        SetPrg8(0, _r[6] & 0xF);
        SetPrg8(1, _r[7] & 0xF);
        SetPrg8(2, LastPrg8 - 1);
        SetPrg8(3, LastPrg8);
    }

    int NtPage(ushort addr) => (_r[(addr >> 11) & 1] >> 5) & 1;
    protected override byte ReadNametable(ushort addr) => _m == 95 ? Ciram[NtPage(addr) * 0x400 + (addr & 0x3FF)] : base.ReadNametable(addr);
    protected override void WriteNametable(ushort addr, byte value)
    {
        if (_m == 95) Ciram[NtPage(addr) * 0x400 + (addr & 0x3FF)] = value; else base.WriteNametable(addr, value);
    }
}
