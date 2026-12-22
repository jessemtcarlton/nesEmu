namespace X86Core;

// Segment registers, their descriptor caches and descriptor-table access.
public sealed partial class Cpu386
{
    /// <summary>Segment selectors ES, CS, SS, DS, FS, GS.</summary>
    public readonly ushort[] Sel = new ushort[6];
    /// <summary>Descriptor cache: base address.</summary>
    public readonly uint[] SegBase = new uint[6];
    /// <summary>Descriptor cache: limit in bytes (granularity applied).</summary>
    public readonly uint[] SegLimit = new uint[6];
    /// <summary>Descriptor cache: the access byte in bits 0-7 and the AVL / D / G bits in 12-15 (descriptor bits 40-55);
    /// 0 for an unusable (null) segment.</summary>
    public readonly uint[] SegAttr = new uint[6];
    /// <summary>Lowest and highest valid offsets (expand-down segments start above the limit).</summary>
    readonly uint[] _segLo = new uint[6], _segHi = new uint[6];
    /// <summary>Bit 0 readable, bit 1 writable (for data accesses).</summary>
    readonly byte[] _segRights = new byte[6];

    /// <summary>Global and interrupt descriptor table registers.</summary>
    public uint GdtBase, IdtBase;
    /// <summary>Table limits.</summary>
    public uint GdtLimit, IdtLimit;
    /// <summary>The local descriptor table register (selector and cache).</summary>
    public ushort LdtSel;
    /// <summary>LDT cache.</summary>
    public uint LdtBase, LdtLimit;
    /// <summary>The task register (selector and cache; <see cref="TrType"/> is the descriptor type: 1 / 3 16-bit TSS, 9 / 11 32-bit).</summary>
    public ushort TrSel;
    /// <summary>TSS cache.</summary>
    public uint TrBase, TrLimit, TrType;

    /// <summary>Sets a segment as real mode (and virtual-8086 mode) load it: base = selector x 16. The limit and attributes are
    /// the ones given (64 KB, present, read / write, accessed after reset and in V86 mode).</summary>
    void SetSegReal(int s, ushort sel, uint segBase, uint limit)
    {
        Sel[s] = sel;
        SegBase[s] = segBase;
        SegLimit[s] = limit;
        SegAttr[s] = s == CS ? 0x9Bu : 0x93u;
        UpdateSeg(s);
    }

    /// <summary>A segment register load in real or virtual-8086 mode (MOV, POP, LDS, far transfers).</summary>
    void LoadSegReal(int s, ushort sel)
    {
        Sel[s] = sel;
        SegBase[s] = (uint)sel << 4;
        if (V86)
        {
            SegLimit[s] = 0xFFFF;
            SegAttr[s] = s == CS ? 0xFBu : 0xF3u;
        }
        UpdateSeg(s);
        if (s == CS) _winLen = 0;
    }

    /// <summary>Recomputes the checked offset range and rights of segment <paramref name="s"/> from its cache.</summary>
    void UpdateSeg(int s)
    {
        uint attr = SegAttr[s];
        uint limit = SegLimit[s];
        _segLo[s] = 0;
        _segHi[s] = limit;
        if (!Protected || V86)
        {
            _segRights[s] = 3;
        }
        else if ((attr & 0x80) == 0)
        {
            _segRights[s] = 0;
        }
        else if ((attr & 8) != 0)
        {
            _segRights[s] = (byte)((attr & 2) != 0 ? 1 : 0);
        }
        else
        {
            _segRights[s] = (byte)(1 | ((attr & 2) != 0 ? 2 : 0));
            if ((attr & 4) != 0)
            {
                _segLo[s] = limit + 1;
                _segHi[s] = (attr & 0x4000) != 0 ? 0xFFFFFFFF : 0xFFFF;
                if (limit == _segHi[s]) { _segLo[s] = 1; _segHi[s] = 0; }
            }
        }
        if (s == CS) _winLen = 0;
    }

    /// <summary>Recomputes every segment's checks (after a mode change or a state load).</summary>
    void UpdateAllSegs()
    {
        for (int s = 0; s < 6; s++) UpdateSeg(s);
        _winLen = 0;
    }

    // ------------------------------------------------------------- descriptors

    static uint DescBase(ulong d) => (uint)((d >> 16) & 0xFFFFFF) | (uint)((d >> 56) & 0xFF) << 24;

    static uint DescLimit(ulong d)
    {
        uint limit = (uint)(d & 0xFFFF) | (uint)((d >> 32) & 0xF0000);
        return (d & (1UL << 55)) != 0 ? limit << 12 | 0xFFF : limit;
    }

