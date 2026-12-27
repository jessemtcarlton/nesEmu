using NesCore;

namespace AtariCore;

/// <summary>
/// Tom's blitter (Technical Reference Manual, "Blitter", "Register Description", "Modes of Operation"; docs/cleanroom/JAGUAR.md):
/// two address generators over pixel windows (A1 with fractional increments and clipping, A2 with masking), the inner and
/// outer loops, the logic function unit, pattern data, the bit and data comparators, Gouraud intensities and Z values for
/// 16-bit pixels, and the phrase-mode pointer rules games compute their steps for.
/// </summary>
/// <remarks>
/// A blit runs to the end when B_CMD is written (the status reads idle from then on) and raises GPU interrupt 4. Phrase mode is
/// done a pixel at a time with the phrase-mode pointer updates at the end of each inner loop: pixels outside the blit in the
/// first and last phrase are left as they were (the real blitter writes them back from the destination data). Collision
/// stops (B_STOP) are not modelled.
/// </remarks>
public sealed class Blitter
{
    [NonState] readonly Jaguar _j;

    public uint A1Base, A1Flags, A1Clip, A2Base, A2Flags, A2Mask, Command, Count;
    /// <summary>A1's pointer in 16.16 (A1_PIXEL integer, A1_FPIXEL fraction), its outer step and inner increment.</summary>
    public int A1X, A1Y, A1StepX, A1StepY, A1FStepX, A1FStepY, A1IncX, A1IncY, A1FIncX, A1FIncY;
    /// <summary>A2's pointer and outer step (integers).</summary>
    public int A2X, A2Y, A2StepX, A2StepY;
    public ulong SrcData, DstData, DstZ, SrcZ1, SrcZ2, Pattern;
    public uint IntensityInc, ZInc, Stop;
    /// <summary>The system clock the last blit's time runs out at: until then the status reads busy.</summary>
    public long BusyUntil;
    /// <summary>Pixels the blitter has written or read since power-on (statistics for tests and benchmarks).</summary>
    [NonState] public long Pixels;
    /// <summary>Called as each blit starts (tests' tracing; null normally).</summary>
    [NonState] public Action<Blitter>? Started;

    public Blitter(Jaguar j) => _j = j;

    public void PowerOn()
    {
        A1Base = A1Flags = A1Clip = A2Base = A2Flags = A2Mask = Command = Count = 0;
        A1X = A1Y = A1StepX = A1StepY = A1FStepX = A1FStepY = A1IncX = A1IncY = A1FIncX = A1FIncY = 0;
        A2X = A2Y = A2StepX = A2StepY = 0;
        SrcData = DstData = DstZ = SrcZ1 = SrcZ2 = Pattern = 0;
        IntensityInc = ZInc = Stop = 0;
        BusyUntil = 0;
    }

    /// <summary>The time of the processor asking: the GPU's own clock while it runs ahead of the slice, else the slice's.</summary>
    long Now() => Math.Max(_j.Clock, _j.Gpu.Running ? _j.Gpu.Clock : 0);

    /// <summary>A read of a blitter register (offset from F02200h): the pointers and the status (idle).</summary>
    public uint ReadRegister(uint off) => off switch
    {
        0x0C => (uint)(A1Y >> 16) << 16 | (uint)(A1X >> 16) & 0xFFFF,
        0x18 => (uint)(A1Y & 0xFFFF) << 16 | (uint)(A1X & 0xFFFF),
        0x30 => (uint)A2Y << 16 | (uint)A2X & 0xFFFF,
        0x38 => Now() >= BusyUntil ? 1u : 0u, // bit 0: idle
        _ => 0,
    };

