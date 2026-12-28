namespace AtariCore;

/// <summary>
/// MARIA, the 7800's graphics chip, from the 7800 Software Guide and the public MARIA documents: the display list list (zones of
/// 1-16 lines, holey DMA, display list interrupts), display lists of 4- and 5-byte headers (direct and indirect / character
/// graphics, one- or two-byte characters), the six graphics modes (160A, 160B, 320A, 320B, 320C, 320D) chosen by the header's
/// write mode and CTRL's read mode, the 25 colour registers, kangaroo mode, colour kill and the DMA's cost in CPU time.
/// A line's graphics are built while DMA runs on the line before (the line buffer), as on the chip.
/// </summary>
public sealed partial class Maria
{
    public const int Width = 320;

    public byte Backgrnd, Ctrl, Dpph, Dppl, Charbase, Offset;
    /// <summary>The colour registers: palette p's colour c (1-3) at [p * 4 + c]; [0] is unused (BACKGRND).</summary>
    public readonly byte[] Colour = new byte[32];

    // the walk through the display list list
    public int DllAddress, DlAddress, ZoneOffset;
    public bool ZoneH16, ZoneH8, ZoneDli;
    /// <summary>The CPU's NMI request (a display list interrupt).</summary>
    public bool Nmi;
    /// <summary>The line being built (palette * 4 + colour, 0 = transparent), shown on the next line.</summary>
    public readonly byte[] Buffer = new byte[Width];

    [NesCore.NonState] Func<int, byte> _read = _ => 0;

    public void Attach(Func<int, byte> read) => _read = read;

    public void PowerOn()
    {
        Backgrnd = Ctrl = Dpph = Dppl = Charbase = Offset = 0;
        Array.Clear(Colour);
        DllAddress = DlAddress = ZoneOffset = 0;
        ZoneH16 = ZoneH8 = ZoneDli = false;
        Nmi = false;
        Array.Clear(Buffer);
    }

    public bool DmaOn => (Ctrl & 0x60) == 0x40;
    bool Kangaroo => (Ctrl & 0x04) != 0;
    int ReadMode => Ctrl & 3;
    bool WideChars => (Ctrl & 0x10) != 0;

    public void Write(int reg, byte v)
    {
        reg &= 0x1F;
        switch (reg)
        {
            case 0x00: Backgrnd = v; break;
            case 0x0C: Dpph = v; break;
            case 0x10: Dppl = v; break;
            case 0x14: Charbase = v; break;
            case 0x18: Offset = v; break;
            case 0x1C: Ctrl = v; break;
            case 0x04: case 0x08: break; // WSYNC and MSTAT: the machine handles WSYNC; MSTAT is read-only
            default:
                if ((reg & 3) != 0) Colour[reg] = v; // 01h-03h P0, 05h-07h P1, ... 1Dh-1Fh P7
                break;
        }
    }

    /// <summary>At the start of a frame's DMA (the line before the first shown): the first zone's DLL entry.</summary>
    public void StartFrame()
    {
        DllAddress = Dpph << 8 | Dppl;
        FetchZone();
        if (ZoneDli) Nmi = true;
    }

    void FetchZone()
    {
        byte b0 = _read(DllAddress);
        DlAddress = _read(DllAddress + 1) << 8 | _read(DllAddress + 2);
        DllAddress = (DllAddress + 3) & 0xFFFF;
        ZoneOffset = b0 & 0x0F;
        ZoneH16 = (b0 & 0x40) != 0;
        ZoneH8 = (b0 & 0x20) != 0;
        ZoneDli = (b0 & 0x80) != 0;
    }

    /// <summary>Runs one line's DMA: builds the next line in <see cref="Buffer"/> from the current zone and returns the
    /// machine clocks the DMA took (the CPU is halted for them). At the zone's last line the next zone is fetched, and a
    /// display list interrupt is requested if it asks for one.</summary>
    public int RunLine()
    {
        Array.Clear(Buffer);
        if (_viewBuf != null) Array.Clear(_viewBuf);
        if (_owner != null) LayerLineStart();
        int clocks = 16; // start-up
        int dl = DlAddress;
        for (int guard = 0; guard < 64; guard++)
        {
            byte b0 = _read(dl), b1 = _read(dl + 1);
            if ((b1 & 0x5F) == 0) { clocks += 4; break; } // end of the display list
            int lo = b0, hi, pal, width, hpos;
            bool indirect = false, writeMode = false;
            if ((b1 & 0x1F) == 0)
            {
                // 5-byte header: lo, mode (write mode bit 7, indirect bit 5), hi, palette / width, position
                writeMode = (b1 & 0x80) != 0;
                indirect = (b1 & 0x20) != 0;
                hi = _read(dl + 2);
                byte pw = _read(dl + 3);
                pal = pw >> 5;
                width = 32 - (pw & 0x1F);
                hpos = _read(dl + 4);
                dl += 5;
                clocks += 10;
                _writeMode = writeMode;
            }
            else
            {
                pal = b1 >> 5;
                width = 32 - (b1 & 0x1F);
                hi = _read(dl + 2);
                hpos = _read(dl + 3);
                dl += 4;
                clocks += 8;
                writeMode = _writeMode;
            }
            _lKind = indirect ? 1 : 0;
            int x = hpos;
            if (!indirect)
            {
                int addr = ((hi + ZoneOffset) & 0xFF) << 8 | lo;
                for (int i = 0; i < width; i++)
                {
                    int a = (addr + i) & 0xFFFF;
                    clocks += 3;
                    if (Holey(a)) { x += BytePixels(writeMode); continue; }
                    x = Draw(_read(a), pal, writeMode, x);
                }
            }
            else
            {
                int chars = WideChars ? 2 : 1;
                for (int i = 0; i < width; i++)
                {
                    byte ch = _read((hi << 8 | lo) + i & 0xFFFF);
                    clocks += 3;
                    for (int k = 0; k < chars; k++)
                    {
                        int a = (((Charbase + ZoneOffset) & 0xFF) << 8 | ch) + k & 0xFFFF;
                        clocks += 3;
                        if (Holey(a)) { x += BytePixels(writeMode); continue; }
                        x = Draw(_read(a), pal, writeMode, x);
                    }
                }
            }
        }
        // the next line of the zone, or the next zone
        if (ZoneOffset == 0)
        {
            FetchZone();
            clocks += 24;
            if (ZoneDli) Nmi = true;
        }
        else ZoneOffset--;
        if (_owner != null) LayerLineEnd();
        return Math.Min(clocks, 420);
    }

