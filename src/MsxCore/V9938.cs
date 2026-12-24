namespace MsxCore;

/// <summary>
/// The MSX2's video chip, the Yamaha V9938: 128 KB of VRAM, the TMS9918A's modes plus TEXT 2 (80 columns), GRAPHIC 3 (sprite
/// mode 2 over GRAPHIC 2) and the bitmap modes GRAPHIC 4-7 (SCREEN 5-8), the 512-colour palette, sprite mode 2, the line
/// interrupt, vertical scroll, 192 / 212 lines, interlace with alternate pages and the command engine. Sources: the MSX2
/// Technical Handbook's VDP chapter, the V9938 Technical Data Book and Grauw's measured command speeds (docs/cleanroom/MSX.md).
/// </summary>
/// <remarks>
/// Time is the machine's CPU cycles: <see cref="StartLine"/> draws the line whole as it starts (register writes during a line show
/// from the next one), the command engine runs up to the CPU's time on every port access and line start.
/// </remarks>
public sealed partial class V9938 : IMsxVdp
{
    public readonly byte[] VramData = new byte[0x20000];
    public readonly byte[] Regs = new byte[64];
    /// <summary>The palette: per colour 0RRR0BBB, 00000GGG as written.</summary>
    public readonly byte[] PaletteData = new byte[32];

    int _addr;
    bool _latch;
    byte _latchValue;
    byte _readBuffer;
    bool _palLatch;
    byte _palFirst;

    // status
    bool _f, _fh, _fifthFlag, _collision;
    int _fifth;
    long _fhAt;
    int _colX, _colY;
    bool _eoField;
    int _line;
    long _lineStart;
    bool _blinkOn;
    int _blinkTimer;

    /// <summary>The power-on default of R9's NT bit (the machine's 50 / 60 Hz).</summary>
    public bool Pal { get; set; }

    public byte[] Vram => VramData;
    public byte Register(int r) => Regs[r & 63];

    public void PowerOn()
    {
        Array.Clear(VramData);
        Array.Clear(PaletteData);
        Reset();
    }

    public void Reset()
    {
        Array.Clear(Regs);
        Regs[9] = (byte)(Pal ? 0x02 : 0);
        _addr = 0; _latch = false; _latchValue = 0; _readBuffer = 0; _palLatch = false; _palFirst = 0;
        _f = _fh = _fifthFlag = _collision = false;
        _fifth = 0; _fhAt = long.MaxValue; _colX = _colY = 0;
        _eoField = false; _line = 0;
        _blinkOn = false; _blinkTimer = 0;
        ResetCommand();
        UpdatePalette();
    }

    // ------------------------------------------------------------------ modes

    /// <summary>The mode bits M5 M4 M3 M2 M1 as one number (M1 = bit 0).</summary>
    int ModeBits => ((Regs[0] >> 1) & 0x07) << 2 | ((Regs[1] >> 3) & 1) << 1 | ((Regs[1] >> 4) & 1);

    enum ScreenMode { Text1, Text2, Multicolour, Graphic1, Graphic2, Graphic3, Graphic4, Graphic5, Graphic6, Graphic7, Unknown }

    ScreenMode Mode => ModeBits switch
    {
        0b00001 => ScreenMode.Text1,
        0b01001 => ScreenMode.Text2,
        0b00010 => ScreenMode.Multicolour,
        0b00000 => ScreenMode.Graphic1,
        0b00100 => ScreenMode.Graphic2,
        0b01000 => ScreenMode.Graphic3,
        0b01100 => ScreenMode.Graphic4,
        0b10000 => ScreenMode.Graphic5,
        0b10100 => ScreenMode.Graphic6,
        0b11100 => ScreenMode.Graphic7,
        _ => ScreenMode.Unknown,
    };

    /// <summary>GRAPHIC 6 and 7 interleave VRAM's two 64 KB banks byte by byte.</summary>
    bool Interleaved => Mode is ScreenMode.Graphic6 or ScreenMode.Graphic7;
    static int Interleave(int a) => ((a & 1) << 16) | ((a >> 1) & 0xFFFF);
    int CpuAddress(int a) => Interleaved ? Interleave(a) : a;

    /// <summary>The display is on (register 1 bit 6).</summary>
    public bool DisplayOn => (Regs[1] & 0x40) != 0;
    bool Tall => (Regs[9] & 0x80) != 0;
    public int ActiveLines => Tall ? 212 : 192;
    public int TotalLines => (Regs[9] & 0x02) != 0 ? 313 : 262;
    bool SpritesOff => (Regs[8] & 0x02) != 0;

    // ------------------------------------------------------------------ ports

    public byte ReadData(long now)
    {
        SyncCommand(now);
        _latch = false;
        byte v = _readBuffer;
        _readBuffer = VramData[CpuAddress(_addr)];
        Advance();
        return v;
    }

    public void WriteData(byte v, long now)
    {
        SyncCommand(now);
        _latch = false;
        VramData[CpuAddress(_addr)] = v;
        _readBuffer = v;
        Advance();
    }

    /// <summary>The 17-bit address counter: A13-A0 count, the carry goes into R14 (A16-A14; in every mode, unverified).</summary>
    void Advance()
    {
        _addr = (_addr + 1) & 0x1FFFF;
        if ((_addr & 0x3FFF) == 0) Regs[14] = (byte)((_addr >> 14) & 7);
    }

