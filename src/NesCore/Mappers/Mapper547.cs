namespace NesCore.Mappers;

/// <summary>
/// Konami QTa adapter with the VRC5 (NES 2.0 mapper 547, NESdev wiki "NES 2.0 Mapper 547"): the NHK Space School and
/// Idemitsu Space College games. PRG ROM is the adapter's 128 KB followed by the cartridge's 512 KB; CHR ROM is the 128 KB
/// kanji mask ROM, which the PPU sees only through the QTRAM; 8 KB CHR RAM; PRG RAM is the cartridge's 8 KB (battery) followed by
/// the adapter's 8 KB.
///   $D000 / $D100  4 KB RAM bank at $6000 / $7000: D0 = RAM A12, D4 = chip (0 cartridge, 1 adapter)
///   $D200-$D400    8 KB ROM bank at $8000 / $A000 / $C000: D0-D5 = A13-A18, D6 = chip (0 adapter, 1 cartridge); $E000 is the
///                  cartridge's last bank
///   $D500          D0 = CHR RAM A12 for PPU $0000-$0FFF (sprites, CPU); $1000-$1FFF is CHR RAM bank 1
///   $D600 / $D700  IRQ latch low / high; $D800 acknowledge, E = A; $D900 acknowledge, A = D0, E = D1, E reloads the counter
///   $DA00          D0 = Q (nametable writes go to the QTRAM), D1 = mirroring (0 vertical, 1 horizontal)
///   $DB00 / $DC00 / $DD00  the kanji translation: glyph quarter and attribute; JIS column; JIS row. Reads of $DC00 / $DD00
///                  give the translated CIRAM tile number and QTRAM byte.
/// The 16-bit IRQ counter counts M2 while enabled; its wrap from $FFFF raises the IRQ and reloads the latch.
/// Each background nametable fetch also reads the QTRAM byte at the same place: D6 = 0 takes the pattern from CHR RAM, bank D0
/// (PPU A12 is ignored), D6 = 1 from the kanji ROM, banks D0-D5, where the second bitplane is all zeros or (D7) all ones.
/// </summary>
public sealed class Mapper547 : Mapper
{
    const int AdapterPrg = 0x20000;
    /// <summary>The wiki's page table: the 36 256-glyph pages of the packed JIS grid to the ROM's 16 pages.</summary>
    static readonly byte[] PageTable =
    [
        0x0, 0x0, 0x2, 0x2, 0x1, 0x1, 0x4, 0x5, 0x6, 0x7, 0x8, 0x9, 0xA, 0xB, 0xC, 0xD, 0xE, 0xF,
        0x0, 0x1, 0x2, 0x3, 0x4, 0x5, 0x6, 0x7, 0x8, 0x9, 0xA, 0xB, 0xC, 0xD, 0xE, 0xF, 0xD, 0xD,
    ];

    readonly byte[] _chrRam = new byte[0x2000];
    readonly byte[] _qtram = new byte[0x800];
    readonly byte[] _ramBank = new byte[2];
    readonly byte[] _prgBank = new byte[3];
    byte _chrBank, _ntCtrl, _kanjiPos, _jisRow, _jisCol;
    /// <summary>The QTRAM byte latched by the last background nametable fetch.</summary>
    byte _qt;
    ushort _irqLatch, _irqCounter;
    bool _irqA, _irqE, _irq;

    public Mapper547(Nes nes, Cartridge cart) : base(nes, cart)
    {
        if (PrgRam.Length < 0x4000) PrgRam = new byte[0x4000];
        Apply();
    }

    public override string Name => "Konami QTa (VRC5)";

    public override bool Irq => _irq;

    public override void Reset(bool hard)
    {
        if (!hard) return;
        Array.Clear(PrgRam, 0x2000, PrgRam.Length - 0x2000); // the adapter's RAM has no battery
        Array.Clear(_ramBank); Array.Clear(_prgBank);
        _chrBank = _ntCtrl = _kanjiPos = _jisRow = _jisCol = _qt = 0;
        _irqLatch = _irqCounter = 0; _irqA = _irqE = _irq = false;
        Apply();
    }

    public override void AfterStateLoad() => Apply();

    void Apply() => Mirroring = (_ntCtrl & 2) != 0 ? MirrorMode.Horizontal : MirrorMode.Vertical;

    int ExternalBanks => Math.Max(1, (Cart.Prg.Length - AdapterPrg) / 0x2000);

    int PrgOffset(ushort addr)
    {
        int slot = (addr - 0x8000) >> 13;
        int bank;
        if (slot == 3) bank = AdapterPrg / 0x2000 + ExternalBanks - 1;
        else
        {
            byte r = _prgBank[slot];
            bank = (r & 0x40) != 0 ? AdapterPrg / 0x2000 + (r & 0x3F) % ExternalBanks : (r & 0x0F);
        }
        return (int)((uint)(bank * 0x2000 + (addr & 0x1FFF)) % (uint)Cart.Prg.Length);
    }

    int RamOffset(ushort addr)
    {
        byte r = _ramBank[(addr >> 12) & 1];
        return ((r & 0x10) != 0 ? 0x2000 : 0) + (r & 1) * 0x1000 + (addr & 0x0FFF);
    }

