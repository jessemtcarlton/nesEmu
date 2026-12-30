
namespace Ps1Core;

/// <summary>
/// The MDEC, the movie decoder: commands 1 (decode macroblocks), 2 (quant tables), 3 (IDCT scale table); run-length
/// blocks with the quant scale, the IDCT by the scale table (the "real_idct_core" of psx-spx, integer), YUV to RGB at 4, 8,
/// 15 and 24 bits, signed or unsigned, and bit 15 set on request. Colour macroblocks come out as a 16 x 16 picture in
/// raster order (what DMA 1's reordering produces), monochrome blocks as 8 x 8.
/// <para>The input is kept whole (a command's parameter words, up to FFFFh); macroblocks are decoded as soon as their data
/// is complete, into an output buffer that DMA 1 or the data port drains. Decoding takes no time (unverified against the
/// real decoder's rate, which games pace with DMA anyway). Source: psx-spx "Macroblock Decoder (MDEC)".</para>
/// </summary>
public sealed class Mdec
{
    const int InputSize = 0x20000, OutputSize = 0x20000;

    readonly Psx _m;
    public readonly ushort[] Input = new ushort[InputSize];
    public int InputCount, InputPos;
    public readonly uint[] Output = new uint[OutputSize];
    public int OutputCount, OutputPos;
    public uint Command;
    public int Remaining;
    public bool DataInEnable, DataOutEnable;
    public readonly byte[] QuantY = new byte[64], QuantUv = new byte[64];
    public readonly short[] Scale = new short[64];
    /// <summary>What the parameter words are for: 0 none, 1 macroblocks, 2 quant tables, 3 scale table.</summary>
    public int Receiving;
    public int CurrentBlock = 4;

    static readonly int[] ZigZag =
    [
        0, 1, 5, 6, 14, 15, 27, 28,
        2, 4, 7, 13, 16, 26, 29, 42,
        3, 8, 12, 17, 25, 30, 41, 43,
        9, 11, 18, 24, 31, 40, 44, 53,
        10, 19, 23, 32, 39, 45, 52, 54,
        20, 22, 33, 38, 46, 51, 55, 60,
        21, 34, 37, 47, 50, 56, 59, 61,
        35, 36, 48, 49, 57, 58, 62, 63,
    ];
    static readonly int[] ZagZig = MakeZagZig();

    static int[] MakeZagZig()
    {
        var z = new int[64];
        for (int i = 0; i < 64; i++) z[ZigZag[i]] = i;
        return z;
    }

    // scratch for one macroblock (not state: rebuilt for every macroblock from the input)
    [NonState] readonly int[] _cr = new int[64], _cb = new int[64], _y = new int[64], _tmp = new int[64];
    [NonState] readonly uint[] _rgb = new uint[256];

    internal Mdec(Psx m) => _m = m;

    internal void Reset()
    {
        InputCount = InputPos = 0; OutputCount = OutputPos = 0; Command = 0; Remaining = 0; Receiving = 0;
        DataInEnable = DataOutEnable = false; CurrentBlock = 4;
    }

    /// <summary>Whether DMA 0 may send (the input is kept whole, so always).</summary>
    public bool CanTakeInput => true;

    /// <summary>Whether there is decoded data for DMA 1.</summary>
    public bool HasOutput => OutputWords > 0;

    /// <summary>Decoded words waiting.</summary>
    public long OutputWords
    {
        get
        {
            DecodeAvailable();
            return OutputCount - OutputPos;
        }
    }

    /// <summary>The status register.</summary>
    public uint Status
    {
        get
        {
            bool outEmpty = OutputPos >= OutputCount;
            uint s = (outEmpty ? 0x80000000u : 0) | (Remaining > 0 || !outEmpty ? 0x20000000u : 0)
                | (DataInEnable && Remaining > 0 ? 0x10000000u : 0) | (DataOutEnable && !outEmpty ? 0x08000000u : 0)
                | ((Command >> 25) & 0xF) << 23 | (uint)(CurrentBlock & 7) << 16 | (uint)((Remaining - 1) & 0xFFFF);
            return s;
        }
    }

    /// <summary>Writes the control / reset register.</summary>
    public void WriteControl(uint v)
    {
        if ((v & 0x80000000) != 0)
        {
            Remaining = 0; Receiving = 0; InputCount = InputPos = 0; OutputCount = OutputPos = 0; CurrentBlock = 4; Command = 0;
        }
        DataInEnable = (v & 0x40000000) != 0;
        DataOutEnable = (v & 0x20000000) != 0;
    }