    /// <summary>A write of a blitter register; B_CMD starts the blit.</summary>
    public void WriteRegister(uint off, uint v)
    {
        switch (off)
        {
            case 0x00: A1Base = v & 0xFFFFF8; break;
            case 0x04: A1Flags = v; break;
            case 0x08: A1Clip = v; break;
            case 0x0C: A1X = (A1X & 0xFFFF) | (int)(v << 16); A1Y = (A1Y & 0xFFFF) | (int)(v & 0xFFFF0000); break;
            case 0x10: A1StepX = (short)v; A1StepY = (short)(v >> 16); break;
            case 0x14: A1FStepX = (int)(v & 0xFFFF); A1FStepY = (int)(v >> 16); break;
            case 0x18: A1X = (int)(A1X & 0xFFFF0000) | (int)(v & 0xFFFF); A1Y = (int)(A1Y & 0xFFFF0000) | (int)(v >> 16); break;
            case 0x1C: A1IncX = (short)v; A1IncY = (short)(v >> 16); break;
            case 0x20: A1FIncX = (int)(v & 0xFFFF); A1FIncY = (int)(v >> 16); break;
            case 0x24: A2Base = v & 0xFFFFF8; break;
            case 0x28: A2Flags = v; break;
            case 0x2C: A2Mask = v; break;
            case 0x30: A2X = (int)(v & 0xFFFF); A2Y = (int)(v >> 16); break;
            case 0x34: A2StepX = (short)v; A2StepY = (short)(v >> 16); break;
            case 0x38: Command = v; Run(); break;
            case 0x3C: Count = v; break;
            case 0x40: SrcData = SetHigh(SrcData, v); break;
            case 0x44: SrcData = SetLow(SrcData, v); break;
            case 0x48: DstData = SetHigh(DstData, v); break;
            case 0x4C: DstData = SetLow(DstData, v); break;
            case 0x50: DstZ = SetHigh(DstZ, v); break;
            case 0x54: DstZ = SetLow(DstZ, v); break;
            case 0x58: SrcZ1 = SetHigh(SrcZ1, v); break;
            case 0x5C: SrcZ1 = SetLow(SrcZ1, v); break;
            case 0x60: SrcZ2 = SetHigh(SrcZ2, v); break;
            case 0x64: SrcZ2 = SetLow(SrcZ2, v); break;
            case 0x68: Pattern = SetHigh(Pattern, v); break;
            case 0x6C: Pattern = SetLow(Pattern, v); break;
            case 0x70: IntensityInc = v; break;
            case 0x74: ZInc = v; break;
            case 0x78: Stop = v; break;
            default:
                if (off >= 0x7C && off < 0x8C) SetIntensity((int)(3 - (off - 0x7C) / 4), v);
                else if (off >= 0x8C && off < 0x9C) SetZ((int)(3 - (off - 0x8C) / 4), v);
                break;
        }
    }

    static ulong SetHigh(ulong r, uint v) => (r & 0xFFFFFFFF) | (ulong)v << 32;
    static ulong SetLow(ulong r, uint v) => (r & 0xFFFFFFFF00000000) | v;

    /// <summary>B_I0-B_I3: the 8.16 intensity of lane n (lane 3 = the leftmost pixel of a phrase, bits 63-48: BeamRacer's
    /// reading, unverified): its integer in the pattern's low byte of the lane, its fraction in the source data's lane.</summary>
    void SetIntensity(int lane, uint v)
    {
        int sh = 16 * lane;
        Pattern = (Pattern & ~(0xFFUL << sh)) | (ulong)(v >> 16 & 0xFF) << sh;
        SrcData = (SrcData & ~(0xFFFFUL << sh)) | (ulong)(v & 0xFFFF) << sh;
    }

    void SetZ(int lane, uint v)
    {
        int sh = 16 * lane;
        SrcZ1 = (SrcZ1 & ~(0xFFFFUL << sh)) | (ulong)(v >> 16) << sh;
        SrcZ2 = (SrcZ2 & ~(0xFFFFUL << sh)) | (ulong)(v & 0xFFFF) << sh;
    }

    // ---------------------------------------------------------------- windows

    /// <summary>The window width from the flags' six-bit float (bits 9-14): (4 + mantissa) x 2^exponent / 4.</summary>
    public static int WindowWidth(uint flags)
    {
        int f = (int)(flags >> 9 & 0x3F);
        int e = f >> 2, m = f & 3;
        return (4 + m) << e >> 2;
    }

    static int PitchPhrases(uint flags) => (flags & 3) switch { 0 => 1, 1 => 2, 2 => 4, _ => 3 };

