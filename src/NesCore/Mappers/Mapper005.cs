namespace NesCore.Mappers;

using NesCore.Audio;

/// <summary>
/// MMC5 (ExROM). PRG modes 0-3 with ROM/RAM, split CHR sets (A = sprites, B = background in 8x16 mode),
/// nametable mapping (CIRAM / ExRAM / fill), ExRAM modes incl. extended attributes, scanline IRQ detected from
/// PPU reads (3 identical nametable reads = new scanline; no read for 3 CPU cycles = out of frame), multiplier.
/// Expansion audio (2 pulses + PCM, $5000-$5015) lives in <see cref="Mmc5Audio"/>.
/// Vertical split mode ($5200-$5202): a left/right tile-column range is fetched from ExRAM (own scroll + 4KB CHR bank),
/// located by counting nametable fetches since the scanline start (tile = (n + 2) % 42, as the real chip does).
/// </summary>
public sealed class Mapper005 : Mapper
{
    readonly Mmc5Audio _audio = new();
    readonly byte[] _exRam = new byte[0x400];
    readonly int _prg8Count, _chr1Count, _ramBanks;

    int _prgMode, _chrMode, _exMode, _ntMap;
    byte _fillTile, _fillAttr;
    int _protA, _protB, _chrUpper;
    bool _lastRegB;
    readonly int[] _prgReg = new int[5];      // $5113-$5117
    readonly int[] _chrReg = new int[12];     // $5120-$512B (with upper bits latched in)

    // slot 0 = $6000, 1 = $8000, 2 = $A000, 3 = $C000, 4 = $E000
    readonly int[] _slotOff = new int[5];
    readonly bool[] _slotRam = new bool[5];
    readonly int[] _chrA = new int[8], _chrB = new int[8];

    // scanline detection
    int _lastAddr = -1, _ntMatch, _idle;
    /// <summary>Three identical nametable reads seen: the next PPU read (the attribute fetch at dot 3) is the scanline detection point.</summary>
    bool _detectPending;
    /// <summary>Scanline detected while not in frame: in-frame is set on the next nametable tile fetch (dot 9), as in Mesen 2.</summary>
    bool _needInFrame;
    bool _inFrame, _irqPending, _irqEnabled;
    int _scanline, _irqTarget;
    int _ntN = -1;          // index of the latest nametable (tile) fetch since the scanline start: 0-31 BG, 32-39 sprites, 40-41 next-line prefetch
    int _splitCtl, _splitScroll, _splitBank;   // $5200-$5202
    bool _inSplit;          // the tile being fetched lies in the vertical-split region
    int _splitRow, _splitCol;
    byte _exByte;           // ExRAM byte of the tile being fetched (extended attribute mode)
    int _mulA = 0xFF, _mulB = 0xFF;

    public Mapper005(Nes nes, Cartridge cart) : base(nes, cart)
    {
        PrgRam = new byte[cart.IsNes20 ? Math.Max(cart.PrgRamSize, 0x2000) : 0x10000];
        _ramBanks = PrgRam.Length / 0x2000;
        _prg8Count = Math.Max(1, cart.Prg.Length / 0x2000);
        _chr1Count = Math.Max(1, cart.Chr.Length / 0x400);
        Init();
    }

    public override string Name => "MMC5 (ExROM)";
    public override bool Irq => (_irqPending && _irqEnabled) || _audio.Irq;
    public override bool HasExpansionAudio => true;
    public override float ExpansionAudio => _audio.Output;
    public override void Reset(bool hard) { if (hard) Init(); }
    public override void AfterStateLoad() => _audio.AfterStateLoad();

    void Init()
    {
        Array.Clear(_exRam); _audio.Reset();
        _prgMode = 3; _chrMode = 0; _exMode = 0; _ntMap = 0; _fillTile = 0; _fillAttr = 0;
        _protA = _protB = 0; _chrUpper = 0; _lastRegB = false;
        Array.Clear(_prgReg); Array.Clear(_chrReg);
        _prgReg[4] = 0xFF;
        _inFrame = false; _irqPending = _irqEnabled = false; _irqTarget = 0; _scanline = 0;
        _lastAddr = -1; _ntMatch = 0; _idle = 0; _ntN = -1; _detectPending = false; _needInFrame = false;
        _splitCtl = _splitScroll = _splitBank = 0; _inSplit = false;
        UpdatePrg(); UpdateChr();
    }

