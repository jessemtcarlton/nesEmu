namespace GbaCore;

/// <summary>
/// The four DMA channels (GBATEK "GBA DMA Transfers"): start immediately, at vertical blank, at horizontal blank (lines 0-159),
/// or on the special request (channels 1 and 2: the sound FIFOs, 4 words each time; channel 3: video capture, lines 2-161).
/// A transfer runs to its end while the CPU waits, lower channels first; it takes 2 internal cycles (4 when both ends are in
/// the game pak) plus one N and then S accesses for every read and write. Sources below 0x02000000 read the last value the DMA
/// moved, as do the BIOS and unused areas.
/// </summary>
public sealed partial class Gba
{
    readonly uint[] _dmaSad = new uint[4], _dmaDad = new uint[4];
    readonly ushort[] _dmaCount = new ushort[4], _dmaCtl = new ushort[4];
    // internal pointers and count, loaded when a channel is enabled (and on repeat)
    readonly uint[] _dmaSrc = new uint[4], _dmaDst = new uint[4];
    readonly int[] _dmaLeft = new int[4];
    /// <summary>Channels whose start condition has occurred, bit = channel.</summary>
    int _dmaPending;
    bool _dmaRunning;
    uint _dmaLatch;
    /// <summary>A transfer ended since the CPU's last instruction: the data bus still holds the transfer's last value, so a read of
    /// unused memory in the next instruction sees it (Hello Kitty Collection's heap walk ends on a 0 that a sound DMA left there).</summary>
    bool _dmaBusHeld;

    void ResetDma()
    {
        Array.Clear(_dmaSad); Array.Clear(_dmaDad); Array.Clear(_dmaCount); Array.Clear(_dmaCtl);
        Array.Clear(_dmaSrc); Array.Clear(_dmaDst); Array.Clear(_dmaLeft);
        _dmaPending = 0; _dmaRunning = false; _dmaLatch = 0; _dmaBusHeld = false;
    }

    ushort DmaRead(int off)
    {
        int rel = off - 0xB0;
        int ch = rel / 12, reg = rel % 12;
        return reg == 10 ? _dmaCtl[ch] : (ushort)0;
    }

    void DmaWrite(int off, ushort v)
    {
        int rel = off - 0xB0;
        int ch = rel / 12, reg = rel % 12;
        switch (reg)
        {
            case 0: _dmaSad[ch] = (_dmaSad[ch] & 0xFFFF0000) | v; break;
            case 2: _dmaSad[ch] = (_dmaSad[ch] & 0xFFFF) | (uint)v << 16; break;
            case 4: _dmaDad[ch] = (_dmaDad[ch] & 0xFFFF0000) | v; break;
            case 6: _dmaDad[ch] = (_dmaDad[ch] & 0xFFFF) | (uint)v << 16; break;
            case 8: _dmaCount[ch] = v; break;
            case 10:
            {
                ushort old = _dmaCtl[ch];
                _dmaCtl[ch] = (ushort)(v & (ch == 3 ? 0xFFE0 : 0xF7E0));
                if ((old & 0x8000) == 0 && (v & 0x8000) != 0)
                {
                    _dmaSrc[ch] = _dmaSad[ch] & (ch == 0 ? 0x07FFFFFFu : 0x0FFFFFFFu);
                    _dmaDst[ch] = _dmaDad[ch] & (ch == 3 ? 0x0FFFFFFFu : 0x07FFFFFFu);
                    _dmaLeft[ch] = DmaUnits(ch);
                    if ((v >> 12 & 3) == 0) _dmaPending |= 1 << ch;
                }
                else if ((v & 0x8000) == 0) _dmaPending &= ~(1 << ch);
                break;
            }
        }
    }

    int DmaUnits(int ch)
    {
        int n = _dmaCount[ch] & (ch == 3 ? 0xFFFF : 0x3FFF);
        return n == 0 ? (ch == 3 ? 0x10000 : 0x4000) : n;
    }

    /// <summary>Starts every enabled channel with the given start timing (1 VBlank, 2 HBlank).</summary>
    internal void DmaTrigger(int timing)
    {
        for (int ch = 0; ch < 4; ch++)
            if ((_dmaCtl[ch] & 0x8000) != 0 && (_dmaCtl[ch] >> 12 & 3) == timing) _dmaPending |= 1 << ch;
    }