    /// <summary>The byte address and the bit offset (from the most significant bit of that byte) of pixel (x, y).</summary>
    static uint PixelAddress(uint baseAddr, uint flags, int x, int y, bool z, out int bit)
    {
        int depth = (int)(flags >> 3 & 7);
        if (depth > 5) depth = 5;
        int bpp = 1 << depth;
        int perPhrase = 64 >> depth;
        long offset = (long)(y & 0xFFF) * WindowWidth(flags) + (x & 0xFFFF);
        long phrase = offset / perPhrase;
        int k = (int)(offset % perPhrase);
        long addr = baseAddr + phrase * PitchPhrases(flags) * 8;
        if (z)
        {
            // Z data: 16 bits a pixel, ZOFFS phrases after the pixels' phrase
            bit = 0;
            return (uint)(addr + (flags >> 6 & 7) * 8 + (k * 2 & 7)) & 0xFFFFFF;
        }
        int bits = k * bpp;
        bit = bits & 7;
        return (uint)(addr + (bits >> 3)) & 0xFFFFFF;
    }

    uint ReadPixel(uint baseAddr, uint flags, int x, int y)
    {
        int depth = (int)(flags >> 3 & 7);
        uint a = PixelAddress(baseAddr, flags, x, y, false, out int bit);
        switch (depth)
        {
            case 3: return _j.Read8(a);
            case 4: return _j.Read16(a);
            case 5: case 6: case 7: return _j.Read32(a);
            default:
            {
                int bpp = 1 << depth;
                return (uint)(_j.Read8(a) >> (8 - bit - bpp)) & (uint)((1 << bpp) - 1);
            }
        }
    }

    void WritePixel(uint baseAddr, uint flags, int x, int y, uint v)
    {
        int depth = (int)(flags >> 3 & 7);
        uint a = PixelAddress(baseAddr, flags, x, y, false, out int bit);
        switch (depth)
        {
            case 3: _j.Write8(a, (byte)v); break;
            case 4: _j.Write16(a, (ushort)v); break;
            case 5: case 6: case 7: _j.Write32(a, v); break;
            default:
            {
                int bpp = 1 << depth;
                int sh = 8 - bit - bpp, mask = ((1 << bpp) - 1) << sh;
                byte old = _j.Read8(a);
                _j.Write8(a, (byte)((old & ~mask) | ((int)v << sh & mask)));
                break;
            }
        }
    }

    ushort ReadZ(uint baseAddr, uint flags, int x, int y) => _j.Read16(PixelAddress(baseAddr, flags, x, y, true, out _));

    void WriteZ(uint baseAddr, uint flags, int x, int y, ushort v) => _j.Write16(PixelAddress(baseAddr, flags, x, y, true, out _), v);

    // ---------------------------------------------------------------- the blit