    // ---------------- banking ----------------
    void SetSlot(int slot, int reg, bool forceRom)
    {
        int v = _prgReg[reg];
        bool rom = forceRom || (v & 0x80) != 0;
        _slotRam[slot] = !rom;
        _slotOff[slot] = rom ? (int)((uint)(v & 0x7F) % (uint)_prg8Count) * 0x2000 : ((v & 7) % _ramBanks) * 0x2000;
    }

    void SetSlot16(int slot, int reg, bool forceRom)
    {
        int v = _prgReg[reg] & 0xFE;
        for (int i = 0; i < 2; i++)
        {
            bool rom = forceRom || (_prgReg[reg] & 0x80) != 0;
            _slotRam[slot + i] = !rom;
            _slotOff[slot + i] = rom ? (int)((uint)((v & 0x7F) + i) % (uint)_prg8Count) * 0x2000 : (((v & 7) + i) % _ramBanks) * 0x2000;
        }
    }

    void UpdatePrg()
    {
        _slotRam[0] = true; _slotOff[0] = (_prgReg[0] & 7) % _ramBanks * 0x2000;
        switch (_prgMode)
        {
            case 0:
                for (int i = 0; i < 4; i++)
                {
                    _slotRam[1 + i] = false;
                    _slotOff[1 + i] = (int)((uint)(((_prgReg[4] & 0x7C) + i)) % (uint)_prg8Count) * 0x2000;
                }
                break;
            case 1:
                SetSlot16(1, 2, false);
                SetSlot16(3, 4, true);
                break;
            case 2:
                SetSlot16(1, 2, false);
                SetSlot(3, 3, false);
                SetSlot(4, 4, true);
                break;
            default:
                SetSlot(1, 1, false); SetSlot(2, 2, false); SetSlot(3, 3, false); SetSlot(4, 4, true);
                break;
        }
    }

    int Wrap(int bank) => (int)((uint)bank % (uint)_chr1Count) * 0x400;

    void UpdateChr()
    {
        int[] r = _chrReg;
        for (int i = 0; i < 8; i++)
        {
            int a, b;
            switch (_chrMode)
            {
                case 0: a = r[7] * 8 + i; b = r[11] * 8 + (i & 7); break;
                case 1: a = r[i < 4 ? 3 : 7] * 4 + (i & 3); b = r[11] * 4 + (i & 3); break;
                case 2: a = r[(i >> 1) * 2 + 1] * 2 + (i & 1); b = r[(i & 2) != 0 ? 11 : 9] * 2 + (i & 1); break;
                default: a = r[i]; b = r[8 + (i & 3)]; break;
            }
            _chrA[i] = Wrap(a); _chrB[i] = Wrap(b);
        }
    }

    // ---------------- CPU side ----------------
    bool RamWritable => _protA == 2 && _protB == 1;

    public override int CpuPeek(ushort addr)
    {
        if (addr >= 0x6000)
        {
            int s = (addr >> 13) - 3;
            int o = _slotOff[s] + (addr & 0x1FFF);
            return _slotRam[s] ? PrgRam[o] : Cart.Prg[o];
        }
        if (addr >= 0x5C00) return _exMode >= 2 ? _exRam[addr & 0x3FF] : -1;
        if (addr >= 0x5010 && addr <= 0x5015) return _audio.Read(addr, true);
        switch (addr)
        {
            case 0x5204: return (_irqPending ? 0x80 : 0) | (_inFrame ? 0x40 : 0);
            case 0x5205: return (_mulA * _mulB) & 0xFF;
            case 0x5206: return ((_mulA * _mulB) >> 8) & 0xFF;
        }
        return -1;
    }

