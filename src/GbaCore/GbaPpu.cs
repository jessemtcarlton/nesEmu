using NesCore;

namespace GbaCore;

/// <summary>
/// The LCD video controller (GBATEK "GBA LCD Video Controller"): 228 lines of 1232 cycles, of which 160 are drawn; a line is
/// drawn for 1006 cycles before its horizontal blank flag is set (GBATEK "LCD I/O Interrupts and Status"). Each visible line is
/// rendered whole at the start of its horizontal blank from the registers as they are then (GbaPpu.Render.cs): register writes
/// in the middle of a line show from the next line, not from the pixel where they happened.
/// </summary>
public sealed partial class GbaPpu
{
    readonly Gba _gba;
    public readonly byte[] Palette = new byte[0x400];
    public readonly byte[] Vram = new byte[0x18000];
    public readonly byte[] Oam = new byte[0x400];
    /// <summary>The picture being drawn, 240x160 ARGB.</summary>
    [NonState] public readonly uint[] Output = new uint[240 * 160];

    public const int LineCycles = 1232, HBlankStart = 1006, Lines = 228, VisibleLines = 160;

    // registers
    ushort _dispcnt, _greenSwap, _dispstat;
    readonly ushort[] _bgcnt = new ushort[4], _hofs = new ushort[4], _vofs = new ushort[4];
    /// <summary>BG2 / BG3 rotation-scaling parameters A-D (index bg-2, parameter).</summary>
    readonly short[] _pa = new short[2], _pb = new short[2], _pc = new short[2], _pd = new short[2];
    /// <summary>Reference point registers as written (28-bit signed) and the internal copies that step per line.</summary>
    readonly int[] _refX = new int[2], _refY = new int[2], _curX = new int[2], _curY = new int[2];
    ushort _win0h, _win1h, _win0v, _win1v, _winin, _winout, _mosaic, _bldcnt, _bldalpha, _bldy;

    // timing
    long _lineStart;
    bool _inHBlank;
    /// <summary>The current line (VCOUNT).</summary>
    public int VCount;

    public GbaPpu(Gba gba) { _gba = gba; }

    /// <summary>Bitmap modes 3-5 (OBJ tiles start at 0x14000).</summary>
    public bool BitmapMode => (_dispcnt & 7) >= 3;
    /// <summary>DISPCNT's forced blank (bit 7).</summary>
    public bool ForcedBlank => (_dispcnt & 0x80) != 0;

    /// <summary>When the next line phase begins (absolute cycle).</summary>
    internal long NextEventTime => _lineStart + (_inHBlank ? LineCycles : HBlankStart);

    internal void PowerOn()
    {
        Array.Clear(Palette); Array.Clear(Vram); Array.Clear(Oam); Array.Clear(Output);
        _dispcnt = 0x80; _greenSwap = 0; _dispstat = 0;
        Array.Clear(_bgcnt); Array.Clear(_hofs); Array.Clear(_vofs);
        _pa[0] = _pa[1] = 0x100; _pb[0] = _pb[1] = 0; _pc[0] = _pc[1] = 0; _pd[0] = _pd[1] = 0x100;
        Array.Clear(_refX); Array.Clear(_refY); Array.Clear(_curX); Array.Clear(_curY);
        _win0h = _win1h = _win0v = _win1v = _winin = _winout = _mosaic = _bldcnt = _bldalpha = _bldy = 0;
        _lineStart = 0; _inHBlank = false; VCount = 0;
    }

    /// <summary>OAM was written (nothing is cached from it today; kept as the place to invalidate a sprite cache).</summary>
    internal void OamChanged() { }

    /// <summary>Runs the line phase due at <paramref name="t"/>; returns when the next one is due.</summary>
    internal long RunEvent(long t)
    {
        _ = t;
        if (!_inHBlank)
        {
            _inHBlank = true;
            if (VCount < VisibleLines)
            {
                RenderLine(VCount);
                for (int i = 0; i < 2; i++) { _curX[i] += _pb[i]; _curY[i] += _pd[i]; }
            }
            if ((_dispstat & 0x10) != 0) _gba.RaiseIrq(Gba.IrqHBlank);
            if (VCount < VisibleLines) _gba.DmaTrigger(2);
            _gba.DmaVideoCapture(VCount);
            if (VCount == VisibleLines - 1) _gba.ArmExtraTime(); // overclock (Gba.Enhance.cs)
            return _lineStart + LineCycles;
        }
        _inHBlank = false;
        _lineStart += LineCycles;
        if (++VCount >= Lines) VCount = 0;
        if (VCount == 0) HiResStartFrame(); // GbaPpu.HiRes.cs
        if (VCount == VisibleLines)
        {
            // the reference points are reloaded for the next frame
            for (int i = 0; i < 2; i++) { _curX[i] = _refX[i]; _curY[i] = _refY[i]; }
            if ((_dispstat & 0x08) != 0) _gba.RaiseIrq(Gba.IrqVBlank);
            _gba.DmaTrigger(1);
            _gba.FrameComplete();
        }
        CheckVCount();
        return _lineStart + HBlankStart;
    }

