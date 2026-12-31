namespace Ps1Core;

/// <summary>
/// The GPU (CXD8561, "v2"): 1 MB of VRAM as 1024 x 512 halfwords, the GP0 command FIFO (drawing, VRAM transfers and the
/// drawing environment), GP1 display control, the status register, the read port (VRAM reads and register reads), the
/// display (start in VRAM, ranges, 256 / 320 / 368 / 512 / 640 dots, 240 / 480 lines, 15- and 24-bit), the video timing
/// (NTSC 263 or PAL 314 lines of 3413 / 3406 video clocks, interlace fields) and the interrupts and timer signals it drives.
/// Drawing is the software rasteriser in Gpu.Raster.cs. Source: psx-spx "Graphics Processing Unit (GPU)".
/// </summary>
public sealed partial class Gpu
{
    public const int VramWidth = 1024, VramHeight = 512;
    /// <summary>The VRAM, row by row.</summary>
    public readonly ushort[] Vram = new ushort[VramWidth * VramHeight];

    // drawing environment (GP0 E1-E6)
    public uint TexPage; // GP0(E1h) bits 0-13
    public uint TexWindow; // GP0(E2h)
    public int DrawX1, DrawY1, DrawX2, DrawY2, OffsetX, OffsetY;
    public bool SetMask, CheckMask;
    public bool TexDisableAllowed;

    // display (GP1)
    public bool DisplayOff = true;
    public uint DmaDirection;
    public int DisplayX, DisplayY;
    public int HRange1 = 0x200, HRange2 = 0x200 + 2560, VRange1 = 0x10, VRange2 = 0x10 + 240;
    public uint DisplayMode;
    public bool Irq1;

    // the command FIFO and the transfers
    public readonly uint[] Fifo = new uint[16];
    public int FifoCount;
    /// <summary>Words a polyline has received (its vertices are kept in <see cref="Fifo"/>, folded as they are drawn).</summary>
    public bool InPolyline;
    // CPU to VRAM / VRAM to CPU transfer: the rectangle and the position in it
    public int XferX, XferY, XferW, XferH, XferI, XferCount;
    public bool XferWrite, XferRead;
    public uint ReadLatch;

    // timing
    public int Line;
    public bool Field; // the interlace field being shown (true: odd)
    public long LineFraction;
    public bool InVblank, SawVblank;
    /// <summary>A PAL console (its video clock, whatever the mode bit says).</summary>
    public bool ConsolePal;
    /// <summary>Frames since power on (the even / odd field follows it).</summary>
    public long Frames;

    [NonState] readonly Psx _m;
    /// <summary>The last finished picture (0xAARRGGBB), <see cref="FrameWidth"/> x <see cref="FrameHeight"/>.</summary>
    [NonState] public readonly uint[] FrameBuffer = new uint[640 * 480];
    [NonState] public int FrameWidth = 320, FrameHeight = 240;
    /// <summary>Skip making the picture (run-ahead and rollback frames that are not shown).</summary>
    [NonState] public bool SkipPicture;
    /// <summary>Pixels drawn since the last frame (the speed report).</summary>
    [NonState] public long PixelsDrawn;

    internal Gpu(Psx m) => _m = m;

    public void Reset()
    {
        Array.Clear(Vram);
        if (_hd != null) Array.Clear(_hd);
        ResetState();
        Line = 0;
        Field = false;
        LineFraction = 0;
        InVblank = true; // line 0 is above the display range: the frame starts in vertical blanking
        Frames = 0;
        _m.Schedule(Psx.EvGpu, _m.Cycles + CyclesThisLine());
    }

    void ResetState()
    {
        TexPage = TexWindow = 0;
        DrawX1 = DrawY1 = DrawX2 = DrawY2 = OffsetX = OffsetY = 0;
        SetMask = CheckMask = false;
        DisplayOff = true;
        DmaDirection = 0;
        DisplayX = DisplayY = 0;
        HRange1 = 0x200; HRange2 = 0x200 + 2560; VRange1 = 0x10; VRange2 = 0x10 + 240;
        DisplayMode = 0;
        Irq1 = false;
        FifoCount = 0;
        InPolyline = false;
        XferWrite = XferRead = false;
    }

