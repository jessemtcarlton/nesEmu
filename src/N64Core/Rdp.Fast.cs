using System.Numerics;
using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The RDP's fast pixel path: the same pipeline as <c>Rdp.Raster.cs</c>, with the work per pixel cut down. The colour
/// combiner's and blender's input selection is worked out once per mode (when SET_COMBINE or SET_OTHER_MODES changes),
/// so a pixel reads its inputs from a table of slots instead of switching on every selector; the tile descriptors are
/// decoded into one fetch kind per format; the attributes step along each span instead of being multiplied out per pixel;
/// texels and shade nobody reads are not computed; fill-mode rectangles are written as spans; the blender divides through a
/// table of reciprocals and the Z encoder counts leading ones. The plain path stays as the reference: pictures, RDRAM, the
/// hidden bits and the noise generator come out the same, bit for bit (<c>n64test</c>: random command lists through both,
/// and <c>--part async</c> on games).
/// </summary>
public sealed partial class Rdp
{
    /// <summary>Run the fast pixel path (off: the plain path, the reference the tests compare it with).</summary>
    [NonState] public bool Fast = true;

    // ------------------------------------------------------------------ the combiner's input slots

    // a pixel's combiner inputs, four channels (R G B A) per colour:
    const int SCombined = 0, STex0 = 4, STex1 = 8, SPrim = 12, SShade = 16, SEnv = 20, SKeyCenter = 24, SKeyScale = 28;
    // and single values, read by every channel
    const int SOne = 32, SZero = 33, SNoise = 34, SK4 = 35, SK5 = 36, SLodFrac = 37, SPrimLod = 38;
    [NonState] readonly int[] _cv = new int[40];
    // per cycle, per channel, the slot of the A, B, C and D input: _ci[cycle * 16 + channel * 4 + input]
    [NonState] readonly int[] _ci = new int[32];
    [NonState] readonly bool[] _cNoise = new bool[2];

    // the modes as decoded (rebuilt when SET_COMBINE or SET_OTHER_MODES gives new words; after a load or reset)
    [NonState] ulong _dModes, _dCombine;
    [NonState] bool _modesDirty = true, _tilesDirty = true;
    [NonState] int _mCycle, _mZMode, _mCvgDest, _mDither;
    [NonState] bool _mCvgXAlpha, _mAlphaCvgSel, _mAlphaCompare, _mDitherAlpha, _mZPrim, _mZCompare, _mZUpdate, _mRead, _mAa, _mForce,
        _mColorOnCvg, _mPersp, _mLod, _mBilinear, _mMid, _mLodSharpen;
    // which inputs the evaluated combiner cycles (and the blender) read
    [NonState] bool _uTex0, _uTex1, _uShade, _uLod;
    // the blender's selectors, cycle 0 then cycle 1
    [NonState] readonly int[] _bP = new int[2], _bA = new int[2], _bM = new int[2], _bB = new int[2];

    /// <summary>Reciprocals for the blender's divide: floor(n / d) = (n x R[d]) &gt;&gt; 32 for every n below 2^17 (n x d &lt; 2^32).</summary>
    static readonly ulong[] Recip = MakeRecip();

    static ulong[] MakeRecip()
    {
        var r = new ulong[512];
        for (int d = 1; d < 512; d++) r[d] = ((1UL << 32) + (ulong)d - 1) / (ulong)d;
        return r;
    }

    /// <summary>The decoded modes are thrown away (after a state load or a reset: the words came from outside the commands).</summary>
    void InvalidateFast()
    {
        _modesDirty = true;
        _tilesDirty = true;
    }

    /// <summary>Brings the decoded modes, the tile fetches and the constant slots up to date before a primitive.</summary>
    void Prepare()
    {
        if (_modesDirty || OtherModes != _dModes || Combine != _dCombine) DecodeModes();
        if (_tilesDirty) DecodeTiles();
        var v = _cv;
        v[SPrim] = (int)(PrimColor >> 24); v[SPrim + 1] = (int)(PrimColor >> 16) & 255; v[SPrim + 2] = (int)(PrimColor >> 8) & 255; v[SPrim + 3] = (int)PrimColor & 255;
        v[SEnv] = (int)(EnvColor >> 24); v[SEnv + 1] = (int)(EnvColor >> 16) & 255; v[SEnv + 2] = (int)(EnvColor >> 8) & 255; v[SEnv + 3] = (int)EnvColor & 255;
        v[SKeyCenter] = KeyCenterR; v[SKeyCenter + 1] = KeyCenterG; v[SKeyCenter + 2] = KeyCenterB;
        v[SKeyScale] = KeyScaleR; v[SKeyScale + 1] = KeyScaleG; v[SKeyScale + 2] = KeyScaleB;
        v[SOne] = 256; v[SZero] = 0; v[SK4] = K4; v[SK5] = K5; v[SPrimLod] = PrimLodFrac;
    }

    void DecodeModes()
    {
        ulong om = OtherModes, cm = Combine;
        // the TLUT bits change how the tiles' texels read
        if (_modesDirty || ((om ^ _dModes) & (3UL << 46)) != 0) _tilesDirty = true;
        _modesDirty = false;
        _dModes = om;
        _dCombine = cm;
        _mCycle = (int)(om >> 52) & 3;
        _mPersp = ((om >> 51) & 1) != 0;
        _mLod = ((om >> 48) & 1) != 0;
        _mLodSharpen = ((om >> 49) & 3) != 0;
        _mBilinear = ((om >> 45) & 1) != 0 && _mCycle != 2;
        _mMid = ((om >> 44) & 1) != 0;
        _mDither = (int)(om >> 38) & 3;
        _mCvgXAlpha = ((om >> 12) & 1) != 0;
        _mAlphaCvgSel = ((om >> 13) & 1) != 0;
        _mForce = ((om >> 14) & 1) != 0;
        _mZMode = (int)(om >> 10) & 3;
        _mCvgDest = (int)(om >> 8) & 3;
        _mColorOnCvg = ((om >> 7) & 1) != 0;
        _mRead = ((om >> 6) & 1) != 0;
        _mZUpdate = ((om >> 5) & 1) != 0;
        _mZCompare = ((om >> 4) & 1) != 0;
        _mAa = ((om >> 3) & 1) != 0;
        _mZPrim = ((om >> 2) & 1) != 0;
        _mDitherAlpha = ((om >> 1) & 1) != 0;
        _mAlphaCompare = (om & 1) != 0;
        for (int cyc = 0; cyc < 2; cyc++)
        {
            int shift = cyc == 0 ? 0 : 2;
            _bP[cyc] = (int)(om >> (30 - shift)) & 3;
            _bA[cyc] = (int)(om >> (26 - shift)) & 3;
            _bM[cyc] = (int)(om >> (22 - shift)) & 3;
            _bB[cyc] = (int)(om >> (18 - shift)) & 3;
        }
        _uTex0 = _uTex1 = _uShade = _uLod = false;
        for (int cyc = 0; cyc < 2; cyc++)
        {
            int sa, sb, sc, sd, aa, ab, ac, ad;
            if (cyc == 0)
            {
                sa = (int)(cm >> 52) & 15; sc = (int)(cm >> 47) & 31; aa = (int)(cm >> 44) & 7; ac = (int)(cm >> 41) & 7;
                sb = (int)(cm >> 28) & 15; sd = (int)(cm >> 15) & 7; ab = (int)(cm >> 12) & 7; ad = (int)(cm >> 9) & 7;
            }
            else
            {
                sa = (int)(cm >> 37) & 15; sc = (int)(cm >> 32) & 31; sb = (int)(cm >> 24) & 15; aa = (int)(cm >> 21) & 7;
                ac = (int)(cm >> 18) & 7; sd = (int)(cm >> 6) & 7; ab = (int)(cm >> 3) & 7; ad = (int)cm & 7;
            }
            _cNoise[cyc] = sa == 7;
            int o = cyc * 16;
            for (int ch = 0; ch < 3; ch++)
            {
                _ci[o + ch * 4] = SlotA(sa, ch);
                _ci[o + ch * 4 + 1] = SlotB(sb, ch);
                _ci[o + ch * 4 + 2] = SlotC(sc, ch);
                _ci[o + ch * 4 + 3] = SlotD(sd, ch);
            }
            _ci[o + 12] = SlotAlpha(aa);
            _ci[o + 13] = SlotAlpha(ab);
            _ci[o + 14] = SlotAlphaC(ac);
            _ci[o + 15] = SlotAlpha(ad);
            // only the cycles that run count (one-cycle mode runs cycle 1's selectors)
            if (cyc == 0 && _mCycle != 1) continue;
            for (int k = 0; k < 16; k++)
            {
                int s = _ci[o + k];
                if (s is >= STex0 and < STex0 + 4) _uTex0 = true;
                else if (s is >= STex1 and < STex1 + 4) _uTex1 = true;
                else if (s is >= SShade and < SShade + 4) _uShade = true;
                else if (s == SLodFrac) _uLod = true;
            }
        }
        // the blender's shade alpha (A input 2)
        if (_bA[0] == 2 || (_mCycle == 1 && _bA[1] == 2)) _uShade = true;
    }

