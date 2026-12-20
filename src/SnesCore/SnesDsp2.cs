namespace SnesCore;

/// <summary>
/// The DSP-2 (Dungeon Master): a uPD77C25 like the DSP-1 with a program of its own for the game's dungeon pictures (Atari ST
/// style 4-bit bitmaps turned into Super NES tiles, flipped, overlaid with a transparent colour, scaled). BeamRacer replaces the
/// program by computing each command from its public description (the command list and data layouts of the "DSP2" page of the
/// Snes9x DSP team's chip documents, fullsnes "DSP2 Commands"; docs/cleanroom/SNESCHIPS.md). Transfers are bytes through DR:
/// a command byte, its parameters, then its results; SR always shows ready.
/// </summary>
public sealed class SnesDsp2 : SnesCoprocessor
{
    /// <summary>0 = waiting for a command byte, 1 = taking parameters, 2 = giving results.</summary>
    int _phase;
    int _command;
    /// <summary>The parameter bytes received so far and how many the command takes (known after its count byte or bytes).</summary>
    readonly byte[] _in = new byte[520];
    int _inCount, _inNeeded;
    readonly byte[] _out = new byte[256];
    int _outIndex, _outCount;
    /// <summary>The transparent colour (command 03).</summary>
    byte _transparent;
    byte _dr = 0x80;

    /// <inheritdoc/>
    public override void Reset()
    {
        _phase = 0; _command = 0; _inCount = _inNeeded = _outIndex = _outCount = 0; _dr = 0x80;
    }

    /// <summary>Diagnostics: called with every access of DR / SR (register, value, write) when set.</summary>
    [NesCore.NonState] public Action<int, byte, bool>? PortLog;

    /// <inheritdoc/>
    public override byte Read(int register, byte openBus)
    {
        byte v = ReadPort(register);
        PortLog?.Invoke(register, v, false);
        return v;
    }

    byte ReadPort(int register)
    {
        // SR, the upper byte: RQM (bit 7, always ready), DRC (bit 2, 8-bit transfers)
        if (register >= SnesDsp1.StatusRegister) return 0x84;
        if (_phase != 2) return _dr;
        byte v = _out[_outIndex++];
        if (_outIndex >= _outCount) { _phase = 0; _dr = 0x80; }
        return v;
    }

    /// <inheritdoc/>
    public override void Write(int register, byte value)
    {
        PortLog?.Invoke(register, value, true);
        if (register >= SnesDsp1.StatusRegister) return;
        if (_phase == 2) { _phase = 0; } // a write while results are pending starts over with a command (the game resynchronises with 0Fh)
        if (_phase == 0)
        {
            _command = value & 0x0F; // 10-FF mirror 00-0F
            _inCount = 0;
            _inNeeded = _command switch
            {
                0x01 => 32,
                0x03 => 1,
                0x05 or 0x06 or 0x0D => 1, // the count byte first; the rest follows from it
                0x07 or 0x08 => 4,
                0x09 => 4,
                _ => 0, // 0F (process command, used to resynchronise) and the unused numbers do nothing
            };
            if (_inNeeded > 0) _phase = 1;
            return;
        }
        _in[_inCount++] = value;
        if (_inCount == 1 && _command is 0x05) _inNeeded = 1 + 2 * value;
        else if (_inCount == 1 && _command is 0x06) _inNeeded = 1 + value;
        else if (_inCount == 2 && _command is 0x0D) _inNeeded = 2 + (_in[0] + 1) / 2;
        else if (_inCount == 1 && _command is 0x0D) _inNeeded = 2;
        if (_inCount >= _inNeeded) Execute();
    }

    void Execute()
    {
        _outCount = 0;
        switch (_command)
        {
            case 0x01: ToBitplanes(); break;
            case 0x03: _transparent = (byte)(_in[0] & 0x0F); break;
            case 0x05: Overlay(); break;
            case 0x06: Mirror(); break;
            case 0x07: Word16(Word(0) + Word(2)); break;
            case 0x08: Word16(Word(0) - Word(2)); break;
            case 0x09: Multiply(); break;
            case 0x0D: Scale(); break;
        }
        _outIndex = 0;
        _phase = _outCount > 0 ? 2 : 0;
        if (_phase == 0) _dr = 0x80;
    }