    public void WriteControl(byte v, long now)
    {
        if (!_latch)
        {
            _latchValue = v;
            _latch = true;
            return;
        }
        _latch = false;
        if ((v & 0x80) != 0)
        {
            WriteRegister(v & 0x3F, _latchValue, now);
            return;
        }
        _addr = (Regs[14] & 7) << 14 | (v & 0x3F) << 8 | _latchValue;
        if ((v & 0x40) == 0)
        {
            SyncCommand(now);
            _readBuffer = VramData[CpuAddress(_addr)];
            Advance();
        }
    }

    public void WritePalette(byte v, long now)
    {
        if (!_palLatch) { _palFirst = v; _palLatch = true; return; }
        _palLatch = false;
        int c = Regs[16] & 15;
        PaletteData[c * 2] = (byte)(_palFirst & 0x77);
        PaletteData[c * 2 + 1] = (byte)(v & 0x07);
        UpdateColour(c);
        Regs[16] = (byte)((c + 1) & 15);
    }

    public void WriteIndirect(byte v, long now)
    {
        int r = Regs[17] & 0x3F;
        if (r != 17) WriteRegister(r, v, now);
        if ((Regs[17] & 0x80) == 0) Regs[17] = (byte)((Regs[17] & 0xC0) | ((r + 1) & 0x3F));
    }

    void WriteRegister(int r, byte v, long now)
    {
        if (r >= 47) return;
        if (r >= 32) { SyncCommand(now); CommandRegister(r, v, now); return; }
        switch (r)
        {
            case 14: Regs[14] = (byte)(v & 7); _addr = (v & 7) << 14 | (_addr & 0x3FFF); return;
            case 16: _palLatch = false; break;
        }
        Regs[r] = v;
    }

    public byte ReadStatus(long now)
    {
        SyncCommand(now);
        _latch = false;
        int s = Regs[15] & 15;
        switch (s)
        {
            case 0:
                {
                    byte v = (byte)((_f ? 0x80 : 0) | (_fifthFlag ? 0x40 : 0) | (_collision ? 0x20 : 0) | (_fifth & 0x1F));
                    _f = _fifthFlag = _collision = false;
                    return v;
                }
            case 1:
                {
                    // FL, LPS (no light pen), ID 0 (V9938), FH
                    bool fh = _fh && now >= _fhAt;
                    if (fh) _fh = false;
                    return (byte)(fh ? 1 : 0);
                }
            case 2:
                {
                    int off = (int)(now - _lineStart);
                    bool hr = off >= HBlankStart || off < 0;
                    bool vr = _line >= ActiveLines;
                    return (byte)((_tr ? 0x80 : 0) | (vr ? 0x40 : 0) | (hr ? 0x20 : 0) | (_bd ? 0x10 : 0) | 0x0C | (_eoField ? 0x02 : 0) | (_ce ? 0x01 : 0));
                }
            case 3: return (byte)_colX;
            case 4: return (byte)(0xFE | (_colX >> 8) & 1);
            case 5: { byte v = (byte)_colY; _colX = _colY = 0; _collisionLatched = false; return v; }
            case 6: return (byte)(0xFC | (_colY >> 8) & 3);
            case 7:
                {
                    byte v = _s7;
                    if (_cmd == CmdLmcm && _tr) { _tr = false; _waiting = false; _cmdAt = Math.Max(_cmdAt, now << 4); }
                    return v;
                }
            case 8: return (byte)_bx;
            case 9: return (byte)(0xFE | (_bx >> 8) & 1);
            default: return 0xFF;
        }
    }

    // ------------------------------------------------------------------ time

    /// <summary>The CPU cycle in a line where the picture ends and the horizontal blank begins (HR, the line interrupt; the
    /// picture's 1024 of the line's 1368 VDP clocks after the left border, unverified).</summary>
    const int HBlankStart = 190;

    public bool Irq(long now) =>
        (_f && (Regs[1] & 0x20) != 0) || (_fh && now >= _fhAt && (Regs[0] & 0x10) != 0);

    public void StartLine(int line, long lineStart)
    {
        SyncCommand(lineStart);
        _line = line;
        _lineStart = lineStart;
        int active = ActiveLines;
        if (line == 0)
        {
            if ((Regs[9] & 0x0C) == 0x0C) _eoField = !_eoField; else _eoField = false;
            Blink();
            BeginFrame();
        }
        if (line == active) _f = true;
        // the line interrupt: on the line whose number counted from the scrolled top (R23) is R19 (unverified)
        if (((line + Regs[23]) & 0xFF) == Regs[19] && line < 256)
        {
            _fh = true;
            _fhAt = lineStart + HBlankStart;
        }
        if (line < active) RenderLine(line);
    }

    /// <summary>R13's blink: TEXT 2's blink colours (and the alternate pages), on and off times in sixths of a second (10 frames
    /// at 60 Hz).</summary>
    void Blink()
    {
        // high nibble: time in the normal colours; low: time in the blink colours (_blinkOn)
        int normal = Regs[13] >> 4, blink = Regs[13] & 15;
        if (blink == 0) { _blinkOn = false; return; }
        if (normal == 0) { _blinkOn = true; return; }
        if (--_blinkTimer > 0) return;
        _blinkOn = !_blinkOn;
        _blinkTimer = (_blinkOn ? blink : normal) * 10;
    }
}