    static int SlotA(int sel, int ch) => sel switch
    {
        0 => SCombined + ch, 1 => STex0 + ch, 2 => STex1 + ch, 3 => SPrim + ch, 4 => SShade + ch, 5 => SEnv + ch, 6 => SOne, 7 => SNoise, _ => SZero,
    };

    static int SlotB(int sel, int ch) => sel switch
    {
        0 => SCombined + ch, 1 => STex0 + ch, 2 => STex1 + ch, 3 => SPrim + ch, 4 => SShade + ch, 5 => SEnv + ch, 6 => SKeyCenter + ch, 7 => SK4, _ => SZero,
    };

    static int SlotC(int sel, int ch) => sel switch
    {
        0 => SCombined + ch, 1 => STex0 + ch, 2 => STex1 + ch, 3 => SPrim + ch, 4 => SShade + ch, 5 => SEnv + ch, 6 => SKeyScale + ch,
        7 => SCombined + 3, 8 => STex0 + 3, 9 => STex1 + 3, 10 => SPrim + 3, 11 => SShade + 3, 12 => SEnv + 3, 13 => SLodFrac, 14 => SPrimLod,
        15 => SK5, _ => SZero,
    };

    static int SlotD(int sel, int ch) => sel switch
    {
        0 => SCombined + ch, 1 => STex0 + ch, 2 => STex1 + ch, 3 => SPrim + ch, 4 => SShade + ch, 5 => SEnv + ch, 6 => SOne, _ => SZero,
    };

    static int SlotAlpha(int sel) => sel switch
    {
        0 => SCombined + 3, 1 => STex0 + 3, 2 => STex1 + 3, 3 => SPrim + 3, 4 => SShade + 3, 5 => SEnv + 3, 6 => SOne, _ => SZero,
    };

