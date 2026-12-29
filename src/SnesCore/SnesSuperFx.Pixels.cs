namespace SnesCore;

/// <summary>
/// The Super FX's bitmap side (fullsnes "SNES Cart GSU-n Bitmap I/O Ports" and "Pixel-Cache"; SNES Development Manual book II,
/// chapter 8 "GSU Special Functions" and the PLOT, RPIX, COLOR, GETC and CMODE pages of chapter 9): the colour register (COLR)
/// and plot options (POR), the screen base and mode (SCBR, SCMR), and PLOT and RPIX, which write and read pixels of a bitmap
/// that is stored in game RAM as Super NES character data (2, 4 or 8 bit planes, the planes in pairs as the PPU reads a tile).
/// PLOT collects the pixels of one 8-pixel row of a character in the primary pixel cache; the row goes to RAM when all eight
/// are set or the next PLOT is in another row. The secondary cache is modelled by its RAM write's end time only: a row is
/// written to RAM at once, and a second row, a GSU load or store, or RAMB before that time waits for it.
/// </summary>
public sealed partial class SnesSuperFx
{
    byte _colr, _por, _scbr, _scmr;
    /// <summary>The primary pixel cache: the eight colours of the row at (<see cref="_pixX"/> AND F8h, <see cref="_pixY"/>), and
    /// which of them were plotted (bit 7 = the leftmost pixel, as in the planes' bytes).</summary>
    readonly byte[] _pix = new byte[8];
    byte _pixFlags;
    byte _pixX, _pixY;
    /// <summary>The GSU clock at which the last row's RAM write (the secondary cache's) has finished.</summary>
    long _pixBusyUntil;

    /// <summary>Bits per pixel from SCMR's MD0-1: 0 = 2, 1 = 4, 3 = 8 (2 is "reserved": 4 here, unverified).</summary>
    int Bpp => (_scmr & 3) switch { 0 => 2, 3 => 8, _ => 4 };

    /// <summary>The screen height mode (SCMR HT0 = bit 2, HT1 = bit 5): 0 = 128, 1 = 160, 2 = 192 lines, 3 = OBJ; POR bit 4 forces
    /// OBJ.</summary>
    int HeightMode => (_por & 0x10) != 0 ? 3 : (_scmr >> 2 & 1) | (_scmr >> 4 & 2);

    /// <summary>The colour register (COLR), for tests and the debugger.</summary>
    public byte ColorRegister => _colr;

    /// <summary>The plot option register (POR).</summary>
    public byte PlotOptions => _por;

    /// <summary>The clocks of a game RAM byte access by the pixel caches: the ROM read figure (3 at 10.7 MHz, 5 at 21.4 MHz),
    /// taken for RAM too. Inferred: PLOT's 48-clock worst case in the manual is 8 planes read and written at 3 clocks each.</summary>
    long RamByteClocks => (_clsr & 1) != 0 ? 5 : 3;

    /// <summary>COLOR / GETC: the new colour, through POR's high-nibble (bit 2: the high nibble replaces the low) and freeze-high
    /// (bit 3: only the low nibble of COLR changes) options.</summary>
    void SetColor(int value)
    {
        int v = value & 0xFF;
        if ((_por & 0x04) != 0) v = (v & 0xF0) | (v >> 4);
        _colr = (_por & 0x08) != 0 ? (byte)((_colr & 0xF0) | (v & 0x0F)) : (byte)v;
    }

