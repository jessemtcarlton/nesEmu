namespace PmCore;

// The LCD controller (LCD Controller; $20FE commands, $20FF data): an SED1565-like chip with 132x65 display RAM in 9 pages of
// 8 rows (a data byte is a column of 8 pixels, bit 0 on top), of which 96x64 are visible. Commands: column (low / high nibble),
// page, display start line, contrast (the next byte), segment direction (reverses the column addressing of later accesses),
// bias, all pixels on, inverse, display on / off, row scan direction, read-modify-write / end, reset, NOP. Reads and writes of
// data move the column on (reads not in read-modify-write mode).
//
// The picture: what the LCD shows at the end of each frame, averaged over the last 6 frames (the panel is slow; games make grey
// by flickering pixels at 1/2 or 1/3 of the frame rate), between a light and a dark greenish grey.
public sealed partial class Pm
{
    const int LcdColumns = 132, LcdPages = 9, HistoryFrames = 6;
    /// <summary>Colours of a pixel off and fully on (0xAARRGGBB).</summary>
    public const uint ColorOff = 0xFFB7C4A6, ColorOn = 0xFF262E26;

    readonly byte[] _gdram = new byte[LcdColumns * LcdPages];
    byte _lcdPage, _lcdColumn, _lcdStartLine, _lcdRmwColumn;
    /// <summary>Contrast (00h-3Fh) and the BIOS's default contrast.</summary>
    byte _lcdContrast, _defaultContrast = 0x1F;
    bool _lcdReverse, _lcdInvert, _lcdAllOn, _lcdOn, _lcdScanReverse, _lcdRmw, _lcdContrastNext, _lcdBias;

    /// <summary>The visible 96x64 bits of the last frames (768 bytes each, page layout), the newest at <see cref="_historyPos"/>.</summary>
    readonly byte[] _lcdHistory = new byte[HistoryFrames * Width * Height / 8];
    int _historyPos;

    /// <summary>The shades for 0..6 frames of 6 on.</summary>
    static readonly uint[] Shade = MakeShades();

    static uint[] MakeShades()
    {
        var s = new uint[HistoryFrames + 1];
        for (int i = 0; i <= HistoryFrames; i++)
        {
            uint Mix(int sh) => (uint)((((ColorOff >> sh) & 0xFF) * (HistoryFrames - i) + ((ColorOn >> sh) & 0xFF) * i) / HistoryFrames);
            s[i] = 0xFF000000 | Mix(16) << 16 | Mix(8) << 8 | Mix(0);
        }
        return s;
    }

    void ResetLcd()
    {
        Array.Clear(_gdram);
        Array.Clear(_lcdHistory);
        _historyPos = 0;
        _lcdPage = _lcdColumn = _lcdStartLine = _lcdRmwColumn = 0;
        _lcdContrast = _defaultContrast;
        _lcdReverse = _lcdInvert = _lcdAllOn = _lcdOn = _lcdScanReverse = _lcdRmw = _lcdContrastNext = _lcdBias = false;
    }

    void LcdCommand(byte v)
    {
        if (_lcdContrastNext)
        {
            _lcdContrastNext = false;
            _lcdContrast = (byte)(v & 0x3F);
            return;
        }
        switch (v)
        {
            case < 0x10: _lcdColumn = (byte)((_lcdColumn & 0xF0) | v); break;
            case < 0x18: _lcdColumn = (byte)((_lcdColumn & 0x0F) | (v & 7) << 4); break;
            case >= 0x40 and < 0x80: _lcdStartLine = (byte)(v & 0x3F); break;
            case 0x81: _lcdContrastNext = true; break;
            case 0xA0 or 0xA1: _lcdReverse = (v & 1) != 0; break;
            case 0xA2 or 0xA3: _lcdBias = (v & 1) != 0; break;
            case 0xA4 or 0xA5: _lcdAllOn = (v & 1) != 0; break;
            case 0xA6 or 0xA7: _lcdInvert = (v & 1) != 0; break;
            case 0xAE or 0xAF: _lcdOn = (v & 1) != 0; break;
            case >= 0xB0 and < 0xC0: _lcdPage = (byte)(v & 0x0F); break;
            case >= 0xC0 and < 0xD0: _lcdScanReverse = (v & 8) != 0; break;
            case 0xE0: _lcdRmw = true; _lcdRmwColumn = _lcdColumn; break;
            case 0xEE: _lcdRmw = false; _lcdColumn = _lcdRmwColumn; break;
            case 0xE2:
                _lcdColumn = 0; _lcdPage = 0; _lcdStartLine = 0; _lcdReverse = false; _lcdScanReverse = false;
                _lcdRmw = false; _lcdContrast = _defaultContrast;
                break;
        }
    }

    /// <summary>The display RAM index of the current page and column, or -1 outside it.</summary>
    int LcdIndex()
    {
        int col = _lcdReverse ? LcdColumns - 1 - _lcdColumn : _lcdColumn;
        if (_lcdPage >= LcdPages || (uint)col >= LcdColumns) return -1;
        return _lcdPage * LcdColumns + col;
    }

    void LcdWriteData(byte v)
    {
        if (_lcdContrastNext)
        {
            _lcdContrastNext = false;
            _lcdContrast = (byte)(v & 0x3F);
            return;
        }
        int i = LcdIndex();
        if (i >= 0) _gdram[i] = v;
        if (_lcdColumn < LcdColumns) _lcdColumn++;
    }

    byte LcdReadData(bool peek)
    {
        int i = LcdIndex();
        byte v = i >= 0 ? _gdram[i] : (byte)0;
        if (!peek && !_lcdRmw && _lcdColumn < LcdColumns) _lcdColumn++;
        return v;
    }

    byte LcdStatus() => (byte)((_lcdReverse ? 0x40 : 0) | (_lcdOn ? 0 : 0x20));

    /// <summary>Sets the LCD up as the BIOS leaves it: reset, contrast, display on.</summary>
    void InitLcd()
    {
        LcdCommand(0xE2);
        LcdCommand(0xA4);
        LcdCommand(0xA6);
        LcdCommand(0xC0);
        LcdCommand(0x40);
        _lcdContrast = _defaultContrast;
        _lcdOn = true;
    }

    /// <summary>The visible pixels now into the history, then the averaged picture into <see cref="FrameBuffer"/>.</summary>
    void ComposePicture()
    {
        const int frameBytes = Width * Height / 8;
        _historyPos = (_historyPos + 1) % HistoryFrames;
        var now = _lcdHistory.AsSpan(_historyPos * frameBytes, frameBytes);
        for (int y = 0; y < Height; y++)
        {
            int line = ((_lcdScanReverse ? Height - 1 - y : y) + _lcdStartLine) & 63;
            int src = (line >> 3) * LcdColumns;
            int bit = line & 7;
            int dst = (y >> 3) * Width;
            byte m = (byte)(1 << (y & 7));
            for (int x = 0; x < Width; x++)
            {
                bool on = _lcdOn && (_lcdAllOn || (((_gdram[src + x] >> bit) & 1) != 0) != _lcdInvert);
                if (on) now[dst + x] |= m; else now[dst + x] = (byte)(now[dst + x] & ~m);
            }
        }
        for (int y = 0; y < Height; y++)
        {
            int row = (y >> 3) * Width;
            byte m = (byte)(1 << (y & 7));
            for (int x = 0; x < Width; x++)
            {
                int n = 0;
                for (int f = 0; f < HistoryFrames; f++) if ((_lcdHistory[f * frameBytes + row + x] & m) != 0) n++;
                FrameBuffer[y * Width + x] = Shade[n];
            }
        }
    }
}
