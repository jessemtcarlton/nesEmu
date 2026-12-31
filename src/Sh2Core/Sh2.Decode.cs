using System.Runtime.CompilerServices;
using NesCore;

namespace Sh2Core;

// The cached interpreter (docs/site/feasibility.md, "SH-2"): two things the plain interpreter did for every instruction are
// done once instead.
//   1. Decoding. Every 16-bit code is classified once, when the class is first used, into an operation number (OpTable: 65536
//      bytes). Execute switches on that byte instead of walking the opcode's fields through nested switches. An SH-2 code
//      means the same wherever it is, so the table never needs invalidating when memory changes (the PS1's R3000A caches per
//      address and must drop entries on stores; this cache is per code and has nothing to drop).
//   2. Fetching. A console can map its RAM and ROM for instruction fetch (MapFetch): 64 KB pages of the 29-bit external space,
//      each naming its array, the offset of the page in it and the wait states of a cache-through and a cached fetch. A fetch
//      from a mapped page reads the array directly instead of calling the bus. The wait states are the console's own (the 32X's
//      SDRAM: 2 through, 0 cached), so the timing is the bus's. Writes go through the bus to the same array, so a fetch always
//      sees memory as it is.
public sealed partial class Sh2
{
    /// <summary>One 64 KB page of the external space as instruction fetches see it.</summary>
    struct FetchPage
    {
        public byte[]? Memory;
        public int Offset;
        public int Through, Cached;
    }

    const int FetchPageShift = 16;
    [NonState] readonly FetchPage[] _fetchPages = new FetchPage[1 << (29 - FetchPageShift)];

    /// <summary>Maps <paramref name="size"/> bytes of the external space from <paramref name="start"/> (both multiples of 64 KB,
    /// bits 31-29 ignored: the cached and cache-through spaces share the map) for instruction fetch, from
    /// <paramref name="memory"/> (big-endian; its length a power of two of at least 64 KB, mirrored across the range).
    /// <paramref name="throughWait"/> and <paramref name="cachedWait"/> are the states a fetch adds through the cache-through
    /// space (or with the cache off) and through the cached space with the cache on. Not state: a console maps again after a
    /// state load.</summary>
    public void MapFetch(uint start, uint size, byte[] memory, int throughWait, int cachedWait)
    {
        ArgumentNullException.ThrowIfNull(memory);
        if (memory.Length < 1 << FetchPageShift || (memory.Length & (memory.Length - 1)) != 0)
            throw new ArgumentException("fetch memory must be a power of two of at least 64 KB", nameof(memory));
        if (((start | size) & ((1u << FetchPageShift) - 1)) != 0)
            throw new ArgumentException("fetch ranges are whole 64 KB pages", nameof(start));
        start &= 0x1FFFFFFF;
        for (uint a = start; a - start < size && a < 0x20000000; a += 1u << FetchPageShift)
        {
            ref FetchPage p = ref _fetchPages[a >> FetchPageShift];
            p.Memory = memory;
            p.Offset = (int)((a - start) & (uint)(memory.Length - 1));
            p.Through = throughWait;
            p.Cached = cachedWait;
        }
    }

    /// <summary>Removes every fetch mapping (fetches go to the bus again).</summary>
    public void UnmapFetch() => Array.Clear(_fetchPages);

    // ---------------------------------------------------------------- the operation table

    /// <summary>The operation of each 16-bit code (one of the K constants; <see cref="KIllegal"/> for undefined codes).</summary>
    static readonly byte[] OpTable = BuildOpTable();

