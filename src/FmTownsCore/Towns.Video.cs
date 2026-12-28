using NesCore;
namespace FmTownsCore;

// Video (FM TOWNS Technical Databook chapter 4): the CRTC's 32 registers (timing, per-layer display window, start address,
// line offset, zoom), the video output controller (layer formats and priority), the palettes, the packed-pixel write mask, the
// FMR-50 compatible plane window at C0000h and the sprite engine. VRAM is kept as the 512 KB single-layer view (80100000h); the
// two-layer view at 80000000h interleaves the two 256 KB layers in 4-byte units (layer 0 the even doublewords, layer 1 the odd
// ones; inferred from the scroll units, unverified). The picture is composed once per frame at the start of vertical sync.
public sealed partial class Towns
{
    public readonly ushort[] Crtc = new ushort[32];
    public byte CrtcIndex;
    public readonly byte[] Voc = new byte[2];
    public byte VocIndex;
    /// <summary>Palettes as written (blue, red, green per entry): 256 colours, then the 16-colour palettes of layers 0 and 1.</summary>
    public readonly byte[] Pal256 = new byte[256 * 3], Pal16 = new byte[2 * 16 * 3];
    public byte PaletteIndex;
    public uint VramMask = 0xFFFFFFFF;
    public byte VramMaskIndex;
    public byte CrtOutput = 0x0F;
    public byte FmrUpdateMode, FmrDisplayMode, FmrPageSelect;
    public readonly byte[] FmrPalette = new byte[8];
    public bool FmrPaletteWritten, TextVramWritten;
    public bool VsyncIrq;
    public readonly byte[] SpriteReg = new byte[8];
    public byte SpriteIndex;
    /// <summary>The sprite buffer being shown (the engine draws into the other one).</summary>
    public int SpriteShown;
    public bool SpriteBusy;

    // raster position
    /// <summary>The current line of the frame, the CPU clock its line started at, the line length in CPU clocks.</summary>
    public int Line;
    public long LineStart;
    public int LineCycles = 508, FrameLines = 525;
    int _vsyncLines = 3;

    [NonState] uint[] _frame = new uint[720 * 512];
    [NonState] int _frameW = 640, _frameH = 480;
    [NonState] readonly uint[] _pal256Argb = new uint[256];
    [NonState] readonly uint[] _pal16Argb = new uint[32];
    [NonState] static readonly uint[] Rgb15 = BuildRgb15();

    /// <summary>The last picture (0xAARRGGBB, <see cref="FrameWidth"/> x <see cref="FrameHeight"/>).</summary>
    public uint[] FrameBuffer => _frame;
    public int FrameWidth => _frameW;
    public int FrameHeight => _frameH;

    static uint[] BuildRgb15()
    {
        var t = new uint[0x8000];
        for (int c = 0; c < 0x8000; c++)
        {
            int b = c & 31, r = (c >> 5) & 31, g = (c >> 10) & 31;
            t[c] = 0xFF000000u | (uint)((r << 3 | r >> 2) << 16 | (g << 3 | g >> 2) << 8 | (b << 3 | b >> 2));
        }
        return t;
    }

    void InitVideo() => ResetVideo();

    void ResetVideo()
    {
        Array.Clear(Crtc);
        // register set 1 (640 x 480, 256 colours, 31.47 kHz) until the boot ROM programs its own
        ushort[] set1 = [0x0060, 0x02C0, 0, 0, 0x031F, 0x0000, 0x0004, 0x0000, 0x0419, 0x008A, 0x030A, 0x008A, 0x030A, 0x0046, 0x0406, 0x0046,
            0x0406, 0x0000, 0x008A, 0x0000, 0x0080, 0x0000, 0x008A, 0x0000, 0x0080, 0x0058, 0x0001, 0x0000, 0x000F, 0x0002, 0x0000, 0x0192];
        set1.CopyTo(Crtc, 0);
        CrtcIndex = 0;
        Voc[0] = 0x0A; Voc[1] = 0x18;
        VocIndex = 0;
        VramMask = 0xFFFFFFFF;
        VramMaskIndex = 0;
        CrtOutput = 0x0F;
        FmrUpdateMode = 0x0F; FmrDisplayMode = 0x77; FmrPageSelect = 0;
        FmrPaletteWritten = TextVramWritten = false;
        VsyncIrq = false;
        Array.Clear(SpriteReg);
        SpriteIndex = 0;
        SpriteShown = 0;
        SpriteBusy = false;
        Line = 0;
        LineStart = Cpu.Cycles;
        UpdateTiming();
        RefreshPalettes();
    }