    /// <summary>PLOT: the colour at (R1, R2) (their low bytes), then R1 + 1. With dither (POR bit 1, 2 and 4 bpp) the high nibble
    /// of COLR is used where bit 0 of X and Y differ (the CMODE page). Without POR bit 0 a colour 0 is not drawn; the test looks at
    /// the plotted colour's 2, 4 or 8 bits, and at the low 4 in 8 bpp with freeze-high (fullsnes "POR").</summary>
    void Plot()
    {
        int x = (byte)_r[1], y = (byte)_r[2];
        int bpp = Bpp;
        int c = _colr;
        if ((_por & 0x02) != 0 && bpp != 8 && ((x ^ y) & 1) != 0) c >>= 4;
        c &= (1 << bpp) - 1;
        int test = bpp == 8 && (_por & 0x08) != 0 ? c & 0x0F : c;
        if ((_por & 0x01) != 0 || test != 0)
        {
            if (_pixFlags != 0 && ((x & 0xF8) != _pixX || y != _pixY)) FlushPixels();
            _pixX = (byte)(x & 0xF8);
            _pixY = (byte)y;
            _pix[x & 7] = (byte)c;
            _pixFlags |= (byte)(0x80 >> (x & 7));
            if (_pixFlags == 0xFF) FlushPixels();
        }
        _r[1] = (ushort)(_r[1] + 1);
    }

    /// <summary>The primary cache's row goes to RAM (through the secondary cache: a write still running is waited for). A row
    /// with pixels missing is merged with the RAM's bytes, which costs a read of each plane too.</summary>
    void FlushPixels()
    {
        if (_pixFlags == 0) return;
        RamWait();
        int bpp = Bpp;
        long row = RowAddress(_pixX, _pixY);
        byte flags = _pixFlags;
        for (int p = 0; p < bpp; p++)
        {
            long a = row + (p >> 1) * 0x10 + (p & 1);
            int bits = 0;
            for (int i = 0; i < 8; i++) bits |= (_pix[i] >> p & 1) << (7 - i);
            if (flags != 0xFF) bits = (RamLinear(a) & ~flags) | (bits & flags);
            RamLinearWrite(a, (byte)bits);
        }
        _pixBusyUntil = _clock + bpp * (flags == 0xFF ? 1 : 2) * RamByteClocks;
        // the references stall the GSU for the row's write (8 PLOTs of a whole 4 bpp row 28 clocks: 8 + 4 x 5)
        if (Timing == SuperFxTiming.Emulators) _clock = _pixBusyUntil;
        _pixFlags = 0;
    }

    /// <summary>RPIX: both pixel caches go to RAM and are waited for, then the pixel at (R1, R2) is read from RAM (never from the
    /// cache, the manual's caution). S and Z from the 16-bit result, so S is always clear (unverified: fullsnes asks whether
    /// it ever is set).</summary>
    ushort ReadPixel()
    {
        FlushPixels();
        RamWait();
        int x = (byte)_r[1], y = (byte)_r[2];
        long row = RowAddress(x & 0xF8, y);
        int bit = 0x80 >> (x & 7), v = 0;
        for (int p = 0, bpp = Bpp; p < bpp; p++)
            if ((RamLinear(row + (p >> 1) * 0x10 + (p & 1)) & bit) != 0) v |= 1 << p;
        return (ushort)v;
    }

    /// <summary>The game RAM offset of the bitplane-0 byte of the row at (x, y): the character number from the height mode
    /// (columns of 10h, 14h or 18h characters, or the OBJ layout of four 128 x 128 quarters), times the character's size, plus
    /// SCBR x 400h and (Y AND 7) x 2 (fullsnes "Tile Number", manual 8.1.5).</summary>
    long RowAddress(int x, int y)
    {
        int tile = HeightMode switch
        {
            0 => (x >> 3) * 0x10 + (y >> 3),
            1 => (x >> 3) * 0x14 + (y >> 3),
            2 => (x >> 3) * 0x18 + (y >> 3),
            _ => (y >> 7) * 0x200 + (x >> 7) * 0x100 + (y >> 3 & 0x0F) * 0x10 + (x >> 3 & 0x0F),
        };
        return _scbr * 0x400L + tile * (Bpp * 8L) + (y & 7) * 2;
    }

    byte RamLinear(long a)
    {
        byte[]? ram = _ram;
        return ram is null || ram.Length == 0 ? (byte)0xFF : ram[a % ram.Length];
    }

    void RamLinearWrite(long a, byte value)
    {
        byte[]? ram = _ram;
        if (ram is null || ram.Length == 0) return;
        ram[a % ram.Length] = value;
    }
}
