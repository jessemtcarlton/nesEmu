using NesCore;
using NesCore.Display;

namespace GbCore;

/// <summary>
/// Pixel transfer (mode 3), one dot at a time (Pan Docs "Pixel FIFO", "Mode 3 length"). Each dot the pixel output runs first,
/// then the background fetcher. The fetcher takes 2 dots for the tile number, 2 for each tile data byte, then pushes 8 pixels
/// as soon as the FIFO is empty. The line starts with a 6-dot fetch whose result is not used, so the first pixel leaves 12
/// dots after the start (172 dots for a plain line). An object whose X is reached stalls the output until the fetcher has
/// finished its current tile, plus 6 dots for the object's own fetch, which gives Pan Docs' "OBJ penalty algorithm"; the
/// window restarts the fetcher (6 dots).
/// </summary>
public sealed partial class GbPpu
{
    const uint White = 0xFFFFFFFFu;

    /// <summary>The tile (in BG or window tile-grid units) the last fetched object started in.</summary>
    int _lastObjTile;

    /// <summary>The current object stall is for an object left of the line's first tile (the BG fetcher waits all through it).</summary>
    bool _stallIdle;
    /// <summary>Dots of the current object stall in all.</summary>
    int _stallLen;
    /// <summary>The object whose low bitplane was read on the last dot of its stall and whose high bitplane is read on the next
    /// (-1 = none), with the low bitplane and the FIFO position then.</summary>
    int _pendObj = -1, _pendCx;
    byte _pendLo;
    /// <summary>The LCD queue slot of the pixel that left the FIFO this dot (-1 = none or dropped) and its object's OAM index.</summary>
    int _popLcd = -1;
    byte _popIdx;
    /// <summary>The window's pixel counter before the line's first pixel: it counts one per dot up to the value the first pixel
    /// has (7 minus the fine scroll), so WX 1-6 start the window while the first tile is being fetched.</summary>
    int _preCount;

    /// <summary>Row within the tile being fetched.</summary>
    int _fetchRow;

    /// <summary>Dots between a pixel leaving the FIFO and its colour being looked up.</summary>
    const int LcdDelay = 6;
    /// <summary>Pixels on their way to the LCD: colour entries, screen x, dots left.</summary>
    readonly byte[] _lcdBg = new byte[8], _lcdOb = new byte[8], _lcdX = new byte[8], _lcdDue = new byte[8];
    int _lcdHead, _lcdCount;
    /// <summary>Unused since the register history replaced them (<see cref="PastPalette"/>); kept so save states keep their
    /// layout and states of earlier builds still load.</summary>
#pragma warning disable CS0414, CA1823, IDE0051 // saved, never read
    int _glitchBgp = -1, _glitchObp0 = -1, _glitchObp1 = -1;
#pragma warning restore CS0414, CA1823, IDE0051

    /// <summary>The pixel being coloured is the line's first (set just before <see cref="Mix"/>; see <see cref="MixDelay"/>).</summary>
    [NonState] bool _mixFirst;

    /// <summary>The four DMG shades (colour 0 = lightest), ARGB. A host setting, not console state.</summary>
    [NonState] public uint[] DmgShades = (uint[])Greyscale.Clone();

    /// <summary>Neutral grey levels for DMG output (the default).</summary>
    public static readonly uint[] Greyscale = [0xFFFFFFFF, 0xFFAAAAAA, 0xFF555555, 0xFF000000];
    /// <summary>The green of the original DMG screen.</summary>
    public static readonly uint[] ClassicGreen = [0xFF9BBC0F, 0xFF8BAC0F, 0xFF306230, 0xFF0F380F];

    void StartTransfer()
    {
        _statMode = 3;
        _inTransfer = true;
        _bgCount = 0; _bgHead = 0;
        Array.Clear(_objFifo); _objHead = 0;
        _fetchStep = 0; _warmup = 6; _fetchTileX = 0;
        _discard = 0;
        _cx = 8;
        _pendObj = -1; _popLcd = -1;
        _x = 0; _stall = 0; _objDone = 0; _inWindow = false; _lastObjTile = int.MinValue; _lcdHead = _lcdCount = 0;
        _layerWinX = int.MaxValue;
        if (HdTiles != null) HdLineStart(); // GbPpu.Hd.cs
    }

