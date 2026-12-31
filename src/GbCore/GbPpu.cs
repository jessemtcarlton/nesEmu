using NesCore;

namespace GbCore;

/// <summary>
/// The picture processing unit (Pan Docs "Rendering", "Pixel FIFO", "LCD Status Registers"; TCAGBD chapter 8), run one dot at
/// a time. A line is 456 dots: OAM scan (80 dots, one object every 2 dots), then the pixel transfer, whose length comes out
/// of the background fetcher and the pixel FIFO (fine scroll, window restart and object fetches stall it), then HBlank. Lines
/// 144-153 are VBlank.
/// Dot 0 of a line here is the start of OAM scan. On DMG hardware LY (and the LY=LYC comparison and the mode 2 interrupt) change
/// 4 dots before that (TCAGBD 8.9: "LY to compare LYC" tables), on CGB in CGB mode at dot 0.
/// </summary>
public sealed partial class GbPpu
{
    public const int Width = 160, Height = 144;
    public const int DotsPerLine = 456, Lines = 154;

    readonly GameBoy _gb;

    /// <summary>Video RAM, two 8 KiB banks (bank 1 only on CGB).</summary>
    public readonly byte[] Vram = new byte[0x4000];
    /// <summary>Object attribute memory, 40 entries of 4 bytes.</summary>
    public readonly byte[] Oam = new byte[0xA0];
    /// <summary>CGB colour RAM: 8 palettes of 4 RGB555 colours, little-endian (Pan Docs "LCD Color Palettes").</summary>
    public readonly byte[] BgPalette = new byte[64], ObjPalette = new byte[64];
    /// <summary>The finished picture, ARGB32 (0xFFRRGGBB), row-major 160x144 (the same format as the NES PPU's frame buffer).</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[Width * Height];
    /// <summary>The picture being drawn (copied to <see cref="FrameBuffer"/> at VBlank, so a host never sees a half frame).</summary>
    [NonState] readonly uint[] _back = new uint[Width * Height];

    public byte Lcdc, Scy, Scx, Lyc, Bgp, Obp0, Obp1, Wy, Wx;
    /// <summary>STAT bits 3-6 (interrupt selects).</summary>
    public byte StatSelect;
    /// <summary>VRAM bank select (VBK bit 0, CGB mode).</summary>
    public byte Vbk;
    /// <summary>BGPI / OBPI (CGB palette index with auto-increment bit 7).</summary>
    public byte Bcps, Ocps;
    /// <summary>OPRI bit 0: 1 = DMG-style object priority (by X), set by the CGB boot ROM for DMG games.</summary>
    public byte Opri;

    /// <summary>Line being processed (0-153) and dot within it (0-455).</summary>
    int _line, _dot;
    /// <summary>The LY register as the CPU reads it.</summary>
    byte _ly;
    /// <summary>The value LYC is compared with, or -1 while the comparison is off (TCAGBD 8.9 "-").</summary>
    int _cmpLy;
    /// <summary>Mode reported in STAT bits 0-1.</summary>
    byte _statMode;
    /// <summary>The combined STAT interrupt line (Pan Docs "STAT blocking": only a rising edge requests the interrupt).</summary>
    bool _statLine;
    /// <summary>The LY=LYC flag (STAT bit 2). It is only updated while the LCD is on: switching the LCD off freezes it, and
    /// the STAT line with it (Mooneye stat_lyc_onoff).</summary>
    bool _lycEqual;
    /// <summary>The first line after the LCD is switched on: no OAM scan, STAT reads mode 0 until the transfer (Mooneye lcdon_timing).</summary>
    bool _firstLine;
    /// <summary>The first frame after the LCD is switched on is not shown (Pan Docs "LCDC.7").</summary>
    bool _blankFrame;
    /// <summary>A complete frame went to <see cref="FrameBuffer"/> (set at VBlank, cleared by the console).</summary>
    [NonState] public bool FrameReady;

