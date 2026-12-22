namespace CommodoreCore;

/// <summary>The sprite address generator and DMA logic (Bauer 3.8.1): MC / MCBASE, the Y expansion flip-flop, DMA and display
/// switching, the pointer and data fetches.</summary>
public sealed partial class VicII
{
    // one bit per sprite; "armed": the shift register holds a line fetched while the display was on, not yet shown
    byte _spriteDma, _spriteDisplay, _spriteArmed, _spriteExpandFlop = 0xFF;
    readonly byte[] _spriteMc = new byte[8], _spriteMcBase = new byte[8], _spritePointer = new byte[8];
    /// <summary>The sprite shift registers as the s-accesses fill them (24 bits, first byte on top).</summary>
    readonly int[] _spriteData = new int[8];

    void ResetSprites()
    {
        _spriteDma = _spriteDisplay = _spriteArmed = 0;
        _spriteExpandFlop = 0xFF;
        Array.Clear(_spriteMc); Array.Clear(_spriteMcBase); Array.Clear(_spritePointer);
        Array.Clear(_spriteData);
    }

    /// <summary>The sprite logic's fixed cycles (Bauer's numbers are for the 6569; on the 6567s the "cycle 58" work moves with
    /// sprite 0's pointer fetch).</summary>
    void SpriteEvents(int cycle)
    {
        if (cycle == 15)
        {
            // rule 7: MCBASE += 2 where the expansion flip-flop is set
            int m = _spriteDma & _spriteExpandFlop;
            for (int n = 0; m != 0; n++, m >>= 1)
                if ((m & 1) != 0) _spriteMcBase[n] = (byte)((_spriteMcBase[n] + 2) & 0x3F);
        }
        else if (cycle == 16)
        {
            // rule 8: MCBASE += 1, and a sprite whose MCBASE reached 63 is finished
            int m = _spriteDma;
            for (int n = 0; m != 0; n++, m >>= 1)
            {
                if ((m & 1) == 0) continue;
                if ((_spriteExpandFlop & (1 << n)) != 0) _spriteMcBase[n] = (byte)((_spriteMcBase[n] + 1) & 0x3F);
                if (_spriteMcBase[n] == 63)
                {
                    _spriteDma &= (byte)~(1 << n);
                    _spriteDisplay &= (byte)~(1 << n);
                }
            }
        }
        else if (cycle == 55 || cycle == 56)
        {
            // rule 2: the flip-flop of a Y-expanded sprite toggles every line
            if (cycle == 55) _spriteExpandFlop ^= _spriteYExpand;
            // rule 3: a sprite whose Y matches starts its DMA
            int y = _raster & 0xFF;
            for (int n = 0; n < 8; n++)
            {
                int bit = 1 << n;
                if ((_spriteEnable & bit) == 0 || _spriteY[n] != y || (_spriteDma & bit) != 0) continue;
                _spriteDma |= (byte)bit;
                _spriteMcBase[n] = 0;
                if ((_spriteYExpand & bit) != 0) _spriteExpandFlop &= (byte)~bit;
            }
        }
        else if (cycle == _lineEndCycle)
        {
            // rule 4: MC from MCBASE; display starts for a sprite whose DMA is on and whose Y matches
            int y = _raster & 0xFF;
            for (int n = 0; n < 8; n++)
            {
                _spriteMc[n] = _spriteMcBase[n];
                if ((_spriteDma & (1 << n)) != 0 && _spriteY[n] == y) _spriteDisplay |= (byte)(1 << n);
            }
        }
    }

    /// <summary>One s-access of sprite <paramref name="n"/> into byte <paramref name="which"/> (0 = left) of its shift
    /// register (an idle access instead when its DMA is off). Without the bus (<paramref name="own"/> false) the VIC reads FFh,
    /// as when a second-phase access comes too soon after BA fell.</summary>
    byte SpriteAccess(int n, bool own, int which)
    {
        if ((_spriteDma & (1 << n)) == 0) return _bus.VicRead(0x3FFF);
        byte v = own ? _bus.VicRead((_spritePointer[n] << 6) | _spriteMc[n]) : (byte)0xFF;
        _spriteMc[n] = (byte)((_spriteMc[n] + 1) & 0x3F);
        int shift = 16 - 8 * which;
        _spriteData[n] = (_spriteData[n] & ~(0xFF << shift)) | (v << shift);
        // a complete line is shown at the next X match. Rule 8 turns the display off in cycle 16 of the line that shows the
        // 21st sprite line, before most X positions are reached, so the line is armed by the fetch, not by the flag later
        if (which == 2 && (_spriteDisplay & (1 << n)) != 0) _spriteArmed |= (byte)(1 << n);
        return v;
    }
}
