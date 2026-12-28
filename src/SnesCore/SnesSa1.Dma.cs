namespace SnesCore;

// The SA-1's DMA (fullsnes "SA-1 DMA Transfers" and "Character Conversion", manual chapters 6 and 9): normal DMA between ROM,
// BW-RAM and I-RAM, character conversion type 1 (the console's DMA reads a packed bitmap in BW-RAM as bit-planed characters) and
// type 2 (the SA-1 CPU writes pixels to the bitmap register file and the chip writes characters to I-RAM).
//
// Time, coarse on purpose: a normal DMA copies its bytes at once when it starts and raises its completion IRQ when the transfer
// time is over (2 master clocks a byte from ROM to I-RAM, 4 for the others: manual table 1-9-3 / fullsnes); with DCNT's DMA
// priority bit the SA-1 CPU waits for that time. Character conversion works at the moment of each access.
public sealed partial class SnesSa1
{
    /// <summary>DCNT (2230h): bits 0-1 source (ROM, BW-RAM, I-RAM), 2 destination (I-RAM, BW-RAM), 4 conversion type (1 = type 1),
    /// 5 character conversion, 6 DMA priority, 7 enable.</summary>
    byte _dcnt;
    /// <summary>CDMA (2231h): bits 0-1 colour depth (8, 4, 2 bits), 2-4 the virtual VRAM's width in characters (1 shl n).</summary>
    byte _cdma;
    uint _sda, _dda;
    ushort _dtc;
    /// <summary>The master clock at which the running normal DMA ends (long.MaxValue: none running).</summary>
    long _dmaAt;
    /// <summary>The bitmap register file (2240h-224Fh): two rows of eight pixels.</summary>
    readonly byte[] _brf = new byte[16];
    /// <summary>Type 2: the character row being written (0-7) and the I-RAM buffer half (0-1) being filled.</summary>
    int _ccRow, _ccBuffer;
    /// <summary>Type 1 runs: the console's reads of BW-RAM return characters.</summary>
    bool _cc1Active;

    void ResetDma()
    {
        _dcnt = 0; _cdma = 0; _dmaAt = long.MaxValue;
        _ccRow = _ccBuffer = 0; _cc1Active = false;
    }

    /// <summary>Bits per pixel from CDMA: 0 = 8, 1 = 4, 2 = 2; 3 is reserved and taken as 2 (unverified).</summary>
    int Bpp => (_cdma & 3) switch { 0 => 8, 1 => 4, _ => 2 };

    void WriteDmaPort(int a, byte v)
    {
        switch (a)
        {
            case 0x2230:
                _dcnt = v;
                // a new setting starts a type 2 conversion from its first row and buffer (unverified: not stated)
                _ccRow = _ccBuffer = 0;
                break;
            case 0x2231:
                _cdma = (byte)(v & 0x1F);
                // bit 7 ends type 1 (fullsnes, manual 6.5 step 7)
                if ((v & 0x80) != 0) _cc1Active = false;
                break;
            case 0x2232: _sda = (_sda & 0xFFFF00) | v; break;
            case 0x2233: _sda = (_sda & 0xFF00FF) | (uint)v << 8; break;
            case 0x2234: _sda = (_sda & 0x00FFFF) | (uint)v << 16; break;
            case 0x2235: _dda = (_dda & 0xFFFF00) | v; break;
            case 0x2236:
                _dda = (_dda & 0xFF00FF) | (uint)v << 8;
                if ((_dcnt & 0x30) == 0x30) StartCharConversion1();
                else if ((_dcnt & 0xA4) == 0x80) StartDma(); // a normal DMA to I-RAM starts here
                break;
            case 0x2237:
                _dda = (_dda & 0x00FFFF) | (uint)v << 16;
                if ((_dcnt & 0xA4) == 0x84) StartDma(); // a normal DMA to BW-RAM starts here
                break;
            case 0x2238: _dtc = (ushort)((_dtc & 0xFF00) | v); break;
            case 0x2239: _dtc = (ushort)((_dtc & 0x00FF) | v << 8); break;
        }
    }

