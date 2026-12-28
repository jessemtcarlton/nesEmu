using NesCore;

namespace MdCore;

// The 32X's picture: two 128 KB frame buffers, one shown while the other is drawn (the frame-buffer control register's FS bit
// picks the drawn one; a change takes effect at the next vertical blank, or at once inside one). A buffer starts with a line
// table of 256 words (each the word address of its line's data); a line is 320 dots of 8-bit palette indexes (packed pixel; SFT
// shifts it one dot left), 320 15-bit colours (direct colour) or runs of (length - 1, index) words (run length). The palette's
// bit 15 is the priority bit; with the bitmap mode's PRI 0 the Mega Drive's picture is in front except where it shows its
// backdrop or the 32X dot has its priority bit set, and with PRI 1 the 32X picture is in front except where its dot is
// transparent (colour index 0 / a zero direct colour) or has its priority bit set. The fill function writes up to 256 words of
// one value along a 256-word page. Sources: the 32X Hardware Manual, VDP chapter (docs/cleanroom/32X.md).
public sealed partial class Mars
{
    int _mode;          // 4100h: bits 1-0 the mode, bit 6 the 240-line mode, bit 7 PRI
    int _shift;         // 4102h bit 0
    int _fillLength, _fillAddress, _fillData;
    long _fillEnd;
    int _displayed;     // the buffer shown
    int _drawSelect;    // FS as written: the buffer the game asked to show
    [NonState] readonly uint[] _rgb = new uint[0x8000];
    /// <summary>When set (the layer report is on): per dot of the line composed last, bit 0 the 32X drew an opaque dot, bit 1 it
    /// was shown over the Mega Drive's picture.</summary>
    [NonState] internal byte[]? LayerDots;
    /// <summary>The 32X's picture is the front layer (PRI 1) and its mode (0 off, 1 packed pixel, 2 direct colour, 3 run length).</summary>
    internal bool PictureInFront => (_mode & 0x80) != 0;
    /// <summary>The layer switches (Md.View.cs): 0 the 32X's picture as the console mixes it, 1 hidden, 2 in front of the Mega
    /// Drive's, 3 behind it. A display choice, not state.</summary>
    [NonState] internal int ViewOrder;
    internal int PictureMode => _mode & 3;

    void ResetVideo()
    {
        _mode = 0; _shift = 0;
        _fillLength = _fillAddress = _fillData = 0;
        _fillEnd = 0;
        _displayed = _drawSelect = 0;
        if (_rgb[0x7FFF] == 0)
            for (int c = 0; c < 0x8000; c++)
            {
                int r = c & 31, g = c >> 5 & 31, b = c >> 10 & 31;
                _rgb[c] = 0xFF000000 | (uint)(r << 3 | r >> 2) << 16 | (uint)(g << 3 | g >> 2) << 8 | (uint)(b << 3 | b >> 2);
            }
    }

    bool VideoConsistent() => _displayed is 0 or 1 && _drawSelect is 0 or 1;

    /// <summary>Byte offset of the buffer being drawn (the one not shown).</summary>
    int DrawOffset => (_displayed ^ 1) << 17;

    void SwapIfPending()
    {
        _displayed = _drawSelect;
    }

    /// <summary>VDP registers (4100h-411Fh on the SH-2s, A15180h-A1519Fh on the 68000).</summary>
    ushort ReadVdp(int r, long shClock, long now)
    {
        switch (r)
        {
            case 0x00: return (ushort)((_md.Pal ? 0 : 0x8000) | _mode);
            case 0x02: return (ushort)_shift;
            case 0x04: return (ushort)_fillLength;
            case 0x06: return (ushort)_fillAddress;
            case 0x08: return (ushort)_fillData;
            case 0x0A:
                {
                    _md.MarsBlanks(now, out bool vblank, out bool hblank);
                    // FEN: the VDP is using the frame buffer: an auto fill, or the picture being read out on a visible line
                    // (Metal Head waits for it to be set before reading the frame buffer; docs/cleanroom/32X.md)
                    bool busy = shClock < _fillEnd || (!vblank && !hblank && (_mode & 3) != 0);
                    return (ushort)((vblank ? 0x8000 : 0) | (hblank ? 0x4000 : 0) | (vblank || hblank || (_mode & 3) == 0 ? 0x2000 : 0)
                        | (busy ? 2 : 0) | _displayed);
                }
            default: return 0;
        }
    }