    public override int CpuRead(ushort addr)
    {
        if (addr >= 0x8000 && addr < 0xC000) { int pv = CpuPeek(addr); _audio.CpuReadPcm((byte)pv); return pv; }
        if (addr >= 0x5010 && addr <= 0x5015) return _audio.Read(addr, false);
        if (addr == 0x5204)
        {
            int v = (_irqPending ? 0x80 : 0) | (_inFrame ? 0x40 : 0);
            _irqPending = false;
            return v;
        }
        if (addr is 0xFFFA or 0xFFFB)
        {
            // the MMC5 watches for the NMI vector fetch: it leaves the frame, resets the scanline counter and acknowledges
            // the IRQ, and forgets the last PPU read, so the nametable reads at the end of line 239 and on the pre-render
            // line never combine into a scanline detection there (NESdev wiki MMC5; Mesen 2). Laser Invasion arms the IRQ in its NMI
            // handler after a frame whose compare value matched.
            _inFrame = false; _lastAddr = 0; _scanline = 0; _irqPending = false;
        }
        return CpuPeek(addr);
    }

    public override void CpuWrite(ushort addr, byte value)
    {
        if (addr >= 0x6000)
        {
            int s = (addr >> 13) - 3;
            if (_slotRam[s] && RamWritable) PrgRam[_slotOff[s] + (addr & 0x1FFF)] = value;
            return;
        }
        if (addr >= 0x5C00)
        {
            if (_exMode <= 1) _exRam[addr & 0x3FF] = _inFrame ? value : (byte)0;
            else if (_exMode == 2) _exRam[addr & 0x3FF] = value;
            return;
        }
        if (addr >= 0x5000 && addr <= 0x5015) { _audio.Write(addr, value); return; }
        if (addr >= 0x5120 && addr <= 0x512B)
        {
            int i = addr - 0x5120;
            _chrReg[i] = value | (_chrUpper << 8);
            _lastRegB = i >= 8;
            UpdateChr();
            return;
        }
        switch (addr)
        {
            case 0x5100: _prgMode = value & 3; UpdatePrg(); break;
            case 0x5101: _chrMode = value & 3; UpdateChr(); break;
            case 0x5102: _protA = value & 3; break;
            case 0x5103: _protB = value & 3; break;
            case 0x5104: _exMode = value & 3; break;
            case 0x5105: _ntMap = value; break;
            case 0x5106: _fillTile = value; break;
            case 0x5107: _fillAttr = (byte)(value & 3); break;
            case 0x5113: case 0x5114: case 0x5115: case 0x5116: case 0x5117:
                _prgReg[addr - 0x5113] = value; UpdatePrg(); break;
            case 0x5130: _chrUpper = value & 3; break;
            case 0x5200: _splitCtl = value; break;
            case 0x5201: _splitScroll = value; break;
            case 0x5202: _splitBank = value; break;
            case 0x5203: _irqTarget = value; break;
            case 0x5204: _irqEnabled = (value & 0x80) != 0; break;
            case 0x5205: _mulA = value; break;
            case 0x5206: _mulB = value; break;
        }
    }

    public override void CpuCycle()
    {
        _audio.Clock();
        if (_idle > 0 && --_idle == 0) _inFrame = false;
    }

    // ---------------- PPU side ----------------
    bool LargeSprites => (Nes.Ppu.Ctrl & 0x20) != 0;