    int Word(int at) => (short)(_in[at] | _in[at + 1] << 8);

    void Word16(int v) { _out[0] = (byte)v; _out[1] = (byte)(v >> 8); _outCount = 2; }

    /// <summary>01: an 8x8 bitmap of 4-bit pixels (4 bytes a row, the high nibble the left pixel of its pair) into a Super NES
    /// 4-bit tile (planes 0 and 1 interleaved in the first 16 bytes, planes 2 and 3 in the next 16).</summary>
    void ToBitplanes()
    {
        for (int row = 0; row < 8; row++)
        {
            int p0 = 0, p1 = 0, p2 = 0, p3 = 0;
            for (int x = 0; x < 8; x++)
            {
                int b = _in[row * 4 + x / 2];
                int pixel = (x & 1) == 0 ? b >> 4 : b & 0x0F;
                p0 = p0 << 1 | (pixel & 1);
                p1 = p1 << 1 | (pixel >> 1 & 1);
                p2 = p2 << 1 | (pixel >> 2 & 1);
                p3 = p3 << 1 | (pixel >> 3 & 1);
            }
            _out[row * 2] = (byte)p0;
            _out[row * 2 + 1] = (byte)p1;
            _out[16 + row * 2] = (byte)p2;
            _out[16 + row * 2 + 1] = (byte)p3;
        }
        _outCount = 32;
    }

    /// <summary>05: n bytes of a background bitmap, then n bytes of the bitmap laid over it: where a pixel of the second has
    /// the transparent colour, the first's pixel shows.</summary>
    void Overlay()
    {
        int n = _in[0];
        for (int i = 0; i < n; i++)
        {
            int under = _in[1 + i], over = _in[1 + n + i];
            int lo = (over & 0x0F) == _transparent ? under & 0x0F : over & 0x0F;
            int hi = (over >> 4) == _transparent ? under & 0xF0 : over & 0xF0;
            _out[i] = (byte)(hi | lo);
        }
        _outCount = n;
    }

    /// <summary>06: n bytes of a bitmap row mirrored left to right (the bytes in reverse order, each byte's two pixels
    /// swapped).</summary>
    void Mirror()
    {
        int n = _in[0];
        for (int i = 0; i < n; i++)
        {
            int b = _in[n - i];
            _out[i] = (byte)(b >> 4 | b << 4);
        }
        _outCount = n;
    }

    /// <summary>09: a 16 x 16-bit signed product as a 32-bit result. The chip's own product of two 1.15 fractions is shifted
    /// left once; the description has each 16-bit half of it shifted back right on its own, the upper half without sign (the
    /// game's version 1.0 depends on that).</summary>
    void Multiply()
    {
        int doubled = Word(0) * Word(2) << 1;
        int low = ((short)doubled >> 1) & 0xFFFF;
        int high = ((doubled >>> 16) & 0xFFFF) >> 1;
        int product = high << 16 | low;
        for (int k = 0; k < 4; k++) _out[k] = (byte)(product >> (8 * k));
        _outCount = 4;
    }

    /// <summary>0D: a row of n pixels stretched or shrunk to m pixels, each output pixel taking the input pixel at the same
    /// fraction of the row.</summary>
    void Scale()
    {
        int n = _in[0], m = _in[1];
        int bytes = (m + 1) / 2;
        Array.Clear(_out, 0, Math.Max(bytes, 1));
        for (int j = 0; j < m && n > 0; j++)
        {
            int i = j * n / m;
            int b = _in[2 + i / 2];
            int pixel = (i & 1) == 0 ? b >> 4 : b & 0x0F;
            _out[j / 2] |= (byte)((j & 1) == 0 ? pixel << 4 : pixel);
        }
        _outCount = bytes;
    }
}