    // ------------------------------------------------------------------ status and read port

    bool Interlaced => (DisplayMode & 0x20) != 0;
    bool Lines480 => (DisplayMode & 0x24) == 0x24;
    bool PalMode => (DisplayMode & 8) != 0;

    /// <summary>The dot clock divider of the horizontal resolution (video clocks per dot: 10, 8, 7, 5 or 4).</summary>
    public int DotDivider => (DisplayMode & 0x40) != 0 ? 7 : (DisplayMode & 3) switch { 0 => 10, 1 => 8, 2 => 5, _ => 4 };

    /// <summary>GPUSTAT (1F801814h read).</summary>
    public uint Status
    {
        get
        {
            uint s = TexPage & 0x7FF;
            if (SetMask) s |= 1u << 11;
            if (CheckMask) s |= 1u << 12;
            if (!Interlaced || Field) s |= 1u << 13;
            s |= ((TexPage >> 11) & 1) << 15;
            s |= ((DisplayMode >> 6) & 1) << 16;
            s |= (DisplayMode & 3) << 17;
            s |= ((DisplayMode >> 2) & 1) << 19;
            s |= ((DisplayMode >> 3) & 1) << 20;
            s |= ((DisplayMode >> 4) & 1) << 21;
            s |= ((DisplayMode >> 5) & 1) << 22;
            if (DisplayOff) s |= 1u << 23;
            if (Irq1) s |= 1u << 24;
            // drawing finishes when its command arrives: always ready for commands and DMA blocks
            bool ready = !XferWrite;
            s |= 1u << 26;
            if (XferRead) s |= 1u << 27;
            s |= 1u << 28;
            uint dreq = DmaDirection switch { 0 => 0, 1 => 1, 2 => 1, _ => XferRead ? 1u : 0 };
            s |= dreq << 25;
            if (!ready) s &= ~(1u << 26);
            s |= DmaDirection << 29;
            // bit 31: in 480-line mode the field being shown, also through vertical blanking; in 240-line mode the line's
            // parity, zero in blanking. psx-spx says zero in blanking for both; Chrono Cross's vblank callback waits for the bit
            // to change from the value it saw at the previous vblank and hangs in its interrupt handler when blanking reads zero
            // (docs/site/errata.md)
            if (Lines480 ? Field : !InVblank && (Line & 1) != 0) s |= 1u << 31;
            return s;
        }
    }

    /// <summary>GPUREAD (1F801810h read): the next VRAM word of a VRAM-to-CPU transfer, or the latched register.</summary>
    public uint ReadData()
    {
        if (!XferRead) return ReadLatch;
        uint lo = ReadXferPixel(), hi = ReadXferPixel();
        ReadLatch = lo | hi << 16;
        return ReadLatch;
    }

    uint ReadXferPixel()
    {
        if (!XferRead) return 0;
        int x = (XferX + XferI % XferW) & 1023, y = (XferY + XferI / XferW) & 511;
        uint v = Vram[y * VramWidth + x];
        if (++XferI >= XferCount) XferRead = false;
        return v;
    }

    // ------------------------------------------------------------------ GP1

    /// <summary>A GP1 (display control) command.</summary>
    public void WriteGp1(uint v)
    {
        uint cmd = (v >> 24) & 0x3F;
        switch (cmd)
        {
            case 0x00:
                ResetState();
                break;
            case 0x01:
                FifoCount = 0;
                InPolyline = false;
                XferWrite = false;
                XferRead = false;
                break;
            case 0x02: Irq1 = false; break;
            case 0x03: DisplayOff = (v & 1) != 0; break;
            case 0x04: DmaDirection = v & 3; break;
            case 0x05: DisplayX = (int)(v & 0x3FE); DisplayY = (int)((v >> 10) & 0x1FF); break;
            case 0x06: HRange1 = (int)(v & 0xFFF); HRange2 = (int)((v >> 12) & 0xFFF); break;
            case 0x07: VRange1 = (int)(v & 0x3FF); VRange2 = (int)((v >> 10) & 0x3FF); break;
            case 0x08:
                _m.Timers.DotClockChanging();
                DisplayMode = v & 0xFF;
                break;
            case 0x09: TexDisableAllowed = (v & 1) != 0; break;
            case >= 0x10 and <= 0x1F:
                switch (v & 0xF)
                {
                    case 2: ReadLatch = TexWindow & 0xFFFFF; break;
                    case 3: ReadLatch = (uint)(DrawX1 | DrawY1 << 10); break;
                    case 4: ReadLatch = (uint)(DrawX2 | DrawY2 << 10); break;
                    case 5: ReadLatch = (uint)((OffsetX & 0x7FF) | (OffsetY & 0x7FF) << 11); break;
                    case 7: ReadLatch = 2; break;
                    case 8: ReadLatch = 0; break;
                }
                break;
        }
    }