    // ---------------------------------------------------------------- OAM scan
    /// <summary>OAM indices of the objects selected on this line (up to 10), in OAM order.</summary>
    readonly byte[] _objIndex = new byte[10];
    readonly byte[] _objX = new byte[10];
    readonly byte[] _objY = new byte[10];
    int _objCount;
    /// <summary>Which selected objects were fetched already (bit per slot).</summary>
    int _objDone;

    // ---------------------------------------------------------------- pixel transfer
    bool _inTransfer;
    /// <summary>Background FIFO: colour (bits 0-1), CGB palette (bits 2-4), CGB BG-priority (bit 7); a ring of 8.</summary>
    readonly byte[] _bgFifo = new byte[8];
    int _bgCount, _bgHead;
    /// <summary>Object FIFO, aligned with the BG FIFO's head: colour (bits 0-1), palette (bits 2-4, DMG palette in bit 4),
    /// priority bit (bit 7); OAM index in <see cref="_objFifoIndex"/>.</summary>
    readonly byte[] _objFifo = new byte[8];
    readonly byte[] _objFifoIndex = new byte[8];
    int _objHead;
    /// <summary>Fetcher step: 0-1 tile number, 2-3 low byte, 4-5 high byte, 6+ waiting to push.</summary>
    int _fetchStep;
    /// <summary>Dummy first fetch of the line still running (its 6 dots are part of the 12-dot start penalty).</summary>
    int _warmup;
    int _fetchTileX;
    byte _fetchTile, _fetchAttr, _fetchLo, _fetchHi;
    /// <summary>Pixels still to drop from the FIFO (SCX fine scroll at the start, the hidden part of a window at WX &lt; 7).</summary>
    int _discard;
    /// <summary>Object X coordinate (screen x + 8) of the pixel at the FIFO head.</summary>
    int _cx;
    /// <summary>Next screen pixel to output.</summary>
    int _x;
    /// <summary>Dots the pixel output is stalled for an object fetch.</summary>
    int _stall;
    int _stallObj = -1;
    bool _inWindow, _wyMatched;
    /// <summary>Window line counter: the window row of the next line that shows the window.</summary>
    int _winLine;
    int _winRow;

    public GbPpu(GameBoy gb) { _gb = gb; }

    public bool LcdOn => (Lcdc & 0x80) != 0;
    public int Line => _line;
    public int Dot => _dot;
    public byte Ly => _ly;
    /// <summary>Mode as STAT reports it (0 while the LCD is off).</summary>
    public byte Mode => LcdOn ? _statMode : (byte)0;

    /// <summary>Power on: LCD off, registers cleared.</summary>
    public void Reset()
    {
        Array.Clear(Vram); Array.Clear(Oam);
        Lcdc = Scy = Scx = Lyc = Bgp = Obp0 = Obp1 = Wy = Wx = StatSelect = Vbk = Bcps = Ocps = Opri = 0;
        for (int i = 0; i < 64; i++) { BgPalette[i] = 0xFF; ObjPalette[i] = 0xFF; }
        _line = _dot = 0; _ly = 0; _cmpLy = 0; _statMode = 0; _statLine = false; _lycEqual = false;
        _firstLine = false; _blankFrame = false; _inTransfer = false;
        _winLine = 0; _wyMatched = false; _objCount = 0; _exCount = 0;
        // the rest of the line machinery, so a power cycle starts exactly like a fresh console
        _objDone = 0; _bgCount = _bgHead = _objHead = 0; _fetchStep = _warmup = _fetchTileX = 0;
        _fetchTile = _fetchAttr = _fetchLo = _fetchHi = 0; _discard = _cx = _x = _stall = 0; _stallObj = -1;
        _inWindow = false; _winRow = 0; _lastObjTile = 0; _fetchRow = 0;
        _lcdHead = _lcdCount = 0; _histPos = 0; FillHistory();
        Array.Clear(_objIndex); Array.Clear(_objX); Array.Clear(_objY); Array.Clear(_bgFifo); Array.Clear(_objFifo); Array.Clear(_objFifoIndex);
        Array.Clear(_lcdBg); Array.Clear(_lcdOb); Array.Clear(_lcdX); Array.Clear(_lcdDue);
        Array.Fill(_back, White);
        Array.Fill(FrameBuffer, White);
    }

