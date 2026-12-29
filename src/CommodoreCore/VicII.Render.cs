using NesCore;

namespace CommodoreCore;

/// <summary>
/// The picture: the graphics data sequencer (Bauer 3.7.3), the sprite data sequencers with priority and collisions (3.8),
/// the border unit (3.9) and the frame buffer.
/// </summary>
/// <remarks>
/// Positions are in Bauer's X coordinates, the sprite coordinate system ($18 is the left edge of the 40-column window). Cycle
/// N shows the 8 pixels from the X counter at the start of cycle N-1 to the one at the start of cycle N, with the registers as
/// they are after the CPU's access of cycle N-1. That puts the graphics fetched in cycle 16 at X $18 (Bauer's "Graph." line)
/// and makes the side border open exactly when CSEL is cleared in cycle 56, and stay shut when it is set in cycle 17, as
/// section 3.14.1 says.
/// </remarks>
public sealed partial class VicII
{
    // per cycle: the first X shown, how many pixels (8, or 0 in the 6567R8's held cycle), the pixel's place in the line,
    // whether a border comparison value falls in it
    [NonState] readonly int[] _xStart, _xLength, _pixelIndex;
    [NonState] readonly bool[] _borderCompare;
    [NonState] readonly int _fullX, _fullWidth, _fullTop, _fullHeight, _normalTop, _normalHeight;

    // the frame buffer window
    [NonState] VicIIBorder _border;
    [NonState] uint[] _frame = [];
    [NonState] int _frameWidth, _frameHeight, _windowIndex, _windowTop;
    [NonState] readonly byte[] _pixels = new byte[8];

    /// <summary>Skip writing pixels (run-ahead, rewind replay). Collisions, borders and everything else still run, so the
    /// emulation is the same.</summary>
    [NonState] public bool DiscardOutput;

    // the graphics fetch of this cycle and of the two before it (the sequencer loads one of them, delayed by XSCROLL)
    bool _gFetched, _g1Valid, _g2Valid;
    byte _gFetchData, _g1Data, _g2Data;
    ushort _gFetchColor, _g1Color, _g2Color;
    // the sequencer's shift register: the byte loaded, its c-data, how many pixels have left it (8 = empty)
    byte _gShift;
    ushort _gColor;
    int _gPos = 8;

    bool _mainBorder = true, _verticalBorder = true;

    // sprite data sequencers: which are shifting out, the 24 bits being shown, pixels shown so far
    byte _spriteRunning;
    readonly int[] _spriteOut = new int[8], _spritePixel = new int[8];

    /// <summary>The picture, 0xAARRGGBB, <see cref="FrameWidth"/> x <see cref="FrameHeight"/>; rows are raster lines from
    /// the top of the area <see cref="Border"/> selects.</summary>
    public uint[] FrameBuffer => _frame;
    /// <summary>Width of <see cref="FrameBuffer"/> in pixels.</summary>
    public int FrameWidth => _frameWidth;
    /// <summary>Height of <see cref="FrameBuffer"/> in lines.</summary>
    public int FrameHeight => _frameHeight;

    /// <summary>How much of the picture the frame buffer holds; setting it makes a new, black buffer.</summary>
    public VicIIBorder Border
    {
        get => _border;
        set
        {
            if (value == _border && _frame.Length != 0) return;
            _border = value;
            SetFrameWindow();
        }
    }

    void SetFrameWindow()
    {
        int x, top;
        switch (_border)
        {
            case VicIIBorder.Cropped:
                x = 0x18; top = 0x33; _frameWidth = 320; _frameHeight = 200;
                break;
            case VicIIBorder.Normal:
                x = (0x18 - 32 + _xWrap) % _xWrap; top = _normalTop; _frameWidth = 384; _frameHeight = _normalHeight;
                break;
            default:
                x = _fullX; top = _fullTop; _frameWidth = _fullWidth; _frameHeight = _fullHeight;
                break;
        }
        _windowIndex = (x - _xStart[1] + _xWrap) % _xWrap;
        _windowX = x;
        _windowTop = top;
        _frame = new uint[_frameWidth * _frameHeight];
        Array.Fill(_frame, Palette[0]);
    }