    /// <summary>A normal DMA of DTC bytes from SDA to DDA. The same device on both ends, or the reserved source, does nothing (the
    /// documents forbid them); DTC = 0 is reserved and moves nothing (unverified). SDA and DDA are not moved on (unverified).</summary>
    void StartDma()
    {
        int source = _dcnt & 3;
        bool toBwram = (_dcnt & 4) != 0;
        if (source == 3 || (source == 1 && toBwram) || (source == 2 && !toBwram) || _dtc == 0) return;
        int n = _dtc;
        for (int i = 0; i < n; i++)
        {
            byte v = source switch
            {
                0 => RomAt(_sda + (uint)i),
                1 => BwRead((int)(_sda & 0x3FFFF) + i, 0),
                _ => _iram[(int)(_sda + (uint)i) & 0x7FF],
            };
            if (toBwram)
            {
                if (_bwram.Length > 0) _bwram[((int)(_dda & 0x3FFFF) + i) & _bwramMask] = v;
            }
            else _iram[(int)(_dda + (uint)i) & 0x7FF] = v;
        }
        long start = _clock;
        long time = (long)n * (source == 0 && !toBwram ? CycleFast : CycleSlow);
        // DMA priority (valid only between BW-RAM and I-RAM, manual 9.2): the SA-1 CPU waits for the transfer
        if ((_dcnt & 0x40) != 0 && source != 0) _clock += time;
        _dmaAt = start + time;
        _eventAt = Math.Min(_timerAt, _dmaAt);
    }

    // ---------------------------------------------------------------- character conversion type 2

    /// <summary>BRF: each row of eight pixels (writing 2247h or 224Fh ends one) becomes one row of the character in the I-RAM
    /// buffer at DDA, the two buffer halves taken in turn after every eight rows (manual 6.6-6.7).</summary>
    void WriteBrf(int index, byte v)
    {
        _brf[index] = v;
        if ((index & 7) != 7 || (_dcnt & 0xB0) != 0xA0) return;
        int bpp = Bpp, half = index & 8, row = _ccRow & 7;
        int at = (int)_dda + (_ccBuffer & 1) * bpp * 8;
        for (int p = 0; p < bpp; p++)
        {
            int b = 0;
            for (int x = 0; x < 8; x++) b |= (_brf[half + x] >> p & 1) << (7 - x);
            _iram[(at + (p >> 1) * 16 + row * 2 + (p & 1)) & 0x7FF] = (byte)b;
        }
        _ccRow = (row + 1) & 7;
        if (_ccRow == 0) _ccBuffer ^= 1;
    }

    // ---------------------------------------------------------------- character conversion type 1

    /// <summary>The console wrote DDA with DCNT set for type 1: the first character is ready, which SFR bit 5 reports (and the
    /// console's IRQ when SIE enables it; manual 6.5 step 5).</summary>
    void StartCharConversion1()
    {
        _cc1Active = true;
        _sfrFlags |= 0x20;
    }

    /// <summary>A console read of BW-RAM while type 1 runs: byte <c>offset - SDA</c> of the character stream. Character c is the
    /// one at column c mod w, row c / w of the virtual VRAM (w = CDMA's width), whose pixels lie packed in BW-RAM from SDA, a
    /// row of w * 8 pixels after the other, the left pixel in the low bits. The byte is the SNES planar format (2 bytes per row
    /// for each pair of planes) and is also written to the I-RAM buffer at DDA, the two halves taken in turn. Reads below SDA
    /// see BW-RAM as it is.</summary>
    byte CharConversion1Read(int offset, byte openBus)
    {
        if (_bwram.Length == 0) return openBus;
        int i = offset - (int)(_sda & 0x3FFFF);
        if (i < 0) return BwRead(offset, openBus);
        int bpp = Bpp, charBytes = bpp * 8, width = 1 << Math.Min(_cdma >> 2 & 7, 5);
        int c = i / charBytes, j = i % charBytes;
        int column = c & (width - 1), charRow = c / width;
        int y = j >> 1 & 7, plane = (j >> 4) << 1 | (j & 1);
        int rowStart = (int)(_sda & 0x3FFFF) + (charRow * 8 + y) * width * bpp + column * bpp;
        int pixelMask = (1 << bpp) - 1, b = 0;
        for (int x = 0; x < 8; x++)
        {
            int bit = x * bpp;
            int pixel = _bwram[(rowStart + (bit >> 3)) & _bwramMask] >> (bit & 7) & pixelMask;
            b |= (pixel >> plane & 1) << (7 - x);
        }
        _iram[((int)_dda + (c & 1) * charBytes + j) & 0x7FF] = (byte)b;
        return (byte)b;
    }
}