    static int SlotAlphaC(int sel) => sel switch
    {
        0 => SLodFrac, 1 => STex0 + 3, 2 => STex1 + 3, 3 => SPrim + 3, 4 => SShade + 3, 5 => SEnv + 3, 6 => SPrimLod, _ => SZero,
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void PutTexel(int[] v, int slot, uint c)
    {
        v[slot] = (int)(c >> 24); v[slot + 1] = (int)(c >> 16) & 255; v[slot + 2] = (int)(c >> 8) & 255; v[slot + 3] = (int)c & 255;
    }

    // ------------------------------------------------------------------ the tile fetches

    // what a texel's bits are, per tile: the format, size and the TLUT bits of the other modes
    const int KI4 = 0, KIa4 = 1, KCi4 = 2, KI8 = 3, KIa8 = 4, KCi8 = 5, KIa16 = 6, KYuv = 7, KCi16 = 8, KRgba16 = 9, KRgba32 = 10;

    struct TileFetch
    {
        public int Kind, ShiftS, ShiftT, OffS, OffT, MaxS, MaxT, MaskS, MaskT, Line, Base, Palette;
        public bool LowS, LowT, MirrorS, MirrorT, IaTlut;
    }

    [NonState] readonly TileFetch[] _tf = new TileFetch[8];

    void DecodeTiles()
    {
        _tilesDirty = false;
        bool tlut = ((OtherModes >> 47) & 1) != 0, ia = ((OtherModes >> 46) & 1) != 0;
        for (int t = 0; t < 8; t++)
        {
            ref var f = ref _tf[t];
            int fmt = TileFormat[t];
            f.Kind = TileSize[t] switch
            {
                0 => tlut || fmt == 2 ? KCi4 : fmt == 3 ? KIa4 : KI4,
                1 => tlut || fmt == 2 ? KCi8 : fmt == 3 ? KIa8 : KI8,
                2 => fmt == 3 ? KIa16 : fmt == 1 ? KYuv : tlut ? KCi16 : KRgba16,
                _ => KRgba32,
            };
            f.IaTlut = ia;
            f.ShiftS = TileShiftS[t]; f.ShiftT = TileShiftT[t];
            f.OffS = TileSl[t] << 3; f.OffT = TileTl[t] << 3;
            f.MaxS = (TileSh[t] - TileSl[t]) >> 2; f.MaxT = (TileTh[t] - TileTl[t]) >> 2;
            f.LowS = TileClampS[t] || TileMaskS[t] == 0; f.LowT = TileClampT[t] || TileMaskT[t] == 0;
            f.MaskS = Math.Min(TileMaskS[t], 10); f.MaskT = Math.Min(TileMaskT[t], 10);
            f.MirrorS = TileMirrorS[t]; f.MirrorT = TileMirrorT[t];
            f.Line = TileLine[t] * 8; f.Base = TileAddr[t] * 8;
            f.Palette = TilePalette[t] << 4;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static int WrapFast(int c, int max, bool low, int mask, bool mirror)
    {
        if (low)
        {
            if (c < 0) c = 0;
            else if (c > max) c = max;
        }
        if (mask != 0)
        {
            if (mirror && ((c >> mask) & 1) != 0) c = ~c;
            c &= (1 << mask) - 1;
        }
        return c;
    }

    /// <summary>The texel at integer coordinates of a decoded tile, as RGBA 8888 (<see cref="Texel"/>'s result).</summary>
    uint TexelFast(ref TileFetch f, int s, int t) =>
        TexelWrapped(ref f, WrapFast(s, f.MaxS, f.LowS, f.MaskS, f.MirrorS), WrapFast(t, f.MaxT, f.LowT, f.MaskT, f.MirrorT));

    /// <summary>The texel at coordinates already clamped, mirrored and masked (<see cref="WrapFast"/>).</summary>
    uint TexelWrapped(ref TileFetch f, int s, int t)
    {
        int baseAddr = f.Base + t * f.Line;
        int swap = (t & 1) << 2;
        var tm = Tmem;
        switch (f.Kind)
        {
            case KRgba16:
                {
                    int a = ((baseAddr + s * 2) ^ swap) & 0xFFE;
                    return Rgba5551((ushort)(tm[a] << 8 | tm[a + 1]));
                }
            case KCi4:
                {
                    int b = tm[((baseAddr + (s >> 1)) ^ swap) & 0xFFF];
                    return PaletteFast(f.Palette | ((s & 1) != 0 ? b & 15 : b >> 4), f.IaTlut);
                }
            case KCi8: return PaletteFast(tm[((baseAddr + s) ^ swap) & 0xFFF], f.IaTlut);
            case KIa8:
                {
                    int b = tm[((baseAddr + s) ^ swap) & 0xFFF];
                    int i = (b >> 4) * 17, al = (b & 15) * 17;
                    return Rgba(i, i, i, al);
                }
            case KIa16:
                {
                    int a = ((baseAddr + s * 2) ^ swap) & 0xFFE;
                    int i = tm[a];
                    return Rgba(i, i, i, tm[a + 1]);
                }
            case KIa4:
                {
                    int b = tm[((baseAddr + (s >> 1)) ^ swap) & 0xFFF];
                    int n = (s & 1) != 0 ? b & 15 : b >> 4;
                    int i = n >> 1, iv = (i << 5) | (i << 2) | (i >> 1);
                    return Rgba(iv, iv, iv, (n & 1) != 0 ? 255 : 0);
                }
            case KI4:
                {
                    int b = tm[((baseAddr + (s >> 1)) ^ swap) & 0xFFF];
                    int n = (s & 1) != 0 ? b & 15 : b >> 4;
                    int i4 = n << 4 | n;
                    return Rgba(i4, i4, i4, i4);
                }
            case KI8:
                {
                    int b = tm[((baseAddr + s) ^ swap) & 0xFFF];
                    return Rgba(b, b, b, b);
                }
            case KCi16:
                {
                    int a = ((baseAddr + s * 2) ^ swap) & 0xFFE;
                    return PaletteFast(tm[a], f.IaTlut);
                }
            case KYuv: return Yuv(s, baseAddr, swap);
            default:
                {
                    int a = (baseAddr + s * 2) ^ swap;
                    int lo = a & 0x7FE, hi = 0x800 | (a & 0x7FE);
                    return Rgba(tm[lo], tm[lo + 1], tm[hi], tm[hi + 1]);
                }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint PaletteFast(int index, bool ia)
    {
        int a = 0x800 + (index & 0xFF) * 8;
        var tm = Tmem;
        if (ia) return Rgba(tm[a], tm[a], tm[a], tm[a + 1]);
        return Rgba5551((ushort)(tm[a] << 8 | tm[a + 1]));
    }

    /// <summary><see cref="Sample"/> on a decoded tile.</summary>
    uint SampleFast(int tile, int s, int t)
    {
        ref var f = ref _tf[tile];
        int shs = f.ShiftS, sht = f.ShiftT;
        if (shs != 0) s = shs < 11 ? s >> shs : s << (16 - shs);
        if (sht != 0) t = sht < 11 ? t >> sht : t << (16 - sht);
        s -= f.OffS;
        t -= f.OffT;
        int si = s >> 5, ti = t >> 5;
        if (!_mBilinear) return TexelFast(ref f, si, ti);
        int sf = s & 31, tf = t & 31;
        if (_mMid) sf = tf = 16;
        // each coordinate and its neighbour wrapped once for the three texels
        int s0 = WrapFast(si, f.MaxS, f.LowS, f.MaskS, f.MirrorS), s1 = WrapFast(si + 1, f.MaxS, f.LowS, f.MaskS, f.MirrorS);
        int t0 = WrapFast(ti, f.MaxT, f.LowT, f.MaskT, f.MirrorT), t1 = WrapFast(ti + 1, f.MaxT, f.LowT, f.MaskT, f.MirrorT);
        uint t10 = TexelWrapped(ref f, s1, t0), t01 = TexelWrapped(ref f, s0, t1);
        if (sf + tf < 32) return TriFast(TexelWrapped(ref f, s0, t0), t10, t01, sf, tf);
        return TriFast(TexelWrapped(ref f, s1, t1), t01, t10, 32 - sf, 32 - tf);
    }

    /// <summary><see cref="Tri"/> channel by channel without the loop.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint TriFast(uint c0, uint cs, uint ct, int fs, int ft) =>
        TriChannel(c0, cs, ct, fs, ft, 24) | TriChannel(c0, cs, ct, fs, ft, 16) | TriChannel(c0, cs, ct, fs, ft, 8) | TriChannel(c0, cs, ct, fs, ft, 0);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static uint TriChannel(uint c0, uint cs, uint ct, int fs, int ft, int sh)
    {
        int a = (int)(c0 >> sh) & 255, b = (int)(cs >> sh) & 255, c = (int)(ct >> sh) & 255;
        int v = a + (((b - a) * fs + (c - a) * ft + 16) >> 5);
        return (uint)Math.Clamp(v, 0, 255) << sh;
    }

    // ------------------------------------------------------------------ triangles

    /// <summary>A triangle as its command gives it, with what its pixels need computed (read by every thread of a split).</summary>
    sealed class TriSetup
    {
        public bool Lft, Shade, Tex, Zbuf, DoShade, DoTex0, DoTex1, DoLod, TwoCycle, Persp;
        public int Level, Tile, Yl, Ym, Yh, Y0, ClipL, ClipR, ScYh, ScYl, Width;
        public long Xl, Dxl, Xh, Dxh, Xm, Dxm;
        // lanes: 0-3 shade R G B A, 4-6 S T W, 7 Z
        public readonly long[] A0 = new long[8], Dx = new long[8], De = new long[8];
    }

    /// <summary>One thread's rows of a triangle: its own input slots (the plain path's per-pixel inputs), the pixels it ran,
    /// whether it covered any, and its last covered pixel's row and attributes (a thread takes its rows in order, so its last
    /// covered pixel is its lowest).</summary>
    sealed class TriBand
    {
        public int[] Cv = new int[40];
        public long Pixels;
        public bool Any;
        public int LastRow;
        public long LastS, LastT, LastW, LastR, LastG, LastB, LastA;

        public void Begin()
        {
            Pixels = 0;
            Any = false;
            LastRow = int.MinValue;
        }
    }

    [NonState] readonly TriSetup _tri = new();
    [NonState] readonly TriBand _mainBand = new();

    void TriangleFast(ReadOnlySpan<ulong> c, bool shade, bool tex, bool zbuf)
    {
        Prepare();
        var t = _tri;
        ulong w0 = c[0];
        t.Lft = ((w0 >> 55) & 1) != 0;
        t.Level = (int)(w0 >> 51) & 7;
        t.Tile = (int)(w0 >> 48) & 7;
        t.Yl = Sx((long)(w0 >> 32), 14); t.Ym = Sx((long)(w0 >> 16), 14); t.Yh = Sx((long)w0, 14);
        t.Xl = Sx((long)(c[1] >> 32), 28); t.Dxl = Sx((long)c[1], 30);
        t.Xh = Sx((long)(c[2] >> 32), 28); t.Dxh = Sx((long)c[2], 30);
        t.Xm = Sx((long)(c[3] >> 32), 28); t.Dxm = Sx((long)c[3], 30);
        long[] a0 = t.A0, dx = t.Dx, de = t.De;
        Array.Clear(a0); Array.Clear(dx); Array.Clear(de);
        int at = 4;
        if (shade)
        {
            for (int k = 0; k < 4; k++)
            {
                a0[k] = Attr(c[at], c[at + 2], k);
                dx[k] = Attr(c[at + 1], c[at + 3], k);
                de[k] = Attr(c[at + 4], c[at + 6], k);
            }
            at += 8;
        }
        if (tex)
        {
            for (int k = 0; k < 3; k++)
            {
                a0[4 + k] = Attr(c[at], c[at + 2], k);
                dx[4 + k] = Attr(c[at + 1], c[at + 3], k);
                de[4 + k] = Attr(c[at + 4], c[at + 6], k);
            }
            at += 8;
        }
        if (zbuf)
        {
            a0[7] = (int)(c[at] >> 32);
            dx[7] = (int)c[at];
            de[7] = (int)(c[at + 1] >> 32);
        }
        t.Shade = shade; t.Tex = tex; t.Zbuf = zbuf;
        bool twoCycle = _mCycle == 1;
        t.TwoCycle = twoCycle;
        // what the pixels need computed: a texel or shade nobody reads is left out (the last covered pixel's are filled in
        // at the end, since the plain path leaves them in place for the next primitive)
        t.DoShade = shade && _uShade;
        t.DoTex0 = tex && (_uTex0 || _uLod || (_uTex1 && !twoCycle));
        t.DoTex1 = tex && _uTex1 && twoCycle;
        t.DoLod = tex && _mLod && (t.DoTex0 || t.DoTex1 || _uLod);
        t.Persp = _mPersp;
        t.Y0 = t.Yh >> 2;
        int yTop = Math.Max(t.Yh, ScissorYh), yBottom = Math.Min(t.Yl, ScissorYl);
        t.ClipL = ScissorXh >> 2; t.ClipR = ScissorXl >> 2;
        t.ScYh = ScissorYh; t.ScYl = ScissorYl;
        t.Width = ColorWidth;
        int first = yTop >> 2, last = (yBottom - 1) >> 2;
        if (last - first > 1024) last = first + 1024;
        if (last < first) return;

        if (CanSplit(t, first, last))
        {
            // the rows are shared out a few at a time between this thread and the helpers; they are independent (each pixel
            // is written once, no noise)
            SplitRows(t, first, last);
            return;
        }
        var main = _mainBand;
        main.Cv = _cv;
        main.Begin();
        TriangleRows(t, main, first, last);
        TriangleEnd(t, main);
        PixelCount += main.Pixels;
    }

    /// <summary>Rows <paramref name="first"/> to <paramref name="last"/> of a triangle, with <paramref name="band"/>'s input
    /// slots; the pixel count, coverage and last covered pixel add to the band's.</summary>
    void TriangleRows(TriSetup t, TriBand band, int first, int last)
    {
        var v = band.Cv;
        long[] a0 = t.A0, de = t.De;
        long dr = t.Dx[0], dg = t.Dx[1], db = t.Dx[2], da = t.Dx[3], ds = t.Dx[4], dt = t.Dx[5], dw = t.Dx[6], dz = t.Dx[7];
        bool shade = t.Shade, tex = t.Tex, zbuf = t.Zbuf, doShade = t.DoShade, doTex0 = t.DoTex0, doTex1 = t.DoTex1, doLod = t.DoLod;
        bool twoCycle = t.TwoCycle, persp = t.Persp, lft = t.Lft;
        int yh = t.Yh, ym = t.Ym, yl = t.Yl, scYh = t.ScYh, scYl = t.ScYl, clipL = t.ClipL, clipR = t.ClipR, width = t.Width;
        int tile = t.Tile, level = t.Level;
        long xh = t.Xh, dxh = t.Dxh, xm = t.Xm, dxm = t.Dxm, xl = t.Xl, dxl = t.Dxl;
        bool any = band.Any;
        long pixels = 0;
        long lastS = band.LastS, lastT = band.LastT, lastW = band.LastW, lastR = band.LastR, lastG = band.LastG, lastB = band.LastB, lastA = band.LastA;
        int lastRow = band.LastRow;
        bool field = ScissorField;
        int odd = ScissorOdd ? 1 : 0;
        for (int y = first; y <= last; y++)
        {
            if (field && (y & 1) != odd) continue;
            long minX = long.MaxValue, maxX = long.MinValue;
            SubLine(y * 4, yh, ym, yl, scYh, scYl, xh, dxh, xm, dxm, xl, dxl, lft, out long l0, out long r0, ref minX, ref maxX);
            SubLine(y * 4 + 1, yh, ym, yl, scYh, scYl, xh, dxh, xm, dxm, xl, dxl, lft, out long l1, out long r1, ref minX, ref maxX);
            SubLine(y * 4 + 2, yh, ym, yl, scYh, scYl, xh, dxh, xm, dxm, xl, dxl, lft, out long l2, out long r2, ref minX, ref maxX);
            SubLine(y * 4 + 3, yh, ym, yl, scYh, scYl, xh, dxh, xm, dxm, xl, dxl, lft, out long l3, out long r3, ref minX, ref maxX);
            if (minX >= maxX) continue;
            int x0 = (int)(minX >> 16), x1 = (int)((maxX + 0xFFFF) >> 16);
            x0 = Math.Max(x0, clipL);
            x1 = Math.Min(x1, clipR);
            if (x1 - x0 > 2048) x1 = x0 + 2048;
            if (x0 >= x1) continue;
            long majorY = xh + dxh * (y * 4 - (yh & ~3)) / 4;
            long dy = y - t.Y0;
            long ox = ((long)x0 << 16) - majorY;
            long maxL = Math.Max(Math.Max(l0, l1), Math.Max(l2, l3)), minR = Math.Min(Math.Min(r0, r1), Math.Min(r2, r3));
            // the attributes at x0, then stepped by their X derivative: ((d x (ox + 65536)) >> 16) = ((d x ox) >> 16) + d exactly
            long vr = a0[0] + de[0] * dy + ((dr * ox) >> 16), vg = a0[1] + de[1] * dy + ((dg * ox) >> 16);
            long vb = a0[2] + de[2] * dy + ((db * ox) >> 16), va = a0[3] + de[3] * dy + ((da * ox) >> 16);
            long vs = a0[4] + de[4] * dy + ((ds * ox) >> 16), vt = a0[5] + de[5] * dy + ((dt * ox) >> 16);
            long vw = a0[6] + de[6] * dy + ((dw * ox) >> 16), vz = a0[7] + de[7] * dy + ((dz * ox) >> 16);
            for (int x = x0; x < x1; x++, vr += dr, vg += dg, vb += db, va += da, vs += ds, vt += dt, vw += dw, vz += dz)
            {
                long xa = ((long)x << 16) + 0x4000, xb = xa + 0x8000;
                int cvg = 0;
                // inside every sub-line's span: all eight samples (a sub-line left out has right 0, so never inside)
                if (xa >= maxL && xb < minR) cvg = 8;
                else
                {
                    if (xa >= l0 && xa < r0) cvg++;
                    if (xb >= l0 && xb < r0) cvg++;
                    if (xa >= l1 && xa < r1) cvg++;
                    if (xb >= l1 && xb < r1) cvg++;
                    if (xa >= l2 && xa < r2) cvg++;
                    if (xb >= l2 && xb < r2) cvg++;
                    if (xa >= l3 && xa < r3) cvg++;
                    if (xb >= l3 && xb < r3) cvg++;
                }
                if (cvg == 0) continue;
                lastRow = y;
                if (!any)
                {
                    any = true;
                    // without shade the plain path's shade inputs are 0 from the first covered pixel on
                    if (!shade) v[SShade] = v[SShade + 1] = v[SShade + 2] = v[SShade + 3] = 0;
                }
                if (doShade)
                {
                    v[SShade] = Clamp9((int)(vr >> 16)); v[SShade + 1] = Clamp9((int)(vg >> 16));
                    v[SShade + 2] = Clamp9((int)(vb >> 16)); v[SShade + 3] = Clamp9((int)(va >> 16));
                }
                else { lastR = vr; lastG = vg; lastB = vb; lastA = va; }
                if (tex)
                {
                    if (doTex0 || doTex1) TexelsAt(v, vs, vt, vw, ds, dt, dw, de[4], de[5], de[6], tile, level, persp, doLod, doTex0, doTex1, twoCycle);
                    lastS = vs; lastT = vt; lastW = vw;
                }
                if (x >= width) continue;
                pixels++;
                PixelFast(v, x, y, zbuf, cvg, vz);
            }
        }
        band.Any = any;
        band.Pixels += pixels;
        band.LastRow = lastRow;
        band.LastS = lastS; band.LastT = lastT; band.LastW = lastW;
        band.LastR = lastR; band.LastG = lastG; band.LastB = lastB; band.LastA = lastA;
    }

    /// <summary>What the plain path leaves behind from a band's last covered pixel: the shade and texels that were not
    /// computed per pixel.</summary>
    void TriangleEnd(TriSetup t, TriBand band)
    {
        if (!band.Any) return;
        var v = band.Cv;
        if (t.Shade && !t.DoShade)
        {
            v[SShade] = Clamp9((int)(band.LastR >> 16)); v[SShade + 1] = Clamp9((int)(band.LastG >> 16));
            v[SShade + 2] = Clamp9((int)(band.LastB >> 16)); v[SShade + 3] = Clamp9((int)(band.LastA >> 16));
        }
        if (t.Tex && !(t.DoTex0 && (t.DoTex1 || !t.TwoCycle)))
            TexelsAt(v, band.LastS, band.LastT, band.LastW, t.Dx[4], t.Dx[5], t.Dx[6], t.De[4], t.De[5], t.De[6], t.Tile, t.Level, t.Persp,
                _mLod, true, t.TwoCycle, t.TwoCycle);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static void SubLine(int ys, int yh, int ym, int yl, int scYh, int scYl, long xh, long dxh, long xm, long dxm, long xl, long dxl, bool lft,
        out long left, out long right, ref long minX, ref long maxX)
    {
        if (ys < yh || ys >= yl || ys < scYh || ys >= scYl) { left = 1; right = 0; return; }
        long major = xh + dxh * (ys - (yh & ~3)) / 4;
        long minor = ys < ym ? xm + dxm * (ys - (yh & ~3)) / 4 : xl + dxl * (ys - ym) / 4;
        left = lft ? major : minor;
        right = lft ? minor : major;
        if (left < right) { if (left < minX) minX = left; if (right > maxX) maxX = right; }
    }

    /// <summary>A pixel's texels and LOD fraction from its S, T, W (the plain path's per-pixel texture step).</summary>
    void TexelsAt(int[] v, long ss, long tt, long ww, long dsx, long dtx, long dwx, long dsy, long dty, long dwy, int tile, int level,
        bool persp, bool lod, bool tex0, bool tex1, bool twoCycle)
    {
        int s105, t105;
        if (persp) { s105 = PerspDiv(ss, ww); t105 = PerspDiv(tt, ww); }
        else { s105 = (int)(ss >> 16); t105 = (int)(tt >> 16); }
        int lodTile = tile, lodFrac = 0;
        if (lod)
        {
            long s2 = ss + dsx, t2 = tt + dtx, w2 = ww + dwx;
            long s3 = ss + dsy, t3 = tt + dty, w3 = ww + dwy;
            int sx1, tx1, sy1, ty1;
            if (persp) { sx1 = PerspDiv(s2, w2); tx1 = PerspDiv(t2, w2); sy1 = PerspDiv(s3, w3); ty1 = PerspDiv(t3, w3); }
            else { sx1 = (int)(s2 >> 16); tx1 = (int)(t2 >> 16); sy1 = (int)(s3 >> 16); ty1 = (int)(t3 >> 16); }
            int d = Math.Max(Math.Max(Math.Abs(sx1 - s105), Math.Abs(tx1 - t105)), Math.Max(Math.Abs(sy1 - s105), Math.Abs(ty1 - t105)));
            lodTile = LodTileFast(tile, level, d, out lodFrac);
        }
        v[SLodFrac] = lodFrac;
        if (tex0)
        {
            uint t0 = SampleFast(lodTile, s105, t105);
            PutTexel(v, STex0, t0);
            if (!twoCycle) PutTexel(v, STex1, t0);
        }
        if (tex1 && twoCycle) PutTexel(v, STex1, SampleFast((lodTile + 1) & 7, s105, t105));
    }

    /// <summary><see cref="LodTile"/> with the fraction returned (the threads of a split each have their own).</summary>
    int LodTileFast(int tile, int maxLevel, int d, out int lodFrac)
    {
        if (d < 32)
        {
            lodFrac = _mLodSharpen ? d * 8 : 0;
            return tile;
        }
        int lod = 0;
        int v = d;
        while (v >= 64 && lod < 7) { v >>= 1; lod++; }
        lodFrac = Math.Min(255, ((v - 32) * 256) / 32);
        if (lod >= maxLevel) { lod = maxLevel; lodFrac = 0xFF; }
        if (lod < PrimMinLevel) lod = Math.Min(PrimMinLevel, maxLevel);
        return (tile + lod) & 7;
    }

    // ------------------------------------------------------------------ splitting a big triangle between threads

    /// <summary>Split triangles of about this many pixels and more across the worker and its helper threads (0: never).</summary>
    [NonState] public int SplitPixels = 600;
    /// <summary>The threads that draw a split triangle, the worker among them: half the host's processors, 2 to 4.</summary>
    [NonState] public int SplitThreads = Math.Clamp(Environment.ProcessorCount / 2, 2, 4);
    /// <summary>Triangles, and rectangles, split between threads (the speed report and the tests).</summary>
    [NonState] public long Splits, RectSplits;

    // rows a thread takes at a time (an odd count would give the scissor's field mode's rows unevenly)
    const int SplitRowsAtOnce = 2;
    [NonState] Thread?[] _helpers = [];
    [NonState] TriBand[] _helperBands = [];
    [NonState] readonly object _helperLock = new();
    // the job: its number (helpers run each number once), open while rows are left to take, the next row, the last row,
    // the helpers that joined it and have not finished, and the helpers asleep
    [NonState] int _jobNumber, _jobOpen, _jobJoined, _helpersSleeping;
    [NonState] int _jobNext, _jobLast;

    /// <summary>A triangle is split only when its rows cannot meet: big enough to pay for it, no noise in its modes (the
    /// generator is one sequence in pixel order), and its Z rows apart from its colour rows.</summary>
    bool CanSplit(TriSetup t, int first, int last)
    {
        if (SplitPixels <= 0 || !Threaded || last - first < 8) return false;
        // the triangle's box from its edges' ends, inside the scissor
        long yBot = t.Yl - (t.Yh & ~3), yMid = t.Ym - (t.Yh & ~3);
        long xa = t.Xh, xb = t.Xh + t.Dxh * yBot / 4, xc = t.Xm, xd = t.Xm + t.Dxm * yMid / 4, xe = t.Xl, xf = t.Xl + t.Dxl * Math.Max(0, t.Yl - t.Ym) / 4;
        long lo = Math.Min(Math.Min(Math.Min(xa, xb), Math.Min(xc, xd)), Math.Min(xe, xf)) >> 16;
        long hi = Math.Max(Math.Max(Math.Max(xa, xb), Math.Max(xc, xd)), Math.Max(xe, xf)) >> 16;
        lo = Math.Max(lo, t.ClipL);
        hi = Math.Min(hi, Math.Min(t.ClipR, t.Width));
        if ((hi - lo) * (last - first + 1) / 2 < SplitPixels) return false;
        return RowsApart(first, last, t.Zbuf);
    }

    /// <summary>The rows <paramref name="first"/> to <paramref name="last"/> of a primitive can be drawn in any order: no noise
    /// in the modes (the generator is one sequence in pixel order), and the Z rows apart from the colour rows.</summary>
    bool RowsApart(int first, int last, bool hasZ)
    {
        if ((_mCycle == 1 && _cNoise[0]) || _cNoise[1] || (_mAlphaCompare && _mDitherAlpha) || (ColorSize == 2 && _mDither == 2)) return false;
        int bytes = ColorSize == 3 ? 4 : ColorSize == 2 ? 2 : 1;
        long row = (long)ColorWidth * bytes;
        long c0 = ColorAddr + first * row, c1 = ColorAddr + (last + 1) * row;
        long z0 = ZAddr + first * (long)ColorWidth * 2, z1 = ZAddr + (last + 1) * (long)ColorWidth * 2;
        if (c1 > N64.RdramMax || z1 > N64.RdramMax) return false; // rows that wrap round RDRAM could meet
        bool zUsed = (hasZ || _mZPrim) && (_mZCompare || _mZUpdate);
        return !zUsed || z1 <= c0 || c1 <= z0;
    }

    /// <summary>A rectangle of <paramref name="width"/> pixels by the rows <paramref name="first"/> to <paramref name="last"/>
    /// is split between the threads.</summary>
    bool CanSplitRect(int first, int last, int width) =>
        SplitPixels > 0 && Threaded && last - first >= 8 && (long)width * (last - first + 1) >= SplitPixels && RowsApart(first, last, false);

    /// <summary>Draws rows <paramref name="first"/> to <paramref name="last"/> of <see cref="_tri"/> with the helpers: each
    /// thread takes the next few rows until none are left. What the plain path leaves for the next primitive comes from the
    /// lowest row covered.</summary>
    void SplitRows(TriSetup t, int first, int last)
    {
        _jobKind = JobTriangle;
        var main = RunJob(first, last);
        var lowest = main;
        for (int i = 0; i < _jobHelpers; i++)
        {
            var b = _helperBands[i];
            if (b.Any && (!lowest.Any || b.LastRow > lowest.LastRow)) lowest = b;
        }
        TriangleEnd(t, lowest);
        if (lowest != main)
        {
            Array.Copy(lowest.Cv, SShade, _cv, SShade, 4);
            Array.Copy(lowest.Cv, STex0, _cv, STex0, 8);
            _cv[SLodFrac] = lowest.Cv[SLodFrac];
        }
    }

    // what a job draws: a triangle's rows (_tri), a fill rectangle's in one or two cycles, a texture rectangle's
    const int JobTriangle = 0, JobFill = 1, JobTexRect = 2;
    [NonState] int _jobKind, _jobHelpers;
    // a rectangle job: its columns (x0 to the last written, xEnd), its origin, texture start and steps, the tile
    [NonState] int _rX0, _rXEnd, _rOx, _rOy, _rS0, _rT0, _rDsdx, _rDtdy, _rTile;
    [NonState] bool _rFlip, _rTwoCycle, _rDoTex0, _rDoTex1;

    /// <summary>Runs the job's rows <paramref name="first"/> to <paramref name="last"/> on this thread and the helpers, the
    /// input slots of each helper copied from this thread's; returns this thread's band once every helper is done.</summary>
    TriBand RunJob(int first, int last)
    {
        int helpers = Math.Max(1, SplitThreads - 1);
        _jobHelpers = helpers;
        StartHelpers(helpers);
        for (int i = 0; i < helpers; i++)
        {
            Array.Copy(_cv, _helperBands[i].Cv, _cv.Length);
            _helperBands[i].Begin();
        }
        _jobNext = first;
        _jobLast = last;
        Interlocked.Exchange(ref _jobOpen, 1);
        Interlocked.Increment(ref _jobNumber);
        if (Volatile.Read(ref _helpersSleeping) != 0) lock (_helperLock) Monitor.PulseAll(_helperLock);
        var main = _mainBand;
        main.Cv = _cv;
        main.Begin();
        TakeRows(main);
        // no helper joins once the job is closed; those that joined finish their rows
        Interlocked.Exchange(ref _jobOpen, 0);
        var spin = new SpinWait();
        while (Volatile.Read(ref _jobJoined) != 0) spin.SpinOnce(-1);
        long pixels = main.Pixels;
        for (int i = 0; i < helpers; i++) pixels += _helperBands[i].Pixels;
        PixelCount += pixels;
        if (_jobKind == JobTriangle) Splits++;
        else RectSplits++;
        return main;
    }

    /// <summary>Takes rows of the open job until none are left.</summary>
    void TakeRows(TriBand band)
    {
        int last = _jobLast;
        while (true)
        {
            int y = Interlocked.Add(ref _jobNext, SplitRowsAtOnce) - SplitRowsAtOnce;
            if (y > last) return;
            int end = Math.Min(last, y + SplitRowsAtOnce - 1);
            switch (_jobKind)
            {
                case JobTriangle: TriangleRows(_tri, band, y, end); break;
                case JobFill: FillRows(band, y, end); break;
                default: TexRectRows(band, y, end); break;
            }
        }
    }

    void StartHelpers(int n)
    {
        if (_helpers.Length >= n) return;
        int had = _helpers.Length;
        var bands = new TriBand[n];
        Array.Copy(_helperBands, bands, had);
        for (int i = had; i < n; i++) bands[i] = new TriBand();
        _helperBands = bands;
        var threads = new Thread?[n];
        Array.Copy(_helpers, threads, had);
        _helpers = threads;
        for (int i = had; i < n; i++)
        {
            int index = i;
            var th = new Thread(() => HelperLoop(index)) { IsBackground = true, Name = "N64 RDP helper", Priority = ThreadPriority.BelowNormal };
            threads[i] = th;
            th.Start();
        }
    }

    void HelperLoop(int index)
    {
        int seen = Volatile.Read(ref _jobNumber);
        while (true)
        {
            // spin a little for the next triangle of the frame, then sleep (between frames)
            for (int i = 0; Volatile.Read(ref _jobNumber) == seen; i++)
            {
                if (i < 4000) { Thread.SpinWait(30); continue; }
                lock (_helperLock)
                {
                    Interlocked.Increment(ref _helpersSleeping);
                    while (Volatile.Read(ref _jobNumber) == seen && !_stopping) Monitor.Wait(_helperLock);
                    Interlocked.Decrement(ref _helpersSleeping);
                }
                if (_stopping) return;
            }
            seen = Volatile.Read(ref _jobNumber);
            // joining a job that is already closed would draw with the next triangle's setup: back out (the pair of
            // Interlocked operations on each side means either the worker sees this helper or it sees the job closed)
            Interlocked.Increment(ref _jobJoined);
            if (Volatile.Read(ref _jobOpen) != 0 && Volatile.Read(ref _jobNumber) == seen) TakeRows(_helperBands[index]);
            Interlocked.Decrement(ref _jobJoined);
        }
    }

    // ------------------------------------------------------------------ rectangles

    void FillRectangleFast(ulong w)
    {
        Prepare();
        int xl = (int)(w >> 44) & 0xFFF, yl = (int)(w >> 32) & 0xFFF, xh = (int)(w >> 12) & 0xFFF, yh = (int)w & 0xFFF;
        int cycle = _mCycle;
        bool inclusive = cycle >= 2;
        int x0 = Math.Max(xh, ScissorXh) >> 2, y0 = Math.Max(yh, ScissorYh) >> 2;
        int x1 = inclusive ? (xl >> 2) + 1 : (xl + 3) >> 2, y1 = inclusive ? (yl >> 2) + 1 : (yl + 3) >> 2;
        x1 = Math.Min(x1, (ScissorXl + 3) >> 2);
        y1 = Math.Min(y1, (ScissorYl + 3) >> 2);
        if (x1 - x0 > 4096) x1 = x0 + 4096;
        if (y1 - y0 > 4096) y1 = y0 + 4096;
        if (x1 <= x0 || y1 <= y0) return;
        int xEnd = Math.Min(x1, ColorWidth); // x past the colour image's width: not written
        if (cycle == 3)
        {
            for (int y = y0; y < y1; y++)
            {
                if (ScissorField && (y & 1) != (ScissorOdd ? 1 : 0)) continue;
                if (xEnd > x0) FillSpan(x0, xEnd, y);
            }
            return;
        }
        if (!AnyRow(y0, y1)) return;
        // the plain path's inputs for a fill rectangle in one or two cycles: no shade, texels or LOD
        Array.Clear(_cv, SShade, 4);
        Array.Clear(_cv, STex0, 8);
        _cv[SLodFrac] = 0;
        _rX0 = x0; _rXEnd = xEnd;
        if (CanSplitRect(y0, y1 - 1, xEnd - x0))
        {
            _jobKind = JobFill;
            RunJob(y0, y1 - 1);
            return;
        }
        var main = _mainBand;
        main.Cv = _cv;
        main.Begin();
        FillRows(main, y0, y1 - 1);
        PixelCount += main.Pixels;
    }

    /// <summary>A row in [<paramref name="y0"/>, <paramref name="y1"/>) is drawn (the scissor's field mode skips every other).</summary>
    bool AnyRow(int y0, int y1)
    {
        for (int y = y0; y < y1; y++)
            if (!ScissorField || (y & 1) == (ScissorOdd ? 1 : 0)) return true;
        return false;
    }

    /// <summary>The last row in [<paramref name="y0"/>, <paramref name="y1"/>) that is drawn (there is one).</summary>
    int LastRow(int y0, int y1)
    {
        for (int y = y1 - 1; y > y0; y--)
            if (!ScissorField || (y & 1) == (ScissorOdd ? 1 : 0)) return y;
        return y0;
    }

    /// <summary>Rows <paramref name="first"/> to <paramref name="last"/> of a fill rectangle in one or two cycles.</summary>
    void FillRows(TriBand band, int first, int last)
    {
        int x0 = _rX0, xEnd = _rXEnd;
        var v = band.Cv;
        for (int y = first; y <= last; y++)
        {
            if (ScissorField && (y & 1) != (ScissorOdd ? 1 : 0)) continue;
            band.Pixels += Math.Max(0, xEnd - x0);
            for (int x = x0; x < xEnd; x++) PixelFast(v, x, y, false, 8, 0);
        }
    }

    /// <summary>Fill mode along one line: the fill colour's bytes, halves or words by x, as <see cref="FillPixel"/> writes them.</summary>
    void FillSpan(int x0, int x1, int y)
    {
        if (y < 0) return;
        PixelCount += x1 - x0;
        var ram = _ram;
        switch (ColorSize)
        {
            case 1:
                for (int x = x0; x < x1; x++) ram[PixelAddr(x, y, 1) & (N64.RdramMax - 1)] = (byte)(FillColor >> ((3 - (x & 3)) * 8));
                break;
            case 2:
                {
                    uint a0 = PixelAddr(x0, y, 2);
                    byte hiHid = (byte)((FillColor >> 16 & 1) != 0 ? 3 : 0), loHid = (byte)((FillColor & 1) != 0 ? 3 : 0);
                    if (((a0 + (uint)(x1 - x0) * 2) & ~(uint)(N64.RdramMax - 1)) == 0 && (a0 & ~(uint)(N64.RdramMax - 1)) == 0 && (a0 & 1) == 0)
                    {
                        // the whole span inside RDRAM: no wrap to mask
                        byte h0 = (byte)(FillColor >> 24), h1 = (byte)(FillColor >> 16), q0 = (byte)(FillColor >> 8), q1 = (byte)FillColor;
                        var hid = Hidden;
                        int a = (int)a0;
                        for (int x = x0; x < x1; x++, a += 2)
                        {
                            if ((x & 1) == 0) { ram[a] = h0; ram[a + 1] = h1; hid[a >> 1] = hiHid; }
                            else { ram[a] = q0; ram[a + 1] = q1; hid[a >> 1] = loHid; }
                        }
                    }
                    else
                        for (int x = x0; x < x1; x++)
                        {
                            uint a = PixelAddr(x, y, 2);
                            ushort hv = (x & 1) == 0 ? (ushort)(FillColor >> 16) : (ushort)FillColor;
                            SetRamHalf(a, hv);
                            Hidden[(a >> 1) & (N64.RdramMax / 2 - 1)] = (byte)((hv & 1) != 0 ? 3 : 0);
                        }
                    break;
                }
            case 3:
                for (int x = x0; x < x1; x++) SetRamWord(PixelAddr(x, y, 4), FillColor);
                break;
        }
    }

    void TextureRectangleFast(ulong w, ulong w1, bool flip)
    {
        Prepare();
        int xl = (int)(w >> 44) & 0xFFF, yl = (int)(w >> 32) & 0xFFF, tile = (int)(w >> 24) & 7, xh = (int)(w >> 12) & 0xFFF, yh = (int)w & 0xFFF;
        int s0 = (short)(w1 >> 48), t0 = (short)(w1 >> 32), dsdx = (short)(w1 >> 16), dtdy = (short)w1;
        int cycle = _mCycle;
        bool inclusive = cycle >= 2;
        if (cycle == 2) dsdx >>= 2;
        int x0 = Math.Max(xh, ScissorXh) >> 2, y0 = Math.Max(yh, ScissorYh) >> 2;
        int x1 = inclusive ? (xl >> 2) + 1 : (xl + 3) >> 2, y1 = inclusive ? (yl >> 2) + 1 : (yl + 3) >> 2;
        x1 = Math.Min(x1, (ScissorXl + 3) >> 2);
        y1 = Math.Min(y1, (ScissorYl + 3) >> 2);
        if (x1 - x0 > 4096) x1 = x0 + 4096;
        if (y1 - y0 > 4096) y1 = y0 + 4096;
        if (x1 <= x0 || y1 <= y0) return;
        int ox = xh >> 2, oy = yh >> 2;
        int width = ColorWidth;
        if (cycle == 2)
        {
            int xEnd = Math.Min(x1, width);
            for (int y = y0; y < y1; y++)
            {
                if (ScissorField && (y & 1) != (ScissorOdd ? 1 : 0)) continue;
                for (int x = x0; x < xEnd; x++)
                {
                    int dxp = x - ox, dyp = y - oy;
                    int s = s0 + ((flip ? dsdx * dyp : dsdx * dxp) >> 5);
                    int t = t0 + ((flip ? dtdy * dxp : dtdy * dyp) >> 5);
                    CopyPixel(x, y, SampleFast(tile, s, t));
                }
            }
            return;
        }
        bool twoCycle = cycle == 1;
        bool doTex0 = _uTex0 || (_uTex1 && !twoCycle), doTex1 = _uTex1 && twoCycle;
        if (!AnyRow(y0, y1)) return;
        var v = _cv;
        Array.Clear(v, SShade, 4);
        v[SLodFrac] = 0;
        _rX0 = x0; _rXEnd = Math.Min(x1, width); _rOx = ox; _rOy = oy; _rS0 = s0; _rT0 = t0; _rDsdx = dsdx; _rDtdy = dtdy;
        _rTile = tile; _rFlip = flip; _rTwoCycle = twoCycle; _rDoTex0 = doTex0; _rDoTex1 = doTex1;
        if (CanSplitRect(y0, y1 - 1, _rXEnd - x0))
        {
            _jobKind = JobTexRect;
            RunJob(y0, y1 - 1);
        }
        else
        {
            var main = _mainBand;
            main.Cv = _cv;
            main.Begin();
            TexRectRows(main, y0, y1 - 1);
            PixelCount += main.Pixels;
        }
        // the plain path samples every pixel, past the image's width too: its last pixel's texels stay for the next primitive
        int lastDx = x1 - 1 - ox, lastDy = LastRow(y0, y1) - oy;
        int lastS = s0 + ((flip ? dsdx * lastDy : dsdx * lastDx) >> 5);
        int lastT = t0 + ((flip ? dtdy * lastDx : dtdy * lastDy) >> 5);
        uint last0 = SampleFast(tile, lastS, lastT);
        PutTexel(v, STex0, last0);
        PutTexel(v, STex1, twoCycle ? SampleFast((tile + 1) & 7, lastS, lastT) : last0);
    }

    /// <summary>Rows <paramref name="first"/> to <paramref name="last"/> of a texture rectangle in one or two cycles.</summary>
    void TexRectRows(TriBand band, int first, int last)
    {
        int x0 = _rX0, xEnd = _rXEnd, ox = _rOx, oy = _rOy, s0 = _rS0, t0 = _rT0, dsdx = _rDsdx, dtdy = _rDtdy, tile = _rTile;
        bool flip = _rFlip, twoCycle = _rTwoCycle, doTex0 = _rDoTex0, doTex1 = _rDoTex1;
        var v = band.Cv;
        for (int y = first; y <= last; y++)
        {
            if (ScissorField && (y & 1) != (ScissorOdd ? 1 : 0)) continue;
            for (int x = x0; x < xEnd; x++)
            {
                int dxp = x - ox, dyp = y - oy;
                int s = s0 + ((flip ? dsdx * dyp : dsdx * dxp) >> 5);
                int t = t0 + ((flip ? dtdy * dxp : dtdy * dyp) >> 5);
                if (doTex0)
                {
                    uint c0 = SampleFast(tile, s, t);
                    PutTexel(v, STex0, c0);
                    if (!twoCycle) PutTexel(v, STex1, c0);
                }
                if (doTex1) PutTexel(v, STex1, SampleFast((tile + 1) & 7, s, t));
                band.Pixels++;
                PixelFast(v, x, y, false, 8, 0);
            }
        }
    }

    // ------------------------------------------------------------------ the pixel pipeline

    /// <summary>Compresses an 18-bit depth as <see cref="ZEncode"/> does, counting the leading ones instead of a loop.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int ZEncodeFast(int z)
    {
        z = Math.Clamp(z, 0, 0x3FFFF);
        int e = Math.Min(7, BitOperations.LeadingZeroCount((uint)~z << 14));
        int m = ((z - ZBase[e]) >> ZShift[e]) & 0x7FF;
        return e << 11 | m;
    }

    /// <summary><see cref="Pixel"/> with the inputs in the slots and the modes decoded. The caller has checked x against the
    /// colour image's width.</summary>
    void PixelFast(int[] v, int x, int y, bool hasZ, int cvg, long z)
    {
        var ci = _ci;
        int cr, cg, cb, ca;
        if (_mCycle == 1)
        {
            v[SCombined] = v[SCombined + 1] = v[SCombined + 2] = v[SCombined + 3] = 0;
            if (_cNoise[0]) v[SNoise] = (int)(NextNoise() & 0xFF);
            int r0 = Mix(v[ci[0]], v[ci[1]], v[ci[2]], v[ci[3]]);
            int g0 = Mix(v[ci[4]], v[ci[5]], v[ci[6]], v[ci[7]]);
            int b0 = Mix(v[ci[8]], v[ci[9]], v[ci[10]], v[ci[11]]);
            int a0 = Mix(v[ci[12]], v[ci[13]], v[ci[14]], v[ci[15]]);
            v[SCombined] = r0; v[SCombined + 1] = g0; v[SCombined + 2] = b0; v[SCombined + 3] = a0;
        }
        else { v[SCombined] = v[SCombined + 1] = v[SCombined + 2] = v[SCombined + 3] = 0; }
        if (_cNoise[1]) v[SNoise] = (int)(NextNoise() & 0xFF);
        cr = Mix(v[ci[16]], v[ci[17]], v[ci[18]], v[ci[19]]);
        cg = Mix(v[ci[20]], v[ci[21]], v[ci[22]], v[ci[23]]);
        cb = Mix(v[ci[24]], v[ci[25]], v[ci[26]], v[ci[27]]);
        ca = Mix(v[ci[28]], v[ci[29]], v[ci[30]], v[ci[31]]);

        if (_mCvgXAlpha) { cvg = cvg * (ca + 1) >> 8; if (cvg == 0) return; }
        int alpha = _mAlphaCvgSel ? Math.Min(255, cvg * 32) : ca;
        if (_mAlphaCompare)
        {
            int threshold = _mDitherAlpha ? (int)(NextNoise() & 0xFF) : (int)(BlendColor & 0xFF);
            if (alpha < threshold) return;
        }
        int size = ColorSize;
        int bytes = size == 3 ? 4 : size == 2 ? 2 : 1;
        int pix = y * ColorWidth + x;
        uint za = ZAddr + (uint)(pix * 2);
        int depth = 0;
        bool zs = _mZPrim;
        if (zs) depth = PrimZ << 3;
        else if (hasZ) depth = (int)Math.Clamp(z >> 13, 0, 0x3FFFF);
        bool zOn = hasZ || zs;
        if (_mZCompare && zOn)
        {
            int stored = RamHalf(za);
            int zmem = ZDecode(stored >> 2);
            bool pass = _mZMode == 3 ? Math.Abs(depth - zmem) <= 0x40 : depth <= zmem;
            if (!pass) return;
        }
        uint fa = ColorAddr + (uint)(pix * bytes);
        int mr = 0, mg = 0, mb = 0, memCvg = 7;
        bool read = _mRead;
        if (read) ReadMemory(fa, out mr, out mg, out mb, out memCvg);
        int pr = cr, pg = cg, pb = cb;
        bool overflow = !read || cvg + memCvg + 1 > 8;
        bool edgeBlend = _mForce || (_mAa && !overflow);
        if (_mCycle == 1)
        {
            BlendFast(v, 0, ref pr, ref pg, ref pb, alpha, mr, mg, mb, memCvg);
            if (edgeBlend) BlendFast(v, 1, ref pr, ref pg, ref pb, alpha, mr, mg, mb, memCvg);
        }
        else if (edgeBlend) BlendFast(v, 0, ref pr, ref pg, ref pb, alpha, mr, mg, mb, memCvg);
        else if (_bP[0] != 0) BlendInput(_bP[0], pr, pg, pb, pr, pg, pb, out pr, out pg, out pb);

        int outCvg = _mCvgDest switch
        {
            0 => !overflow ? Math.Min(7, cvg + memCvg) : cvg - 1,
            1 => (cvg - 1 + memCvg + 1) & 7,
            2 => 7,
            _ => memCvg,
        };
        bool colorOnCvg = _mColorOnCvg && !overflow;
        if (_mZUpdate && zOn) SetRamHalf(za, (ushort)(ZEncodeFast(depth) << 2));
        WriteColorFast(fa, x, y, pr, pg, pb, outCvg, colorOnCvg);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void BlendFast(int[] v, int cyc, ref int pr, ref int pg, ref int pb, int pixelAlpha, int mr, int mg, int mb, int memCvg)
    {
        int a = _bA[cyc] switch { 0 => pixelAlpha, 1 => (int)(FogColor & 255), 2 => v[SShade + 3], _ => 0 };
        int bb = _bB[cyc] switch { 0 => 255 - a, 1 => memCvg * 32 + 31, 2 => 255, _ => 0 };
        BlendInput(_bP[cyc], pr, pg, pb, mr, mg, mb, out int p0, out int p1, out int p2);
        BlendInput(_bM[cyc], pr, pg, pb, mr, mg, mb, out int m0, out int m1, out int m2);
        int sum = _mForce ? 255 : a + bb;
        if (sum == 0) { pr = p0; pg = p1; pb = p2; return; }
        ulong rc = Recip[sum];
        int half = sum >> 1;
        pr = Math.Min(255, (int)((ulong)(p0 * a + m0 * bb + half) * rc >> 32));
        pg = Math.Min(255, (int)((ulong)(p1 * a + m1 * bb + half) * rc >> 32));
        pb = Math.Min(255, (int)((ulong)(p2 * a + m2 * bb + half) * rc >> 32));
    }

    void WriteColorFast(uint a, int x, int y, int r, int g, int b, int cvg, bool cvgOnly)
    {
        switch (ColorSize)
        {
            case 2:
                {
                    int d = _mDither switch
                    {
                        0 => MagicSquare[(y & 3) * 4 + (x & 3)],
                        1 => Bayer[(y & 3) * 4 + (x & 3)],
                        2 => (int)(NextNoise() & 7),
                        _ => -1,
                    };
                    a &= N64.RdramMax - 2;
                    var ram = _ram;
                    ushort nv;
                    if (cvgOnly) nv = (ushort)(((ram[a] << 8 | ram[a + 1]) & ~1) | ((cvg >> 2) & 1));
                    else nv = (ushort)(Dither(r, d) << 11 | Dither(g, d) << 6 | Dither(b, d) << 1 | ((cvg >> 2) & 1));
                    ram[a] = (byte)(nv >> 8);
                    ram[a + 1] = (byte)nv;
                    Hidden[a >> 1] = (byte)(cvg & 3);
                    break;
                }
            case 3:
                {
                    uint nv = cvgOnly ? (RamWord(a) & 0xFFFFFF00) | (uint)(cvg << 5) : (uint)(r << 24 | g << 16 | b << 8 | cvg << 5);
                    SetRamWord(a, nv);
                    break;
                }
            default:
                _ram[a & (N64.RdramMax - 1)] = (byte)r;
                break;
        }
    }
}
