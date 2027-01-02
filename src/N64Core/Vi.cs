using System.Buffers.Binary;

namespace N64Core;

/// <summary>
/// The Video Interface: the line counter timed from VI_H_SYNC and VI_V_SYNC at the VI clock (NTSC 48.681812 MHz, PAL
/// 49.656530 MHz, MPAL 48.628316 MHz), the VI interrupt at VI_V_INTR, and the scan-out of the 16-bit (RGBA 5551) or 32-bit
/// (RGBA 8888) framebuffer at VI_ORIGIN with the X / Y scale and the H / V video window. The picture is made once a field,
/// when the counter wraps, from the registers then. The VI's anti-alias, divot and dither filters are replaced by an
/// optional bilinear resample (<see cref="Filter"/>); off, every output pixel is the nearest framebuffer pixel.
/// <para>Sources: n64brew "Video Interface". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed class Vi
{
    public uint Ctrl, Origin, Width, VIntr, VCurrent, Burst, VSync, HSync, HSyncLeap, HVideo, VVideo, VBurst, XScale, YScale;
    /// <summary>The line now being scanned (0 at the top of the field) and the field (interlaced modes).</summary>
    public int Line, Field;
    /// <summary>The fraction of a CPU cycle carried from line to line (the line length is not a whole number of cycles).</summary>
    public long LineFrac;
    /// <summary>The console's TV standard: 0 PAL, 1 NTSC, 2 MPAL (the VI clock).</summary>
    public int TvType = 1;

    /// <summary>The picture of the last field (0xAARRGGBB).</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[MaxWidth * MaxHeight];
    [NonState] public int FrameWidth = 320, FrameHeight = 240;
    /// <summary>Resample the framebuffer bilinearly in place of the VI's filters (a host option).</summary>
    [NonState] public bool Filter;
    /// <summary>Skip making the picture (run-ahead's hidden frames).</summary>
    [NonState] public bool SkipPicture;
    /// <summary>Fields made since power on.</summary>
    public long FieldCount;

    public const int MaxWidth = 640, MaxHeight = 576;
    [NonState] readonly N64 _m;

    internal Vi(N64 m) => _m = m;

    /// <summary>The VI clock of the TV standard.</summary>
    public int Clock => TvType switch { 0 => 49656530, 2 => 48628316, _ => 48681812 };

    public void Reset()
    {
        Ctrl = Origin = Width = VCurrent = Burst = HSyncLeap = HVideo = VVideo = VBurst = XScale = YScale = 0;
        VIntr = 0x3FF;
        VSync = HSync = 0;
        Line = Field = 0;
        LineFrac = 0;
        FieldCount = 0;
        ScheduleLine();
    }

    /// <summary>Half-lines per field (VI_V_SYNC + 1); NTSC's 525 until the game sets it.</summary>
    int HalfLines => (VSync & 0x3FF) is var v and >= 32 ? (int)v + 1 : TvType == 0 ? 625 : 525;
    /// <summary>VI clocks per line (VI_H_SYNC + 1); the standard's until the game sets it.</summary>
    int LineClocks => (HSync & 0xFFF) is var h and >= 256 ? (int)h + 1 : TvType == 0 ? 3178 : 3094;

    void ScheduleLine()
    {
        long num = (long)LineClocks * N64.CpuClock + LineFrac;
        long cycles = num / Clock;
        LineFrac = num % Clock;
        _m.Schedule(N64.EvVi, (_m.EventAt[N64.EvVi] == long.MaxValue ? _m.Cycles : _m.EventTime) + cycles);
    }

    /// <summary>The start of a line: VI_CURRENT moves, the interrupt fires at VI_V_INTR, the field ends at the last line.</summary>
    internal void LineEvent()
    {
        int lines = HalfLines >> 1;
        if ((HalfLines & 1) != 0 && Field == 1) lines++;
        Line++;
        if (Line >= lines)
        {
            Line = 0;
            if ((HalfLines & 1) != 0 && (Ctrl & 0x40) != 0) Field ^= 1;
            else Field = 0;
            EndField();
        }
        VCurrent = (uint)((Line << 1) | Field) & 0x3FF;
        if ((VCurrent & ~1u) == (VIntr & 0x3FE)) _m.Irq(N64.IntrVi);
        _m.Schedule(N64.EvVi, _m.EventTime + LineCycles());
    }

    long LineCycles()
    {
        long num = (long)LineClocks * N64.CpuClock + LineFrac;
        LineFrac = num % Clock;
        return num / Clock;
    }

    /// <summary>Ends a frame that the VI never ended (a game stopped with the VI off).</summary>
    internal void ForceFrame()
    {
        ForcedFrames++;
        EndField();
    }

    /// <summary>Frames ended by the guard because the VI's line counter never wrapped (the game stopped or never set up the VI).</summary>
    [NonState] public long ForcedFrames;

    void EndField()
    {
        FieldCount++;
        _m.FrameDone = true;
        if (!SkipPicture) ScanOut();
    }

    public uint Read(uint p) => ((p >> 2) & 15) switch
    {
        0 => Ctrl,
        1 => Origin,
        2 => Width,
        3 => VIntr,
        4 => VCurrent,
        5 => Burst,
        6 => VSync,
        7 => HSync,
        8 => HSyncLeap,
        9 => HVideo,
        10 => VVideo,
        11 => VBurst,
        12 => XScale,
        13 => YScale,
        _ => 0,
    };

    public void Write(uint p, uint v)
    {
        switch ((p >> 2) & 15)
        {
            case 0: Ctrl = v & 0x1FBFF; break;
            case 1: Origin = v & 0xFFFFFF; _m.Trace?.Invoke($"VI_ORIGIN {Origin:X6}"); break;
            case 2: Width = v & 0xFFF; break;
            case 3: VIntr = v & 0x3FF; break;
            case 4: _m.ClearIrq(N64.IntrVi); break; // a write to VI_CURRENT acknowledges the interrupt
            case 5: Burst = v & 0x3FFFFFFF; break;
            case 6: VSync = v & 0x3FF; break;
            case 7: HSync = v & 0x1FFFFF; break;
            case 8: HSyncLeap = v & 0x0FFF0FFF; break;
            case 9: HVideo = v & 0x03FF03FF; break;
            case 10: VVideo = v & 0x03FF03FF; break;
            case 11: VBurst = v & 0x03FF03FF; break;
            case 12: XScale = v & 0x0FFF0FFF; break;
            case 13: YScale = v & 0x0FFF0FFF; break;
        }
    }

    // ------------------------------------------------------------------ scan-out

    /// <summary>Makes the picture from the framebuffer as the registers describe it now.</summary>
    public void ScanOut()
    {
        int type = (int)(Ctrl & 3);
        int hStart = (int)((HVideo >> 16) & 0x3FF), hEnd = (int)(HVideo & 0x3FF);
        int vStart = (int)((VVideo >> 16) & 0x3FF), vEnd = (int)(VVideo & 0x3FF);
        uint xs = XScale & 0xFFF, ys = YScale & 0xFFF;
        int w = (int)(((long)Math.Max(0, hEnd - hStart) * xs + 512) >> 10);
        int h = (int)(((long)(Math.Max(0, vEnd - vStart) >> 1) * ys + 512) >> 10);
        if (type < 2 || w <= 0 || h <= 0 || Width == 0)
        {
            FrameWidth = 320;
            FrameHeight = 240;
            Array.Clear(FrameBuffer, 0, 320 * 240);
            return;
        }
        w = Math.Min(w, MaxWidth);
        h = Math.Min(h, MaxHeight);
        FrameWidth = w;
        FrameHeight = h;
        var ram = _m.Rdram;
        uint size = _m.RdramSize;
        int stride = (int)Width;
        bool rgba32 = type == 3;
        // the RDP worker has finished drawing what was sent before this field into the rows shown (a buffer still being
        // drawn while another is shown is not waited for)
        _m.Fence.BeforeRange(Origin, (long)h * stride * (rgba32 ? 4 : 2) + w * 4L, write: false);
        // the picture is sampled at the framebuffer's own resolution: the VI scale maps output pixels 1:1 to it here, and the
        // filter, when on, blends the neighbours by the scale's fraction of the window
        int bpp = rgba32 ? 4 : 2;
        for (int y = 0; y < h; y++)
        {
            int row = y * w;
            uint start = Origin + (uint)(y * stride * bpp);
            if (start + (uint)(w * bpp) <= size)
            {
                // the whole line inside RDRAM: no pixel to check
                var src = ram.AsSpan((int)start, w * bpp);
                var dst = FrameBuffer.AsSpan(row, w);
                if (rgba32)
                    for (int x = 0; x < dst.Length; x++) dst[x] = 0xFF000000 | (BinaryPrimitives.ReadUInt32BigEndian(src[(x * 4)..]) >> 8);
                else
                    for (int x = 0; x < dst.Length; x++) dst[x] = Rgba5551((uint)(src[x * 2] << 8 | src[x * 2 + 1]));
                continue;
            }
            for (int x = 0; x < w; x++)
            {
                uint a = Origin + (uint)((y * stride + x) * bpp);
                FrameBuffer[row + x] = Pixel(ram, size, a, rgba32);
            }
        }
        if (Filter) Smooth(w, h);
    }

    static uint Pixel(byte[] ram, uint size, uint a, bool rgba32)
    {
        if (rgba32)
        {
            if (a + 4 > size) return 0xFF000000;
            uint c = BinaryPrimitives.ReadUInt32BigEndian(ram.AsSpan((int)a));
            return 0xFF000000 | (c >> 8);
        }
        if (a + 2 > size) return 0xFF000000;
        return Rgba5551(BinaryPrimitives.ReadUInt16BigEndian(ram.AsSpan((int)a)));
    }

    /// <summary>A 16-bit framebuffer pixel (5-5-5 and the coverage bit) as the host's 8-bit channels.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    static uint Rgba5551(uint p)
    {
        uint r = (p >> 11) & 31, g = (p >> 6) & 31, b = (p >> 1) & 31;
        return 0xFF000000 | ((r << 3 | r >> 2) << 16) | ((g << 3 | g >> 2) << 8) | (b << 3 | b >> 2);
    }

    [NonState] uint[]? _smooth;

    /// <summary>The optional filter: each pixel averaged with its right and lower neighbours (a soft picture like the VI's).</summary>
    void Smooth(int w, int h)
    {
        _smooth ??= new uint[MaxWidth * MaxHeight];
        var s = _smooth;
        Array.Copy(FrameBuffer, s, w * h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                uint a = s[y * w + x], b = s[y * w + Math.Min(x + 1, w - 1)], c = s[Math.Min(y + 1, h - 1) * w + x];
                uint r = (((a >> 16) & 255) * 2 + ((b >> 16) & 255) + ((c >> 16) & 255)) >> 2;
                uint g = (((a >> 8) & 255) * 2 + ((b >> 8) & 255) + ((c >> 8) & 255)) >> 2;
                uint bl = ((a & 255) * 2 + (b & 255) + (c & 255)) >> 2;
                FrameBuffer[y * w + x] = 0xFF000000 | r << 16 | g << 8 | bl;
            }
    }
}