    /// <summary>The sound FIFO <paramref name="fifo"/> (0 A, 1 B) wants data: the channel 1 or 2 set to feed it starts.</summary>
    internal void DmaFifoRequest(int fifo)
    {
        uint addr = fifo == 0 ? 0x040000A0u : 0x040000A4u;
        for (int ch = 1; ch <= 2; ch++)
            if ((_dmaCtl[ch] & 0xB000) == 0xB000 && (_dmaDad[ch] & 0x0FFFFFFC) == addr) _dmaPending |= 1 << ch;
    }

    /// <summary>Video capture (channel 3, special timing): runs in the horizontal blank of lines 2-161 and stops at line 162.</summary>
    internal void DmaVideoCapture(int line)
    {
        if ((_dmaCtl[3] & 0xB000) != 0xB000) return;
        if (line is >= 2 and < 162) _dmaPending |= 8;
        else if (line == 162) _dmaCtl[3] &= 0x7FFF;
    }

    void RunPendingDma()
    {
        while (_dmaPending != 0)
        {
            int ch = System.Numerics.BitOperations.TrailingZeroCount(_dmaPending);
            _dmaPending &= ~(1 << ch);
            if ((_dmaCtl[ch] & 0x8000) != 0) RunDma(ch);
            if (_now >= _nextEvent) RunEvents();
        }
    }

    void RunDma(int ch)
    {
        ushort ctl = _dmaCtl[ch];
        int timing = ctl >> 12 & 3;
        bool fifo = timing == 3 && ch is 1 or 2;
        bool word = fifo || (ctl & 0x400) != 0;
        int count = fifo ? 4 : _dmaLeft[ch];
        int unit = word ? 4 : 2;
        int dstCtl = ctl >> 5 & 3, srcCtl = ctl >> 7 & 3;
        int dstStep = fifo ? 0 : dstCtl switch { 0 or 3 => unit, 1 => -unit, _ => 0 };
        int srcStep = srcCtl switch { 0 or 3 => unit, 1 => -unit, _ => 0 };
        uint src = _dmaSrc[ch], dst = _dmaDst[ch];
        // DMA3 to the EEPROM: the number of bits sent says the EEPROM's address width
        if (ch == 3 && Cart != null && (Save.IsEeprom || Save.Detecting) && Cart.IsEepromAddress(dst)) Save.DmaLength(count);
        bool romSrc = src >= 0x08000000, romDst = dst >= 0x08000000;
        _dmaRunning = true;
        Idle(romSrc && romDst ? 4 : 2);
        bool seq = false;
        for (int k = 0; k < count; k++)
        {
            if (word)
            {
                uint a = src & ~3u;
                uint v;
                if (a >= 0x02000000) { v = Read32(a, seq); _dmaLatch = v; }
                else { Tick(1); v = _dmaLatch; }
                Write32(dst & ~3u, v, seq);
            }
            else
            {
                uint a = src & ~1u;
                uint v;
                if (a >= 0x02000000)
                {
                    v = Read16(a, seq);
                    _dmaLatch = v | v << 16;
                }
                else { Tick(1); v = _dmaLatch >> (int)((a & 2) * 8) & 0xFFFF; }
                Write16(dst & ~1u, (ushort)v, seq);
            }
            src = (uint)(src + srcStep);
            dst = (uint)(dst + dstStep);
            seq = true;
        }
        _dmaRunning = false;
        _dmaBusHeld = true;
        _dmaSrc[ch] = src;
        _dmaDst[ch] = dst;
        if ((ctl & 0x200) != 0 && timing != 0)
        {
            // repeat: the count reloads, and the destination too with "increment/reload"
            _dmaLeft[ch] = DmaUnits(ch);
            if (dstCtl == 3) _dmaDst[ch] = _dmaDad[ch] & (ch == 3 ? 0x0FFFFFFFu : 0x07FFFFFFu);
        }
        else _dmaCtl[ch] &= 0x7FFF;
        if ((ctl & 0x4000) != 0) RaiseIrq(IrqDma0 << ch);
    }

    bool DmaStateIsConsistent()
    {
        foreach (int n in _dmaLeft) if (n is < 0 or > 0x10000) return false;
        return true;
    }
}