    void Run()
    {
        Started?.Invoke(this);
        uint cmd = Command;
        bool srcen = (cmd & 1) != 0, srcenz = (cmd & 2) != 0, srcenx = (cmd & 4) != 0;
        bool dsten = (cmd & 8) != 0, dstenz = (cmd & 0x10) != 0, dstwrz = (cmd & 0x20) != 0, clip = (cmd & 0x40) != 0;
        bool upda1f = (cmd & 0x100) != 0, upda1 = (cmd & 0x200) != 0, upda2 = (cmd & 0x400) != 0, dsta2 = (cmd & 0x800) != 0;
        bool gourd = (cmd & 0x1000) != 0, gourz = (cmd & 0x2000) != 0;
        bool patdsel = (cmd & 0x10000) != 0, adddsel = (cmd & 0x20000) != 0;
        int zmode = (int)(cmd >> 18 & 7), lfu = (int)(cmd >> 21 & 0xF);
        bool cmpdst = (cmd & 0x2000000) != 0, bcompen = (cmd & 0x4000000) != 0, dcompen = (cmd & 0x8000000) != 0;
        bool bkgwren = (cmd & 0x10000000) != 0, srcshade = (cmd & 0x40000000) != 0;

        int inner = (int)(Count & 0xFFFF), outer = (int)(Count >> 16);
        if (inner == 0) inner = 0x10000;
        if (outer == 0) outer = 0x10000;
        if ((long)inner * outer > 4_000_000) outer = Math.Max(1, 4_000_000 / inner); // a guard against a runaway count
        Pixels += (long)inner * outer;
        // its time (BeamRacer's estimate, unverified): a clock a pixel, or a phrase in phrase mode, one more for each read
        // (source, destination, Z), and a few clocks an outer loop
        {
            int perPhrase = 64 >> Math.Min((int)((dsta2 ? A2Flags : A1Flags) >> 3 & 7), 5);
            long steps = (A1Flags >> 16 & 3) == 0 ? (inner + perPhrase - 1) / perPhrase : inner;
            int reads = (srcen ? 1 : 0) + (dsten ? 1 : 0) + (dstenz ? 1 : 0) + (srcenz ? 1 : 0);
            BusyUntil = Now() + outer * (steps * (1 + reads) + 4);
        }

        uint dstFlags = dsta2 ? A2Flags : A1Flags, srcFlags = dsta2 ? A1Flags : A2Flags;
        uint dstBase = dsta2 ? A2Base : A1Base, srcBase = dsta2 ? A1Base : A2Base;
        int dstDepth = (int)(dstFlags >> 3 & 7), srcDepth = (int)(srcFlags >> 3 & 7);
        int dstBpp = 1 << Math.Min(dstDepth, 5);
        uint dstMask = dstBpp >= 32 ? 0xFFFFFFFF : (1u << dstBpp) - 1;
        int a1Mode = (int)(A1Flags >> 16 & 3), a2Mode = (int)(A2Flags >> 16 & 3);
        bool phrase = a1Mode == 0;
        // the Y add-control bug: A1's bit drives both generators (the manual's "Blitter bugs")
        int yAdd = (A1Flags >> 18 & 1) != 0 ? ((A1Flags >> 20 & 1) != 0 ? -1 : 1) : 0;
        int a1XAdd = a1Mode == 1 ? ((A1Flags >> 19 & 1) != 0 ? -1 : 1) : 0;
        int a2XAdd = a2Mode == 1 ? ((A2Flags >> 19 & 1) != 0 ? -1 : 1) : 0;
        int clipW = (int)(A1Clip & 0x7FFF), clipH = (int)(A1Clip >> 16 & 0x7FFF);
        bool mask2 = (A2Flags & 0x8000) != 0;
        int maskX = (int)(A2Mask & 0xFFFF), maskY = (int)(A2Mask >> 16);
        int a1PerPhrase = 64 >> Math.Min((int)(A1Flags >> 3 & 7), 5), a2PerPhrase = 64 >> Math.Min((int)(A2Flags >> 3 & 7), 5);

        // the four Gouraud / Z lanes (lane 3 = the leftmost pixel of a phrase)
        Span<int> inten = stackalloc int[4];
        Span<long> zval = stackalloc long[4];
        for (int l = 0; l < 4; l++)
        {
            inten[l] = (int)((Pattern >> (16 * l) & 0xFF) << 16 | (SrcData >> (16 * l) & 0xFFFF));
            zval[l] = (long)((SrcZ1 >> (16 * l) & 0xFFFF) << 16 | (SrcZ2 >> (16 * l) & 0xFFFF));
        }
        int iinc = (int)IntensityInc, zinc = (int)ZInc;

        for (int o = 0; o < outer; o++)
        {
            int a1StartX = A1X >> 16, a2StartX = A2X;
            int bitCounter = 0;
            ulong srcPhrase = 0;
            if (bcompen && srcen && srcDepth != 0)
            {
                // the bit comparator reads its bits from the source phrase (see the remarks)
                int sx = dsta2 ? A1X >> 16 : A2X, sy = dsta2 ? A1Y >> 16 : A2Y;
                srcPhrase = _j.Read64(PixelAddress(srcBase, srcFlags, sx, sy, false, out _) & 0xFFFFF8);
            }
            for (int i = 0; i < inner; i++)
            {
                int ax = A1X >> 16, ay = A1Y >> 16;
                int bx = A2X, by = A2Y;
                if (mask2) { bx &= maskX; by &= maskY; }
                int dx = dsta2 ? bx : ax, dy = dsta2 ? by : ay;
                int sx = dsta2 ? ax : bx, sy = dsta2 ? ay : by;
                int lane = 3 - ((dx & 0xFFFF) & 3);

                uint src = srcen ? ReadPixel(srcBase, srcFlags, sx, sy) : LanePixel(SrcData, dstBpp, dx);
                uint dst = dsten ? ReadPixel(dstBase, dstFlags, dx, dy) : LanePixel(DstData, dstBpp, dx);
                if (srcshade) src = Shade(src, iinc);

                bool inhibit = false;
                if (clip && !dsta2 && ((short)ax < 0 || (short)ay < 0 || ax >= clipW || ay >= clipH)) inhibit = true;
                if (clip && dsta2 && ((short)ax < 0 || (short)ay < 0 || ax >= clipW || ay >= clipH)) inhibit = true;
                if (bcompen)
                {
                    bool set = srcDepth == 0 && srcen ? src != 0 : (srcPhrase >> (63 - (bitCounter & 63)) & 1) != 0;
                    if (!set) inhibit = true;
                    bitCounter++;
                }
                if (dcompen && dstDepth is 3 or 4)
                {
                    uint pat = LanePixel(Pattern, dstBpp, dx);
                    if ((cmpdst ? dst : src) == pat) inhibit = true;
                }
                uint srcZ = 0, dstZv = 0;
                if (zmode != 0 || dstwrz)
                {
                    srcZ = gourz ? (uint)(zval[lane] >> 16) & 0xFFFF : srcenz ? ReadZ(srcBase, srcFlags, sx, sy) : (uint)(SrcZ1 >> (16 * lane) & 0xFFFF);
                    dstZv = dstenz ? ReadZ(dstBase, dstFlags, dx, dy) : (uint)(DstZ >> (16 * lane) & 0xFFFF);
                    if (zmode != 0 && dstDepth == 4)
                    {
                        if ((zmode & 1) != 0 && srcZ < dstZv) inhibit = true;
                        if ((zmode & 2) != 0 && srcZ == dstZv) inhibit = true;
                        if ((zmode & 4) != 0 && srcZ > dstZv) inhibit = true;
                    }
                }

                uint data;
                if (gourd) data = (uint)(LanePixel(Pattern, 16, dx) & 0xFF00) | (uint)(inten[lane] >> 16 & 0xFF);
                else if (patdsel) data = LanePixel(Pattern, dstBpp, dx);
                else if (adddsel) data = AddPixels(src, dst, (cmd & 0x4000) != 0 && (cmd & 0x8000) != 0);
                else data = Lfu(lfu, src, dst);

                if (!inhibit) WritePixel(dstBase, dstFlags, dx, dy, data & dstMask);
                else if (bkgwren && !phrase) WritePixel(dstBase, dstFlags, dx, dy, dst & dstMask);
                if (dstwrz && !inhibit) WriteZ(dstBase, dstFlags, dx, dy, (ushort)srcZ);

                // the pointers' inner-loop update
                if (!phrase)
                {
                    if (a1Mode == 3)
                    {
                        long nx = (long)A1X + (A1IncX << 16) + A1FIncX, ny = (long)A1Y + (A1IncY << 16) + A1FIncY;
                        A1X = (int)nx; A1Y = (int)ny;
                    }
                    else
                    {
                        A1X += a1XAdd << 16;
                        A1Y += yAdd << 16;
                    }
                    A2X += a2XAdd;
                    A2Y += yAdd;
                    if (gourd || gourz)
                    {
                        for (int l = 0; l < 4; l++)
                        {
                            inten[l] = Math.Clamp(inten[l] + iinc, 0, 0xFFFFFF);
                            zval[l] = Math.Clamp(zval[l] + zinc, 0, 0xFFFFFFFFL);
                        }
                    }
                }
                else
                {
                    A1X += 1 << 16;
                    A2X += 1;
                    if ((gourd || gourz) && ((dx + 1) & 3) == 0)
                    {
                        for (int l = 0; l < 4; l++)
                        {
                            inten[l] = Math.Clamp(inten[l] + iinc, 0, 0xFFFFFF);
                            zval[l] = Math.Clamp(zval[l] + zinc, 0, 0xFFFFFFFFL);
                        }
                    }
                }
            }
            if (phrase)
            {
                // the X pointers end at the phrase after the last one written (the source one phrase further with SRCENX)
                int dStart = dsta2 ? a2StartX : a1StartX, dPer = dsta2 ? a2PerPhrase : a1PerPhrase;
                int sStart = dsta2 ? a1StartX : a2StartX, sPer = dsta2 ? a1PerPhrase : a2PerPhrase;
                int dEnd = (dStart + inner + dPer - 1) / dPer * dPer;
                int phrases = (dEnd - dStart / dPer * dPer) / dPer;
                int sEnd = sStart / sPer * sPer + (phrases + (srcenx ? 1 : 0)) * sPer;
                if (dsta2) { A2X = dEnd; A1X = (A1X & 0xFFFF) | sEnd << 16; }
                else { A1X = (A1X & 0xFFFF) | dEnd << 16; A2X = sEnd; }
            }
            // the outer loop's steps
            if (upda1f)
            {
                A1X += A1FStepX;
                A1Y += A1FStepY;
            }
            if (upda1)
            {
                A1X += A1StepX << 16;
                A1Y += A1StepY << 16;
            }
            if (upda2)
            {
                A2X += A2StepX;
                A2Y += A2StepY;
            }
            A2X &= 0xFFFF;
            A2Y &= 0xFFFF;
        }
        // the computed intensities and Z values stay in their registers
        for (int l = 0; l < 4; l++)
        {
            Pattern = (Pattern & ~(0xFFUL << (16 * l))) | (ulong)(inten[l] >> 16 & 0xFF) << (16 * l);
            SrcData = (SrcData & ~(0xFFFFUL << (16 * l))) | (ulong)(inten[l] & 0xFFFF) << (16 * l);
            SrcZ1 = (SrcZ1 & ~(0xFFFFUL << (16 * l))) | (ulong)(zval[l] >> 16 & 0xFFFF) << (16 * l);
            SrcZ2 = (SrcZ2 & ~(0xFFFFUL << (16 * l))) | (ulong)(zval[l] & 0xFFFF) << (16 * l);
        }
        _j.Gpu.Raise(4);
    }

