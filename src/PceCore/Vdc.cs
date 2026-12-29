using NesCore;

namespace PceCore;

/// <summary>
/// The HuC6270 video display controller: 64 KB of VRAM, a tiled background (32-128 x 32-64 characters), 64 sprites (16 per line,
/// 16x16 to 32x64), the sprite attribute table filled by DMA from VRAM, VRAM-to-VRAM DMA, and the raster-compare, vertical blank,
/// sprite overflow, sprite 0 collision and DMA interrupts. The console's VCE drives its sync: <see cref="Vsync"/> once a frame,
/// <see cref="BeginLine"/> once a line, <see cref="RenderLine"/> at the line's display start and <see cref="LineEvents"/> at the
/// end of its display (where the raster compare and vertical blank interrupts of the next line are raised).
/// Written from pcetech.txt and the archaicpixels HuC6270 page (docs/cleanroom/PCENGINE.md).
/// </summary>
public sealed partial class Vdc
{
    /// <summary>Status bits (port 0 reads).</summary>
    public const byte StatusCr = 0x01, StatusOr = 0x02, StatusRr = 0x04, StatusDs = 0x08, StatusDv = 0x10, StatusVd = 0x20;
    /// <summary>A pixel code: bits 0-3 colour, 4-7 palette, bit 8 sprite. <see cref="Overscan"/> marks the border colour.</summary>
    public const ushort Overscan = 0x8000, SpriteBit = 0x100;

    public readonly ushort[] Vram = new ushort[0x8000];
    public readonly ushort[] Sat = new ushort[256];
    /// <summary>The 20 registers (0-13h; 3 and 4 unused).</summary>
    public readonly ushort[] Regs = new ushort[0x20];
    public byte Status;
    byte _select;
    ushort _readBuffer, _writeLatch;
    /// <summary>The background line counter (BYR + lines since it was written or the display started).</summary>
    int _bgY;
    /// <summary>Lines since the last vertical sync, and the frame's vertical layout latched at sync.</summary>
    int _vLine, _dispStart, _dispEnd, _frameEnd;
    /// <summary>The raster counter of the current line (64 on the first display line).</summary>
    int _raster;
    /// <summary>Background and sprites off when the display started: BURST mode for the whole display (no VRAM fetches).</summary>
    bool _burst;
    bool _satbPending;
    int _dsDelay = -1;
    bool _vramDmaPending;

    // registers by name
    const int MAWR = 0, MARR = 1, VxR = 2, CR = 5, RCR = 6, BXR = 7, BYR = 8, MWR = 9, HSR = 10, HDR = 11, VPR = 12, VDW = 13, VCR = 14;
    const int DCR = 15, SOUR = 16, DESR = 17, LENR = 18, DVSSR = 19;

    // per-line sprite buffer (rebuilt each line; not state)
    [NonState] readonly int[] _sprX = new int[MaxUnits];
    [NonState] readonly ushort[] _sprPlane0 = new ushort[MaxUnits], _sprPlane1 = new ushort[MaxUnits], _sprPlane2 = new ushort[MaxUnits], _sprPlane3 = new ushort[MaxUnits];
    [NonState] readonly ushort[] _sprAttr = new ushort[MaxUnits];
    [NonState] readonly bool[] _sprIsZero = new bool[MaxUnits];
    /// <summary>16-dot sprite units a line can hold with <see cref="NoSpriteLimit"/>: 64 sprites of two units.</summary>
    const int MaxUnits = 128;
    /// <summary>How many of the line's units the chip itself has (the rest are the enhancement's).</summary>
    [NonState] int _hwUnits;

    /// <summary>Enhancement (a host setting, not console state): draw every sprite of a line, past the chip's 16 units. The
    /// overflow and sprite 0 collision flags still come from the chip's 16; only the picture changes.</summary>
    [NonState] public bool NoSpriteLimit;

    /// <summary>When set (the layer report is on), <see cref="RenderLine"/> writes per dot what the layers drew before this chip
    /// chose between them: <see cref="LayerBg"/> an opaque background pixel, <see cref="LayerSpriteFront"/> /
    /// <see cref="LayerSpriteBack"/> an opaque sprite pixel in front of / behind the background.</summary>
    [NonState] public byte[]? LayerCodes;