    void TransferDot()
    {
        if (_pendObj >= 0) MergeObjectHigh();
        _popLcd = -1;
        if (_stall > 0 && !_gb.IsCgbHardware && (Past(_hLcdc, CancelDelay) & 2) == 0)
        {
            // objects switched off (LCDC bit 1) during an object's stall: the fetch is cancelled and the pixels move again at
            // once (Pan Docs "Object Fetch Canceling"; Mealybug m3_lcdc_obj_en_change_variant); the Color ignores the bit here
            _stall = 0;
        }
        else if (_stall > 0)
        {
            if (--_stall > 0)
            {
                if (_stallIdle)
                {
                    // an object left of the line's first tile is fetched at the start of its stall, and the background fetcher
                    // waits all through it (Mealybug m3_lcdc_obj_size_change, m3_lcdc_bg_map_change)
                    if (_stallLen - _stall == IdleFetchDot) FetchObjectIdle(_stallObj);
                }
                // otherwise the background fetcher finishes its tile in the first part of the stall and waits while the
                // object's own fetch takes the last ObjectFetchDots (Pan Docs "OBJ penalty algorithm")
                else if (_stall >= ObjectFetchDots) FetcherStep();
                return;
            }
            if (!_stallIdle) FetchObjectLow(_stallObj);
        }
        if (_bgCount > 0)
        {
            if (_inWindow && _fetchTileX > 1 && _fetchStep == 0 && _bgCount == 8 && _cx == Past(_hWx, WindowDelay) + 1 && WindowWanted())
            {
                // WX reached again while the window is drawn, on the dot its next tile number is read: a pixel of colour 0
                // goes out ahead of the tile (Pan Docs "Pixel FIFO", The Window; Mealybug m3_wx_4_change)
                ZeroPixel();
                if (_x == Width) { EndTransfer(); return; }
                FetcherStep();
                return;
            }
            int slot = (Past(_hLcdc, ObjectDelay) & 2) != 0 || _gb.IsCgbHardware ? NextObject() : -1;
            // an object left of the line's first tile is fetched before a window that starts on the first pixel (Mealybug
            // m3_lcdc_win_map_change: with X 0-2 the window's first tile number is read after the object)
            bool leftObject = slot >= 0 && !_inWindow && _objX[slot] - 8 + (Past(_hScx, ObjectDelay) & 7) < 0;
            if (!leftObject && !_inWindow && WindowWanted() && WindowStartsHere())
            {
                StartWindow();
                FetcherStep();
                return;
            }
            if (slot >= 0)
            {
                _stall = _stallLen = ObjectPenalty(_objX[slot]);
                _stallObj = slot;
                _objDone |= 1 << slot;
                if (!_stallIdle) FetcherStep();
                return;
            }
            PopPixel();
            if (_x == Width)
            {
                EndTransfer();
                return;
            }
        }
        else if (_x == 0 && !_inWindow && _warmup == 0 && _fetchTileX == 0)
        {
            // before the first pixel: WX 1-6 start the window as the counter passes them (Mealybug m3_window_timing: their
            // first visible window pixel leaves when WX = 7's does, and the window is shifted left by 7 - WX)
            int wx = Past(_hWx, WindowDelay);
            if (++_preCount == wx && wx > 0 && WindowWanted())
            {
                _cx = wx + 1;
                _discard = 7 - wx;
                StartWindow();
                FetcherStep();
                return;
            }
        }
        FetcherStep();
    }

    /// <summary>
    /// Dots an object fetch stalls the pixel output (Pan Docs "OBJ penalty algorithm"): 6 for the object's tile, plus, for the
    /// first object in a given BG or window tile, the wait for the BG fetch of that tile to finish (5 minus the object's pixel
    /// position in the tile, if positive). The first object at X = 0 costs 11 whatever SCX is.
    /// </summary>
    int ObjectPenalty(int x)
    {
        int pos = _inWindow ? x - 8 - (Past(_hWx, ObjectDelay) - 7) : x - 8 + (Past(_hScx, ObjectDelay) & 7); // the object's leftmost pixel in the tile grid
        int tile = (pos + 256) >> 3;
        _stallIdle = pos < 0;
        bool first = tile != _lastObjTile;
        _lastObjTile = tile;
        if (!first) return 6;
        return x == 0 ? 11 : 6 + Math.Max(0, 5 - (pos & 7)); // further objects at X = 0 cost 6 (Mooneye intr_2_mode0_timing_sprites)
    }