    // operation numbers; grouped as the opcode map is, the order is otherwise free
    const byte KIllegal = 0,
        KStcSr = 1, KStcGbr = 2, KStcVbr = 3, KBsrf = 4, KBraf = 5, KMovBS0 = 6, KMovWS0 = 7, KMovLS0 = 8, KMulL = 9,
        KClrt = 10, KSett = 11, KClrmac = 12, KNop = 13, KDiv0u = 14, KMovt = 15, KStsMach = 16, KStsMacl = 17, KStsPr = 18,
        KRts = 19, KSleep = 20, KRte = 21, KMovBL0 = 22, KMovWL0 = 23, KMovLL0 = 24, KMacL = 25,
        KMovLS4 = 26,
        KMovBS = 27, KMovWS = 28, KMovLS = 29, KMovBM = 30, KMovWM = 31, KMovLM = 32, KDiv0s = 33, KTst = 34, KAnd = 35,
        KXor = 36, KOr = 37, KCmpStr = 38, KXtrct = 39, KMuluW = 40, KMulsW = 41,
        KCmpEq = 42, KCmpHs = 43, KCmpGe = 44, KDiv1 = 45, KDmulu = 46, KCmpHi = 47, KCmpGt = 48, KSub = 49, KSubc = 50,
        KSubv = 51, KAdd = 52, KDmuls = 53, KAddc = 54, KAddv = 55,
        KShll = 56, KDt = 57, KShal = 58, KShlr = 59, KCmpPz = 60, KShar = 61, KStsMachM = 62, KStsMaclM = 63, KStsPrM = 64,
        KStcSrM = 65, KStcGbrM = 66, KStcVbrM = 67, KRotl = 68, KRotcl = 69, KRotr = 70, KCmpPl = 71, KRotcr = 72,
        KLdsMachP = 73, KLdsMaclP = 74, KLdsPrP = 75, KLdcSrP = 76, KLdcGbrP = 77, KLdcVbrP = 78, KShll2 = 79, KShll8 = 80,
        KShll16 = 81, KShlr2 = 82, KShlr8 = 83, KShlr16 = 84, KLdsMach = 85, KLdsMacl = 86, KLdsPr = 87, KJsr = 88, KTas = 89,
        KJmp = 90, KLdcSr = 91, KLdcGbr = 92, KLdcVbr = 93, KMacW = 94,
        KMovLL4 = 95,
        KMovBL = 96, KMovWL = 97, KMovLL = 98, KMov = 99, KMovBP = 100, KMovWP = 101, KMovLP = 102, KNot = 103, KSwapB = 104,
        KSwapW = 105, KNegc = 106, KNeg = 107, KExtuB = 108, KExtuW = 109, KExtsB = 110, KExtsW = 111,
        KAddI = 112,
        KMovBS4 = 113, KMovWS4 = 114, KMovBL4 = 115, KMovWL4 = 116, KCmpIm = 117, KBt = 118, KBf = 119, KBts = 120, KBfs = 121,
        KMovWPc = 122, KBra = 123, KBsr = 124,
        KMovBSG = 125, KMovWSG = 126, KMovLSG = 127, KTrapa = 128, KMovBLG = 129, KMovWLG = 130, KMovLLG = 131, KMova = 132,
        KTstI = 133, KAndI = 134, KXorI = 135, KOrI = 136, KTstB = 137, KAndB = 138, KXorB = 139, KOrB = 140,
        KMovLPc = 141, KMovI = 142;

    static byte[] BuildOpTable()
    {
        var t = new byte[0x10000];
        for (int op = 0; op < 0x10000; op++) t[op] = Classify(op);
        return t;
    }