    // ------------------------------------------------------------------ CRTC

    ushort CrtcRead()
    {
        if (CrtcIndex == 0x1C) return (ushort)(Crtc[0x1C] & 0x8000);
        if (CrtcIndex != 0x1E) return 0;
        int pos = (int)(Cpu.Cycles - LineStart);
        bool hsync = pos >= LineCycles * 4 / 5;
        int disp0 = Line * 2 - Crtc[0x0D], disp1 = Line * 2 - Crtc[0x0F];
        bool v0 = Line * 2 >= Crtc[0x0D] && Line * 2 < Crtc[0x0E], v1 = Line * 2 >= Crtc[0x0F] && Line * 2 < Crtc[0x10];
        _ = disp0; _ = disp1;
        return (ushort)((v1 ? 0x8000 : 0) | (v0 ? 0x4000 : 0) | (!hsync && v1 ? 0x2000 : 0) | (!hsync && v0 ? 0x1000 : 0)
            | ((FrameCount & 1) != 0 ? 0x800 : 0) | (InVsync ? 0x400 : 0) | (hsync ? 0x200 : 0));
    }

    void CrtcWrite(ushort v)
    {
        Crtc[CrtcIndex] = v;
        if (CrtcIndex is 0x04 or 0x08 or 0x1D) UpdateTiming();
    }

    /// <summary>Dot clock from CR1's CLKSEL.</summary>
    int DotClock => (Crtc[0x1D] & 3) switch { 0 => 28_636_300, 1 => 24_545_400, 2 => 25_175_000, _ => 21_052_500 };

    bool Hz15 => Crtc[0x04] > 1200;

    void UpdateTiming()
    {
        int hst = Crtc[0x04] + 1;
        if (hst < 200) hst = 800;
        LineCycles = (int)Math.Clamp((long)hst * CpuClock / DotClock, 200, 2000);
        int vst = Crtc[0x08];
        FrameLines = Math.Clamp(vst > 100 ? (vst + 1) / 2 : 525, 200, 700);
        _vsyncLines = Math.Clamp((Crtc[0x06] + 1) / 2, 2, 12);
    }

    public bool InVsync => Line < _vsyncLines;
    public bool InHsync => Cpu.Cycles - LineStart >= LineCycles * 4 / 5;

    byte SubStatus() => (byte)((InHsync ? 2 : 0) | (InVsync ? 1 : 0));

    byte VocStatusRead()
    {
        byte r = (byte)((FmrPaletteWritten ? 0x80 : 0) | (SpriteBusy ? 2 : 0) | (SpriteShown == 0 ? 1 : 0));
        FmrPaletteWritten = false;
        return r;
    }

    // ------------------------------------------------------------------ palette

    int PaletteTarget
    {
        get
        {
            int sel = Voc[1] >> 4 & 3; // bit 1 = PLT0, bit 0 = PLT1
            if ((sel & 1) != 0) return 2;
            return (sel & 2) != 0 ? 1 : 0;
        }
    }

    byte PaletteRead(int gun)
    {
        int t = PaletteTarget;
        return t == 2 ? Pal256[PaletteIndex * 3 + gun] : Pal16[(t * 16 + (PaletteIndex & 15)) * 3 + gun];
    }

    void PaletteWrite(int gun, byte v)
    {
        int t = PaletteTarget;
        if (t == 2)
        {
            Pal256[PaletteIndex * 3 + gun] = v;
            RefreshPalette256(PaletteIndex);
        }
        else
        {
            int i = t * 16 + (PaletteIndex & 15);
            Pal16[i * 3 + gun] = (byte)(v & 0xF0);
            RefreshPalette16(i);
        }
    }

    void RefreshPalette256(int i) =>
        _pal256Argb[i] = 0xFF000000u | (uint)(Pal256[i * 3 + 1] << 16 | Pal256[i * 3 + 2] << 8 | Pal256[i * 3]);

    void RefreshPalette16(int i)
    {
        int b = Pal16[i * 3] >> 4, r = Pal16[i * 3 + 1] >> 4, g = Pal16[i * 3 + 2] >> 4;
        _pal16Argb[i] = 0xFF000000u | (uint)((r * 17) << 16 | (g * 17) << 8 | b * 17);
    }

    void RefreshPalettes()
    {
        for (int i = 0; i < 256; i++) RefreshPalette256(i);
        for (int i = 0; i < 32; i++) RefreshPalette16(i);
    }

    // ------------------------------------------------------------------ VRAM

    static int TwoLayerOffset(uint a)
    {
        int o = (int)(a & 0x7FFFF);
        int layer = o >> 18, lo = o & 0x3FFFF;
        return (lo >> 2) << 3 | layer << 2 | (lo & 3);
    }