    bool WindowWanted()
    {
        int lcdc = Past(_hLcdc, WindowDelay);
        return (lcdc & 0x20) != 0 && _wyMatched && Past(_hWx, WindowDelay) <= 166 && (_gb.CgbMode || (lcdc & 1) != 0);
    }

    /// <summary>The window's pixel counter has reached WX (Pan Docs "Window": the counter must equal WX, so a WX already passed
    /// does not start it). On the line's first pixel a smaller WX starts it too: WX 0, which is switched to before the fine
    /// scroll, and WX 1-6 when the dots before the first pixel did not see them.</summary>
    bool WindowStartsHere()
    {
        int wx = Past(_hWx, WindowDelay);
        return _cx == wx + 1 || (_x == 0 && _cx > wx + 1);
    }

    void StartWindow()
    {
        _inWindow = true;
        _layerWinX = _x;
        _bgCount = 0;
        _fetchStep = 0;
        _fetchTileX = 0;
        _winRow = _winLine++;
        _lastObjTile = int.MinValue;
        // WX 0-6: the window starts left of the screen; its hidden pixels went by while the line's first tile was fetched, so
        // dropping them costs no time (Mealybug m3_window_timing: the first window pixel leaves when it does for WX = 7).
        // WX = 0 is switched to before the fine scroll, which then applies to the window instead, one dot late when SCX mod 8
        // is not 0 (Pan Docs "Window"; Mealybug m3_window_timing_wx_0).
        int wx = Past(_hWx, WindowDelay);
        if (wx == 0 && _x == 0) { if (_discard > 0) _warmup = 1; }
        else if (_cx > wx + 1) _discard += _cx - (wx + 1);
    }

    /// <summary>The selected object to fetch now: the lowest X at or left of the FIFO head, ties by OAM order (-1 = none).</summary>
    int NextObject()
    {
        int best = -1, bestX = 256;
        for (int i = 0; i < _objCount; i++)
        {
            if ((_objDone & 1 << i) != 0) continue;
            int x = _objX[i];
            if (x <= _cx && x < bestX) { best = i; bestX = x; }
        }
        return best;
    }

    void EndTransfer()
    {
        _inTransfer = false;
        _statMode = 0;
        _gb.HBlankStarted();
    }

    // ---------------------------------------------------------------- background fetcher

    void FetcherStep()
    {
        if (_warmup > 0)
        {
            // SCX's fine scroll is taken as the first real tile fetch starts (Mealybug m3_scx_low_3_bits: "read at the start of
            // the B of the first B01s")
            if (--_warmup == 0 && !_inWindow) { _discard = Past(_hScx, 0) & 7; _cx = 8 - _discard; _preCount = -_discard; }
            return;
        }
        switch (_fetchStep)
        {
            case 0 when _fetchTileX == 0 && !_inWindow: FetchTileNumber(); _fetchStep++; break;
            case 2 when _fetchTileX != 0 || _inWindow: FetchTileNumber(); _fetchStep++; break;
            case 4: _fetchLo = Vram[TileDataAddress(DataDelayLo)]; _fetchStep++; break;
            case 5:
                _fetchHi = Vram[TileDataAddress(DataDelayHi) + 1]; _fetchStep++;
                if (HdTiles != null) _hdFetchAddr = TileDataAddress(DataDelayHi);
                TryPush();
                break;
            case < 6: _fetchStep++; break;
            default: TryPush(); break;
        }
    }