    /// <summary>The layer switches (a display choice, not state; set by <see cref="Pce"/>'s layer view): the view is not the
    /// console's picture; the background or the sprites left out; the layer drawn in front (0 background, 1 sprites, -1 the
    /// sprites' priority bit).</summary>
    [NonState] public bool ViewEdit, ViewHideBg, ViewHideSprites;
    /// <summary>See <see cref="ViewEdit"/>.</summary>
    [NonState] public int ViewOnTop = -1;
    /// <summary>Bits of <see cref="LayerCodes"/>.</summary>
    public const byte LayerBg = 1, LayerSpriteFront = 2, LayerSpriteBack = 4;

    /// <summary>The background is switched on (control register bit 7) and the frame is not in burst mode.</summary>
    public bool BackgroundOn => (Regs[CR] & 0x80) != 0 && !_burst;
    /// <summary>The sprites are switched on (control register bit 6) and the frame is not in burst mode.</summary>
    public bool SpritesOn => (Regs[CR] & 0x40) != 0 && !_burst;

    /// <summary>An interrupt condition is flagged (the CPU's IRQ1 line).</summary>
    public bool Irq => (Status & 0x3F) != 0;

    /// <summary>The line counter (Lua's emu.getState).</summary>
    public int Line => _vLine;

    /// <summary>The VDC is in its display period on this line (for the line renderer and DMA).</summary>
    public bool InDisplay => _vLine >= _dispStart && _vLine < _dispEnd;
    /// <summary>The display ends with this line (its vertical blank comes at this line's <see cref="LineEvents"/>).</summary>
    public bool LastDisplayLine => InDisplay && _vLine + 1 == _dispEnd;
    /// <summary>The background or the sprites are on (CR bits 6-7).</summary>
    public bool Shows => (Regs[CR] & 0xC0) != 0;

    /// <summary>Power on: registers cleared, a standard 256x224 layout so a game that never sets one still shows something.</summary>
    public void Reset()
    {
        Array.Clear(Regs);
        Status = 0; _select = 0; _readBuffer = 0; _writeLatch = 0; _bgY = 0; _vLine = 0; _raster = 64;
        _burst = false; _satbPending = false; _dsDelay = -1; _vramDmaPending = false; _rrLate = false;
        Regs[HSR] = 0x0202; Regs[HDR] = 0x041F; Regs[VPR] = 0x1702; Regs[VDW] = 0xDF; Regs[VCR] = 0x0C;
        LatchVertical();
    }

    /// <summary>Clears video memory (power on).</summary>
    public void ClearMemory()
    {
        Array.Clear(Vram);
        Array.Clear(Sat);
    }

    int Increment => (Regs[CR] >> 11 & 3) switch { 0 => 1, 1 => 32, 2 => 64, _ => 128 };

    // ---------------------------------------------------------------- CPU ports

    /// <summary>Reads port 0 (status; clears the flags), 1 (0), 2 / 3 (the VRAM read buffer).</summary>
    public byte ReadPort(int port)
    {
        switch (port & 3)
        {
            case 0:
                {
                    byte s = Status;
                    Status &= 0x40;
                    return s;
                }
            case 1: return 0;
            case 2: return (byte)_readBuffer;
            default:
                {
                    byte v = (byte)(_readBuffer >> 8);
                    if (_select == VxR)
                    {
                        Regs[MARR] = (ushort)(Regs[MARR] + Increment);
                        _readBuffer = ReadVram(Regs[MARR]);
                    }
                    return v;
                }
        }
    }

    /// <summary>Peeks a port without side effects (debuggers, RAM search's bus view).</summary>
    public byte PeekPort(int port) => (port & 3) switch { 0 => Status, 1 => 0, 2 => (byte)_readBuffer, _ => (byte)(_readBuffer >> 8) };

    ushort ReadVram(int a) => Vram[a & 0x7FFF]; // 128 KB addressable, 64 KB fitted: the upper half reads as the lower

    void WriteVram(int a, ushort v)
    {
        if (a < 0x8000) Vram[a] = v; // writes to the missing upper half are ignored (pcetech.txt)
    }

    /// <summary>Writes port 0 (register select), 2 (data low) or 3 (data high).</summary>
    public void WritePort(int port, byte v)
    {
        switch (port & 3)
        {
            case 0: _select = (byte)(v & 0x1F); break;
            case 1: break;
            case 2: WriteRegister(false, v); break;
            default: WriteRegister(true, v); break;
        }
    }

