namespace NesCore.Mappers;

/// <summary>
/// MMC6 (HKROM, mapper 4 submapper 1: StarTropics 1/2). MMC3 banking/IRQ plus 1KB internal PRG-RAM at $7000-$7FFF (mirrored), in two
/// 512-byte halves with separate read/write enables in $A001 (bit 7/6: $7200-$73FF read/write, bit 5/4: $7000-$71FF read/write).
/// $8000 bit 5 enables the RAM; while it is clear $A001 is held at 0 (writes ignored). Neither half readable: $7000-$7FFF is open bus;
/// one half readable: the other reads 0. Writes need the half's read enable too. $6000-$6FFF is open bus.
/// IRQ counter: the old (MMC3A-like) behaviour, an automatic reload to 0 does not fire (blargg's mmc3_test 6-MMC6, written against a
/// real MMC6 cart, fails #3 otherwise; the NESdev MMC3 page notes the MMC6 shows NEC behaviour, single IRQ on reload value $00).
/// The two behaviours differ only while the latch holds 0 (StarTropics 1/2: unchanged RAM+screen hashes in the regression baseline).
/// </summary>
public sealed class Mmc6 : Mapper004
{
    int _protect;

    public Mmc6(Nes nes, Cartridge cart) : base(nes, cart) { PrgRam = new byte[0x400]; NewIrqBehavior = false; }
    public override string Name => "MMC6 (HKROM)";

    bool RamEnabled => (_sel & 0x20) != 0;

    protected override void WriteReg(ushort addr, byte value)
    {
        if ((addr & 0xE001) == 0xA001) { if (RamEnabled) _protect = value & 0xF0; return; }
        base.WriteReg(addr, value);
        if (!RamEnabled) _protect = 0;
    }

    public override void Reset(bool hard) { base.Reset(hard); if (hard) _protect = 0; }

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x8000 || addr < 0x6000) return base.CpuRead(addr);
        if (addr < 0x7000 || (_protect & 0xA0) == 0) return -1;
        int readBit = (addr & 0x200) != 0 ? 0x80 : 0x20;
        return (_protect & readBit) != 0 ? PrgRam[addr & 0x3FF] : 0;
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x8000 || addr < 0x6000) { base.CpuWrite(addr, value); return; }
        if (addr < 0x7000) return;
        int bits = (addr & 0x200) != 0 ? 0xC0 : 0x30;
        if ((_protect & bits) == bits) PrgRam[addr & 0x3FF] = value;
    }
}

/// <summary>
/// Acclaim MC-ACC (mapper 4 submapper 3: Alien 3, The Incredible Crash Dummies, Spider-Man: Return of the Sinister Six, T&amp;C 2...).
/// MMC3 clone whose scanline counter is clocked by PPU A12 *falling* edges through a divide-by-8 prescaler instead of the MMC3's
/// filtered rising edge (games put sprites at $1000: 8 sprite pattern fetches = one clock per scanline, a few dots after the MMC3's).
/// Writing $C001 (reload) also resets the prescaler.
/// </summary>
public sealed class McAcc : Mapper004
{
    int _prescaler;
    bool _a12;

    public McAcc(Nes nes, Cartridge cart) : base(nes, cart) { }
    public override string Name => "MC-ACC (Acclaim MMC3)";

    protected override void WriteReg(ushort addr, byte value)
    {
        if ((addr & 0xE001) == 0xC001) _prescaler = 0;
        base.WriteReg(addr, value);
    }

    public override void Reset(bool hard) { base.Reset(hard); if (hard) { _prescaler = 0; _a12 = false; } }

    public override void PpuAddressChanged(ushort addr)
    {
        bool a12 = (addr & 0x1000) != 0;
        if (_a12 && !a12)
        {
            if (_prescaler == 0) ClockCounter();
            _prescaler = (_prescaler + 1) & 7;
        }
        _a12 = a12;
    }
}

/// <summary>Tengen 800037 (mapper 158, Alien Syndrome): RAMBO-1 whose CIRAM A10 comes from bit 7 of the 1KB CHR bank at $0000-$0FFF (like TxSROM).</summary>
public sealed class Mapper158 : Mapper064
{
    public Mapper158(Nes nes, Cartridge cart) : base(nes, cart) { }
    public override string Name => "Tengen 800037 (158)";
    int Page(ushort addr) => (ChrReg[(addr >> 10) & 3] >> 7) & 1;
    protected override byte ReadNametable(ushort addr) => Ciram[Page(addr) * 0x400 + (addr & 0x3FF)];
    protected override void WriteNametable(ushort addr, byte value) => Ciram[Page(addr) * 0x400 + (addr & 0x3FF)] = value;
}