    /// <summary>The operation of one code, by the opcode map of the programming manual (the same cases, and the same codes
    /// refused as illegal, as the field-by-field decoder this table replaced).</summary>
    static byte Classify(int op)
    {
        int n = (op >> 8) & 15, m = (op >> 4) & 15, lo = op & 15;
        switch (op >> 12)
        {
            case 0x0:
                switch (lo)
                {
                    case 0x2: return m switch { 0 => KStcSr, 1 => KStcGbr, 2 => KStcVbr, _ => KIllegal };
                    case 0x3: return m switch { 0 => KBsrf, 2 => KBraf, _ => KIllegal };
                    case 0x4: return KMovBS0;
                    case 0x5: return KMovWS0;
                    case 0x6: return KMovLS0;
                    case 0x7: return KMulL;
                    case 0x8: return n != 0 ? KIllegal : m switch { 0 => KClrt, 1 => KSett, 2 => KClrmac, _ => KIllegal };
                    case 0x9: return m switch { 0 when n == 0 => KNop, 1 when n == 0 => KDiv0u, 2 => KMovt, _ => KIllegal };
                    case 0xA: return m switch { 0 => KStsMach, 1 => KStsMacl, 2 => KStsPr, _ => KIllegal };
                    case 0xB: return n != 0 ? KIllegal : m switch { 0 => KRts, 1 => KSleep, 2 => KRte, _ => KIllegal };
                    case 0xC: return KMovBL0;
                    case 0xD: return KMovWL0;
                    case 0xE: return KMovLL0;
                    case 0xF: return KMacL;
                    default: return KIllegal;
                }
            case 0x1: return KMovLS4;
            case 0x2:
                return lo switch
                {
                    0x0 => KMovBS, 0x1 => KMovWS, 0x2 => KMovLS, 0x4 => KMovBM, 0x5 => KMovWM, 0x6 => KMovLM, 0x7 => KDiv0s,
                    0x8 => KTst, 0x9 => KAnd, 0xA => KXor, 0xB => KOr, 0xC => KCmpStr, 0xD => KXtrct, 0xE => KMuluW, 0xF => KMulsW,
                    _ => KIllegal,
                };
            case 0x3:
                return lo switch
                {
                    0x0 => KCmpEq, 0x2 => KCmpHs, 0x3 => KCmpGe, 0x4 => KDiv1, 0x5 => KDmulu, 0x6 => KCmpHi, 0x7 => KCmpGt,
                    0x8 => KSub, 0xA => KSubc, 0xB => KSubv, 0xC => KAdd, 0xD => KDmuls, 0xE => KAddc, 0xF => KAddv,
                    _ => KIllegal,
                };
            case 0x4:
                switch (op & 0xFF)
                {
                    case 0x00: return KShll;
                    case 0x10: return KDt;
                    case 0x20: return KShal;
                    case 0x01: return KShlr;
                    case 0x11: return KCmpPz;
                    case 0x21: return KShar;
                    case 0x02: return KStsMachM;
                    case 0x12: return KStsMaclM;
                    case 0x22: return KStsPrM;
                    case 0x03: return KStcSrM;
                    case 0x13: return KStcGbrM;
                    case 0x23: return KStcVbrM;
                    case 0x04: return KRotl;
                    case 0x24: return KRotcl;
                    case 0x05: return KRotr;
                    case 0x15: return KCmpPl;
                    case 0x25: return KRotcr;
                    case 0x06: return KLdsMachP;
                    case 0x16: return KLdsMaclP;
                    case 0x26: return KLdsPrP;
                    case 0x07: return KLdcSrP;
                    case 0x17: return KLdcGbrP;
                    case 0x27: return KLdcVbrP;
                    case 0x08: return KShll2;
                    case 0x18: return KShll8;
                    case 0x28: return KShll16;
                    case 0x09: return KShlr2;
                    case 0x19: return KShlr8;
                    case 0x29: return KShlr16;
                    case 0x0A: return KLdsMach;
                    case 0x1A: return KLdsMacl;
                    case 0x2A: return KLdsPr;
                    case 0x0B: return KJsr;
                    case 0x1B: return KTas;
                    case 0x2B: return KJmp;
                    case 0x0E: return KLdcSr;
                    case 0x1E: return KLdcGbr;
                    case 0x2E: return KLdcVbr;
                }
                return lo == 0xF ? KMacW : KIllegal;
            case 0x5: return KMovLL4;
            case 0x6:
                return lo switch
                {
                    0x0 => KMovBL, 0x1 => KMovWL, 0x2 => KMovLL, 0x3 => KMov, 0x4 => KMovBP, 0x5 => KMovWP, 0x6 => KMovLP,
                    0x7 => KNot, 0x8 => KSwapB, 0x9 => KSwapW, 0xA => KNegc, 0xB => KNeg, 0xC => KExtuB, 0xD => KExtuW,
                    0xE => KExtsB, _ => KExtsW,
                };
            case 0x7: return KAddI;
            case 0x8:
                return n switch
                {
                    0x0 => KMovBS4, 0x1 => KMovWS4, 0x4 => KMovBL4, 0x5 => KMovWL4, 0x8 => KCmpIm, 0x9 => KBt, 0xB => KBf,
                    0xD => KBts, 0xF => KBfs, _ => KIllegal,
                };
            case 0x9: return KMovWPc;
            case 0xA: return KBra;
            case 0xB: return KBsr;
            case 0xC:
                return n switch
                {
                    0x0 => KMovBSG, 0x1 => KMovWSG, 0x2 => KMovLSG, 0x3 => KTrapa, 0x4 => KMovBLG, 0x5 => KMovWLG, 0x6 => KMovLLG,
                    0x7 => KMova, 0x8 => KTstI, 0x9 => KAndI, 0xA => KXorI, 0xB => KOrI, 0xC => KTstB, 0xD => KAndB, 0xE => KXorB,
                    _ => KOrB,
                };
            case 0xD: return KMovLPc;
            case 0xE: return KMovI;
            default: return KIllegal;
        }
    }

    /// <summary>The operation number of a code (tests: the table against the field-by-field reading).</summary>
    public static int OperationOf(ushort op) => OpTable[op];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    ushort FetchMapped(uint a)
    {
        ref FetchPage p = ref _fetchPages[(a & 0x1FFFFFFF) >> FetchPageShift];
        if (p.Memory is not { } mem) return _bus.Fetch16(a);
        Cycles += a >= 0x20000000 || (_ccr & 1) == 0 ? p.Through : p.Cached;
        int o = p.Offset + (int)(a & ((1u << FetchPageShift) - 1));
        return (ushort)(mem[o] << 8 | mem[o + 1]);
    }
}