    public override byte PpuRead(ushort addr)
    {
        addr &= 0x3FFF;
        _idle = 3;
        if (_detectPending) { _detectPending = false; ScanlineDetected(); }
        if (addr >= 0x2000)
        {
            if (_lastAddr == addr) { if (++_ntMatch >= 2) { _ntN = -1; _detectPending = true; _ntMatch = 0; } }
            else _ntMatch = 0;
            _lastAddr = addr;
            bool isTile = addr < 0x3000 && (addr & 0x3FF) < 0x3C0;
            if (isTile)
            {
                if (_ntN < 200) _ntN++;
                if (!_inFrame && _needInFrame) { _needInFrame = false; _inFrame = true; }
                _inSplit = _inFrame && SplitTile();
                if (_inSplit) return _exRam[_splitRow * 32 + _splitCol];
            }
            else if (_inSplit && addr < 0x3000)
            {
                // attribute byte of the split tile, replicated so any PPU shift picks the right quadrant
                int a = _exRam[0x3C0 + (_splitRow >> 2) * 8 + (_splitCol >> 2)];
                return (byte)(((a >> (((_splitRow & 2) << 1) | (_splitCol & 2))) & 3) * 0x55);
            }
            byte b = ReadNametable(addr);
            if (_inFrame && _exMode == 1)
            {
                int off = addr & 0x3FF;
                if (off < 0x3C0) _exByte = _exRam[off];
                else b = (byte)((_exByte >> 6) * 0x55);
            }
            return b;
        }
        _ntMatch = 0; _lastAddr = addr;
        byte c;
        if (_inFrame && _inSplit && !InSpritePhase())
            c = Cart.Chr[(int)((uint)_splitBank % (uint)Math.Max(1, Cart.Chr.Length / 0x1000)) * 0x1000 + (addr & 0xFFF)];
        else if (_inFrame && _exMode == 1 && !InSpritePhase())
        {
            int bank = (_exByte & 0x3F) | (_chrUpper << 6);
            c = Cart.Chr[(int)((uint)bank % (uint)Math.Max(1, Cart.Chr.Length / 0x1000)) * 0x1000 + (addr & 0xFFF)];
        }
        else c = Cart.Chr[SelectMap()[(addr >> 10) & 7] + (addr & 0x3FF)];
        return c;
    }

    bool InSpritePhase() => _ntN >= 32 && _ntN < 40;

    /// <summary>Is the tile just fetched (index _ntN) inside the vertical split region? Also latches its ExRAM row/column.</summary>
    bool SplitTile()
    {
        if ((_splitCtl & 0x80) == 0) return false;
        int tile = (_ntN + 2) % 42;
        if (tile >= 32) return false;
        int delim = _splitCtl & 0x1F;
        if ((_splitCtl & 0x40) != 0 ? tile < delim : tile >= delim) return false;
        int y = _scanline + (_ntN >= 40 ? 1 : 0);   // tiles 0/1 are prefetched at the end of the previous line
        _splitRow = ((y + _splitScroll) >> 3) % 30;
        _splitCol = tile;
        return true;
    }

    int[] SelectMap()
    {
        if (!LargeSprites) return _chrA;
        if (_inFrame) return InSpritePhase() ? _chrA : _chrB;
        return _lastRegB ? _chrB : _chrA;
    }

    /// <summary>
    /// Scanline detection (NESdev wiki MMC5): after three consecutive reads of the same nametable address, the next PPU
    /// read, whatever its address (the attribute fetch at PPU cycle 4), sets in-frame / clocks the scanline counter and
    /// raises IRQ pending on a match with $5203.
    /// </summary>
    void ScanlineDetected()
    {
        if (!_inFrame && !_needInFrame) { _needInFrame = true; _scanline = 0; }
        else
        {
            _scanline++;
            if (_scanline == _irqTarget) _irqPending = true;
        }
    }

    public override byte ChrRead(ushort addr) => Cart.Chr[SelectMap()[(addr >> 10) & 7] + (addr & 0x3FF)];
    public override byte ChrPeek(ushort addr) => ChrRead(addr);
    public override void ChrWrite(ushort addr, byte value)
    {
        if (Cart.ChrIsRam) Cart.Chr[SelectMap()[(addr >> 10) & 7] + (addr & 0x3FF)] = value;
    }

    protected override byte ReadNametable(ushort addr)
    {
        int off = addr & 0x3FF;
        switch ((_ntMap >> (((addr >> 10) & 3) * 2)) & 3)
        {
            case 0: return Ciram[off];
            case 1: return Ciram[0x400 + off];
            case 2: return _exMode <= 1 ? _exRam[off] : (byte)0;
            default: return off < 0x3C0 ? _fillTile : (byte)(_fillAttr * 0x55);
        }
    }

    protected override void WriteNametable(ushort addr, byte value)
    {
        int off = addr & 0x3FF;
        switch ((_ntMap >> (((addr >> 10) & 3) * 2)) & 3)
        {
            case 0: Ciram[off] = value; break;
            case 1: Ciram[0x400 + off] = value; break;
            case 2: if (_exMode <= 1) _exRam[off] = value; break;
        }
    }
}