    /// <summary>A command or parameter word.</summary>
    public void WriteCommand(uint v)
    {
        if (Remaining == 0)
        {
            Command = v;
            int cmd = (int)(v >> 29);
            switch (cmd)
            {
                case 1:
                    Receiving = 1;
                    Remaining = (int)(v & 0xFFFF);
                    InputCount = InputPos = 0;
                    OutputCount = OutputPos = 0;
                    break;
                case 2: Receiving = 2; Remaining = (v & 1) != 0 ? 32 : 16; InputCount = 0; break;
                case 3: Receiving = 3; Remaining = 32; InputCount = 0; break;
                default: Receiving = 0; Remaining = 0; break;
            }
            return;
        }
        if (InputCount + 2 <= InputSize)
        {
            Input[InputCount++] = (ushort)v;
            Input[InputCount++] = (ushort)(v >> 16);
        }
        Remaining--;
        if (Remaining != 0) return;
        switch (Receiving)
        {
            case 2:
                for (int i = 0; i < 64; i++) QuantY[i] = (byte)(Input[i >> 1] >> ((i & 1) * 8));
                if ((Command & 1) != 0) for (int i = 0; i < 64; i++) QuantUv[i] = (byte)(Input[32 + (i >> 1)] >> ((i & 1) * 8));
                break;
            case 3:
                for (int i = 0; i < 64; i++) Scale[i] = (short)Input[i];
                break;
            case 1:
                _m.Schedule(Psx.EvMdec, _m.Cycles + 1); // DMA 1 may be waiting for this data
                break;
        }
    }

    /// <summary>Lets a waiting DMA 1 run.</summary>
    internal void Event() => _m.Dma.Kick(1);

    /// <summary>A word from the data port (garbage when nothing is decoded).</summary>
    public uint ReadData()
    {
        if (OutputPos >= OutputCount) DecodeAvailable();
        if (OutputPos >= OutputCount) return 0xFFFFFFFF;
        uint v = Output[OutputPos++];
        if (OutputPos >= OutputCount) { OutputPos = OutputCount = 0; }
        return v;
    }

    // ------------------------------------------------------------------ decoding

    int Depth => (int)((Command >> 27) & 3);

    void DecodeAvailable()
    {
        if (Receiving != 1) return;
        bool complete = Remaining == 0;
        while (true)
        {
            int words = Depth switch { 0 => 8, 1 => 16, 2 => 192, _ => 128 };
            if (OutputCount + words > OutputSize)
            {
                if (OutputPos == 0) return;
                // move what is left to the front
                Array.Copy(Output, OutputPos, Output, 0, OutputCount - OutputPos);
                OutputCount -= OutputPos;
                OutputPos = 0;
                if (OutputCount + words > OutputSize) return;
            }
            int save = InputPos;
            if (!DecodeMacroblock())
            {
                InputPos = save;
                if (complete) Receiving = 0;
                return;
            }
        }
    }

    bool DecodeMacroblock()
    {
        if (Depth <= 1)
        {
            CurrentBlock = 4;
            if (!RlBlock(_y, QuantY)) return false;
            Idct(_y);
            Mono();
            return true;
        }
        CurrentBlock = 4;
        if (!RlBlock(_cr, QuantUv)) return false;
        Idct(_cr);
        CurrentBlock = 5;
        if (!RlBlock(_cb, QuantUv)) return false;
        Idct(_cb);
        for (int b = 0; b < 4; b++)
        {
            CurrentBlock = b;
            if (!RlBlock(_y, QuantY)) return false;
            Idct(_y);
            YuvToRgb((b & 1) * 8, (b >> 1) * 8);
        }
        CurrentBlock = 4;
        Emit();
        return true;
    }

    bool Next(out int n)
    {
        if (InputPos >= InputCount) { n = 0; return false; }
        n = Input[InputPos++];
        return true;
    }

    static int Signed10(int n) => (n << 22) >> 22;