    void FetchTileNumber()
    {
        int map, tx, ty;
        int lcdc = Past(_hLcdc, TileDelay);
        if (_inWindow && (Past(_hLcdc, WindowOffDelay) & 0x20) == 0)
        {
            // the window switched off (LCDC bit 5) while drawn: the tile in the FIFO finishes and the fetcher goes on with the
            // background, on a tile boundary, the fine scroll not applied again (Mealybug's PPU notes, "WIN_EN")
            _inWindow = false;
        }
        if (_inWindow)
        {
            map = (lcdc & 0x40) != 0 ? 0x1C00 : 0x1800;
            tx = _fetchTileX & 31;
            ty = _winRow & 0xFF;
        }
        else
        {
            map = (lcdc & 0x08) != 0 ? 0x1C00 : 0x1800;
            tx = ((Past(_hScx, TileDelay) >> 3) + _fetchTileX) & 31;
            ty = (_line + Past(_hScy, TileDelay)) & 0xFF;
        }
        int at = map + (ty >> 3) * 32 + tx;
        _fetchTile = Vram[at];
        _fetchAttr = _gb.CgbMode ? Vram[0x2000 + at] : (byte)0;
        _fetchRow = ty & 7;
    }

    int TileDataAddress(int delay)
    {
        // the background row is worked out again from SCY for each bitplane, so a write between the two reads mixes rows
        // (Mealybug m3_scy_change; its notes: DMG and CGB up to CPU CGB C read SCY in all three fetch steps)
        int fetchRow = _inWindow ? _fetchRow : (_line + Past(_hScy, delay)) & 7;
        int row = (_fetchAttr & 0x40) != 0 ? 7 - fetchRow : fetchRow;
        int tile = (Past(_hLcdc, delay) & 0x10) != 0 ? _fetchTile * 16 : 0x1000 + (sbyte)_fetchTile * 16;
        return ((_fetchAttr & 0x08) != 0 ? 0x2000 : 0) + tile + row * 2;
    }

    void TryPush()
    {
        if (_bgCount != 0) return;
        byte lo = _fetchLo, hi = _fetchHi, attr = _fetchAttr;
        int extra = (attr & 7) << 2 | (attr & 0x80);
        bool flip = (attr & 0x20) != 0;
        for (int i = 0; i < 8; i++)
        {
            int b = flip ? i : 7 - i;
            int color = (hi >> b & 1) << 1 | (lo >> b & 1);
            _bgFifo[(_bgHead + i) & 7] = (byte)(color | extra);
        }
        if (HdTiles != null) HdPushBg(attr);
        _bgCount = 8;
        _fetchStep = 0;
        _fetchTileX++;
    }

    // ---------------------------------------------------------------- objects

    /// <summary>Address of the low bitplane of an object's row on this line, for the object size in <paramref name="lcdc"/>.</summary>
    int ObjectRowAddress(int tile, int attr, int y, int lcdc)
    {
        bool tall = (lcdc & 4) != 0;
        int h = tall ? 16 : 8;
        int row = (_line + 16 - y) & (h - 1);
        if ((attr & 0x40) != 0) row = h - 1 - row;
        if (tall) tile &= 0xFE;
        return tile * 16 + row * 2 + (_gb.CgbMode && (attr & 0x08) != 0 ? 0x2000 : 0);
    }

    /// <summary>Stall dot (counted from the dot the object was reached) on which an object left of the first tile is fetched.</summary>
    const int IdleFetchDot = 5;

    /// <summary>An object left of the line's first tile: both bitplanes are read inside its stall.</summary>
    void FetchObjectIdle(int slot)
    {
        int i = _objIndex[slot];
        int tile = Oam[i * 4 + 2], attr = Oam[i * 4 + 3], y = _objY[slot];
        byte lo = Vram[ObjectRowAddress(tile, attr, y, Past(_hLcdc, IdleLowDelay))];
        _pendObj = slot; _pendLo = lo; _pendCx = _cx;
        MergeObjectHigh();
    }