    // ---------------------------------------------------------------- clock

    /// <summary>Runs <paramref name="dots"/> dots (4 per M-cycle at normal speed, 2 at double speed).</summary>
    public void Step(int dots)
    {
        if (!LcdOn) return;
        for (int i = 0; i < dots; i++) DotStep();
    }

    void DotStep()
    {
        if (++_dot == DotsPerLine)
        {
            _dot = 0;
            _line = _line == Lines - 1 ? 0 : _line + 1;
            StartLine();
        }
        int d = _dot;
        if (_line < Height)
        {
            RecordHistory();
            if (d < 80)
            {
                if (!_firstLine && (d & 1) == 1) ScanObject(d >> 1);
            }
            else if (d == 80) StartTransfer();
            if (_lcdCount > 0) LcdDot();
            if (_inTransfer) TransferDot();
        }
        else if (_line == Lines - 1) Line153(d);
        if (d == DotsPerLine - 4) LateLineEvents();
        UpdateStatLine();
    }

    /// <summary>Dot 0 of a line.</summary>
    void StartLine()
    {
        _firstLine = false;
        bool cgbTiming = _gb.CgbMode;
        if (_line < Height)
        {
            _statMode = 2;
            _objCount = 0;
            _exCount = 0;
            if (_line == 0) { _winLine = 0; _wyMatched = false; }
            if (Wy == _line) _wyMatched = true;
            if (cgbTiming || _line == 0) { _ly = (byte)_line; _cmpLy = _line; }
            else _cmpLy = _ly;
        }
        else if (_line == Height)
        {
            _statMode = 1;
            if (cgbTiming) _ly = (byte)_line;
            _cmpLy = _ly;
            _gb.IF |= GameBoy.IntVBlank;
            FinishFrame();
        }
        else if (_line < Lines - 1)
        {
            if (cgbTiming) _ly = (byte)_line;
            _cmpLy = _ly;
        }
        else
        {
            // line 153: LY reads 153 briefly, then 0 for the rest of the line (TCAGBD 8.9 "Line 153")
            if (cgbTiming) _ly = 153;
            _cmpLy = 153;
            if (!cgbTiming && !_gb.IsCgbHardware) _ly = 0;
        }
    }

    /// <summary>Dot 452: on DMG hardware LY moves to the next line now and the comparison is off for these 4 dots.</summary>
    void LateLineEvents()
    {
        if (_gb.CgbMode) return;
        if (_line < Lines - 2) { _ly = (byte)(_line + 1); _cmpLy = _gb.IsCgbHardware ? _line : -1; }
        else if (_line == Lines - 2) { _ly = 153; _cmpLy = _gb.IsCgbHardware ? _line : -1; }
    }

    void Line153(int d)
    {
        if (d == 4)
        {
            _ly = 0;
            _cmpLy = _gb.IsCgbHardware ? 153 : -1;
        }
        else if (d == 8) _cmpLy = 0;
    }

    /// <summary>The STAT interrupt line: the OR of the selected conditions; a rising edge requests the interrupt.</summary>
    void UpdateStatLine()
    {
        if (LcdOn) _lycEqual = _cmpLy == Lyc;
        bool line = StatCondition(StatSelect);
        if (line && !_statLine) _gb.IF |= GameBoy.IntStat;
        _statLine = line;
    }