    bool _writeMode;

    bool Holey(int a) => a >= 0x8000 && (ZoneH16 && (a & 0x1000) != 0 || ZoneH8 && (a & 0x0800) != 0);

    /// <summary>160-unit pixels a byte covers in a mode (for skipped bytes).</summary>
    int BytePixels(bool writeMode) => ReadMode switch
    {
        0 => writeMode ? 2 : 4,
        _ => 4,
    };

    /// <summary>Draws one graphics byte at 160-unit position <paramref name="x"/> (0-255, wrapping); returns the position after
    /// it.</summary>
    int Draw(byte d, int pal, bool writeMode, int x)
    {
        switch (ReadMode)
        {
            case 0 when !writeMode: // 160A: 4 pixels of 2 bits
                for (int p = 0; p < 4; p++) Put160(x + p, pal, d >> (6 - 2 * p) & 3);
                return x + 4;
            case 0: // 160B: 2 pixels, colour from bits 7-6 / 5-4, palette (header bit 2) | bits 3-2 / 1-0
                Put160Full(x, (pal & 4) | (d >> 2 & 3), d >> 6 & 3);
                Put160Full(x + 1, (pal & 4) | (d & 3), d >> 4 & 3);
                return x + 2;
            case 2 when !writeMode: // 320B: 4 pixels of 2 bits (bit 7 with bit 3, 6 with 2, ...)
                for (int p = 0; p < 4; p++) Put320(x * 2 + p, pal, (d >> (7 - p) & 1) << 1 | (d >> (3 - p) & 1));
                return x + 2;
            case 2: // 320D: 8 pixels of 1 bit, the palette's bit 1 / 0 as the low colour bit
                for (int p = 0; p < 8; p++) Put320(x * 2 + p, pal & 4, (d >> (7 - p) & 1) << 1 | (pal >> (1 - (p & 1)) & 1));
                return x + 4;
            case 3 when !writeMode: // 320A: 8 pixels of 1 bit in colour 2
                for (int p = 0; p < 8; p++) if ((d >> (7 - p) & 1) != 0) Put320(x * 2 + p, pal, 2); else if (Kangaroo) Put320(x * 2 + p, pal, 0);
                return x + 4;
            case 3: // 320C: 4 pixels on (bits 7-4) in colour 2, palette (header bit 2) | bits 3-2 for the first two, 1-0 for the others
                for (int p = 0; p < 4; p++)
                {
                    int pp = (pal & 4) | (p < 2 ? d >> 2 & 3 : d & 3);
                    if ((d >> (7 - p) & 1) != 0) Put320(x * 2 + p, pp, 2); else if (Kangaroo) Put320(x * 2 + p, pp, 0);
                }
                return x + 2;
            default: // read mode 1: undefined, drawn as 160A
                for (int p = 0; p < 4; p++) Put160(x + p, pal, d >> (6 - 2 * p) & 3);
                return x + 4;
        }
    }

    void Put160(int x, int pal, int c)
    {
        x &= 0xFF;
        if (x >= 160) return;
        if (c == 0 && !Kangaroo) return;
        byte v = c == 0 ? (byte)0 : (byte)(pal * 4 + c);
        Buffer[x * 2] = v; Buffer[x * 2 + 1] = v;
        if (_owner != null) Own(x * 2, 2, v);
        if (_viewBuf != null) ViewPut(x * 2, 2, v);
    }

    void Put160Full(int x, int pal, int c) => Put160(x, pal, c);

    void Put320(int x, int pal, int c)
    {
        x &= 0x1FF;
        if (x >= Width) return;
        if (c == 0 && !Kangaroo) return;
        Buffer[x] = c == 0 ? (byte)0 : (byte)(pal * 4 + c);
        if (_owner != null) Own(x, 1, Buffer[x]);
        if (_viewBuf != null) ViewPut(x, 1, Buffer[x]);
    }

    /// <summary>The colour byte of a line buffer entry.</summary>
    public byte ColourOf(byte entry) => entry == 0 ? Backgrnd : Colour[entry];

    public bool ColourKill => (Ctrl & 0x80) != 0;
}
