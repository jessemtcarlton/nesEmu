using System.Buffers.Binary;
using NesCore;

namespace X86Core;

// Physical memory map, paging with a TLB, segment checks, the stack and instruction fetch.
public sealed partial class Cpu386
{
    /// <summary>One 4 KB physical page mapped straight to an array.</summary>
    struct PageMap
    {
        public byte[]? Mem;
        public int Offset;
        public bool Writable;
    }

    /// <summary>Physical pages by address bits 31-22, then 21-12; null where the bus decodes the address.</summary>
    [NonState] readonly PageMap[]?[] _dir = new PageMap[1024][];

    /// <summary>Paging is on (CR0.PG with PE).</summary>
    [NonState] bool _paging;
    [NonState] readonly uint[] _tlbTag = new uint[256];
    [NonState] readonly uint[] _tlbPhys = new uint[256];
    /// <summary>Per TLB entry: bit 0 user may read, bit 1 user may write, bit 2 the dirty bit is already set.</summary>
    [NonState] readonly byte[] _tlbFlags = new byte[256];

    /// <summary>The fetch window: bytes at EIP values [_winLo, _winLo + _winLen) are _win[eip + _winDelta].</summary>
    [NonState] byte[]? _win;
    [NonState] uint _winLo, _winLen, _winDelta;

    /// <summary>Maps <paramref name="length"/> bytes of physical memory at <paramref name="start"/> (both multiples of 4 KB) to
    /// <paramref name="mem"/> from <paramref name="offset"/>; reads (and writes, when <paramref name="writable"/>) no longer go
    /// to the bus. A non-writable page sends writes to the bus (ROM, or memory whose writes have side effects).</summary>
    public void MapMemory(uint start, uint length, byte[] mem, int offset, bool writable)
    {
        ArgumentNullException.ThrowIfNull(mem);
        if ((start & 0xFFF) != 0 || (length & 0xFFF) != 0) throw new ArgumentException("Mappings are whole 4 KB pages");
        if ((long)offset + length > mem.Length) throw new ArgumentOutOfRangeException(nameof(length));
        for (uint p = 0; p < length; p += 0x1000)
        {
            uint a = start + p;
            var d = _dir[a >> 22] ??= new PageMap[1024];
            d[(a >> 12) & 1023] = new PageMap { Mem = mem, Offset = offset + (int)p, Writable = writable };
        }
        _winLen = 0;
    }

    /// <summary>Sends <paramref name="length"/> bytes at <paramref name="start"/> back to the bus.</summary>
    public void UnmapMemory(uint start, uint length)
    {
        for (uint p = 0; p < length; p += 0x1000)
        {
            uint a = start + p;
            var d = _dir[a >> 22];
            if (d != null) d[(a >> 12) & 1023] = default;
        }
        _winLen = 0;
    }

    /// <summary>Empties the TLB and the fetch window (CR3 load, CR0 change, task switch, state load).</summary>
    public void FlushTlb()
    {
        Array.Clear(_tlbTag);
        _paging = (Cr0 & (CrPG | CrPE)) == (CrPG | CrPE);
        _winLen = 0;
    }

    // ------------------------------------------------------------- physical

    // Lua hooks (NesCore.Scripting) and the debugger (Cpu386.Debug.cs) see the physical reads and writes, page-table walks included
    const System.Runtime.CompilerServices.MethodImplOptions Inline = System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining;

    /// <summary>Physical byte read (memory map or bus).</summary>
    [System.Runtime.CompilerServices.MethodImpl(Inline)]
    public byte PhysRead8(uint a) { byte v = PhysRead8Raw(a); Watch(a, v, false, 1); return Script is { Access: true } s ? (byte)s.Read(a, v, 1) : v; }

    /// <summary>Physical word read inside one page.</summary>
    [System.Runtime.CompilerServices.MethodImpl(Inline)]
    public ushort PhysRead16(uint a) { ushort v = PhysRead16Raw(a); Watch(a, v, false, 2); return Script is { Access: true } s ? (ushort)s.Read(a, v, 2) : v; }

    /// <summary>Physical doubleword read inside one page.</summary>
    [System.Runtime.CompilerServices.MethodImpl(Inline)]
    public uint PhysRead32(uint a) { uint v = PhysRead32Raw(a); Watch(a, (int)v, false, 4); return Script is { Access: true } s ? (uint)s.Read(a, (int)v, 4) : v; }

    byte PhysRead8Raw(uint a)
    {
        var d = _dir[a >> 22];
        if (d != null)
        {
            ref var p = ref d[(a >> 12) & 1023];
            if (p.Mem != null) return p.Mem[p.Offset + (int)(a & 0xFFF)];
        }
        return _bus.Read8(a);
    }