    static uint DescAttr(ulong d) => (uint)(d >> 40) & 0xF0FF;
    static int DescDpl(ulong d) => (int)(d >> 45) & 3;
    static bool DescPresent(ulong d) => (d & (1UL << 47)) != 0;
    /// <summary>Descriptor type with the S bit: 10h-1Fh code / data, 00h-0Fh system.</summary>
    static int DescType(ulong d) => (int)(d >> 40) & 0x1F;

    /// <summary>The linear address of the descriptor for <paramref name="sel"/>, or a #GP(selector) when it is outside its table
    /// (or <paramref name="vector"/> when given: #TS for task loads).</summary>
    uint DescAddr(ushort sel, int vector = 13)
    {
        uint index = (uint)sel & 0xFFF8;
        if ((sel & 4) != 0)
        {
            if ((LdtSel & 0xFFFC) == 0 || index + 7 > LdtLimit) throw Exc(vector, (uint)sel & 0xFFFC);
            return LdtBase + index;
        }
        if (index + 7 > GdtLimit) throw Exc(vector, (uint)sel & 0xFFFC);
        return GdtBase + index;
    }

    ulong ReadDesc(uint addr) => SysRead32(addr) | (ulong)SysRead32(addr + 4) << 32;

    /// <summary>Sets the accessed bit of a code / data descriptor in its table.</summary>
    void SetAccessed(uint addr, ulong d)
    {
        if ((d & (1UL << 40)) == 0) SysWrite8(addr + 5, (byte)((d >> 40) | 1));
    }

    void LoadSegDesc(int s, ushort sel, ulong d)
    {
        Sel[s] = sel;
        SegBase[s] = DescBase(d);
        SegLimit[s] = DescLimit(d);
        SegAttr[s] = DescAttr(d) | 1;
        UpdateSeg(s);
    }

    void LoadNull(int s, ushort sel)
    {
        Sel[s] = sel;
        SegBase[s] = 0;
        SegLimit[s] = 0;
        SegAttr[s] = 0;
        UpdateSeg(s);
    }

    /// <summary>Loads a data segment register or SS (MOV, POP, LDS...) with the protected-mode checks.</summary>
    void LoadSeg(int s, ushort sel)
    {
        if (!Protected || V86)
        {
            LoadSegReal(s, sel);
            return;
        }
        uint err = (uint)sel & 0xFFFC;
        if (s == SS)
        {
            if (err == 0) throw Gp(0);
            uint addr = DescAddr(sel);
            ulong d = ReadDesc(addr);
            int type = DescType(d);
            if ((sel & 3) != Cpl || DescDpl(d) != Cpl || (type & 0x1A) != 0x12) throw Gp(err);
            if (!DescPresent(d)) throw Exc(12, err);
            SetAccessed(addr, d);
            LoadSegDesc(SS, sel, d);
            return;
        }
        if (err == 0)
        {
            LoadNull(s, sel);
            return;
        }
        {
            uint addr = DescAddr(sel);
            ulong d = ReadDesc(addr);
            int type = DescType(d);
            if ((type & 0x10) == 0 || (type & 0x0A) == 0x08) throw Gp(err);
            bool conforming = (type & 0x0C) == 0x0C;
            if (!conforming && Math.Max(Cpl, sel & 3) > DescDpl(d)) throw Gp(err);
            if (!DescPresent(d)) throw Exc(11, err);
            SetAccessed(addr, d);
            LoadSegDesc(s, sel, d);
        }
    }

    /// <summary>After a return to an outer level: data segment registers the new level may not use become null.</summary>
    void ValidateDataSegs()
    {
        foreach (int s in DataSegs)
        {
            uint attr = SegAttr[s];
            if ((attr & 0x80) == 0) continue;
            bool conformingCode = (attr & 0x1C) == 0x1C;
            int dpl = (int)(attr >> 5) & 3;
            if (!conformingCode && dpl < Cpl) LoadNull(s, 0);
        }
    }

    static readonly int[] DataSegs = [ES, DS, FS, GS];

    /// <summary>Loads CS from a code descriptor, at privilege <paramref name="cpl"/> (the selector's RPL becomes it).</summary>
    void LoadCs(ushort sel, ulong d, int cpl)
    {
        Sel[CS] = (ushort)((sel & 0xFFFC) | cpl);
        SegBase[CS] = DescBase(d);
        SegLimit[CS] = DescLimit(d);
        SegAttr[CS] = DescAttr(d) | 1;
        if (Cpl != cpl) DropFetchWindow();
        Cpl = cpl;
        UpdateSeg(CS);
    }

    /// <summary>The TLB keeps user and supervisor rights per page, so a privilege change needs nothing; the fetch window was made
    /// under the old level's rights and is dropped.</summary>
    void DropFetchWindow() => _winLen = 0;

    /// <summary>The D bit of the code segment: 32-bit operands and addresses by default.</summary>
    bool Code32 => (SegAttr[CS] & 0x4000) != 0;
}