    void WriteRegister(bool high, byte v)
    {
        int r = _select;
        if (r == VxR)
        {
            if (!high) { _writeLatch = (ushort)((_writeLatch & 0xFF00) | v); return; }
            _writeLatch = (ushort)((_writeLatch & 0x00FF) | v << 8);
            WriteVram(Regs[MAWR], _writeLatch);
            Regs[MAWR] = (ushort)(Regs[MAWR] + Increment);
            return;
        }
        if (r > DVSSR || r == 3 || r == 4) return;
        ushort old = Regs[r];
        Regs[r] = high ? (ushort)((old & 0x00FF) | v << 8) : (ushort)((old & 0xFF00) | v);
        switch (r)
        {
            case MARR:
                if (high) _readBuffer = ReadVram(Regs[MARR]);
                break;
            case BYR:
                _bgY = Regs[BYR] & 0x1FF; // the next line shows BYR + 1 (archaicpixels)
                break;
            case LENR:
                if (high) { _vramDmaPending = true; if (!InDisplay || _burst) RunVramDma(); }
                break;
            case DVSSR:
                _satbPending = true;
                break;
        }
    }

    // ---------------------------------------------------------------- DMA

    void RunVramDma()
    {
        _vramDmaPending = false;
        int dcr = Regs[DCR];
        int sInc = (dcr & 4) != 0 ? -1 : 1, dInc = (dcr & 8) != 0 ? -1 : 1;
        ushort s = Regs[SOUR], d = Regs[DESR];
        int len = Regs[LENR];
        // LENR counts down to FFFFh: LENR + 1 words in all (pcetech.txt)
        for (int n = 0; n <= len; n++)
        {
            WriteVram(d, ReadVram(s));
            s = (ushort)(s + sInc); d = (ushort)(d + dInc);
        }
        Regs[SOUR] = s; Regs[DESR] = d; Regs[LENR] = 0xFFFF;
        if ((dcr & 2) != 0) Status |= StatusDv;
    }

    void RunSatbDma()
    {
        int a = Regs[DVSSR];
        for (int i = 0; i < 256; i++) Sat[i] = ReadVram(a + i);
        _dsDelay = 4; // the end interrupt comes four lines after the display ends (pcetech.txt)
    }

    // ---------------------------------------------------------------- timing

    void LatchVertical()
    {
        int vpr = Regs[VPR];
        int vsw = vpr & 0x1F, vds = vpr >> 8;
        _dispStart = (vsw + 1) + (vds + 2);
        _dispEnd = _dispStart + (Regs[VDW] & 0x1FF) + 1;
        _frameEnd = _dispEnd + (Regs[VCR] & 0xFF) + 3;
    }

    /// <summary>The VCE's vertical sync: a new VDC frame starts (the vertical registers are latched now).</summary>
    public void Vsync()
    {
        if (InDisplay) VblankStart(); // a display longer than the frame still ends at the sync (pcetech.txt: line 261)
        _vLine = -1;
        LatchVertical();
    }

    /// <summary>A new line begins (after <see cref="Vsync"/> for the first one).</summary>
    public void BeginLine()
    {
        if (_rrLate) { _rrLate = false; Status |= StatusRr; }
        _vLine++;
        if (_vLine >= _frameEnd) { _vLine = 0; LatchVertical(); } // VCR ran out before the sync: the VDC starts another frame
        if (_vLine == _dispStart)
        {
            _raster = 64;
            _burst = (Regs[CR] & 0xC0) == 0; // sampled as the display starts (archaicpixels: BURST mode)
        }
        else _raster = _raster >= 0x146 ? 0x40 : _raster + 1;
        if (_dsDelay >= 0 && --_dsDelay < 0 && (Regs[DCR] & 1) != 0) Status |= StatusDs;
    }

    /// <summary>A raster match for the first line after the display, raised as that line starts.</summary>
    bool _rrLate;