    void VramWrite8(int off, byte v)
    {
        byte m = (byte)(VramMask >> ((off & 3) * 8));
        Vram[off] = (byte)((Vram[off] & ~m) | (v & m));
    }

    void SetMaskByte(int high, byte v)
    {
        int shift = (VramMaskIndex == 1 ? 16 : 0) + high * 8;
        VramMask = (VramMask & ~(0xFFu << shift)) | (uint)v << shift;
    }

    /// <summary>A byte of layer <paramref name="layer"/>'s own address space (two-layer formats).</summary>
    byte LayerByte(int layer, int a)
    {
        a &= 0x3FFFF;
        return Vram[(a >> 2) << 3 | layer << 2 | (a & 3)];
    }

    // FMR-50 planes at C0000h-C7FFFh: 4 planes of 640 x 400 x 1 bit over layer 0's 16-colour pixels, page from FF83h bit 4;
    // the most significant bit is the leftmost pixel (the FMR convention; unverified for the TOWNS)
    int PlaneBase(uint o) => ((FmrPageSelect >> 4) & 1) * 0x20000 + (int)(o / 80) * 320 + (int)(o % 80) * 4;

    byte FmrPlaneRead(uint o)
    {
        int b = PlaneBase(o), p = (FmrUpdateMode >> 6) & 3;
        int r = 0;
        for (int i = 0; i < 8; i++)
        {
            byte pair = LayerByte(0, b + (i >> 1));
            int px = (i & 1) == 0 ? pair & 15 : pair >> 4;
            r |= ((px >> p) & 1) << (7 - i);
        }
        return (byte)r;
    }

    void FmrPlaneWrite(uint o, byte v)
    {
        int b = PlaneBase(o), planes = FmrUpdateMode & 15;
        for (int i = 0; i < 8; i++)
        {
            int a = b + (i >> 1);
            int idx = ((a & 0x3FFFF) >> 2) << 3 | (a & 3);
            byte pair = Vram[idx];
            int shift = (i & 1) * 4;
            int px = (pair >> shift) & 15;
            int bit = (v >> (7 - i)) & 1;
            for (int p = 0; p < 4; p++) if ((planes & (1 << p)) != 0) px = (px & ~(1 << p)) | bit << p;
            Vram[idx] = (byte)((pair & ~(15 << shift)) | px << shift);
        }
    }

    // ------------------------------------------------------------------ sprites

    byte SpriteRegRead() => SpriteIndex == 6 ? (byte)((SpriteReg[6] & 0x80) != 0 ? 0x10 : 0) : SpriteReg[SpriteIndex];

    void SpriteRegWrite(byte v) => SpriteReg[SpriteIndex] = v;

    bool SpritesOn => (SpriteReg[1] & 0x80) != 0;

    /// <summary>Draws the sprite list into the hidden buffer of layer 1 (256 x 256 x 32768 colours, 512 bytes a line) and swaps
    /// the buffers: the engine's work for one frame, done at the start of vertical sync.</summary>
    void DrawSprites()
    {
        int draw = SpriteShown ^ 1;
        int bufBase = draw * 0x20000;
        for (int y = 0; y < 256; y++)
        {
            int row = bufBase + y * 512;
            for (int x = 0; x < 256; x++)
            {
                LayerWrite16(1, row + x * 2, 0x8000);
            }
        }
        int first = (SpriteReg[0] | (SpriteReg[1] & 3) << 8) & 1023;
        int ox = SpriteReg[2] | (SpriteReg[3] & 1) << 8, oy = SpriteReg[4] | (SpriteReg[5] & 1) << 8;
        for (int i = first; i < 1024; i++)
        {
            int e = i * 8;
            int sx = SpriteWord(e) & 0x1FF, sy = SpriteWord(e + 2) & 0x1FF;
            int attr = SpriteWord(e + 4), col = SpriteWord(e + 6);
            if ((col & 0x2000) != 0) continue;
            if ((attr & 0x8000) != 0) { sx = (sx + ox) & 0x1FF; sy = (sy + oy) & 0x1FF; }
            int rot = (attr >> 12) & 7;
            bool halfY = (attr & 0x800) != 0, halfX = (attr & 0x400) != 0;
            int pattern = attr & 0x3FF;
            bool table = (col & 0x8000) != 0;
            int tableAt = (col & 0xFFF) * 32;
            int w = halfX ? 8 : 16, h = halfY ? 8 : 16;
            for (int v = 0; v < h; v++)
            {
                int dy = (sy + v) & 0x1FF;
                if (dy >= 256) continue;
                for (int u = 0; u < w; u++)
                {
                    int dx = (sx + u) & 0x1FF;
                    if (dx >= 256) continue;
                    int pu = halfX ? u * 2 : u, pv = halfY ? v * 2 : v;
                    (int px, int py) = rot switch
                    {
                        0 => (pu, pv),
                        1 => (pu, 15 - pv),
                        2 => (15 - pu, pv),
                        3 => (15 - pu, 15 - pv),
                        4 => (15 - pv, 15 - pu),
                        5 => (15 - pv, pu),
                        6 => (pv, 15 - pu),
                        _ => (pv, pu),
                    };
                    ushort c;
                    if (table)
                    {
                        int b = SpriteRam[(pattern * 128 + py * 8 + (px >> 1)) & 0x1FFFF];
                        int n = (px & 1) == 0 ? b & 15 : b >> 4;
                        if (n == 0) continue;
                        c = SpriteWord((tableAt + n * 2) & 0x1FFFF);
                    }
                    else
                    {
                        c = SpriteWord((pattern * 128 + (py * 16 + px) * 2) & 0x1FFFF);
                        if ((c & 0x8000) != 0) continue;
                    }
                    LayerWrite16(1, bufBase + dy * 512 + dx * 2, c);
                }
            }
        }
        SpriteShown = draw;
    }

