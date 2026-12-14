namespace NesCore;

/// <summary>
/// Vs. System front-panel inputs (coin slots, service button, DIP switches) exposed on $4016/$4017.
/// Partial support: no per-game DIP database, no controller-swap or dual-system (two-board) handling.
/// </summary>
public sealed class VsSystem
{
    readonly Nes _nes;
    /// <summary>Eight DIP switches: bits 0-1 are read on $4016 (bits 3-4), bits 2-7 on $4017 (bits 2-7).</summary>
    public byte Dip;
    public bool Service;
    bool _coinHeld1, _coinHeld2;
    long _coin1Until = -1, _coin2Until = -1;

    public VsSystem(Nes nes) { _nes = nes; }

    /// <summary>Holds the coin switch while a key is held (or false to release).</summary>
    public void SetCoin(int slot, bool pressed) { if (slot == 0) _coinHeld1 = pressed; else _coinHeld2 = pressed; }

    /// <summary>Pulses a coin switch for ~8 frames (for UIs without a held key).</summary>
    public void InsertCoin(int slot)
    {
        long until = _nes.Ppu.FrameCount + 8;
        if (slot == 0) _coin1Until = until; else _coin2Until = until;
    }

    bool Coin1 => _coinHeld1 || _nes.Ppu.FrameCount < _coin1Until;
    bool Coin2 => _coinHeld2 || _nes.Ppu.FrameCount < _coin2Until;

    public byte Read4016(byte v) => (byte)((v & 0x83) | (Service ? 4 : 0) | ((Dip & 3) << 3) | (Coin1 ? 0x20 : 0) | (Coin2 ? 0x40 : 0));
    public byte Read4017(byte v) => (byte)((v & 0x03) | (Dip & 0xFC));
}

/// <summary>
/// Mapper 99 (Vs. System): 8 KB CHR bank selected by $4016 bit 2; with 40 KB PRG the first 8 KB at $8000 is also switched
/// by that bit (page 0 / page 4). 2 KB WRAM at $6000.
/// </summary>
public sealed class Mapper099 : Mapper
{
    int _bank;
    public Mapper099(Nes nes, Cartridge cart) : base(nes, cart) { }
    public override string Name => "Vs. System";

    public override void Write4016(byte value) => _bank = (value >> 2) & 1;

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x8000)
        {
            int off = addr - 0x8000;
            if (Cart.Prg.Length > 0x8000 && off < 0x2000) off += _bank * 0x8000;
            return Cart.Prg[off % Cart.Prg.Length];
        }
        if (addr >= 0x6000) return PrgRamRead(addr);
        return -1;
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000 && addr < 0x8000) PrgRamWrite(addr, value);
    }

    int ChrIndex(ushort addr) => (addr & 0x1FFF) + (Cart.Chr.Length > 0x2000 ? _bank * 0x2000 : 0);
    public override byte ChrRead(ushort addr) => Cart.Chr[ChrIndex(addr) % Cart.Chr.Length];
    public override void ChrWrite(ushort addr, byte value)
    {
        if (Cart.ChrIsRam) Cart.Chr[ChrIndex(addr) % Cart.Chr.Length] = value;
    }
}
