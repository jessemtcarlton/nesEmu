namespace CommodoreCore;

/// <summary>The VIC-II's 47 registers (Bauer 3.2), the raster / collision / light pen interrupts (3.11, 3.12).</summary>
public sealed partial class VicII
{
    // $D000-$D010: sprite positions (X with its ninth bit folded in)
    readonly int[] _spriteX = new int[8];
    readonly byte[] _spriteY = new byte[8];
    byte _ctrl1, _ctrl2, _memPtr, _spriteEnable, _spriteYExpand, _spritePriority, _spriteMulticolor, _spriteXExpand;
    byte _irqLatch, _irqEnable, _spriteCollision, _dataCollision, _lightPenX, _lightPenY;
    /// <summary>$D020-$D02E: border, background 0-3, sprite multicolour 0-1, sprite 0-7 colours (4 bits each).</summary>
    readonly byte[] _colors = new byte[15];
    int _rasterCompare;
    bool _rasterMatch;
    bool _lightPenLevel = true, _lightPenTriggered;

    void ResetRegisters()
    {
        Array.Clear(_spriteX); Array.Clear(_spriteY); Array.Clear(_colors);
        _ctrl1 = _ctrl2 = _memPtr = _spriteEnable = _spriteYExpand = _spritePriority = _spriteMulticolor = _spriteXExpand = 0;
        _irqLatch = _irqEnable = _spriteCollision = _dataCollision = _lightPenX = _lightPenY = 0;
        _rasterCompare = 0;
        _rasterMatch = false;
        _lightPenLevel = true; _lightPenTriggered = false;
    }

    /// <summary>A CPU read of register <paramref name="reg"/> (0-63; the 64 registers repeat through $D000-$D3FF). Reading
    /// the collision registers clears them.</summary>
    public byte Read(int reg)
    {
        reg &= 0x3F;
        byte v = Peek(reg);
        if (reg == 0x1E) _spriteCollision = 0;
        else if (reg == 0x1F) _dataCollision = 0;
        return v;
    }

    /// <summary>What <see cref="Read"/> would return, without its side effects (debuggers).</summary>
    public byte Peek(int reg)
    {
        reg &= 0x3F;
        if (reg < 0x10) return (reg & 1) == 0 ? (byte)_spriteX[reg >> 1] : _spriteY[reg >> 1];
        if (reg >= 0x20) return reg < 0x2F ? (byte)(_colors[reg - 0x20] | 0xF0) : (byte)0xFF; // unused bits and registers read 1
        return reg switch
        {
            0x10 => SpriteXMsb(),
            0x11 => (byte)((_ctrl1 & 0x7F) | ((_raster & 0x100) >> 1)),
            0x12 => (byte)_raster,
            0x13 => _lightPenX,
            0x14 => _lightPenY,
            0x15 => _spriteEnable,
            0x16 => (byte)(_ctrl2 | 0xC0),
            0x17 => _spriteYExpand,
            0x18 => (byte)(_memPtr | 0x01),
            0x19 => (byte)(_irqLatch | 0x70 | (Irq ? 0x80 : 0)),
            0x1A => (byte)(_irqEnable | 0xF0),
            0x1B => _spritePriority,
            0x1C => _spriteMulticolor,
            0x1D => _spriteXExpand,
            0x1E => _spriteCollision,
            _ => _dataCollision,
        };
    }

    byte SpriteXMsb()
    {
        int v = 0;
        for (int n = 0; n < 8; n++) v |= (_spriteX[n] >> 8) << n;
        return (byte)v;
    }

    /// <summary>A CPU write of register <paramref name="reg"/>. It counts from the next <see cref="Tick"/> on.</summary>
    public void Write(int reg, byte value)
    {
        reg &= 0x3F;
        if (reg < 0x10)
        {
            if ((reg & 1) == 0) _spriteX[reg >> 1] = (_spriteX[reg >> 1] & 0x100) | value;
            else _spriteY[reg >> 1] = value;
            return;
        }
        if (reg >= 0x20)
        {
            if (reg < 0x2F) _colors[reg - 0x20] = (byte)(value & 0x0F);
            return;
        }
        switch (reg)
        {
            case 0x10:
                for (int n = 0; n < 8; n++) _spriteX[n] = (_spriteX[n] & 0xFF) | (((value >> n) & 1) << 8);
                break;
            case 0x11:
                _ctrl1 = value;
                _rasterCompare = (_rasterCompare & 0xFF) | ((value & 0x80) << 1);
                CheckRaster();
                break;
            case 0x12:
                _rasterCompare = (_rasterCompare & 0x100) | value;
                CheckRaster();
                break;
            case 0x15: _spriteEnable = value; break;
            case 0x16: _ctrl2 = value; break;
            case 0x17:
                _spriteYExpand = value;
                _spriteExpandFlop |= (byte)~value; // the flip-flop is held set while MxYE is clear (Bauer 3.8.1, rule 1)
                break;
            case 0x18: _memPtr = value; break;
            case 0x19: _irqLatch &= (byte)~value; break; // writing 1 acknowledges
            case 0x1A: _irqEnable = (byte)(value & 0x0F); break;
            case 0x1B: _spritePriority = value; break;
            case 0x1C: _spriteMulticolor = value; break;
            case 0x1D: _spriteXExpand = value; break;
            // $D013 / $D014 (light pen) and $D01E / $D01F (collisions) cannot be written
        }
    }

    /// <summary>The raster interrupt: flagged when RASTER becomes equal to the compare line, whether RASTER stepped (cycle 1,
    /// cycle 2 on line 0) or the CPU wrote the compare line; once per match, not every cycle of the line.</summary>
    void CheckRaster()
    {
        bool match = _raster == _rasterCompare;
        if (match && !_rasterMatch) _irqLatch |= 0x01;
        _rasterMatch = match;
    }

    /// <summary>The LP input (true = high). A falling edge latches the beam position into $D013 / $D014 and flags the light
    /// pen interrupt, once per frame (Bauer 3.11). On the C64 it is wired to CIA 1 port B bit 4 and joystick port 1's fire
    /// line.</summary>
    public void SetLightPen(bool level)
    {
        bool falling = _lightPenLevel && !level;
        _lightPenLevel = level;
        if (falling && !_lightPenTriggered) LatchLightPen();
    }

    void LatchLightPen()
    {
        _lightPenTriggered = true;
        // the X position at the end of the current cycle (Bauer 3.11: LP in cycle 20 of a 6569 line reads $1E), halved
        int next = _cycle == _cyclesPerLine ? 1 : _cycle + 1;
        _lightPenX = (byte)(_xCounter[next] >> 1);
        _lightPenY = (byte)_raster;
        _irqLatch |= 0x08;
    }
}