    // ------------------------------------------------------------------ GP0

    /// <summary>A GP0 word: a command, its parameters or transfer data.</summary>
    public void WriteGp0(uint v)
    {
        if (XferWrite) { WriteXfer(v); return; }
        if (InPolyline) { PolylineWord(v); return; }
        if (FifoCount == 0)
        {
            uint op = v >> 24;
            // single-word commands that take no FIFO space
            if (op == 0x00 || (op >= 0x03 && op <= 0x1E) || op == 0xE0 || op >= 0xE7) return;
            if (op == 0x01) return; // clear the texture cache (there is none here)
            if (op == 0x1F) { Irq1 = true; _m.Irq(Psx.IrqGpu); return; }
            if (op >= 0xE1 && op <= 0xE6) { Environment(v); return; }
        }
        if (_pg != null) _fifoTag[FifoCount] = _pg.Incoming;
        Fifo[FifoCount++] = v;
        uint c = Fifo[0] >> 24;
        int need = CommandLength(c);
        if ((c >> 5) == 2 && (c & 0x08) != 0 && FifoCount == need)
        {
            // a polyline: the first segment is complete; the rest comes vertex by vertex
            DrawFirstPolylineSegment();
            return;
        }
        if (FifoCount < need) return;
        FifoCount = 0;
        Execute();
    }

    /// <summary>Words in the command <paramref name="c"/> (a polyline: up to its first segment).</summary>
    static int CommandLength(uint c)
    {
        switch (c >> 5)
        {
            case 1:
                {
                    int verts = (c & 0x08) != 0 ? 4 : 3;
                    int per = (c & 0x04) != 0 ? 2 : 1;
                    return 1 + verts * per + ((c & 0x10) != 0 ? verts - 1 : 0);
                }
            case 2: return (c & 0x10) != 0 ? 4 : 3;
            case 3:
                {
                    int n = 2 + ((c & 0x04) != 0 ? 1 : 0);
                    if (((c >> 3) & 3) == 0) n++;
                    return n;
                }
            case 4: return 4;
            case 5: return 3;
            case 6: return 3;
            default: return c == 0x02 ? 3 : 1;
        }
    }

    void Environment(uint v)
    {
        switch (v >> 24)
        {
            case 0xE1: TexPage = v & 0x3FFF; break;
            case 0xE2: TexWindow = v & 0xFFFFF; break;
            case 0xE3: DrawX1 = (int)(v & 0x3FF); DrawY1 = (int)((v >> 10) & 0x1FF); break;
            case 0xE4: DrawX2 = (int)(v & 0x3FF); DrawY2 = (int)((v >> 10) & 0x1FF); break;
            case 0xE5: OffsetX = ((int)(v << 21)) >> 21; OffsetY = ((int)(v << 10)) >> 21; break;
            case 0xE6: SetMask = (v & 1) != 0; CheckMask = (v & 2) != 0; break;
        }
    }

    void Execute()
    {
        uint c = Fifo[0] >> 24;
        switch (c >> 5)
        {
            case 0: if (c == 0x02) { Fill(); HdPass(c); } break;
            case 1: Polygon(c); break; // the enhanced VRAM's pass is in Polygon
            case 2: Line2(c); break;   // and in Line2 / PolylineWord
            case 3: Rectangle(c); HdPass(c); break;
            case 4: CopyVram(); HdPass(c); break;
            case 5:
                XferX = (int)(Fifo[1] & 0x3FF); XferY = (int)((Fifo[1] >> 16) & 0x1FF);
                XferW = (int)(((Fifo[2] & 0xFFFF) - 1) & 0x3FF) + 1; XferH = (int)(((Fifo[2] >> 16) - 1) & 0x1FF) + 1;
                XferI = 0;
                XferCount = XferW * XferH;
                XferWrite = true;
                break;
            case 6:
                XferX = (int)(Fifo[1] & 0x3FF); XferY = (int)((Fifo[1] >> 16) & 0x1FF);
                XferW = (int)(((Fifo[2] & 0xFFFF) - 1) & 0x3FF) + 1; XferH = (int)(((Fifo[2] >> 16) - 1) & 0x1FF) + 1;
                XferI = 0;
                XferCount = XferW * XferH;
                XferRead = true;
                break;
        }
    }