    /// <summary>One run-length block (psx-spx "rl_decode_block"); false when the input ends first.</summary>
    bool RlBlock(int[] blk, byte[] qt)
    {
        Array.Clear(blk);
        int n;
        do { if (!Next(out n)) return false; } while (n == 0xFE00);
        int k = 0;
        int q = (n >> 10) & 0x3F;
        int val = Signed10(n & 0x3FF) * qt[0];
        while (true)
        {
            if (q == 0) val = Signed10(n & 0x3FF) * 2;
            val = Math.Clamp(val, -0x400, 0x3FF);
            if (q > 0) blk[ZagZig[k]] = val;
            else blk[k] = val;
            if (!Next(out n)) return false;
            k += ((n >> 10) & 0x3F) + 1;
            if (k > 63) break;
            val = (Signed10(n & 0x3FF) * qt[k] * q + 4) / 8;
        }
        return true;
    }

    /// <summary>The IDCT by the scale table (psx-spx "real_idct_core").</summary>
    void Idct(int[] blk)
    {
        var src = blk;
        var dst = _tmp;
        for (int pass = 0; pass < 2; pass++)
        {
            for (int x = 0; x < 8; x++)
            {
                for (int y = 0; y < 8; y++)
                {
                    long sum = 0;
                    for (int z = 0; z < 8; z++) sum += (long)src[y + z * 8] * (Scale[x + z * 8] >> 3);
                    dst[x + y * 8] = (int)((sum + 0xFFF) >> 13);
                }
            }
            (src, dst) = (dst, src);
        }
        // after two passes the result is back in blk
    }

    void YuvToRgb(int xx, int yy)
    {
        bool signed = (Command & 0x04000000) != 0;
        for (int y = 0; y < 8; y++)
        {
            for (int x = 0; x < 8; x++)
            {
                int ci = ((x + xx) >> 1) + ((y + yy) >> 1) * 8;
                int cr = _cr[ci], cb = _cb[ci];
                int g = (-22527 * cb - 46811 * cr) >> 16; // -0.3437 Cb - 0.7143 Cr, 16-bit fraction
                int r = (91881 * cr) >> 16;               // 1.402 Cr
                int b = (116130 * cb) >> 16;              // 1.772 Cb
                int luma = _y[x + y * 8];
                int rr = Math.Clamp(luma + r, -128, 127), gg = Math.Clamp(luma + g, -128, 127), bb = Math.Clamp(luma + b, -128, 127);
                uint bgr = (uint)(rr & 0xFF) | (uint)(gg & 0xFF) << 8 | (uint)(bb & 0xFF) << 16;
                if (!signed) bgr ^= 0x808080;
                _rgb[(x + xx) + (y + yy) * 16] = bgr;
            }
        }
    }

    void Emit()
    {
        if (Depth == 2)
        {
            // 24-bit: the 768 bytes packed into 192 words
            uint acc = 0;
            int bits = 0;
            for (int i = 0; i < 256; i++)
            {
                uint p = _rgb[i];
                for (int c = 0; c < 3; c++)
                {
                    acc |= ((p >> (c * 8)) & 0xFF) << bits;
                    bits += 8;
                    if (bits == 32) { Output[OutputCount++] = acc; acc = 0; bits = 0; }
                }
            }
            return;
        }
        uint bit15 = (Command & 0x02000000) != 0 ? 0x8000u : 0;
        for (int i = 0; i < 256; i += 2)
        {
            Output[OutputCount++] = To15(_rgb[i]) | bit15 | (To15(_rgb[i + 1]) | bit15) << 16;
        }
    }

    static uint To15(uint bgr) => ((bgr >> 3) & 0x1F) | ((bgr >> 11) & 0x1F) << 5 | ((bgr >> 19) & 0x1F) << 10;

    void Mono()
    {
        bool signed = (Command & 0x04000000) != 0;
        Span<byte> px = stackalloc byte[64];
        for (int i = 0; i < 64; i++)
        {
            int yv = (_y[i] << 23) >> 23; // clip to signed 9 bits
            yv = Math.Clamp(yv, -128, 127);
            if (!signed) yv ^= 0x80;
            px[i] = (byte)yv;
        }
        if (Depth == 1)
        {
            for (int i = 0; i < 64; i += 4) Output[OutputCount++] = (uint)(px[i] | px[i + 1] << 8 | px[i + 2] << 16 | px[i + 3] << 24);
        }
        else
        {
            for (int i = 0; i < 64; i += 8)
            {
                uint w = 0;
                for (int j = 0; j < 8; j++) w |= (uint)(px[i + j] >> 4) << (j * 4);
                Output[OutputCount++] = w;
            }
        }
    }
}