    void WriteVdp(int r, ushort v, int byteMask, long shClock)
    {
        switch (r)
        {
            case 0x00: if ((byteMask & 1) != 0) _mode = v & 0xC3; return;
            case 0x02: if ((byteMask & 1) != 0) _shift = v & 1; return;
            case 0x04: if ((byteMask & 1) != 0) _fillLength = v & 0xFF; return;
            case 0x06: _fillAddress = Merge((ushort)_fillAddress, v, byteMask); return;
            case 0x08:
                {
                    _fillData = Merge((ushort)_fillData, v, byteMask);
                    // fills (length + 1) words along the 256-word page; the frame buffer is busy for 7 + 3 x length clocks
                    int baseOff = DrawOffset;
                    int addr = _fillAddress;
                    for (int i = 0; i <= _fillLength; i++)
                    {
                        int o = baseOff + ((addr & 0xFFFF) << 1);
                        _fb[o] = (byte)(_fillData >> 8);
                        _fb[o + 1] = (byte)_fillData;
                        addr = (addr & ~0xFF) | ((addr + 1) & 0xFF);
                    }
                    _fillAddress = addr & 0xFFFF;
                    _fillEnd = shClock + 7 + 3 * _fillLength;
                    return;
                }
            case 0x0A:
                if ((byteMask & 1) == 0) return;
                _drawSelect = v & 1;
                _md.MarsBlanks(_md.NowMaster, out bool vblank, out _);
                // in the vertical blank (or with the display off) the buffers change at once
                if (vblank || (_mode & 3) == 0) SwapIfPending();
                return;
        }
    }

    /// <summary>Puts the 32X's line <paramref name="line"/> over the Mega Drive's (in <paramref name="dst"/>, with
    /// <paramref name="mdBackdrop"/> marking where it shows its backdrop).</summary>
    internal void ComposeLine(int line, Span<uint> dst, ReadOnlySpan<bool> mdBackdrop, long now)
    {
        CatchUp(now);
        if (LayerDots != null) Array.Clear(LayerDots);
        int mode = _mode & 3;
        if (mode == 0 || line >= 240 || ViewOrder == 1) return;
        bool pri = ViewOrder == 0 ? (_mode & 0x80) != 0 : ViewOrder == 2;
        int fb = _displayed << 17;
        var buf = _fb;
        var pal = _palette;
        int table = fb + (line << 1);
        int lineAddr = (buf[table] << 8 | buf[table + 1]) << 1;
        int width = Math.Min(dst.Length, 320);
        switch (mode)
        {
            case 1:
                {
                    int start = lineAddr + _shift;
                    for (int x = 0; x < width; x++)
                    {
                        int idx = buf[fb + ((start + x) & 0x1FFFF)];
                        Put(dst, mdBackdrop, x, pal[idx], idx == 0, pri);
                    }
                    break;
                }
            case 2:
                for (int x = 0; x < width; x++)
                {
                    int o = fb + ((lineAddr + x * 2) & 0x1FFFE);
                    ushort c = (ushort)(buf[o] << 8 | buf[o + 1]);
                    Put(dst, mdBackdrop, x, c, (c & 0x7FFF) == 0 && (c & 0x8000) == 0, pri);
                }
                break;
            default:
                {
                    int x = 0, a = lineAddr;
                    // a line is at most 320 dots; a run table that never reaches them is cut at the buffer's end
                    for (int guard = 0; x < width && guard < 320; guard++)
                    {
                        int o = fb + (a & 0x1FFFE);
                        int run = buf[o] + 1, idx = buf[o + 1];
                        a += 2;
                        ushort c = pal[idx];
                        for (int k = 0; k < run && x < width; k++, x++) Put(dst, mdBackdrop, x, c, idx == 0, pri);
                    }
                    break;
                }
        }
    }

    void Put(Span<uint> dst, ReadOnlySpan<bool> mdBackdrop, int x, ushort c, bool transparent, bool pri)
    {
        bool through = (c & 0x8000) != 0;
        bool show = pri ? !transparent && !(through && !mdBackdrop[x]) : mdBackdrop[x] ? !transparent || through : through;
        if (show) dst[x] = _rgb[c & 0x7FFF];
        if (LayerDots is { } ld) ld[x] = (byte)((transparent ? 0 : 1) | (show ? 2 : 0));
    }
}
