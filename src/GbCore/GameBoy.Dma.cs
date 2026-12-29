namespace GbCore;

/// <summary>
/// OAM DMA (GBCTR chapter 9, Pan Docs "OAM DMA Transfer") and CGB VRAM DMA (Pan Docs "DMA Transfers to VRAM").
/// OAM DMA: a write to 0xFF46 is a request; the M-cycle after it resets the counter and the one after that copies byte 0, then
/// one byte per M-cycle for 160 cycles. While it runs, the CPU sees 0xFF in OAM, and a CPU access on the bus the DMA is reading
/// from (external bus or VRAM bus) meets the DMA's byte instead. A new write restarts it; the old transfer keeps going until the
/// new one starts.
/// </summary>
public sealed partial class GameBoy
{
    byte _dmaRegister = 0xFF;
    bool _dmaActive;
    int _dmaIndex;
    ushort _dmaSource;
    /// <summary>M-cycles until a requested transfer starts (0 = none requested).</summary>
    int _dmaStartIn;
    ushort _dmaPendingSource;
    /// <summary>The byte the DMA is moving in the current cycle (what a conflicting CPU read sees).</summary>
    byte _dmaByte = 0xFF;

    // VRAM DMA (CGB)
    ushort _hdmaSrc, _hdmaDst;
    bool _hdmaActive;
    /// <summary>Blocks of 16 bytes left, minus 1 (the HDMA5 low bits).</summary>
    byte _hdmaRemaining = 0x7F;
    /// <summary>HDMA5 reads 0xFF after a transfer, or bit 7 set with the remaining length after a cancel.</summary>
    byte _hdmaStatus = 0xFF;
    /// <summary>An HBlank started: one HDMA block is due before the CPU's next instruction.</summary>
    bool _hdmaPending;

    public bool OamDmaActive => _dmaActive;

    void ResetDma()
    {
        _dmaRegister = _cgbHardware ? (byte)0 : (byte)0xFF;
        _dmaActive = false; _dmaIndex = 0; _dmaStartIn = 0; _dmaByte = 0xFF;
        _hdmaSrc = 0; _hdmaDst = 0; _hdmaActive = false; _hdmaRemaining = 0x7F; _hdmaStatus = 0xFF; _hdmaPending = false;
    }

    void StartOamDma(byte v)
    {
        _dmaRegister = v;
        _dmaPendingSource = (ushort)(v << 8);
        _dmaStartIn = 2;
    }

    void StepOamDma()
    {
        if (_dmaStartIn != 0 && --_dmaStartIn == 0)
        {
            _dmaActive = true;
            _dmaIndex = 0;
            _dmaSource = _dmaPendingSource;
        }
        if (!_dmaActive) return;
        if (_dmaIndex == 0xA0)
        {
            _dmaActive = false; // OAM stays blocked through the cycle of the last copy (Mooneye oam_dma_timing)
            return;
        }
        byte b = DmaRead((ushort)(_dmaSource + _dmaIndex));
        _dmaByte = b;
        Ppu.Oam[_dmaIndex] = b;
        _dmaIndex++;
    }

    /// <summary>The OAM DMA's read: 0x00-0x7F and 0xA0-0xFF on the external bus (cartridge, or work RAM for 0xC0-0xFF; 0xE0-0xFF
    /// reach work RAM again through the echo), 0x80-0x9F on the VRAM bus (GBCTR table 9.1).</summary>
    byte DmaRead(ushort a)
    {
        if (a < 0x8000) return _cheatPatches is { } cp ? cp.Apply(a, Cart!.ReadRom(a)) : Cart!.ReadRom(a);
        if (a < 0xA000) return Ppu.Vram[VramBankOffset + (a - 0x8000)];
        if (a < 0xC000) return Cart!.ReadRam(a);
        return _wram[WramOffset(a < 0xE000 ? a : a - 0x2000)];
    }

    /// <summary>A CPU access to <paramref name="a"/> collides with the running OAM DMA (both on the VRAM bus, or both on the external
    /// bus; on CGB work RAM has a bus of its own, Pan Docs "OAM DMA bus conflicts").</summary>
    bool DmaConflict(ushort a) => BusOf(a) == BusOf((ushort)(_dmaSource < 0xE000 ? _dmaSource : _dmaSource - 0x2000));

    /// <summary>0 = external (cartridge), 1 = VRAM, 2 = work RAM (its own bus on CGB, the external one on DMG).</summary>
    int BusOf(ushort a)
    {
        if (a >= 0x8000 && a < 0xA000) return 1;
        if (a >= 0xC000 && _cgbHardware) return 2;
        return 0;
    }

    // ---------------------------------------------------------------- VRAM DMA

    byte ReadHdma5() => _hdmaActive ? _hdmaRemaining : _hdmaStatus;

    void WriteHdma5(byte v)
    {
        if (_hdmaActive && (v & 0x80) == 0)
        {
            // cancel: bit 7 set, the blocks left in the low bits
            _hdmaActive = false;
            _hdmaStatus = (byte)(0x80 | _hdmaRemaining);
            return;
        }
        _hdmaRemaining = (byte)(v & 0x7F);
        if ((v & 0x80) == 0)
        {
            // general-purpose DMA: everything now, the CPU waits (8 us per 16 bytes)
            _hdmaActive = false;
            while (true)
            {
                bool more = CopyHdmaBlock();
                if (!more) break;
            }
            return;
        }
        _hdmaActive = true;
        // HBlank DMA started in HBlank or with the LCD off copies the first block at once (Pan Docs "Bit 7 = 1: HBlank DMA")
        if (!Ppu.LcdOn || (Ppu.Mode == 0 && Ppu.Line < GbPpu.Height)) _hdmaPending = true;
    }

    /// <summary>Called by the PPU when HBlank starts on a visible line.</summary>
    internal void HBlankStarted()
    {
        if (_hdmaActive) _hdmaPending = true;
    }

    /// <summary>Runs a due HDMA block before the CPU's next instruction (not while it is halted: Pan Docs).</summary>
    internal void RunPendingHdma()
    {
        if (!_hdmaPending) return;
        _hdmaPending = false;
        if (_hdmaActive && !CopyHdmaBlock()) _hdmaActive = false;
    }

    internal bool HdmaPending => _hdmaPending;

    /// <summary>Copies 16 bytes and takes 8 us (8 M-cycles, 16 at double speed). Returns false when the transfer is complete.</summary>
    bool CopyHdmaBlock()
    {
        int bank = (Ppu.Vbk & 1) != 0 ? 0x2000 : 0;
        for (int i = 0; i < 16; i++)
        {
            ushort src = (ushort)(_hdmaSrc + i);
            byte b = src >= 0x8000 && src < 0xA000 ? (byte)0xFF : src >= 0xE000 ? (byte)0xFF : DmaRead(src);
            Ppu.Vram[bank + ((_hdmaDst + i) & 0x1FFF)] = b;
        }
        _hdmaSrc += 16;
        _hdmaDst = (ushort)((_hdmaDst + 16) & 0x1FFF);
        int cycles = _doubleSpeed ? 16 : 8;
        for (int i = 0; i < cycles; i++) Tick();
        if (_hdmaRemaining == 0 || _hdmaDst == 0)
        {
            _hdmaRemaining = 0x7F;
            _hdmaStatus = 0xFF;
            return false;
        }
        _hdmaRemaining--;
        return true;
    }

    internal bool DmaStateIsConsistent() => _dmaIndex is >= 0 and <= 0xA0 && _dmaStartIn is >= 0 and <= 2 && _hdmaRemaining <= 0x7F;
}