    ushort PhysRead16Raw(uint a)
    {
        var d = _dir[a >> 22];
        if (d != null)
        {
            ref var p = ref d[(a >> 12) & 1023];
            if (p.Mem != null) return BinaryPrimitives.ReadUInt16LittleEndian(p.Mem.AsSpan(p.Offset + (int)(a & 0xFFF)));
        }
        return _bus.Read16(a);
    }

    uint PhysRead32Raw(uint a)
    {
        var d = _dir[a >> 22];
        if (d != null)
        {
            ref var p = ref d[(a >> 12) & 1023];
            if (p.Mem != null) return BinaryPrimitives.ReadUInt32LittleEndian(p.Mem.AsSpan(p.Offset + (int)(a & 0xFFF)));
        }
        return _bus.Read32(a);
    }

    /// <summary>Physical byte write.</summary>
    public void PhysWrite8(uint a, byte v)
    {
        Watch(a, v, true, 1);
        if (Script is { Access: true } s) s.Write(a, v, 1);
        var d = _dir[a >> 22];
        if (d != null)
        {
            ref var p = ref d[(a >> 12) & 1023];
            if (p.Writable) { p.Mem![p.Offset + (int)(a & 0xFFF)] = v; return; }
        }
        _bus.Write8(a, v);
    }

    /// <summary>Physical word write inside one page.</summary>
    public void PhysWrite16(uint a, ushort v)
    {
        Watch(a, v, true, 2);
        if (Script is { Access: true } s) s.Write(a, v, 2);
        var d = _dir[a >> 22];
        if (d != null)
        {
            ref var p = ref d[(a >> 12) & 1023];
            if (p.Writable) { BinaryPrimitives.WriteUInt16LittleEndian(p.Mem.AsSpan(p.Offset + (int)(a & 0xFFF)), v); return; }
        }
        _bus.Write16(a, v);
    }

    /// <summary>Physical doubleword write inside one page.</summary>
    public void PhysWrite32(uint a, uint v)
    {
        Watch(a, (int)v, true, 4);
        if (Script is { Access: true } s) s.Write(a, (int)v, 4);
        var d = _dir[a >> 22];
        if (d != null)
        {
            ref var p = ref d[(a >> 12) & 1023];
            if (p.Writable) { BinaryPrimitives.WriteUInt32LittleEndian(p.Mem.AsSpan(p.Offset + (int)(a & 0xFFF)), v); return; }
        }
        _bus.Write32(a, v);
    }

    // ------------------------------------------------------------- paging

    /// <summary>Linear to physical for an access by the current program (user when CPL is 3).</summary>
    uint Translate(uint lin, bool write) => _paging ? Translate(lin, write, Cpl == 3) : lin;

    uint Translate(uint lin, bool write, bool user)
    {
        if (!_paging) return lin;
        uint i = (lin >> 12) & 255;
        if (_tlbTag[i] == ((lin & 0xFFFFF000) | 1))
        {
            int f = _tlbFlags[i];
            bool ok = (!user || (f & 1) != 0) && (!write || (f & 4) != 0 && (!user || (f & 2) != 0));
            if (ok) return _tlbPhys[i] | (lin & 0xFFF);
        }
        return Walk(lin, write, user);
    }

    uint Walk(uint lin, bool write, bool user)
    {
        uint pdeAddr = (Cr3 & 0xFFFFF000) | ((lin >> 20) & 0xFFC);
        uint pde = PhysRead32(pdeAddr);
        if ((pde & 1) == 0) throw PageFault(lin, 0, write, user);
        uint pteAddr = (pde & 0xFFFFF000) | ((lin >> 10) & 0xFFC);
        uint pte = PhysRead32(pteAddr);
        if ((pte & 1) == 0) throw PageFault(lin, 0, write, user);
        bool userOk = (pde & pte & 4) != 0;
        bool writeOk = (pde & pte & 2) != 0;
        if (user && (!userOk || write && !writeOk)) throw PageFault(lin, 1, write, user);
        if ((pde & 0x20) == 0) PhysWrite32(pdeAddr, pde | 0x20);
        uint newPte = pte | 0x20 | (write ? 0x40u : 0);
        if (newPte != pte) PhysWrite32(pteAddr, newPte);
        uint i = (lin >> 12) & 255;
        _tlbTag[i] = (lin & 0xFFFFF000) | 1;
        _tlbPhys[i] = pte & 0xFFFFF000;
        _tlbFlags[i] = (byte)((userOk ? 1 : 0) | (userOk && writeOk ? 2 : 0) | ((newPte & 0x40) != 0 ? 4 : 0));
        return (pte & 0xFFFFF000) | (lin & 0xFFF);
    }