    /// <summary>The end of this line's display: raises the raster compare for the next line and, when the display ends with this
    /// line, the vertical blank (with the sprite table DMA). The compare matches the lines of the display and the first line
    /// after it, whose match comes a moment after the vertical blank's (at that line's start): games put RCR there or further
    /// to keep the raster interrupt quiet, and their handlers take a status with RR set for a raster line, so the two must not
    /// arrive together; lines further down the blank do not match (inferred from games, see docs/cleanroom/PCENGINE.md). When
    /// the display runs past the VCE's sync (<paramref name="syncNext"/>: the sync comes before the next line), the sync ends
    /// it with the vertical blank and the count the next line would have does not match: Snatcher parks RCR there after its
    /// opening wipe and needs a vertical blank of its own each frame (inferred from the game).</summary>
    public void LineEvents(bool syncNext = false)
    {
        int next = _vLine + 1;
        int rcNext = next == _dispStart ? 64 : (_raster >= 0x146 ? 0x40 : _raster + 1);
        if ((Regs[CR] & 4) != 0 && rcNext == (Regs[RCR] & 0x3FF) && !(syncNext && next < _dispEnd))
        {
            if (next >= _dispStart && next < _dispEnd) Status |= StatusRr;
            else if (next == _dispEnd) _rrLate = true;
        }
        if (next == _dispEnd) VblankStart();
    }

    void VblankStart()
    {
        if ((Regs[CR] & 8) != 0) Status |= StatusVd;
        if (_satbPending || (Regs[DCR] & 0x10) != 0) { _satbPending = false; RunSatbDma(); }
        if (_vramDmaPending) RunVramDma();
    }

    /// <summary>Horizontal layout in dots from the sync: where the display starts and how wide it is.</summary>
    public int DisplayStartDot => ((Regs[HSR] & 0x1F) + 1 + ((Regs[HSR] >> 8) & 0x7F) + 1) * 8;
    /// <summary>Width of the display in dots.</summary>
    public int DisplayWidth => ((Regs[HDR] & 0x7F) + 1) * 8;

    // ---------------------------------------------------------------- rendering

