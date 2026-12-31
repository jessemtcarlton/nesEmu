using System.Runtime.CompilerServices;
using NesCore;

namespace M68kCore;

// The cached interpreter (docs/site/feasibility.md). Every 16-bit opcode is decoded once, at start-up, into the opcode map
// (M68k.Decode.cs): the decode is keyed by the opcode word itself, so it can never be stale. What is left per instruction is the
// fetch through the bus, an interface call and the console's address decoding for every opcode and extension word. The code
// page map removes it: for each 2 KB page the bus says once whether fetches there are plain reads of an array (ROM, work RAM),
// and the CPU then reads that array itself, with the same 4 clocks a fetch costs on the bus. Pages the bus does not hand over
// (I/O, memory with wait states or side effects, a page a debug hook watches) keep going through it. Writes need no
// invalidation (the CPU reads the live array); the bus calls InvalidateCode when what a page maps to changes. The map is not
// saved in states: Attach (called after every load) and Reset forget it.
public sealed partial class M68k
{
    /// <summary>The code page size: 2 KB pages (address bits 11-23).</summary>
    public const int CodePageBits = 11;
    const int CodePageCount = 1 << (24 - CodePageBits);
    const uint CodePageMask = (1u << CodePageBits) - 1;

    /// <summary>The bus's code pages (null: every fetch goes through the bus).</summary>
    [NonState] IM68kCodePages? _codePages;
    /// <summary>The array behind each page the bus handed over (null: not asked yet, or fetched through the bus).</summary>
    [NonState] readonly byte[]?[] _codeMem = new byte[]?[CodePageCount];
    /// <summary>The array index of each handed-over page's first byte.</summary>
    [NonState] readonly int[] _codeOff = new int[CodePageCount];
    /// <summary>The bus was asked about the page (and said no when <see cref="_codeMem"/> is null).</summary>
    [NonState] readonly bool[] _codeAsked = new bool[CodePageCount];
    [NonState] bool _codeMapOn = true;

    /// <summary>Fetches from the bus's plain pages are read directly (true, the default); false runs the plain interpreter, every
    /// fetch through <see cref="IM68kBus.Read16"/>. A hidden test switch: both give the same results, the equivalence check
    /// (NesTest dcachetest) runs them side by side.</summary>
    public bool CodePageMap
    {
        get => _codeMapOn;
        set { _codeMapOn = value; InvalidateCode(); }
    }

    /// <summary>Forgets every code page: what the bus maps changed (a bank switch, a state load, a debug hook added).</summary>
    public void InvalidateCode()
    {
        Array.Clear(_codeMem);
        Array.Clear(_codeAsked);
    }

    /// <summary>Forgets the code pages from <paramref name="start"/> to <paramref name="end"/> (24-bit addresses, both
    /// included).</summary>
    public void InvalidateCode(uint start, uint end)
    {
        int first = (int)((start & 0xFFFFFF) >> CodePageBits), last = (int)((end & 0xFFFFFF) >> CodePageBits);
        if (last < first) return;
        Array.Clear(_codeMem, first, last - first + 1);
        Array.Clear(_codeAsked, first, last - first + 1);
    }

    /// <summary>An instruction word: an address error at an odd address, then 4 clocks, then the word from the page's array or
    /// the bus.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    ushort ReadProgram(uint a)
    {
        if ((a & 1) != 0) Odd(a, true, true);
        Cycles += 4;
        int page = (int)((a & 0xFFFFFF) >> CodePageBits);
        if (_codeMem[page] is { } m)
        {
            int o = _codeOff[page] + (int)(a & CodePageMask);
            return (ushort)(m[o] << 8 | m[o + 1]);
        }
        return ReadProgramSlow(a, page);
    }

    /// <summary>A fetch from a page not handed over: asks the bus about the page the first time, then reads.</summary>
    ushort ReadProgramSlow(uint a, int page)
    {
        if (!_codeAsked[page] && _codeMapOn && _codePages != null)
        {
            _codeAsked[page] = true;
            if (_codePages.CodePage(page, out int off) is { } m && off >= 0 && (long)off + (1 << CodePageBits) <= m.Length)
            {
                _codeMem[page] = m;
                _codeOff[page] = off;
                int o = off + (int)(a & CodePageMask);
                return (ushort)(m[o] << 8 | m[o + 1]);
            }
        }
        return _bus.Read16(a & 0xFFFFFF);
    }
}