    CpuFault PageFault(uint lin, uint present, bool write, bool user)
    {
        Cr2 = lin;
        return Exc(14, present | (write ? 2u : 0) | (user ? 4u : 0));
    }

    // ------------------------------------------------------------- linear

    /// <summary>Linear byte read by the running program (paging with its CPL).</summary>
    public byte LinRead8(uint lin) => PhysRead8(Translate(lin, false));

    /// <summary>Linear word read.</summary>
    public ushort LinRead16(uint lin)
    {
        if ((lin & 0xFFF) > 0xFFE) return (ushort)(LinRead8(lin) | LinRead8(lin + 1) << 8);
        return PhysRead16(Translate(lin, false));
    }

    /// <summary>Linear doubleword read.</summary>
    public uint LinRead32(uint lin)
    {
        if ((lin & 0xFFF) > 0xFFC) return LinRead16(lin) | (uint)LinRead16(lin + 2) << 16;
        return PhysRead32(Translate(lin, false));
    }

    /// <summary>Linear byte write.</summary>
    public void LinWrite8(uint lin, byte v) => PhysWrite8(Translate(lin, true), v);

    /// <summary>Linear word write; a write across a page checks both pages first.</summary>
    public void LinWrite16(uint lin, ushort v)
    {
        if ((lin & 0xFFF) > 0xFFE)
        {
            uint a = Translate(lin, true), b = Translate(lin + 1, true);
            PhysWrite8(a, (byte)v); PhysWrite8(b, (byte)(v >> 8));
            return;
        }
        PhysWrite16(Translate(lin, true), v);
    }

    /// <summary>Linear doubleword write; a write across a page checks both pages first.</summary>
    public void LinWrite32(uint lin, uint v)
    {
        if ((lin & 0xFFF) > 0xFFC)
        {
            Translate(lin, true); Translate(lin + 3, true);
            for (int k = 0; k < 4; k++) PhysWrite8(Translate(lin + (uint)k, true), (byte)(v >> (8 * k)));
            return;
        }
        PhysWrite32(Translate(lin, true), v);
    }

    // system accesses (descriptor tables, TSS, IDT) are supervisor accesses whatever the CPL
    byte SysRead8(uint lin) => PhysRead8(Translate(lin, false, false));
    ushort SysRead16(uint lin) => (lin & 0xFFF) > 0xFFE ? (ushort)(SysRead8(lin) | SysRead8(lin + 1) << 8) : PhysRead16(Translate(lin, false, false));
    uint SysRead32(uint lin) => (lin & 0xFFF) > 0xFFC ? SysRead16(lin) | (uint)SysRead16(lin + 2) << 16 : PhysRead32(Translate(lin, false, false));
    void SysWrite8(uint lin, byte v) => PhysWrite8(Translate(lin, true, false), v);
    void SysWrite16(uint lin, ushort v)
    {
        if ((lin & 0xFFF) > 0xFFE) { SysWrite8(lin, (byte)v); SysWrite8(lin + 1, (byte)(v >> 8)); return; }
        PhysWrite16(Translate(lin, true, false), v);
    }
    void SysWrite32(uint lin, uint v)
    {
        if ((lin & 0xFFF) > 0xFFC) { SysWrite16(lin, (ushort)v); SysWrite16(lin + 2, (ushort)(v >> 16)); return; }
        PhysWrite32(Translate(lin, true, false), v);
    }

    // ------------------------------------------------------------- segmented

    /// <summary>The linear address of an access of <paramref name="size"/> bytes at <paramref name="off"/> in segment
    /// <paramref name="seg"/>, after the limit and type checks (#GP(0), or #SS(0) for the stack segment).</summary>
    uint Lin(int seg, uint off, uint size, bool write)
    {
        uint hi = _segHi[seg];
        if ((_segRights[seg] & (write ? 2 : 1)) == 0 || off < _segLo[seg] || off > hi || hi - off < size - 1)
            throw seg == SS ? Exc(12, 0) : Gp(0);
        return SegBase[seg] + off;
    }

    byte Read8(int seg, uint off) => LinRead8(Lin(seg, off, 1, false));
    ushort Read16(int seg, uint off) => LinRead16(Lin(seg, off, 2, false));
    uint Read32(int seg, uint off) => LinRead32(Lin(seg, off, 4, false));
    void Write8(int seg, uint off, uint v) => LinWrite8(Lin(seg, off, 1, true), (byte)v);
    void Write16(int seg, uint off, uint v) => LinWrite16(Lin(seg, off, 2, true), (ushort)v);
    void Write32(int seg, uint off, uint v) => LinWrite32(Lin(seg, off, 4, true), v);