    bool StatCondition(byte select)
    {
        if ((select & 0x40) != 0 && _lycEqual) return true;
        if (!LcdOn) return false;
        int mode = _statMode;
        // the HBlank interrupt is raised 3 dots before STAT reads mode 0: within the M-cycle before (Mooneye intr_2_0_timing),
        // and in its last dot, so each pixel of fine scroll moves it as hblank_ly_scx_timing-GS measures (SCX mod 8 = 1 and 5
        // each cost one more M-cycle)
        if ((select & 0x08) != 0 && _line < Height && !_firstLine && (mode == 0 || (_inTransfer && _x >= Width - 3))) return true;
        if ((select & 0x10) != 0 && mode == 1) return true;
        if ((select & 0x20) != 0)
        {
            // mode 2 condition: OAM scan, from 4 dots early on DMG timing; also once at the start of line 144 (Mooneye vblank_stat_intr)
            if (_line < Height && _dot < 80 && !_firstLine) return true;
            if (!_gb.CgbMode && _dot >= DotsPerLine - 4 && _line < Height - 1) return true;
            // ...and once as VBlank starts: on CGB hardware one M-cycle before the VBlank interrupt (Mooneye vblank_stat_intr-C)
            if (_gb.IsCgbHardware ? _line == Height - 1 && _dot >= DotsPerLine - 4 : _line == Height && _dot < 4) return true;
        }
        return false;
    }

    // ---------------------------------------------------------------- OAM scan

    void ScanObject(int i)
    {
        if (_gb.OamDmaActive) return;
        if (_objCount >= 10)
        {
            if (NoSpriteLimit) ScanExtraObject(i); // GbPpu.Render.cs
            return;
        }
        int y = Oam[i * 4];
        int h = (Lcdc & 4) != 0 ? 16 : 8;
        int row = _line + 16 - y;
        if (row < 0 || row >= h) return;
        _objIndex[_objCount] = (byte)i;
        _objY[_objCount] = (byte)y;
        _objX[_objCount] = Oam[i * 4 + 1];
        _objCount++;
    }

    // ---------------------------------------------------------------- register access

    public byte ReadStat()
    {
        int match = _lycEqual ? 4 : 0;
        return (byte)(0x80 | StatSelect | match | Mode);
    }

    public void WriteStat(byte v)
    {
        // DMG: the write behaves as if 0xFF were written for one cycle, which can raise a spurious STAT interrupt (Pan Docs
        // "Spurious STAT interrupts"); CGB does not do this
        if (!_gb.IsCgbHardware && LcdOn && StatCondition(0x78) && !_statLine) _gb.IF |= GameBoy.IntStat;
        StatSelect = (byte)(v & 0x78);
        UpdateStatLine();
    }

    public void WriteLyc(byte v)
    {
        Lyc = v;
        if (LcdOn) UpdateStatLine();
    }

    public void WriteLcdc(byte v)
    {
        bool was = LcdOn;
        // Pan Docs ("Window rendering criteria") says clearing the window bit on the Color resets the WY condition; the Mealybug
        // pictures from a CGB C (m2_win_en_toggle, m3_lcdc_win_en_change_multiple) show the window back on the same frame, so it
        // does not (docs/site/errata.md)
        Lcdc = v;
        if (was && !LcdOn) TurnOff();
        else if (!was && LcdOn) TurnOn();
    }

    void TurnOff()
    {
        _line = 0; _dot = 0; _ly = 0; _statMode = 0; _inTransfer = false;
        ShowBlank();
        FrameReady = true;
    }

    void TurnOn()
    {
        // line 0 after enabling starts with mode 0 and goes straight to mode 3, a little late (Mooneye lcdon_timing-GS)
        _line = 0; _dot = LcdOnDot; _ly = 0; _cmpLy = 0; _statMode = 0;
        _firstLine = true; _blankFrame = true;
        _objCount = 0; _exCount = 0; _winLine = 0; _wyMatched = Wy == 0;
        UpdateStatLine();
    }

