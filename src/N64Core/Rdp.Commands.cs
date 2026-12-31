using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The RDP's state commands, the texture loads into TMEM (LOAD_BLOCK with its dxt line counter, LOAD_TILE, LOAD_TLUT; odd
/// lines have their 32-bit halves swapped, 32-bit texels split between the low and high halves of TMEM), the tile
/// descriptors, and the texel fetch with clamp, mirror and mask for every format (RGBA 16 / 32, YUV, CI 4 / 8 through the
/// TLUT, IA 4 / 8 / 16, I 4 / 8).
/// <para>Sources: n64brew "RDP commands", "TMEM", "Texture formats". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed partial class Rdp
{
    [NonState] readonly byte[] _ram;

    /// <summary>TMEM, 4 KB (512 words of 64 bits).</summary>
    public readonly byte[] Tmem = new byte[4096];
    /// <summary>The RDRAM's hidden ninth bits: two per halfword (the coverage of a 16-bit pixel, the Z buffer's delta-Z).</summary>
    public readonly byte[] Hidden = new byte[N64.RdramMax / 2];

    // the tile descriptors
    public readonly int[] TileFormat = new int[8], TileSize = new int[8], TileLine = new int[8], TileAddr = new int[8], TilePalette = new int[8];
    public readonly bool[] TileClampS = new bool[8], TileMirrorS = new bool[8], TileClampT = new bool[8], TileMirrorT = new bool[8];
    public readonly int[] TileMaskS = new int[8], TileShiftS = new int[8], TileMaskT = new int[8], TileShiftT = new int[8];
    public readonly int[] TileSl = new int[8], TileTl = new int[8], TileSh = new int[8], TileTh = new int[8];

    public ulong OtherModes, Combine;
    public uint FillColor, FogColor, BlendColor, PrimColor, EnvColor;
    public int PrimMinLevel, PrimLodFrac;
    public int PrimZ, PrimDz;
    public int KeyWidthR, KeyWidthG, KeyWidthB, KeyCenterR, KeyCenterG, KeyCenterB, KeyScaleR, KeyScaleG, KeyScaleB;
    public int K0, K1, K2, K3, K4, K5;
    public int ScissorXh, ScissorYh, ScissorXl, ScissorYl;
    public bool ScissorField, ScissorOdd;
    public int TexFormat, TexSize, TexWidth;
    public uint TexAddr;
    public int ColorFormat, ColorSize, ColorWidth;
    public uint ColorAddr, ZAddr;
    /// <summary>The noise generator (a fixed sequence, so frames are reproducible).</summary>
    public uint Noise = 1;

    void ResetRenderer()
    {
        Array.Clear(Tmem);
        OtherModes = Combine = 0;
        FillColor = FogColor = BlendColor = PrimColor = EnvColor = 0;
        ColorAddr = ZAddr = TexAddr = 0;
        ColorWidth = TexWidth = 1;
        ScissorXh = ScissorYh = 0; ScissorXl = 320 << 2; ScissorYl = 240 << 2;
        Noise = 1;
        Array.Clear(TileFormat); Array.Clear(TileSize); Array.Clear(TileLine); Array.Clear(TileAddr);
        InvalidateFast();
    }

    /// <summary>Runs one command (on the worker, or inline when not threaded).</summary>
    void Execute(ReadOnlySpan<ulong> c)
    {
        ulong w = c[0];
        int op = (int)(w >> 56) & 0x3F;
        switch (op)
        {
            case >= 0x08 and <= 0x0F:
                if (Fast) TriangleFast(c, (op & 4) != 0, (op & 2) != 0, (op & 1) != 0);
                else Triangle(c, (op & 4) != 0, (op & 2) != 0, (op & 1) != 0);
                break;
            case 0x24: case 0x25:
                if (Fast) TextureRectangleFast(w, c[1], op == 0x25);
                else TextureRectangle(w, c[1], op == 0x25);
                break;
            case 0x26: case 0x27: case 0x28: case 0x29: case 0x00: break; // the syncs and NOP: the worker is in order
            case 0x2A:
                KeyWidthG = (int)(w >> 44) & 0xFFF; KeyWidthB = (int)(w >> 32) & 0xFFF;
                KeyCenterG = (int)(w >> 24) & 0xFF; KeyScaleG = (int)(w >> 16) & 0xFF;
                KeyCenterB = (int)(w >> 8) & 0xFF; KeyScaleB = (int)w & 0xFF;
                break;
            case 0x2B: KeyWidthR = (int)(w >> 16) & 0xFFF; KeyCenterR = (int)(w >> 8) & 0xFF; KeyScaleR = (int)w & 0xFF; break;
            case 0x2C:
                K0 = Sx9((int)(w >> 45)); K1 = Sx9((int)(w >> 36)); K2 = Sx9((int)(w >> 27));
                K3 = Sx9((int)(w >> 18)); K4 = Sx9((int)(w >> 9)); K5 = Sx9((int)w);
                break;
            case 0x2D:
                ScissorXh = (int)(w >> 44) & 0xFFF; ScissorYh = (int)(w >> 32) & 0xFFF;
                ScissorField = ((w >> 25) & 1) != 0; ScissorOdd = ((w >> 24) & 1) != 0;
                ScissorXl = (int)(w >> 12) & 0xFFF; ScissorYl = (int)w & 0xFFF;
                break;
            case 0x2E: PrimZ = (int)(w >> 16) & 0x7FFF; PrimDz = (int)w & 0xFFFF; break;
            case 0x2F: OtherModes = w; break;
            case 0x30: LoadTlut(w); _tilesDirty = true; break;
            case 0x32:
                {
                    int t = (int)(w >> 24) & 7;
                    TileSl[t] = (int)(w >> 44) & 0xFFF; TileTl[t] = (int)(w >> 32) & 0xFFF;
                    TileSh[t] = (int)(w >> 12) & 0xFFF; TileTh[t] = (int)w & 0xFFF;
                    _tilesDirty = true;
                    break;
                }
            case 0x33: LoadBlock(w); _tilesDirty = true; break;
            case 0x34: LoadTile(w); _tilesDirty = true; break;
            case 0x35:
                {
                    int t = (int)(w >> 24) & 7;
                    TileFormat[t] = (int)(w >> 53) & 7; TileSize[t] = (int)(w >> 51) & 3;
                    TileLine[t] = (int)(w >> 41) & 0x1FF; TileAddr[t] = (int)(w >> 32) & 0x1FF;
                    TilePalette[t] = (int)(w >> 20) & 15;
                    TileClampT[t] = ((w >> 19) & 1) != 0; TileMirrorT[t] = ((w >> 18) & 1) != 0;
                    TileMaskT[t] = (int)(w >> 14) & 15; TileShiftT[t] = (int)(w >> 10) & 15;
                    TileClampS[t] = ((w >> 9) & 1) != 0; TileMirrorS[t] = ((w >> 8) & 1) != 0;
                    TileMaskS[t] = (int)(w >> 4) & 15; TileShiftS[t] = (int)w & 15;
                    _tilesDirty = true;
                    break;
                }
            case 0x36:
                if (Fast) FillRectangleFast(w);
                else FillRectangle(w);
                break;
            case 0x37: FillColor = (uint)w; break;
            case 0x38: FogColor = (uint)w; break;
            case 0x39: BlendColor = (uint)w; break;
            case 0x3A: PrimColor = (uint)w; PrimMinLevel = (int)(w >> 40) & 0x1F; PrimLodFrac = (int)(w >> 32) & 0xFF; break;
            case 0x3B: EnvColor = (uint)w; break;
            case 0x3C: Combine = w; break;
            case 0x3D: TexFormat = (int)(w >> 53) & 7; TexSize = (int)(w >> 51) & 3; TexWidth = (int)((w >> 32) & 0x3FF) + 1; TexAddr = (uint)w & 0xFFFFFF; break;
            case 0x3E: ZAddr = (uint)w & 0xFFFFFF; break;
            case 0x3F: ColorFormat = (int)(w >> 53) & 7; ColorSize = (int)(w >> 51) & 3; ColorWidth = (int)((w >> 32) & 0x3FF) + 1; ColorAddr = (uint)w & 0xFFFFFF; break;
        }
    }

    static int Sx9(int v) => ((v & 0x1FF) << 23) >> 23;

    // ------------------------------------------------------------------ RDRAM access (the worker's)

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    byte RamByte(uint a) => a < N64.RdramMax ? _ram[a] : (byte)0;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    ushort RamHalf(uint a)
    {
        a &= N64.RdramMax - 2;
        return (ushort)(_ram[a] << 8 | _ram[a + 1]);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void SetRamHalf(uint a, ushort v)
    {
        a &= N64.RdramMax - 2;
        _ram[a] = (byte)(v >> 8);
        _ram[a + 1] = (byte)v;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint RamWord(uint a) => BinaryPrimitives.ReadUInt32BigEndian(_ram.AsSpan((int)(a & (N64.RdramMax - 4))));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void SetRamWord(uint a, uint v) => BinaryPrimitives.WriteUInt32BigEndian(_ram.AsSpan((int)(a & (N64.RdramMax - 4))), v);

    // ------------------------------------------------------------------ loads

    /// <summary>LOAD_BLOCK: a run of texels into TMEM as 64-bit words; dxt is added per word, and the words of odd lines (bit
    /// 11 of the sum) have their 32-bit halves swapped.</summary>
    void LoadBlock(ulong w)
    {
        int tile = (int)(w >> 24) & 7;
        int sl = (int)(w >> 44) & 0xFFF, tl = (int)(w >> 32) & 0xFFF, sh = (int)(w >> 12) & 0xFFF, dxt = (int)w & 0xFFF;
        TileSl[tile] = sl; TileTl[tile] = tl; TileSh[tile] = sh; TileTh[tile] = dxt;
        int texels = Math.Min(sh - sl + 1, 2048);
        if (texels <= 0) return;
        int bitsPer = 4 << TexSize;
        uint src = TexAddr + (uint)(((tl * TexWidth + sl) * bitsPer) >> 3);
        int words = (texels * bitsPer + 63) >> 6;
        int tmemWord = TileAddr[tile];
        int t = 0;
        bool split = TexSize == 3; // 32-bit texels: red and green in the low half, blue and alpha in the high half
        for (int i = 0; i < words; i++)
        {
            bool odd = ((t >> 11) & 1) != 0;
            uint a = src + (uint)(i * 8);
            if (split)
            {
                // two texels: their red-green halves to the low half of TMEM, blue-alpha to the high half, 4 bytes each
                int dst = ((tmemWord * 8) + i * 4) ^ (odd ? 4 : 0);
                for (int k = 0; k < 2; k++)
                {
                    uint px = RamWord(a + (uint)(k * 4));
                    WriteTmemHalf((dst + k * 2) & 0x7FF, (ushort)(px >> 16));
                    WriteTmemHalf(0x800 | ((dst + k * 2) & 0x7FF), (ushort)px);
                }
            }
            else
            {
                int dst = ((tmemWord + i) & 0x1FF) * 8;
                for (int b = 0; b < 8; b++) Tmem[(dst + b) ^ (odd ? 4 : 0)] = RamByte(a + (uint)b);
            }
            t += dxt;
        }
    }

    void WriteTmemHalf(int byteAddr, ushort v)
    {
        byteAddr &= 0xFFE;
        Tmem[byteAddr] = (byte)(v >> 8);
        Tmem[byteAddr + 1] = (byte)v;
    }

    /// <summary>LOAD_TILE: a rectangle of the texture image into TMEM, row by row at the tile's line pitch.</summary>
    void LoadTile(ulong w)
    {
        int tile = (int)(w >> 24) & 7;
        int sl = (int)(w >> 44) & 0xFFF, tl = (int)(w >> 32) & 0xFFF, sh = (int)(w >> 12) & 0xFFF, th = (int)w & 0xFFF;
        TileSl[tile] = sl; TileTl[tile] = tl; TileSh[tile] = sh; TileTh[tile] = th;
        int s0 = sl >> 2, t0 = tl >> 2, s1 = sh >> 2, t1 = th >> 2;
        int line = TileLine[tile] * 8;
        int baseAddr = TileAddr[tile] * 8;
        if (s1 < s0 || t1 < t0) return;
        for (int t = t0; t <= t1 && t - t0 < 1024; t++)
        {
            bool odd = ((t - t0) & 1) != 0;
            int row = baseAddr + (t - t0) * line;
            for (int s = s0; s <= s1 && s - s0 < 1024; s++)
            {
                int ds = s - s0;
                switch (TexSize)
                {
                    case 0:
                        {
                            if ((ds & 1) != 0) break;
                            byte v = RamByte(TexAddr + (uint)((t * TexWidth + s) >> 1));
                            Tmem[((row + (ds >> 1)) ^ (odd ? 4 : 0)) & 0xFFF] = v;
                            break;
                        }
                    case 1:
                        Tmem[((row + ds) ^ (odd ? 4 : 0)) & 0xFFF] = RamByte(TexAddr + (uint)(t * TexWidth + s));
                        break;
                    case 2:
                        {
                            ushort v = RamHalf(TexAddr + (uint)((t * TexWidth + s) * 2));
                            WriteTmemHalf((row + ds * 2) ^ (odd ? 4 : 0), v);
                            break;
                        }
                    default:
                        {
                            uint v = RamWord(TexAddr + (uint)((t * TexWidth + s) * 4));
                            int a = (row + ds * 2) ^ (odd ? 4 : 0); // 32-bit: a halfword in each half, the line counted per half
                            WriteTmemHalf(a & 0x7FE, (ushort)(v >> 16));
                            WriteTmemHalf(0x800 | (a & 0x7FE), (ushort)v);
                            break;
                        }
                }
            }
        }
    }

    /// <summary>LOAD_TLUT: 16-bit palette entries, each written four times (one 64-bit word per entry).</summary>
    void LoadTlut(ulong w)
    {
        int tile = (int)(w >> 24) & 7;
        int sl = (int)(w >> 44) & 0xFFF, tl = (int)(w >> 32) & 0xFFF, sh = (int)(w >> 12) & 0xFFF, th = (int)w & 0xFFF;
        TileSl[tile] = sl; TileTl[tile] = tl; TileSh[tile] = sh; TileTh[tile] = th;
        int s0 = sl >> 2, s1 = sh >> 2, t0 = tl >> 2;
        int dst = TileAddr[tile] * 8;
        for (int s = s0; s <= s1 && s - s0 < 256; s++)
        {
            ushort v = RamHalf(TexAddr + (uint)((t0 * TexWidth + s) * 2));
            int a = dst + (s - s0) * 8;
            for (int k = 0; k < 4; k++) WriteTmemHalf((a + k * 2) & 0xFFF, v);
        }
    }

    // ------------------------------------------------------------------ texel fetch

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    ushort TmemHalf(int byteAddr)
    {
        byteAddr &= 0xFFE;
        return (ushort)(Tmem[byteAddr] << 8 | Tmem[byteAddr + 1]);
    }

    /// <summary>A coordinate (integer texels) after the tile's clamp, mirror and mask.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int Wrap(int c, int lo, int hi, bool clamp, bool mirror, int mask)
    {
        if (clamp || mask == 0)
        {
            int max = (hi - lo) >> 2;
            if (c < 0) c = 0;
            else if (mask == 0 && c > max) c = max;
            else if (clamp && c > max) c = max;
        }
        if (mask != 0)
        {
            int m = Math.Min(mask, 10);
            if (mirror && ((c >> m) & 1) != 0) c = ~c;
            c &= (1 << m) - 1;
        }
        return c;
    }

    /// <summary>The texel at integer coordinates (s, t) of tile <paramref name="tile"/>, as RGBA 8888.</summary>
    uint Texel(int tile, int s, int t)
    {
        s = Wrap(s, TileSl[tile], TileSh[tile], TileClampS[tile], TileMirrorS[tile], TileMaskS[tile]);
        t = Wrap(t, TileTl[tile], TileTh[tile], TileClampT[tile], TileMirrorT[tile], TileMaskT[tile]);
        int line = TileLine[tile] * 8;
        int baseAddr = TileAddr[tile] * 8 + t * line;
        int swap = (t & 1) != 0 ? 4 : 0;
        int fmt = TileFormat[tile], size = TileSize[tile];
        bool tlut = ((OtherModes >> 47) & 1) != 0;
        switch (size)
        {
            case 0:
                {
                    int b = Tmem[((baseAddr + (s >> 1)) ^ swap) & 0xFFF];
                    int n = (s & 1) != 0 ? b & 15 : b >> 4;
                    if (tlut || fmt == 2) return Palette(TilePalette[tile] << 4 | n);
                    if (fmt == 3) { int i = n >> 1, iv = (i << 5) | (i << 2) | (i >> 1); return Rgba(iv, iv, iv, (n & 1) != 0 ? 255 : 0); }
                    int i4 = n << 4 | n;
                    return Rgba(i4, i4, i4, i4);
                }
            case 1:
                {
                    int b = Tmem[((baseAddr + s) ^ swap) & 0xFFF];
                    if (tlut || fmt == 2) return Palette(b);
                    if (fmt == 3) { int i = (b >> 4) * 17, a = (b & 15) * 17; return Rgba(i, i, i, a); }
                    return Rgba(b, b, b, b);
                }
            case 2:
                {
                    ushort v = TmemHalf((baseAddr + s * 2) ^ swap);
                    if (fmt == 3) return Rgba(v >> 8, v >> 8, v >> 8, v & 0xFF);
                    if (fmt == 1) return Yuv(s, baseAddr, swap);
                    if (tlut) return Palette(v >> 8);
                    return Rgba5551(v);
                }
            default:
                {
                    int a = (baseAddr + s * 2) ^ swap;
                    ushort rg = TmemHalf(a & 0x7FE), ba = TmemHalf(0x800 | (a & 0x7FE));
                    return Rgba(rg >> 8, rg & 0xFF, ba >> 8, ba & 0xFF);
                }
        }
    }

    uint Yuv(int s, int baseAddr, int swap)
    {
        // a pair of texels shares U and V: UY VY in TMEM (converted with K0-K3)
        int pair = s & ~1;
        ushort a = TmemHalf((baseAddr + pair * 2) ^ swap), b = TmemHalf((baseAddr + pair * 2 + 2) ^ swap);
        int u = (a >> 8) - 128, v = (b >> 8) - 128, y = (s & 1) != 0 ? b & 0xFF : a & 0xFF;
        int r = y + ((K0 * v) >> 8), g = y + ((K1 * u + K2 * v) >> 8), bl = y + ((K3 * u) >> 8);
        return Rgba(Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(bl, 0, 255), 255);
    }

    /// <summary>A palette entry from the TLUT in TMEM's upper half (RGBA 5551, or IA 88 with TLUT type set).</summary>
    uint Palette(int index)
    {
        ushort v = TmemHalf(0x800 + (index & 0xFF) * 8);
        if (((OtherModes >> 46) & 1) != 0) return Rgba(v >> 8, v >> 8, v >> 8, v & 0xFF);
        return Rgba5551(v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Rgba(int r, int g, int b, int a) => (uint)((r & 255) << 24 | (g & 255) << 16 | (b & 255) << 8 | (a & 255));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint Rgba5551(ushort v)
    {
        int r = (v >> 11) & 31, g = (v >> 6) & 31, b = (v >> 1) & 31;
        return Rgba(r << 3 | r >> 2, g << 3 | g >> 2, b << 3 | b >> 2, (v & 1) != 0 ? 255 : 0);
    }
}