    void WriteXfer(uint v)
    {
        WriteXferPixel((ushort)v);
        if (XferWrite) WriteXferPixel((ushort)(v >> 16));
    }

    void WriteXferPixel(ushort p)
    {
        int x = (XferX + XferI % XferW) & 1023, y = (XferY + XferI / XferW) & 511;
        int i = y * VramWidth + x;
        if (!CheckMask || (Vram[i] & 0x8000) == 0) Vram[i] = (ushort)(p | (SetMask ? 0x8000 : 0));
        if (_hd != null) HdUpload(x, y, p);
        if (++XferI >= XferCount) XferWrite = false;
    }

    void Fill()
    {
        uint col = Fifo[0];
        ushort p = (ushort)(((col >> 3) & 0x1F) | ((col >> 11) & 0x1F) << 5 | ((col >> 19) & 0x1F) << 10);
        int x0 = (int)(Fifo[1] & 0x3F0), y0 = (int)((Fifo[1] >> 16) & 0x1FF);
        int w = (int)(((Fifo[2] & 0x3FF) + 0xF) & ~0xFu), h = (int)((Fifo[2] >> 16) & 0x1FF);
        var vram = Vram;
        for (int y = 0; y < h; y++)
        {
            int row = ((y0 + y) & 511) * VramWidth;
            for (int x = 0; x < w; x++) vram[row + ((x0 + x) & 1023)] = p;
        }
        PixelsDrawn += (long)w * h;
    }

    void CopyVram()
    {
        int sx = (int)(Fifo[1] & 0x3FF), sy = (int)((Fifo[1] >> 16) & 0x1FF);
        int dx = (int)(Fifo[2] & 0x3FF), dy = (int)((Fifo[2] >> 16) & 0x1FF);
        int w = (int)(((Fifo[3] & 0xFFFF) - 1) & 0x3FF) + 1, h = (int)(((Fifo[3] >> 16) - 1) & 0x1FF) + 1;
        var vram = Vram;
        for (int y = 0; y < h; y++)
        {
            int srow = ((sy + y) & 511) * VramWidth, drow = ((dy + y) & 511) * VramWidth;
            for (int x = 0; x < w; x++)
            {
                ushort p = vram[srow + ((sx + x) & 1023)];
                int d = drow + ((dx + x) & 1023);
                if (CheckMask && (vram[d] & 0x8000) != 0) continue;
                vram[d] = (ushort)(p | (SetMask ? 0x8000 : 0));
            }
        }
        PixelsDrawn += (long)w * h;
    }

    // ------------------------------------------------------------------ timing

    int LinesPerFrame => PalMode ? (Interlaced ? (Field ? 313 : 312) : 314) : (Interlaced ? (Field ? 263 : 262) : 263);

    /// <summary>CPU cycles of the next line: 3413 (NTSC) or 3406 (PAL) clocks of the console's video clock.</summary>
    long CyclesThisLine()
    {
        long videoPerLine = PalMode ? 3406 : 3413;
        long videoClock = ConsolePal ? 53203425 : 53693175;
        long num = videoPerLine * Psx.CpuClock + LineFraction;
        long c = num / videoClock;
        LineFraction = num % videoClock;
        return c;
    }

