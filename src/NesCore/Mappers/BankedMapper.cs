namespace NesCore.Mappers;

/// <summary>
/// Shared base for bank-switched boards: PRG is mapped in four 8KB slots ($8000-$FFFF), CHR in eight 1KB slots.
/// Offsets are precomputed on register writes so reads are a single array index.
/// </summary>
public abstract class BankedMapper : Mapper
{
    protected readonly int[] PrgMap = new int[4];
    protected readonly int[] ChrMap = new int[8];
    protected readonly int Prg8Count, Chr1Count;
    protected readonly bool FourScreen;
    protected bool PrgRamEnabled = true;
    protected bool PrgRamWritable = true;
    /// <summary>Offset added to PRG RAM accesses (for banked RAM).</summary>
    protected int PrgRamBase;

    protected BankedMapper(Nes nes, Cartridge cart) : base(nes, cart)
    {
        Prg8Count = Math.Max(1, cart.Prg.Length / 0x2000);
        Chr1Count = Math.Max(1, cart.Chr.Length / 0x400);
        FourScreen = cart.Mirroring == MirrorMode.FourScreen;
    }

    protected void SetPrg8(int slot, int bank) => PrgMap[slot] = (int)((uint)bank % (uint)Prg8Count) * 0x2000;
    /// <summary>slot is 0 or 2.</summary>
    protected void SetPrg16(int slot, int bank) { SetPrg8(slot, bank * 2); SetPrg8(slot + 1, bank * 2 + 1); }
    protected void SetPrg32(int bank) { SetPrg16(0, bank * 2); SetPrg16(2, bank * 2 + 1); }
    protected int LastPrg8 => Prg8Count - 1;

    protected void SetChr1(int slot, int bank) => ChrMap[slot] = (int)((uint)bank % (uint)Chr1Count) * 0x400;
    protected void SetChr2(int slot, int bank) { SetChr1(slot, bank * 2); SetChr1(slot + 1, bank * 2 + 1); }
    protected void SetChr4(int slot, int bank) { SetChr2(slot, bank * 2); SetChr2(slot + 2, bank * 2 + 1); }
    protected void SetChr8(int bank) { SetChr4(0, bank * 2); SetChr4(4, bank * 2 + 1); }

    /// <summary>Hardwired H/V mirroring control (ignored on four-screen boards).</summary>
    protected void MirrorHv(bool horizontal) { if (!FourScreen) Mirroring = horizontal ? MirrorMode.Horizontal : MirrorMode.Vertical; }
    /// <summary>Single-screen mirroring control (ignored on four-screen boards).</summary>
    protected void MirrorOne(bool upper) { if (!FourScreen) Mirroring = upper ? MirrorMode.SingleScreenB : MirrorMode.SingleScreenA; }

    /// <summary>NES 2.0 submapper 2 of the discrete boards (UxROM, CNROM, AxROM): the ROM drives the data bus during the
    /// register write, so the latch receives value AND the ROM byte at the written address (submapper 1 / 0: no conflicts).</summary>
    protected byte BusConflict(ushort addr, byte value)
        => Cart.SubMapper == 2 ? (byte)(value & Cart.Prg[PrgMap[(addr >> 13) & 3] + (addr & 0x1FFF)]) : value;

    /// <summary>Handles a write to $8000-$FFFF.</summary>
    protected abstract void WriteReg(ushort addr, byte value);

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x8000) return Cart.Prg[PrgMap[(addr >> 13) & 3] + (addr & 0x1FFF)];
        if (addr >= 0x6000 && PrgRamEnabled && Cart.HasPrgRam) return PrgRam[(PrgRamBase + addr - 0x6000) % PrgRam.Length];
        return -1;
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x8000) WriteReg(addr, value);
        else if (addr >= 0x6000)
        {
            if (PrgRamEnabled && PrgRamWritable && Cart.HasPrgRam) PrgRam[(PrgRamBase + addr - 0x6000) % PrgRam.Length] = value;
            WriteLowReg(addr, value);
        }
    }

    /// <summary>Hook for registers in $6000-$7FFF (NINA-001).</summary>
    protected virtual void WriteLowReg(ushort addr, byte value) { }

    public override int CpuToPrgOffset(ushort addr) => addr >= 0x8000 ? PrgMap[(addr >> 13) & 3] + (addr & 0x1FFF) : -1;
    public override int PpuToChrOffset(ushort addr) => addr < 0x2000 && !Cart.ChrIsRam ? ChrMap[(addr >> 10) & 7] + (addr & 0x3FF) : -1;

    protected byte ChrRaw(ushort addr) => Cart.Chr[ChrMap[(addr >> 10) & 7] + (addr & 0x3FF)];
    public override byte ChrRead(ushort addr) => ChrRaw(addr);
    public override byte ChrPeek(ushort addr) => ChrRaw(addr);

    public override void ChrWrite(ushort addr, byte value)
    {
        if (Cart.ChrIsRam) Cart.Chr[ChrMap[(addr >> 10) & 7] + (addr & 0x3FF)] = value;
    }
}