    ushort SpriteWord(int a) => (ushort)(SpriteRam[a & 0x1FFFF] | SpriteRam[(a + 1) & 0x1FFFF] << 8);

    void LayerWrite16(int layer, int a, ushort v)
    {
        a &= 0x3FFFF;
        int i = (a >> 2) << 3 | layer << 2 | (a & 3);
        Vram[i] = (byte)v;
        Vram[i + 1] = (byte)(v >> 8);
    }

    // ------------------------------------------------------------------ composing the picture

    /// <summary>Composes the frame from the two layers as the CRTC and the output controller describe them.</summary>
    void RenderFrame()
    {
        bool twoLayer = (Voc[0] & 0x10) != 0;
        bool on = (Crtc[0x1C] & 0x8000) != 0;
        int fmt0, fmt1; // 0 off, 4, 8 or 16 bits a pixel
        if (twoLayer)
        {
            fmt0 = (Voc[0] & 3) switch { 1 => 4, 3 => 16, _ => 0 };
            fmt1 = (Voc[0] >> 2 & 3) switch { 1 => 4, 3 => 16, _ => 0 };
            if ((CrtOutput & 0x0C) == 0) fmt0 = 0;
            if ((CrtOutput & 0x03) == 0) fmt1 = 0;
        }
        else
        {
            fmt0 = (Voc[0] & 3) switch { 2 => 8, 3 => 16, _ => 0 };
            fmt1 = 0;
            if ((CrtOutput & 0x0C) == 0) fmt0 = 0;
        }
        if (_viewEdit) { if (_view.Hides(0)) fmt0 = 0; if (_view.Hides(1)) fmt1 = 0; } // the layer switches (Towns.View.cs)
        bool hz15 = Hz15;
        int hdiv = hz15 ? 2 : 1;
        int x0 = int.MaxValue, x1 = 0, y0 = int.MaxValue, y1 = 0;
        for (int l = 0; l < 2; l++)
        {
            if (!twoLayer && l == 1) break;
            int hds = Crtc[0x09 + l * 2] & 0x7FF, hde = Crtc[0x0A + l * 2] & 0x7FF;
            int vds = Crtc[0x0D + l * 2] & 0x7FF, vde = Crtc[0x0E + l * 2] & 0x7FF;
            if (hde <= hds || vde <= vds) continue;
            x0 = Math.Min(x0, hds); x1 = Math.Max(x1, hde);
            y0 = Math.Min(y0, vds); y1 = Math.Max(y1, vde);
        }
        if (x0 >= x1 || y0 >= y1) { x0 = 0x8A; x1 = 0x30A; y0 = 0x46; y1 = 0x406; }
        int vdiv = hz15 ? 1 : 2;
        int w = Math.Clamp((x1 - x0) / hdiv, 16, 720), h = Math.Clamp((y1 - y0) / vdiv, 16, 512);
        if (_frame.Length < w * h) _frame = new uint[w * h];
        _frameW = w; _frameH = h;
        var frame = _frame;
        if (!on || (fmt0 == 0 && fmt1 == 0))
        {
            Array.Clear(frame, 0, w * h);
            Array.Fill(frame, 0xFF000000u, 0, w * h);
            return;
        }
        bool layer1Front = _viewEdit && _view.OnTop >= 0 ? _view.OnTop == 1 : (Voc[1] & 1) != 0;
        int front = layer1Front ? 1 : 0, back = front ^ 1;
        int[] fmts = [fmt0, fmt1];
        for (int oy = 0; oy < h; oy++)
        {
            int hl = y0 + oy * vdiv;
            int row = oy * w;
            for (int ox = 0; ox < w; ox++) frame[row + ox] = 0xFF000000u;
            for (int pass = 0; pass < 2; pass++)
            {
                int l = pass == 0 ? back : front;
                if (!twoLayer && l == 1) continue;
                int fmt = fmts[l];
                if (fmt == 0) continue;
                RenderLayerLine(l, fmt, twoLayer, hz15, hl, x0, hdiv, frame, row, w, pass == 1 || !twoLayer);
            }
        }
    }