    /// <summary>The last dot of an object's stall: the low bitplane is read now, the high one on the next dot, as the pixels move
    /// again (Pan Docs "Pixel FIFO": the upper address is retrieved after exiting the object fetch; Mealybug
    /// m3_lcdc_obj_size_change shows each read taking the object size of its own dot).</summary>
    void FetchObjectLow(int slot)
    {
        int i = _objIndex[slot];
        int tile = Oam[i * 4 + 2], attr = Oam[i * 4 + 3], y = _objY[slot];
        _pendLo = Vram[ObjectRowAddress(tile, attr, y, Past(_hLcdc, ObjectLowDelay))];
        _pendObj = slot;
        _pendCx = _cx;
    }

    /// <summary>Reads the pending object's high bitplane and mixes its row into the object FIFO; a pixel that already left the FIFO
    /// on the dot before is mixed where it waits for the LCD.</summary>
    void MergeObjectHigh()
    {
        int slot = _pendObj;
        _pendObj = -1;
        int i = _objIndex[slot];
        int y = _objY[slot], x = _objX[slot];
        int tile = Oam[i * 4 + 2], attr = Oam[i * 4 + 3];
        int hiAddr = ObjectRowAddress(tile, attr, y, Past(_hLcdc, ObjectHighDelay));
        byte lo = _pendLo, hi = Vram[hiAddr + 1];
        bool flip = (attr & 0x20) != 0;
        int pal = _gb.CgbMode ? attr & 7 : attr >> 4 & 1;
        byte entry = (byte)(pal << 2 | (attr & 0x80));
        bool byIndex = _gb.CgbMode && (Opri & 1) == 0;
        for (int j = _pendCx - x; j < 8; j++)
        {
            int b = flip ? j : 7 - j;
            int color = (hi >> b & 1) << 1 | (lo >> b & 1);
            if (color == 0) continue;
            int pos = x + j;
            if (pos < _cx)
            {
                // left the FIFO on the dot the low bitplane was read
                if (pos != _cx - 1 || _popLcd < 0) continue;
                if ((_lcdOb[_popLcd] & 3) != 0 && !(byIndex && i < _popIdx)) continue;
                _lcdOb[_popLcd] = (byte)(color | entry);
                if (HdTiles != null) _hdLcdOb[_popLcd] = HdObjSource(hiAddr, attr, flip ? 7 - j : j);
                continue;
            }
            int k = (_objHead + pos - _cx) & 7;
            if ((_objFifo[k] & 3) != 0 && !(byIndex && i < _objFifoIndex[k])) continue;
            _objFifo[k] = (byte)(color | entry);
            _objFifoIndex[k] = (byte)i;
            if (HdTiles != null) _hdObjFifo[k] = HdObjSource(hiAddr, attr, flip ? 7 - j : j);
        }
    }

    // ---------------------------------------------------------------- objects past the limit (enhancement)

    /// <summary>Enhancement (a host setting, not console state): draw every object of a line, past the 10 the OAM scan keeps.
    /// The extra objects take no time in mode 3 (its length, the STAT interrupt timing and everything the CPU can see stay the
    /// hardware's) and show only where none of the line's 10 has a pixel; among themselves the priority rules of the mode
    /// hold (CGB: OAM order; DMG: lowest X, then OAM order).</summary>
    [NonState] public bool NoSpriteLimit;
    [NonState] readonly byte[] _exIndex = new byte[30], _exX = new byte[30], _exLo = new byte[30], _exHi = new byte[30], _exEntry = new byte[30];
    [NonState] int _exCount;

    /// <summary>An object of this line past the first 10 (mode 2): its pattern row is read at once (nothing the CPU sees).</summary>
    void ScanExtraObject(int i)
    {
        int y = Oam[i * 4];
        bool tall = (Lcdc & 4) != 0;
        int h = tall ? 16 : 8;
        int row = _line + 16 - y;
        if (row < 0 || row >= h || _exCount >= _exIndex.Length) return;
        int tile = Oam[i * 4 + 2], attr = Oam[i * 4 + 3];
        if ((attr & 0x40) != 0) row = h - 1 - row;
        if (tall) tile &= 0xFE;
        int addr = tile * 16 + row * 2 + (_gb.CgbMode && (attr & 0x08) != 0 ? 0x2000 : 0);
        byte lo = Vram[addr], hi = Vram[addr + 1];
        if ((attr & 0x20) != 0) { lo = Reverse(lo); hi = Reverse(hi); }
        int pal = _gb.CgbMode ? attr & 7 : attr >> 4 & 1;
        int e = _exCount++;
        _exIndex[e] = (byte)i;
        _exX[e] = Oam[i * 4 + 1];
        _exLo[e] = lo; _exHi[e] = hi;
        _exEntry[e] = (byte)(pal << 2 | (attr & 0x80));
    }