    /// <summary>The translated glyph tile (glyph x 4 + quarter): the JIS row and column packed into a 96 x 96 grid of 32-column
    /// thirds and 16-row sixths, its 256-glyph page remapped by <see cref="PageTable"/>. The grid starts at row and column $20,
    /// not $21 as the wiki's code comment says (its own table comments count rows from $20): with $21 the games' messages come
    /// out as unrelated kanji, with $20 they read right (errata.md, "NES 2.0 Mapper 547").</summary>
    int KanjiTile()
    {
        int row = (_jisRow - 0x20) & 0x7F, col = (_jisCol - 0x20) & 0x7F;
        int code = (col & 31) + (row & 15) * 32 + (col >> 5) * 512 + (row >> 4) * 1536;
        int glyph = (code & 0xFF) | (PageTable[(code >> 8) % PageTable.Length] << 8);
        return glyph * 4 | (_kanjiPos & 3);
    }

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x8000)
        {
            if ((addr & 0xFF00) == 0xDC00) return KanjiTile() & 0xFF;
            if ((addr & 0xFF00) == 0xDD00) return (KanjiTile() >> 8) | 0x40 | ((_kanjiPos & 4) != 0 ? 0x80 : 0);
            return Cart.Prg[PrgOffset(addr)];
        }
        if (addr >= 0x6000) return PrgRam[RamOffset(addr)];
        return -1;
    }

    public override int CpuPeek(ushort addr) => CpuRead(addr);

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr is >= 0x6000 and < 0x8000) { PrgRam[RamOffset(addr)] = value; return; }
        if ((addr & 0xF000) != 0xD000) return;
        switch ((addr >> 8) & 0x0F)
        {
            case 0x0: _ramBank[0] = value; break;
            case 0x1: _ramBank[1] = value; break;
            case 0x2: _prgBank[0] = value; break;
            case 0x3: _prgBank[1] = value; break;
            case 0x4: _prgBank[2] = value; break;
            case 0x5: _chrBank = value; break;
            case 0x6: _irqLatch = (ushort)((_irqLatch & 0xFF00) | value); break;
            case 0x7: _irqLatch = (ushort)((_irqLatch & 0x00FF) | (value << 8)); break;
            case 0x8: _irq = false; _irqE = _irqA; break;
            case 0x9:
                _irq = false;
                _irqA = (value & 1) != 0; _irqE = (value & 2) != 0;
                if (_irqE) _irqCounter = _irqLatch;
                break;
            case 0xA: _ntCtrl = value; Apply(); break;
            case 0xB: _kanjiPos = value; break;
            case 0xC: _jisCol = (byte)(value & 0x7F); break;
            case 0xD: _jisRow = (byte)(value & 0x7F); break;
        }
    }

    public override void CpuCycle()
    {
        if (!_irqE) return;
        if (++_irqCounter == 0) { _irq = true; _irqCounter = _irqLatch; }
    }

    // ---- PPU side ----

    /// <summary>Sprite fetches and CPU accesses: $0000-$0FFF the CHR RAM bank of $D500, $1000-$1FFF bank 1.</summary>
    int ChrRamOffset(ushort addr) => (addr < 0x1000 ? (_chrBank & 1) : 1) * 0x1000 + (addr & 0x0FFF);

    /// <summary>The byte a background pattern fetch of <paramref name="addr"/> reads under the QTRAM byte <paramref name="qt"/>
    /// (also for tests: the kanji ROM's address wiring).</summary>
    public byte BackgroundPattern(byte qt, ushort addr)
    {
        if ((qt & 0x40) == 0) return _chrRam[(qt & 1) * 0x1000 + (addr & 0x0FFF)];
        if ((addr & 8) != 0) return (qt & 0x80) != 0 ? (byte)0xFF : (byte)0; // the ROM is disabled for the second plane
        // the PPU's view (bank D0-D5 above A4-A11 tile, A3 plane, A0-A2 row) to the 1 bpp ROM: row to A1-A3, tile bit 0 to A0
        int p = ((qt & 0x3F) << 12) | (addr & 0x0FFF);
        int rom = ((p & 7) << 1) | ((p & 0x10) >> 4) | ((p & 0x3FFE0) >> 1);
        return Cart.Chr[rom % Cart.Chr.Length];
    }

    public override byte PpuRead(ushort addr)
    {
        addr &= 0x3FFF;
        if (addr >= 0x2000)
        {
            int off = NametableOffset(addr);
            if ((addr & 0x3FF) < 0x3C0 && Nes.Ppu.BackgroundFetchPhase) _qt = _qtram[off & 0x7FF];
            return Ciram[off];
        }
        return Nes.Ppu.BackgroundFetchPhase ? BackgroundPattern(_qt, addr) : _chrRam[ChrRamOffset(addr)];
    }

    public override byte PpuPeek(ushort addr)
    {
        addr &= 0x3FFF;
        return addr >= 0x2000 ? Ciram[NametableOffset(addr)] : _chrRam[ChrRamOffset(addr)];
    }

    public override byte ChrRead(ushort addr) => _chrRam[ChrRamOffset(addr)];

    public override void ChrWrite(ushort addr, byte value) => _chrRam[ChrRamOffset(addr)] = value;

    protected override void WriteNametable(ushort addr, byte value)
    {
        int off = NametableOffset(addr);
        if ((_ntCtrl & 1) != 0) _qtram[off & 0x7FF] = value;
        else Ciram[off] = value;
    }

    public override int CpuToPrgOffset(ushort addr) => addr >= 0x8000 ? PrgOffset(addr) : -1;

    public override int PpuToChrOffset(ushort addr) => -1;
}