    void RenderLayerLine(int l, int fmt, bool twoLayer, bool hz15, int hl, int x0, int hdiv, uint[] frame, int row, int w, bool overlay)
    {
        int hds = Crtc[0x09 + l * 2] & 0x7FF, hde = Crtc[0x0A + l * 2] & 0x7FF;
        int vds = Crtc[0x0D + l * 2] & 0x7FF, vde = Crtc[0x0E + l * 2] & 0x7FF;
        if (hl < vds || hl >= vde) return;
        int zoom = Crtc[0x1B] >> (l * 8);
        int zh = (zoom & 15) + 1, zv = ((zoom >> 4) & 15) + 1;
        int srcY = hz15 ? (hl - vds) * 2 / zv : (hl - vds) / (2 * zv);
        int unit = twoLayer ? 4 : 8;
        int fa = Crtc[0x11 + l * 4] * unit, lo = Crtc[0x14 + l * 4] * unit;
        if (l == 1 && twoLayer && SpritesOn) fa += SpriteShown * 0x20000;
        else if (l == 1 && twoLayer && (SpriteReg[6] & 0x80) != 0 && fmt == 16 && lo == 512) fa += 0x20000;
        int space = twoLayer ? 0x40000 : 0x80000;
        int lineAddr = fa + srcY * lo;
        bool front = overlay;
        int lineBytes = lo > 0 ? lo : 1024;
        for (int ox = 0; ox < w; ox++)
        {
            int clk = x0 + ox * hdiv;
            if (clk < hds || clk >= hde) continue;
            int sx = (clk - hds) / zh;
            int bitOff = sx * fmt;
            int xb = (bitOff >> 3) % lineBytes;
            int a = (lineAddr + xb) & (space - 1);
            uint argb;
            switch (fmt)
            {
                case 4:
                {
                    int b = twoLayer ? LayerByte(l, a) : Vram[a];
                    int n = (sx & 1) == 0 ? b & 15 : b >> 4;
                    if (n == 0 && front && twoLayer) continue;
                    argb = _pal16Argb[l * 16 + n];
                    break;
                }
                case 8:
                {
                    int n = twoLayer ? LayerByte(l, a) : Vram[a];
                    argb = _pal256Argb[n];
                    break;
                }
                default:
                {
                    int c = twoLayer ? LayerByte(l, a) | LayerByte(l, a + 1) << 8 : Vram[a] | Vram[(a + 1) & (space - 1)] << 8;
                    if ((c & 0x8000) != 0 && front && twoLayer) continue;
                    argb = Rgb15[c & 0x7FFF];
                    break;
                }
            }
            frame[row + ox] = argb;
        }
    }

    // ------------------------------------------------------------------ the frame loop

    /// <summary>Runs one video frame: line by line, the CPU and the devices; VSYNC (IRQ 11) at the frame's first line, the sprite
    /// engine and the picture then.</summary>
    public void RunFrame()
    {
        for (int line = 0; line < FrameLines; line++)
        {
            Line = line;
            LineStart = Cpu.Cycles;
            if (line == 0)
            {
                RenderFrame();
                if (SpritesOn) { SpriteBusy = true; DrawSprites(); }
                VsyncIrq = true;
                UpdateIrq();
            }
            if (line == _vsyncLines) SpriteBusy = false;
            long end = LineStart + LineCycles;
            while (Cpu.Cycles < end)
            {
                long slice = Math.Min(end, Cpu.Cycles + 64);
                if (Cpu.Halted && !Cpu.Intr && !Cpu.NmiPending) { Cpu.Cycles = slice; CatchUp(); continue; }
                Cpu.Run(slice);
                CatchUp();
            }
            RunSound();
        }
        FrameCount++;
    }
}