    /// <summary>The pixel of a data register that belongs at destination X (the register holds a phrase; the leftmost pixel in
    /// the top bits).</summary>
    static uint LanePixel(ulong reg, int bpp, int x)
    {
        int perPhrase = 64 / bpp;
        int k = (x & 0xFFFF) % perPhrase;
        return (uint)(reg >> (64 - bpp * (k + 1))) & (bpp >= 32 ? 0xFFFFFFFF : (1u << bpp) - 1);
    }

    static uint Lfu(int f, uint s, uint d)
    {
        uint r = 0;
        if ((f & 1) != 0) r |= ~s & ~d;
        if ((f & 2) != 0) r |= ~s & d;
        if ((f & 4) != 0) r |= s & ~d;
        if ((f & 8) != 0) r |= s & d;
        return r;
    }

    /// <summary>ADDDSEL: the source as signed offsets to the destination's CRY fields (intensity saturating), or a 16-bit
    /// saturating add with TOPBEN and TOPNEN set.</summary>
    static uint AddPixels(uint s, uint d, bool whole)
    {
        if (whole) return (uint)Math.Clamp((int)(d & 0xFFFF) + (short)s, 0, 0xFFFF);
        int y = Math.Clamp((int)(d & 0xFF) + (sbyte)(s & 0xFF), 0, 255);
        int r = (int)((d >> 8) + (s >> 8)) & 0xF;
        int c = (int)((d >> 12) + (s >> 12)) & 0xF;
        return (uint)(c << 12 | r << 8 | y);
    }

    /// <summary>SRCSHADE: the source pixel's intensity byte plus IINC's integer part, saturating.</summary>
    static uint Shade(uint s, int iinc) => (s & 0xFF00) | (uint)Math.Clamp((int)(s & 0xFF) + (iinc >> 16), 0, 255);
}