    /// <summary>
    /// Renders this line's pixel codes into <paramref name="codes"/>: <paramref name="width"/> dots from dot
    /// <paramref name="windowStart"/> after the sync. Outside the display: <see cref="Overscan"/>. Sets the overflow and
    /// collision flags as the line is drawn.
    /// </summary>
    public void RenderLine(Span<ushort> codes, int windowStart, int width)
    {
        var lc = LayerCodes;
        if (lc != null) Array.Clear(lc, 0, width);
        var hd = HdSrc; // Vdc.Hd.cs
        if (hd != null) Array.Fill(hd, -1, 0, width);
        if (!InDisplay)
        {
            codes[..width].Fill(Overscan);
            return;
        }
        int line = _vLine - _dispStart;
        _bgY = line == 0 ? Regs[BYR] & 0x1FF : (_bgY + 1) & 0x1FF;
        int start = DisplayStartDot, dispW = DisplayWidth;
        int cr = Regs[CR];
        if (_burst)
        {
            for (int i = 0; i < width; i++) codes[i] = Overscan;
            return;
        }
        bool bg = (cr & 0x80) != 0, spr = (cr & 0x40) != 0;
        int sprites = spr ? FetchSprites(line) : 0;
        // the layer switches (Pce.View.cs), for the picture only: the sprites are still fetched and still collide
        bool showSpr = true;
        int frontAttr = 0x80, frontForce = 0;
        if (ViewEdit)
        {
            bg &= !ViewHideBg;
            showSpr = !ViewHideSprites;
            if (ViewOnTop == 0) frontAttr = 0;
            else if (ViewOnTop == 1) frontForce = 0x80;
        }
        int mwr = Regs[MWR];
        int wMask = ((mwr >> 4 & 3) switch { 0 => 32, 1 => 64, _ => 128 }) - 1;
        int hMask = ((mwr & 0x40) != 0 ? 64 : 32) - 1;
        int wShift = (mwr >> 4 & 3) switch { 0 => 5, 1 => 6, _ => 7 };
        int y = _bgY;
        int row = (y >> 3) & hMask, fine = y & 7;
        int scrollX = Regs[BXR] & 0x3FF;
        bool cg = (mwr & 3) == 3;
        int cgPlanes = cg ? ((mwr & 0x80) != 0 ? 2 : 1) : 0; // dot width 3: two bitplanes only (pcetech.txt, MWR bit 7)
        int lastTile = -1;
        int p01 = 0, p23 = 0, pal = 0, hdTile = -1;
        for (int i = 0; i < width; i++)
        {
            int dot = windowStart + i - start;
            if ((uint)dot >= (uint)dispW) { codes[i] = Overscan; continue; }
            int bgPix = 0;
            if (bg)
            {
                int x = (scrollX + dot) & 0x3FF;
                int tile = (row << wShift) | ((x >> 3) & wMask);
                if (tile != lastTile)
                {
                    lastTile = tile;
                    ushort bat = ReadVram(tile);
                    pal = bat >> 12;
                    int addr = ((bat & 0xFFF) << 4) | fine;
                    p01 = cgPlanes == 2 ? 0 : ReadVram(addr);
                    p23 = cgPlanes == 1 ? 0 : ReadVram(addr + 8);
                    hdTile = cg ? -1 : (bat & 0xFFF) | pal << 12;
                }
                int b = 7 - (x & 7);
                int pix = (p01 >> b & 1) | (p01 >> (b + 8) & 1) << 1 | (p23 >> b & 1) << 2 | (p23 >> (b + 8) & 1) << 3;
                if (pix != 0)
                {
                    bgPix = pal << 4 | pix;
                    if (hd != null) { hd[i] = hdTile; HdOfs[i] = (byte)((x & 7) | fine << 3); }
                }
            }
            ushort outCode = (ushort)bgPix;
            if (lc != null && bgPix != 0) lc[i] = LayerBg;
            if (sprites > 0)
            {
                int sx = dot + 32;
                int found = -1, foundPix = 0;
                for (int s = 0; s < sprites; s++)
                {
                    int dx = sx - _sprX[s];
                    if ((uint)dx >= 16) continue;
                    int b = 15 - dx;
                    int pix = (_sprPlane0[s] >> b & 1) | (_sprPlane1[s] >> b & 1) << 1 | (_sprPlane2[s] >> b & 1) << 2 | (_sprPlane3[s] >> b & 1) << 3;
                    if (pix == 0) continue;
                    if (found < 0) { found = s; foundPix = pix; if (!_sprIsZero[s]) break; }
                    else
                    {
                        // sprite 0 over another opaque sprite pixel (one the chip has: units past its 16 never collide)
                        if ((cr & 1) != 0 && s < _hwUnits) Status |= StatusCr;
                        break;
                    }
                }
                if (found >= 0 && _sprIsZero[found] && (cr & 1) != 0 && (Status & StatusCr) == 0)
                {
                    // sprite 0 came first: look on for another opaque sprite under it
                    for (int s = found + 1; s < _hwUnits; s++)
                    {
                        int dx = sx - _sprX[s];
                        if ((uint)dx >= 16) continue;
                        int b = 15 - dx;
                        if (((_sprPlane0[s] | _sprPlane1[s] | _sprPlane2[s] | _sprPlane3[s]) >> b & 1) != 0) { Status |= StatusCr; break; }
                    }
                }
                if (found >= 0)
                {
                    int attr = _sprAttr[found];
                    bool front = ((attr & frontAttr) | frontForce) != 0;
                    if (showSpr && (front || bgPix == 0))
                    {
                        outCode = (ushort)(SpriteBit | (attr & 0xF) << 4 | foundPix);
                        if (hd != null)
                        {
                            if (_sprCg) hd[i] = -1;
                            else HdSpritePixel(i, found, sx - _sprX[found]);
                        }
                    }
                    if (lc != null) lc[i] |= front ? LayerSpriteFront : LayerSpriteBack;
                }
            }
            codes[i] = outCode;
        }
    }