    /// <summary>A new line begins: horizontal blanking for the timers, vertical blanking and the frame at its edges.</summary>
    internal void LineEvent()
    {
        Line++;
        if (Line >= LinesPerFrame)
        {
            Line = 0;
            if (Interlaced) Field = !Field;
            else Field = false;
            if (!SawVblank)
            {
                // a display range with no blanking in it (Y1 = 0, Y2 past the last line): the frame still ends here
                Frames++;
                if (!SkipPicture) MakePicture();
                _m.FrameDone = true;
            }
            SawVblank = false;
        }
        _m.Timers.Hblank(true);
        _m.Timers.Hblank(false);
        int vbStart = Math.Min(VRange2, LinesPerFrame), vbEnd = VRange1;
        bool vb = Line < vbEnd || Line >= vbStart;
        if (vb != InVblank)
        {
            InVblank = vb;
            _m.Timers.Vblank(vb);
            if (vb)
            {
                SawVblank = true;
                _m.Irq(Psx.IrqVblank);
                Frames++;
                if (!SkipPicture) MakePicture();
                _m.FrameDone = true;
            }
        }
        _m.Spu.CatchUp();
        _m.Schedule(Psx.EvGpu, _m.EventTime + CyclesThisLine());
    }

    // ------------------------------------------------------------------ the picture

    internal static uint Rgb15(ushort p)
    {
        uint r = (uint)(p & 0x1F), g = (uint)((p >> 5) & 0x1F), b = (uint)((p >> 10) & 0x1F);
        r = r << 3 | r >> 2; g = g << 3 | g >> 2; b = b << 3 | b >> 2;
        return 0xFF000000 | r << 16 | g << 8 | b;
    }

    /// <summary>Copies the display area to <see cref="FrameBuffer"/>: its width by the resolution (640 shown as 320, the
    /// hosts' limit is 512), its height by the vertical display range (doubled in 480-line mode, halved again above 480).</summary>
    void MakePicture()
    {
        int w = (DisplayMode & 0x40) != 0 ? 368 : (DisplayMode & 3) switch { 0 => 256, 1 => 320, 2 => 512, _ => 640 };
        int lines = Math.Clamp(VRange2 - VRange1, 1, PalMode ? 288 : 240);
        int h = Lines480 ? lines * 2 : lines;
        int step = 1;
        if (h > 480) { h /= 2; step = 2; }
        int outW = w > 512 ? w / 2 : w;
        FrameWidth = outW;
        FrameHeight = h;
        var fb = FrameBuffer;
        var vram = Vram;
        if (DisplayOff)
        {
            Array.Fill(fb, 0xFF000000u, 0, outW * h);
            if (_hd != null) HdBlank(outW, h);
            return;
        }
        bool rgb24 = (DisplayMode & 0x10) != 0;
        if (_hd != null && !rgb24)
        {
            HdPicture(w, h, step, outW); // with the enhancements on, the picture is the enhanced VRAM's (Gpu.Hd.cs)
            return;
        }
        for (int y = 0; y < h; y++)
        {
            int vy = (DisplayY + y * step) & 511;
            int row = vy * VramWidth;
            int o = y * outW;
            if (rgb24)
            {
                int baseByte = DisplayX * 2;
                for (int x = 0; x < outW; x++)
                {
                    int sx = w > 512 ? x * 2 : x;
                    int b = baseByte + sx * 3;
                    uint r = Byte24(vram, row, b), g = Byte24(vram, row, b + 1), bl = Byte24(vram, row, b + 2);
                    fb[o + x] = 0xFF000000 | r << 16 | g << 8 | bl;
                }
            }
            else if (w > 512)
            {
                for (int x = 0; x < outW; x++)
                {
                    uint a = Rgb15(vram[row + ((DisplayX + x * 2) & 1023)]), b = Rgb15(vram[row + ((DisplayX + x * 2 + 1) & 1023)]);
                    fb[o + x] = 0xFF000000 | (((a & 0xFEFEFE) >> 1) + ((b & 0xFEFEFE) >> 1));
                }
            }
            else for (int x = 0; x < outW; x++) fb[o + x] = Rgb15(vram[row + ((DisplayX + x) & 1023)]);
        }
        if (_hd != null) HdFromFrame(outW, h); // 24-bit: the real VRAM's picture (a movie), made larger
    }

    static uint Byte24(ushort[] vram, int row, int b)
    {
        ushort p = vram[row + ((b >> 1) & 1023)];
        return (b & 1) == 0 ? (uint)(p & 0xFF) : (uint)(p >> 8);
    }
}