    static byte Reverse(byte b)
    {
        b = (byte)((b & 0xF0) >> 4 | (b & 0x0F) << 4);
        b = (byte)((b & 0xCC) >> 2 | (b & 0x33) << 2);
        return (byte)((b & 0xAA) >> 1 | (b & 0x55) << 1);
    }

    /// <summary>The extra objects' pixel at screen <paramref name="x"/> as an object FIFO entry (colour 0: none).</summary>
    byte ExtraPixel(int x)
    {
        bool byIndex = _gb.CgbMode && (Opri & 1) == 0;
        int bestX = 256;
        byte best = 0;
        for (int e = 0; e < _exCount; e++)
        {
            int ox = _exX[e];
            int j = x + 8 - ox;
            if ((uint)j >= 8 || ox >= bestX) continue;
            int b = 7 - j;
            int color = (_exHi[e] >> b & 1) << 1 | (_exLo[e] >> b & 1);
            if (color == 0) continue;
            best = (byte)(color | _exEntry[e]);
            if (byIndex) break;
            bestX = ox;
        }
        return best;
    }

    // ---------------------------------------------------------------- output

    void PopPixel()
    {
        byte bg = _bgFifo[_bgHead];
        int hdBg = 0, hdOb = 0;
        if (HdTiles != null) { hdBg = _hdBgFifo[_bgHead]; hdOb = _hdObjFifo[_objHead]; }
        _bgHead = (_bgHead + 1) & 7;
        _bgCount--;
        byte ob = _objFifo[_objHead];
        _objFifo[_objHead] = 0;
        _popIdx = _objFifoIndex[_objHead];
        _objHead = (_objHead + 1) & 7;
        _cx++;
        if (_discard > 0) { _discard--; return; }
        _popLcd = (_lcdHead + _lcdCount) & 7;
        // the colour is looked up when the pixel reaches the LCD, a few dots after it leaves the FIFO, so register writes in
        // mode 3 show that much further left (Mealybug m3_bgp_change)
        int k = (_lcdHead + _lcdCount) & 7;
        _lcdBg[k] = bg; _lcdOb[k] = ob; _lcdX[k] = (byte)_x; _lcdDue[k] = (byte)LcdDelay;
        if (HdTiles != null) { _hdLcdBg[k] = hdBg; _hdLcdOb[k] = hdOb; }
        _lcdCount++;
        _x++;
    }

    /// <summary>Sends a background pixel of colour 0 (palette 0, no priority) to the LCD without taking one from the BG FIFO.</summary>
    void ZeroPixel()
    {
        int hdOb = HdTiles != null ? _hdObjFifo[_objHead] : 0;
        byte ob = _objFifo[_objHead];
        _objFifo[_objHead] = 0;
        _objHead = (_objHead + 1) & 7;
        _cx++;
        if (_discard > 0) { _discard--; return; }
        int k = (_lcdHead + _lcdCount) & 7;
        _lcdBg[k] = 0; _lcdOb[k] = ob; _lcdX[k] = (byte)_x; _lcdDue[k] = (byte)LcdDelay;
        if (HdTiles != null) { _hdLcdBg[k] = 0; _hdLcdOb[k] = hdOb; }
        _lcdCount++;
        _x++;
    }