    /// <summary>Where the boot ROM hands over: LCD on, in line 153 after LY has wrapped to 0 (Pan Docs: LY = 0, STAT mode 1 at
    /// PC = 0x0100 on DMG).</summary>
    internal void SetPostBootPosition()
    {
        Lcdc = 0x91;
        _line = Lines - 1; _dot = PostBootDot; _ly = 0; _cmpLy = 0; _statMode = 1;
        _firstLine = false; _blankFrame = false; _statLine = false;
        FillHistory();
    }

    const int PostBootDot = 400;

    /// <summary>Dot counter right after the LCD is switched on (the first line runs a little late).</summary>
    const int LcdOnDot = 2;

    /// <summary>In OAM scan on a visible line (not the first line after the LCD is switched on, which has none).</summary>
    bool Scanning => _line < Height && !_firstLine && _dot < 80;

    /// <summary>The CPU can read OAM now (Pan Docs "Accessing VRAM and OAM"). Reads are cut off one M-cycle before STAT shows the
    /// next mode: from dot 452 of the line before a visible line on DMG timing (with LY), and in the last M-cycle of OAM scan
    /// (Mooneye lcdon_timing).</summary>
    public bool OamReadable => !LcdOn || !(Scanning || _inTransfer || (!_gb.CgbMode && _dot >= DotsPerLine - 4 && _line < Height - 1));

    /// <summary>The CPU can write OAM now: writes are cut off at the mode change itself, and pass in the last M-cycle of OAM scan
    /// (Mooneye lcdon_write_timing).</summary>
    public bool OamWritable => !LcdOn || !((Scanning && _dot < 76) || _inTransfer);

    /// <summary>The CPU can read VRAM now: not in mode 3, nor in the M-cycle before it.</summary>
    public bool VramReadable => !LcdOn || !(_inTransfer || (Scanning && _dot >= 76));

    /// <summary>The CPU can write VRAM now: not in mode 3.</summary>
    public bool VramWritable => !LcdOn || !_inTransfer;

    /// <summary>CGB palette data can be accessed now (not in mode 3).</summary>
    public bool PaletteAccessible => VramWritable;

    public byte ReadBgpd() => PaletteAccessible ? BgPalette[Bcps & 0x3F] : (byte)0xFF;
    public byte ReadObpd() => PaletteAccessible ? ObjPalette[Ocps & 0x3F] : (byte)0xFF;

    public void WriteBgpd(byte v)
    {
        if (PaletteAccessible) BgPalette[Bcps & 0x3F] = v;
        if ((Bcps & 0x80) != 0) Bcps = (byte)(0x80 | ((Bcps + 1) & 0x3F)); // increments even when the write is blocked
    }

    public void WriteObpd(byte v)
    {
        if (PaletteAccessible) ObjPalette[Ocps & 0x3F] = v;
        if ((Ocps & 0x80) != 0) Ocps = (byte)(0x80 | ((Ocps + 1) & 0x3F));
    }

    internal bool StateIsConsistent() =>
        _line is >= 0 and < Lines && _dot is >= 0 and < DotsPerLine && _objCount is >= 0 and <= 10 && _bgCount is >= 0 and <= 8
        && _bgHead is >= 0 and < 8 && _objHead is >= 0 and < 8 && _x is >= 0 and <= Width && _lcdHead is >= 0 and < 8 && _lcdCount is >= 0 and <= 8
        // indices read from the state: an object's OAM index is used to address OAM (40 entries), the stalled slot to pick one of
        // the 10 selected objects, and a queued pixel's X to address the line (a bad one would fail the next frame)
        && _stallObj is >= -1 and < 10 && _pendObj is >= -1 and < 10 && _popLcd is >= -1 and < 8 && OamIndexesAreValid() && LcdXAreValid();

    bool OamIndexesAreValid()
    {
        for (int i = 0; i < _objIndex.Length; i++) if (_objIndex[i] >= 40) return false;
        return true;
    }

    bool LcdXAreValid()
    {
        for (int i = 0; i < _lcdX.Length; i++) if (_lcdX[i] >= Width) return false; // LcdDot writes _back[line * Width + x]
        return true;
    }
}