    uint ReadSz(int seg, uint off, int sz) => sz == 8 ? Read8(seg, off) : sz == 16 ? Read16(seg, off) : Read32(seg, off);

    void WriteSz(int seg, uint off, int sz, uint v)
    {
        if (sz == 8) Write8(seg, off, v);
        else if (sz == 16) Write16(seg, off, v);
        else Write32(seg, off, v);
    }

    /// <summary>Checks that a write of <paramref name="size"/> bytes would succeed (segment and page), for instructions that must
    /// not change anything before a later write faults.</summary>
    void CheckWrite(int seg, uint off, uint size)
    {
        uint lin = Lin(seg, off, size, true);
        Translate(lin, true);
        if (((lin + size - 1) & 0xFFF) < (lin & 0xFFF)) Translate(lin + size - 1, true);
    }

    // ------------------------------------------------------------- stack

    /// <summary>The stack is 32-bit (SS's B bit).</summary>
    bool Stack32 => (SegAttr[SS] & 0x4000) != 0;

    uint Sp => Stack32 ? Regs[ESP] : Regs[ESP] & 0xFFFF;

    void SetSp(uint v)
    {
        if (Stack32) Regs[ESP] = v;
        else Regs[ESP] = (Regs[ESP] & 0xFFFF0000) | (v & 0xFFFF);
    }

    void Push16(uint v)
    {
        uint sp = Sp - 2;
        if (!Stack32) sp &= 0xFFFF;
        Write16(SS, sp, v);
        SetSp(sp);
    }

    void Push32(uint v)
    {
        uint sp = Sp - 4;
        if (!Stack32) sp &= 0xFFFF;
        Write32(SS, sp, v);
        SetSp(sp);
    }

    void PushV(uint v)
    {
        if (_o32) Push32(v); else Push16(v);
    }

    ushort Pop16()
    {
        uint sp = Sp;
        ushort v = Read16(SS, sp);
        SetSp(sp + 2);
        return v;
    }

    uint Pop32()
    {
        uint sp = Sp;
        uint v = Read32(SS, sp);
        SetSp(sp + 4);
        return v;
    }

    uint PopV() => _o32 ? Pop32() : Pop16();

    /// <summary>Reads the stack at SP + <paramref name="delta"/> without popping.</summary>
    uint PeekSz(uint delta, bool dword)
    {
        uint sp = Sp + delta;
        if (!Stack32) sp &= 0xFFFF;
        return dword ? Read32(SS, sp) : Read16(SS, sp);
    }

    // ------------------------------------------------------------- instruction fetch

    byte Fetch8()
    {
        _comp++;
        uint e = Eip;
        if (e - _winLo < _winLen)
        {
            Eip = e + 1;
            return _win![(int)(e + _winDelta)];
        }
        return FetchSlow();
    }

    byte FetchSlow()
    {
        uint e = Eip;
        if (e < _segLo[CS] || e > _segHi[CS]) throw Gp(0);
        uint lin = SegBase[CS] + e;
        uint phys = Translate(lin, false);
        var d = _dir[phys >> 22];
        if (d != null)
        {
            ref var p = ref d[(phys >> 12) & 1023];
            if (p.Mem != null)
            {
                _win = p.Mem;
                _winLo = e;
                ulong inPage = 0x1000 - (lin & 0xFFF);
                ulong inLimit = (ulong)_segHi[CS] - e + 1;
                _winLen = (uint)Math.Min(inPage, inLimit);
                _winDelta = (uint)(p.Offset + (int)(phys & 0xFFF)) - e;
                Eip = e + 1;
                return p.Mem[p.Offset + (int)(phys & 0xFFF)];
            }
        }
        Eip = e + 1;
        return _bus.Read8(phys);
    }

    ushort Fetch16()
    {
        uint e = Eip;
        if (e - _winLo < _winLen - 1 && _winLen > 1)
        {
            _comp++;
            Eip = e + 2;
            return BinaryPrimitives.ReadUInt16LittleEndian(_win.AsSpan((int)(e + _winDelta)));
        }
        ushort v = (ushort)(Fetch8() | Fetch8() << 8);
        _comp--;
        return v;
    }

    uint Fetch32()
    {
        uint e = Eip;
        if (e - _winLo < _winLen - 3 && _winLen > 3)
        {
            _comp++;
            Eip = e + 4;
            return BinaryPrimitives.ReadUInt32LittleEndian(_win.AsSpan((int)(e + _winDelta)));
        }
        uint v = Fetch16() | (uint)Fetch16() << 16;
        _comp--;
        return v;
    }

    uint FetchImm(int sz) => sz == 8 ? Fetch8() : sz == 16 ? Fetch16() : Fetch32();
}
