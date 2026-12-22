namespace MdCore;

// The graphics ASIC ("stamp" rotation and scaling, 2M mode): for each of V-dot-size lines it reads a trace vector (start X and Y
// in 13.3 fixed point, then the per-pixel steps in signed 5.11) from the table at the trace vector base and walks the stamp map
// along it for H-dot-size pixels, each pixel read from the stamp under it (16x16 or 32x32 pixels, flipped and turned by the map
// entry, stamp 0 transparent) and written into the image buffer, a block of VDP cells stacked (V cell size + 1) high, starting
// at the buffer's start address and pixel offset. Outside the map the pixel is 0 unless the map repeats. The operation takes
// time (GRON reads 1 until then); its end raises the level 1 interrupt. The register formats are the Hardware Manual's; the
// rotation direction and the time per pixel are assumptions (docs/cleanroom/SEGACD.md).
public sealed partial class MegaCd
{
    /// <summary>Sub-CPU clocks per pixel drawn (an assumption).</summary>
    const int GfxClocksPerPixel = 4;

    int _stampSize;
    ushort _stampMap, _imageStart, _traceBase;
    int _imageVCells, _imageOffset, _imageH, _imageV;
    long _gfxDone = long.MaxValue;

    void ResetGfx()
    {
        _stampSize = 0; _stampMap = _imageStart = _traceBase = 0;
        _imageVCells = _imageOffset = _imageH = _imageV = 0;
        _gfxDone = long.MaxValue;
    }

    bool GfxBusy => _gfxDone != long.MaxValue;

    ushort GfxRegister(uint r) => r switch
    {
        0x58 => (ushort)((GfxBusy ? 0x8000 : 0) | _stampSize),
        0x5A => _stampMap,
        0x5C => (ushort)_imageVCells,
        0x5E => _imageStart,
        0x60 => (ushort)_imageOffset,
        0x62 => (ushort)_imageH,
        0x64 => GfxBusy ? (ushort)_imageV : (ushort)0,
        _ => _traceBase,
    };

    void WriteGfxRegister(uint r, ushort v, int byteMask)
    {
        if (byteMask != 3)
        {
            // bytes go to the register's low or high half
            ushort old = GfxRegister(r);
            v = (byteMask & 2) != 0 ? (ushort)(old & 0x00FF | v & 0xFF00) : (ushort)(old & 0xFF00 | v & 0x00FF);
        }
        switch (r)
        {
            case 0x58: _stampSize = v & 7; break;
            case 0x5A: _stampMap = v; break;
            case 0x5C: _imageVCells = v & 0x1F; break;
            case 0x5E: _imageStart = (ushort)(v & 0xFFF8); break;
            case 0x60: _imageOffset = v & 0x3F; break;
            case 0x62: _imageH = v & 0x1FF; break;
            case 0x64: _imageV = v & 0xFF; break;
            case 0x66:
                _traceBase = (ushort)(v & 0xFFFE);
                StartGfx();
                break;
        }
    }

    void StartGfx()
    {
        DrawStamps();
        long clocks = 32 + (long)_imageV * (_imageH * GfxClocksPerPixel + 16);
        _gfxDone = Sub.Cycles + clocks;
        UpdateNextEvent();
    }

    void GfxFinished()
    {
        _gfxDone = long.MaxValue;
        _imageV = 0;
        Raise(1);
    }

    ushort W16(int o) => (ushort)(_wram[o & 0x3FFFE] << 8 | _wram[(o & 0x3FFFE) + 1]);

    /// <summary>The whole operation into Word RAM (2M layout).</summary>
    void DrawStamps()
    {
        bool big = (_stampSize & 2) != 0, screens16 = (_stampSize & 4) != 0, repeat = (_stampSize & 1) != 0;
        int stamp = big ? 32 : 16;
        int mapDots = screens16 ? 4096 : 256;
        int mapW = mapDots / stamp;
        int mapMask = screens16 ? big ? 0x38000 : 0x20000 : big ? 0x3FF80 : 0x3FE00;
        int mapBase = (_stampMap << 2) & mapMask;
        int bufBase = (_imageStart << 2) & 0x3FFE0;
        int vcells = _imageVCells + 1;
        int offY = (_imageOffset >> 3) & 7, offX = _imageOffset & 7;
        int trace = (_traceBase << 2) & 0x3FFF8;
        for (int line = 0; line < _imageV; line++)
        {
            int tv = trace + line * 8;
            // positions in 1/2048 pixel: 13.3 start values shifted up, 5.11 steps
            long x = (long)W16(tv) << 8, y = (long)W16(tv + 2) << 8;
            int dx = (short)W16(tv + 4), dy = (short)W16(tv + 6);
            int oy = line + offY;
            for (int px = 0; px < _imageH; px++)
            {
                int ix = (int)(x >> 11), iy = (int)(y >> 11);
                x += dx; y += dy;
                int pixel = 0;
                bool outside = (ix & ~(mapDots - 1)) != 0 || (iy & ~(mapDots - 1)) != 0;
                if (!outside || repeat)
                {
                    ix &= mapDots - 1; iy &= mapDots - 1;
                    int entry = W16(mapBase + ((iy / stamp) * mapW + ix / stamp) * 2);
                    int number = big ? entry & 0x7FC : entry & 0x7FF;
                    if (number != 0)
                    {
                        int sx = ix & (stamp - 1), sy = iy & (stamp - 1);
                        if ((entry & 0x8000) != 0) sx = stamp - 1 - sx;
                        int u, v;
                        switch ((entry >> 13) & 3)
                        {
                            case 0: u = sx; v = sy; break;
                            case 1: u = sy; v = stamp - 1 - sx; break;
                            case 2: u = stamp - 1 - sx; v = stamp - 1 - sy; break;
                            default: u = stamp - 1 - sy; v = sx; break;
                        }
                        int cells = stamp / 8;
                        int addr = number * 128 + ((u >> 3) * cells + (v >> 3)) * 32 + (v & 7) * 4 + ((u & 7) >> 1);
                        byte b = _wram[addr & 0x3FFFF];
                        pixel = (u & 1) == 0 ? b >> 4 : b & 0x0F;
                    }
                }
                int ox = px + offX;
                int o = bufBase + ((ox >> 3) * vcells + (oy >> 3)) * 32 + (oy & 7) * 4 + ((ox & 7) >> 1);
                o &= 0x3FFFF;
                _wram[o] = (ox & 1) == 0 ? (byte)(_wram[o] & 0x0F | pixel << 4) : (byte)(_wram[o] & 0xF0 | pixel);
            }
        }
    }

    bool GfxConsistent() => _imageVCells is >= 0 and < 32 && _imageH is >= 0 and < 512 && _imageV is >= 0 and < 256;
}