    /// <summary>One dot of the pixels on their way to the LCD.</summary>
    void LcdDot()
    {
        for (int i = 0; i < _lcdCount; i++) _lcdDue[(_lcdHead + i) & 7]--;
        while (_lcdCount > 0 && _lcdDue[_lcdHead] == 0)
        {
            int k = _lcdHead;
            byte ob = _lcdOb[k];
            bool extra = false;
            if (_exCount > 0 && (ob & 3) == 0) { ob = ExtraPixel(_lcdX[k]); extra = (ob & 3) != 0; }
            _mixFirst = _lcdX[k] == 0;
            _back[_line * Width + _lcdX[k]] = _viewEdit ? ViewMix(_lcdBg[k], ob, _lcdX[k]) : Mix(_lcdBg[k], ob);
            if (Layers != null) LayerPixel(_lcdBg[k], ob, _lcdX[k]);
            if (HdTiles != null) HdPixel(_lcdBg[k], ob, k, extra);
            _lcdHead = (_lcdHead + 1) & 7;
            _lcdCount--;
        }
    }

    /// <summary>Palette register writes (BGP, OBP0, OBP1).</summary>
    public void WriteBgp(byte v)
    {
        Bgp = v;
    }

    public void WriteObp0(byte v)
    {
        Obp0 = v;
    }

    public void WriteObp1(byte v)
    {
        Obp1 = v;
    }

    uint Mix(byte bg, byte ob)
    {
        int bgColor = bg & 3, obColor = ob & 3;
        int lcdc = Past(_hLcdc, MixDelay);
        bool objOn = obColor != 0 && (lcdc & 2) != 0;
        if (_gb.CgbMode)
        {
            bool bgWins = (lcdc & 1) != 0 && bgColor != 0 && ((bg & 0x80) != 0 || (ob & 0x80) != 0);
            return objOn && !bgWins ? Color(ObjPalette, ob >> 2 & 7, obColor) : Color(BgPalette, bg >> 2 & 7, bgColor);
        }
        if ((lcdc & 1) == 0) bgColor = 0; // DMG: BG and window blank, drawn as BGP colour 0 (TCAGBD 8.2)
        if (objOn && !((ob & 0x80) != 0 && bgColor != 0))
        {
            int pal = ob >> 2 & 1;
            int obp = PastPalette(pal != 0 ? _hObp1 : _hObp0, PaletteDelay);
            int shade = (obp >> (obColor * 2)) & 3;
            return _gb.IsCgbHardware ? Color(ObjPalette, pal, shade) : DmgShades[shade];
        }
        int bgShade = (PastPalette(_hBgp, PaletteDelay) >> (bgColor * 2)) & 3;
        return _gb.IsCgbHardware ? Color(BgPalette, 0, bgShade) : DmgShades[bgShade];
    }

    /// <summary>RGB555 colour <paramref name="index"/> of palette <paramref name="pal"/> as ARGB: 5 bits widened to 8 by
    /// repeating the top bits, or with <see cref="ColourCorrection"/> the colour the Color's LCD shows.</summary>
    uint Color(byte[] ram, int pal, int index)
    {
        int o = pal * 8 + index * 2;
        return _rgb[(ram[o] | ram[o + 1] << 8) & 0x7FFF];
    }

    /// <summary>15-bit colour to ARGB (<see cref="Color"/>).</summary>
    [NonState] uint[] _rgb = LcdColours.Widened;

    /// <summary>Enhancement (a host setting, not console state): Game Boy Color colours as its LCD shows them
    /// (<see cref="LcdColours.Gbc"/>). DMG shades are not changed (they are a palette of their own, <see cref="DmgShades"/>).</summary>
    public bool ColourCorrection
    {
        get => !ReferenceEquals(_rgb, LcdColours.Widened);
        set => _rgb = value ? LcdColours.Gbc : LcdColours.Widened;
    }

    uint Blank => _gb.IsCgbHardware ? White : DmgShades[0];

    /// <summary>VBlank: the finished picture becomes visible (a blank one for the first frame after the LCD was switched on).</summary>
    void FinishFrame()
    {
        if (HdTiles != null) HdFrameEnd(_blankFrame);
        if (_blankFrame) { Array.Fill(FrameBuffer, Blank); _blankFrame = false; }
        else Array.Copy(_back, FrameBuffer, _back.Length);
        FrameReady = true;
    }

    /// <summary>Fills the visible picture with the blank colour (LCD off).</summary>
    void ShowBlank()
    {
        if (HdTiles != null) HdFrameEnd(true);
        Array.Fill(_back, Blank);
        Array.Copy(_back, FrameBuffer, _back.Length);
    }
}