    void CheckVCount()
    {
        if (VCount == _dispstat >> 8)
        {
            if ((_dispstat & 0x20) != 0) _gba.RaiseIrq(Gba.IrqVCount);
        }
    }

    bool InVBlank => VCount is >= VisibleLines and < Lines - 1;

    // ---------------------------------------------------------------- registers

    internal ushort ReadRegister(int off) => off switch
    {
        0x00 => _dispcnt,
        0x02 => _greenSwap,
        0x04 => (ushort)((_dispstat & 0xFF38) | (InVBlank ? 1 : 0) | (_inHBlank ? 2 : 0) | (VCount == _dispstat >> 8 ? 4 : 0)),
        0x06 => (ushort)VCount,
        0x08 or 0x0A or 0x0C or 0x0E => _bgcnt[(off - 8) >> 1],
        0x48 => _winin,
        0x4A => _winout,
        0x50 => _bldcnt,
        0x52 => _bldalpha,
        _ => 0,
    };

    internal void WriteRegister(int off, ushort v, ushort mask, long now)
    {
        _ = mask; _ = now;
        switch (off)
        {
            case 0x00: _dispcnt = v; break;
            case 0x02: _greenSwap = (ushort)(v & 1); break;
            case 0x04:
            {
                _dispstat = (ushort)((_dispstat & 0x0007) | (v & 0xFF38));
                break;
            }
            case 0x08: case 0x0A: case 0x0C: case 0x0E: _bgcnt[(off - 8) >> 1] = v; break;
            case >= 0x10 and < 0x20:
            {
                int bg = (off - 0x10) >> 2;
                if ((off & 2) == 0) _hofs[bg] = (ushort)(v & 0x1FF); else _vofs[bg] = (ushort)(v & 0x1FF);
                break;
            }
            case >= 0x20 and < 0x40:
            {
                int i = (off - 0x20) >> 4;
                switch (off & 0xF)
                {
                    case 0x0: _pa[i] = (short)v; break;
                    case 0x2: _pb[i] = (short)v; break;
                    case 0x4: _pc[i] = (short)v; break;
                    case 0x6: _pd[i] = (short)v; break;
                    case 0x8: _refX[i] = SignExtend28((_refX[i] & ~0xFFFF) | v); _curX[i] = _refX[i]; break;
                    case 0xA: _refX[i] = SignExtend28((_refX[i] & 0xFFFF) | v << 16); _curX[i] = _refX[i]; break;
                    case 0xC: _refY[i] = SignExtend28((_refY[i] & ~0xFFFF) | v); _curY[i] = _refY[i]; break;
                    default: _refY[i] = SignExtend28((_refY[i] & 0xFFFF) | v << 16); _curY[i] = _refY[i]; break;
                }
                break;
            }
            case 0x40: _win0h = v; break;
            case 0x42: _win1h = v; break;
            case 0x44: _win0v = v; break;
            case 0x46: _win1v = v; break;
            case 0x48: _winin = (ushort)(v & 0x3F3F); break;
            case 0x4A: _winout = (ushort)(v & 0x3F3F); break;
            case 0x4C: _mosaic = v; break;
            case 0x50: _bldcnt = (ushort)(v & 0x3FFF); break;
            case 0x52: _bldalpha = (ushort)(v & 0x1F1F); break;
            case 0x54: _bldy = (ushort)(v & 0x1F); break;
        }
    }

    static int SignExtend28(int v) => v << 4 >> 4;

    /// <summary>The DISPSTAT status bits written by the BIOS-less start (VCOUNT match flag left to the hardware).</summary>
    internal void SetDispcnt(ushort v) => _dispcnt = v;

    internal bool StateIsConsistent() => VCount is >= 0 and < Lines && Vram.Length == 0x18000 && Palette.Length == 0x400 && Oam.Length == 0x400;
}