    /// <summary>Finds the sprites on display line <paramref name="line"/> (up to 16 16-dot units, in table order) and fetches
    /// their pattern rows; returns how many units.</summary>
    int FetchSprites(int line)
    {
        int count = 0;
        int sy = line + 64;
        int mwr = Regs[MWR];
        bool cgMode = (mwr >> 2 & 3) >= 2; // sprite dot width 2 / 3: two planes per sprite chosen by its CG bit
        _sprCg = cgMode;
        _hwUnits = -1;
        for (int n = 0; n < 64; n++)
        {
            int baseIdx = n * 4;
            int y = Sat[baseIdx] & 0x3FF;
            int attr = Sat[baseIdx + 3];
            int cgy = (attr >> 12) & 3;
            int height = cgy == 0 ? 16 : cgy == 1 ? 32 : 64;
            int dy = sy - y;
            if ((uint)dy >= (uint)height) continue;
            bool wide = (attr & 0x100) != 0;
            int units = wide ? 2 : 1;
            if (_hwUnits < 0 && count + units > 16)
            {
                if ((Regs[CR] & 2) != 0) Status |= StatusOr;
                if (NoSpriteLimit) _hwUnits = 16; // the chip has 16 units (a wide sprite's left half fits): the rest are the enhancement's
                else if (count < 16) units = 1; // only the left half fits (pcetech.txt)
                else break;
            }
            int x = Sat[baseIdx + 1] & 0x3FF;
            int pattern = (Sat[baseIdx + 2] >> 1) & 0x3FF;
            bool cgBit = (Sat[baseIdx + 2] & 1) != 0;
            if (wide) pattern &= ~1;
            if (cgy == 1) pattern &= ~2;
            else if (cgy >= 2) pattern &= ~6;
            bool hflip = (attr & 0x800) != 0, vflip = (attr & 0x8000) != 0;
            if (vflip) dy = height - 1 - dy;
            int cellRow = dy >> 4, rowInCell = dy & 15;
            for (int u = 0; u < units; u++)
            {
                int cellCol = wide ? (hflip ? 1 - u : u) : 0;
                int cell = pattern + cellRow * 2 + cellCol;
                int addr = (cell << 6) + rowInCell;
                ushort a0 = ReadVram(addr), a1 = ReadVram(addr + 16), a2 = ReadVram(addr + 32), a3 = ReadVram(addr + 48);
                if (cgMode)
                {
                    if (cgBit) { a0 = a2; a1 = a3; }
                    a2 = a3 = 0;
                }
                if (hflip) { a0 = Reverse16(a0); a1 = Reverse16(a1); a2 = Reverse16(a2); a3 = Reverse16(a3); }
                _sprX[count] = x + u * 16;
                _sprPlane0[count] = a0; _sprPlane1[count] = a1; _sprPlane2[count] = a2; _sprPlane3[count] = a3;
                _sprAttr[count] = (ushort)attr;
                _sprIsZero[count] = n == 0;
                if (HdSrc != null) { _sprCell[count] = cell; _sprRow[count] = (byte)rowInCell; _sprHFlip[count] = hflip; _sprVFlip[count] = vflip; } // Vdc.Hd.cs
                count++;
            }
            if (NoSpriteLimit && _hwUnits < 0 && count == 16)
            {
                // the chip's buffer is exactly full: a further sprite would be an overflow, and is drawn with the enhancement
                _hwUnits = 16;
                for (int m = n + 1; m < 64; m++)
                {
                    int my = Sat[m * 4] & 0x3FF, mcgy = (Sat[m * 4 + 3] >> 12) & 3;
                    int mh = mcgy == 0 ? 16 : mcgy == 1 ? 32 : 64;
                    if ((uint)(sy - my) < (uint)mh) { if ((Regs[CR] & 2) != 0) Status |= StatusOr; break; }
                }
                continue;
            }
            if (count >= 16 && !NoSpriteLimit)
            {
                // a further sprite on this line is an overflow even if this one filled the buffer exactly
                for (int m = n + 1; m < 64; m++)
                {
                    int my = Sat[m * 4] & 0x3FF, mcgy = (Sat[m * 4 + 3] >> 12) & 3;
                    int mh = mcgy == 0 ? 16 : mcgy == 1 ? 32 : 64;
                    if ((uint)(sy - my) < (uint)mh) { if ((Regs[CR] & 2) != 0) Status |= StatusOr; break; }
                }
                break;
            }
        }
        if (_hwUnits < 0) _hwUnits = count;
        return count;
    }

    static ushort Reverse16(ushort v)
    {
        uint x = v;
        x = ((x >> 1) & 0x5555) | ((x & 0x5555) << 1);
        x = ((x >> 2) & 0x3333) | ((x & 0x3333) << 2);
        x = ((x >> 4) & 0x0F0F) | ((x & 0x0F0F) << 4);
        x = ((x >> 8) & 0x00FF) | ((x & 0x00FF) << 8);
        return (ushort)x;
    }

    /// <summary>Values a loaded state could carry that the VDC would index with or loop on.</summary>
    public bool IsConsistent() => Vram.Length == 0x8000 && Sat.Length == 256 && Regs.Length == 0x20 && _select < 0x20
        && _vLine >= -1 && _vLine < 0x400 && _dsDelay >= -1 && _dsDelay <= 4 && _raster >= 0 && _raster < 0x400;
}