    void ResetRender()
    {
        _gFetched = _g1Valid = _g2Valid = false;
        _gFetchData = _g1Data = _g2Data = _gShift = 0;
        _gFetchColor = _g1Color = _g2Color = _gColor = 0;
        _gPos = 8;
        _mainBorder = _verticalBorder = true;
        _spriteRunning = 0;
        Array.Clear(_spriteOut); Array.Clear(_spritePixel);
    }

    void Render()
    {
        int c = _cycle;
        _g2Valid = _g1Valid; _g2Data = _g1Data; _g2Color = _g1Color;
        _g1Valid = _gFetched; _g1Data = _gFetchData; _g1Color = _gFetchColor;
        int len = _xLength[c];
        if (len == 0) return;

        // every cycle starts at an X of 4 mod 8 and the window at 0 mod 8, so XSCROLL 0-3 loads the byte fetched one cycle
        // ago in this cycle's second half, XSCROLL 4-7 the byte fetched two cycles ago in its first half
        int xscroll = _ctrl2 & 7;
        int loadAt = (xscroll + 4) & 7;
        bool load;
        byte loadData;
        ushort loadColor;
        if (xscroll < 4) { load = _g1Valid; loadData = _g1Data; loadColor = _g1Color; }
        else { load = _g2Valid; loadData = _g2Data; loadColor = _g2Color; }

        int x0 = _xStart[c];
        int active = _spriteRunning;
        int waiting = _spriteArmed & ~active;
        for (int n = 0; waiting != 0; n++, waiting >>= 1)
        {
            if ((waiting & 1) == 0) continue;
            int d = _spriteX[n] - x0;
            if (d < 0) d += _xWrap;
            if (d < len && _spriteX[n] < _xWrap) active |= 1 << n;
        }

        // nothing in these 8 pixels can collide or move a border flip-flop: only the shift register needs to advance
        if (active == 0 && !_borderCompare[c] && (_mainBorder || DiscardOutput))
        {
            if (load) { _gShift = loadData; _gColor = loadColor; _gPos = 8 - loadAt; }
            else _gPos = 8;
            if (!DiscardOutput) FillPixels(c, _colors[0]);
            return;
        }

        int mode = ((_ctrl1 & 0x60) | (_ctrl2 & 0x10)) >> 4; // ECM, BMM, MCM
        bool wide = (_ctrl2 & 0x08) != 0, tall = (_ctrl1 & 0x08) != 0, den = (_ctrl1 & 0x10) != 0;
        int left = wide ? 0x18 : 0x1F, right = wide ? 0x158 : 0x14F;
        int top = tall ? 0x33 : 0x37, bottom = tall ? 0xFB : 0xF7;
        bool track = Layers != null, view = _viewEdit;
        byte[] colors = _colors;
        for (int k = 0; k < 8; k++)
        {
            if (k == loadAt && load) { _gShift = loadData; _gColor = loadColor; _gPos = 0; }
            int x = x0 + k;
            if (x >= _xWrap) x -= _xWrap;
            if (x == right) _mainBorder = true;
            else if (x == left)
            {
                if (_raster == bottom) _verticalBorder = true;
                else if (_raster == top && den) _verticalBorder = false;
                if (!_verticalBorder) _mainBorder = false;
            }

            int color;
            bool fg = false;
            if (_verticalBorder) color = colors[1];
            else if (_gPos >= 8) color = mode >= 5 ? 0 : colors[1];
            else
            {
                int pos = _gPos, cd = _gColor;
                int bit = (_gShift >> (7 - pos)) & 1;
                int pair = (_gShift >> (6 - (pos & 6))) & 3;
                switch (mode)
                {
                    case 0: // standard text
                        fg = bit != 0;
                        color = fg ? (cd >> 8) & 15 : colors[1];
                        break;
                    case 1: // multicolour text: colour bit 3 picks multicolour per character
                        if ((cd & 0x800) != 0)
                        {
                            fg = pair >= 2;
                            color = pair switch { 0 => colors[1], 1 => colors[2], 2 => colors[3], _ => (cd >> 8) & 7 };
                        }
                        else
                        {
                            fg = bit != 0;
                            color = fg ? (cd >> 8) & 7 : colors[1];
                        }
                        break;
                    case 2: // standard bitmap
                        fg = bit != 0;
                        color = fg ? (cd >> 4) & 15 : cd & 15;
                        break;
                    case 3: // multicolour bitmap
                        fg = pair >= 2;
                        color = pair switch { 0 => colors[1], 1 => (cd >> 4) & 15, 2 => cd & 15, _ => (cd >> 8) & 15 };
                        break;
                    case 4: // extended background colour text
                        fg = bit != 0;
                        color = fg ? (cd >> 8) & 15 : colors[1 + ((cd >> 6) & 3)];
                        break;
                    case 5: // the invalid modes are black but still have foreground pixels for collisions
                        fg = (cd & 0x800) != 0 ? pair >= 2 : bit != 0;
                        color = 0;
                        break;
                    case 6:
                        fg = bit != 0;
                        color = 0;
                        break;
                    default:
                        fg = pair >= 2;
                        color = 0;
                        break;
                }
            }
            if (_gPos < 8) _gPos++;

            int lHits = 0, vSprite = -1; bool lBehind = false;
            if (active != 0)
            {
                int spriteColor = -1, hits = 0;
                bool behind = false;
                for (int n = 0, m = active; m != 0; n++, m >>= 1)
                {
                    if ((m & 1) == 0) continue;
                    int b = 1 << n;
                    if ((_spriteRunning & b) == 0)
                    {
                        // rule 6: shifting starts where the beam's X equals the sprite's
                        if (x != _spriteX[n] || (_spriteArmed & b) == 0) continue;
                        _spriteArmed &= (byte)~b;
                        _spriteRunning |= (byte)b;
                        _spriteOut[n] = _spriteData[n];
                        _spritePixel[n] = 0;
                    }
                    int p = _spritePixel[n]++;
                    bool expand = (_spriteXExpand & b) != 0;
                    int idx = expand ? p >> 1 : p;
                    if (p + 1 >= (expand ? 48 : 24)) _spriteRunning &= (byte)~b;
                    int v, sc;
                    if ((_spriteMulticolor & b) != 0)
                    {
                        v = (_spriteOut[n] >> (22 - (idx & ~1))) & 3;
                        sc = v == 1 ? colors[5] : v == 2 ? colors[7 + n] : colors[6];
                    }
                    else
                    {
                        v = (_spriteOut[n] >> (23 - idx)) & 1;
                        sc = colors[7 + n];
                    }
                    if (v == 0) continue;
                    hits |= b;
                    if (spriteColor < 0) { spriteColor = sc; behind = (_spritePriority & b) != 0; }
                }
                if (hits != 0)
                {
                    // only the first collision after the register was read raises an interrupt (Bauer 3.12)
                    if ((hits & (hits - 1)) != 0)
                    {
                        if (_spriteCollision == 0) _irqLatch |= 0x04;
                        _spriteCollision |= (byte)hits;
                    }
                    if (fg)
                    {
                        if (_dataCollision == 0) _irqLatch |= 0x02;
                        _dataCollision |= (byte)hits;
                    }
                    if (view) { vSprite = spriteColor; lBehind = behind; }
                    else if (!(behind && fg)) color = spriteColor;
                    if (track) { lHits = hits; lBehind = behind; }
                }
            }

            if (view) color = ViewPixel(color, vSprite, lBehind, fg); // the layer switches (VicII.View.cs): picture only
            if (_mainBorder) color = colors[0];
            _pixels[k] = (byte)color;
            if (track) LayerPixel(fg, lHits, lBehind, mode);
        }
        if (!DiscardOutput) WritePixels(c);
    }

    int RowOffset()
    {
        int row = _line - _windowTop;
        if (row < 0) row += _linesPerFrame;
        return row < _frameHeight ? row * _frameWidth : -1;
    }

    void WritePixels(int cycle)
    {
        int row = RowOffset();
        if (row < 0) return;
        int col = _pixelIndex[cycle] - _windowIndex;
        if (col <= -8 || col >= _frameWidth) return;
        for (int k = 0; k < 8; k++)
        {
            int x = col + k;
            if ((uint)x < (uint)_frameWidth) _frame[row + x] = Palette[_pixels[k]];
        }
    }

    void FillPixels(int cycle, int color)
    {
        int row = RowOffset();
        if (row < 0) return;
        int col = _pixelIndex[cycle] - _windowIndex;
        if (col <= -8 || col >= _frameWidth) return;
        uint argb = Palette[color];
        for (int k = 0; k < 8; k++)
        {
            int x = col + k;
            if ((uint)x < (uint)_frameWidth) _frame[row + x] = argb;
        }
    }
}
