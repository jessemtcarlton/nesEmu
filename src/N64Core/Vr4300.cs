using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The Nintendo 64's CPU, an NEC VR4300 (MIPS III): 32 general registers of 64 bits, HI / LO, the branch delay slot (and the
/// branch-likely forms that skip it when not taken), 32-bit operations whose results are sign-extended to 64 bits, the
/// system control coprocessor (COP0: Status, Cause, EPC, the TLB registers, Count / Compare, ErrorEPC) with its exceptions and
/// interrupts, the 32-entry joint TLB with page sizes 4 KB to 16 MB, and the FPU as coprocessor 1 (<c>Vr4300.Fpu.cs</c>).
/// Addresses are used in the 32-bit compatibility form the games run in (Status.KX/SX/UX clear); the caches are not
/// modelled (memory is always coherent), so CACHE is accepted and costs its cycle.
/// <para>A cached interpreter (docs/site/feasibility.md): each instruction word of RDRAM is decoded once into an operation
/// number kept beside it (<see cref="_opRam"/>); a store, a DMA into RDRAM or a debugger poke clears its entry. The
/// interpreter then switches on one byte instead of decoding the opcode fields again.</para>
/// <para>Sources: NEC VR4300 user's manual (instruction set, pipeline, exceptions, TLB, FPU); n64brew "VR4300", "COP0".
/// docs/cleanroom/N64.md.</para>
/// </summary>
public sealed partial class Vr4300
{
    /// <summary>The general registers (R[0] reads 0).</summary>
    public readonly ulong[] R = new ulong[32];
    public ulong Hi, Lo;
    /// <summary>The address of the next instruction to run and of the one after it (a branch sets the second); 32-bit
    /// virtual addresses (the registers hold them sign-extended).</summary>
    public uint Pc, NextPc;
    /// <summary>The address of the instruction now running (exceptions and the debugger).</summary>
    public uint CurrentPc;
    /// <summary>The load-linked bit (LL / SC).</summary>
    public bool LlBit;

    // COP0
    public uint Index, EntryLo0, EntryLo1, PageMask, Wired, Status, Cause, Config, LlAddr, WatchLo, WatchHi, TagLo, TagHi, ParityError, CacheError;
    public ulong Context, BadVAddr, EntryHi, Epc, XContext, ErrorEpc;
    public uint Compare;
    /// <summary>The cycle at which Count was 0 (Count advances every other CPU cycle).</summary>
    public long CountBase;
    /// <summary>The last value written to a COP0 register (reads of the unused ones return it, as the manual says).</summary>
    public ulong Cop0Latch;

    /// <summary>The TLB: per entry its page mask, EntryHi (VPN2, ASID; G in bit 12 here), EntryLo0 and EntryLo1.</summary>
    public readonly uint[] TlbMask = new uint[32];
    public readonly ulong[] TlbHi = new ulong[32];
    public readonly uint[] TlbLo0 = new uint[32], TlbLo1 = new uint[32];

    // this instruction is a branch (the next is its delay slot); this instruction is in a delay slot
    bool _branch, _delaySlot;

    [NonState] readonly N64 _m;
    [NonState] readonly byte[] _ram;
    /// <summary>The RDP worker's busy pages: a load waits for the RDP's writes to its page, a store for every use.</summary>
    [NonState] readonly RdpFence _fence;
    /// <summary>The decoded operation per RDRAM word (0 = not decoded yet).</summary>
    [NonState] readonly byte[] _opRam = new byte[N64.RdramMax / 4];
    /// <summary>The decode cache is used (off: every instruction is decoded again, for the speed comparison).</summary>
    [NonState] public bool DecodeCache = true;

    // the TLB's translations by 4 KB virtual page: physical page | 1 (valid) | 2 (writable); 0 = look up the TLB
    [NonState] readonly uint[] _tlbCache = new uint[1 << 20];
    [NonState] readonly int[] _tlbFilled = new int[4096];
    [NonState] int _tlbFilledCount;

    /// <summary>The processor debugger's hook: told of every instruction and, while it watches them, every load and store.</summary>
    [NonState] public NesCore.Inspect.Cpu.CpuDebugHook? Debug;

    internal Vr4300(N64 m)
    {
        _m = m;
        _ram = m.Rdram;
        _fence = m.Fence;
    }

    // ------------------------------------------------------------------ reset

    /// <summary>Cold reset: the reset vector, kernel mode with ERL and BEV set (the boot exception vectors).</summary>
    public void Reset()
    {
        Array.Clear(R);
        Hi = Lo = 0;
        Pc = 0xBFC00000;
        NextPc = Pc + 4;
        CurrentPc = Pc;
        LlBit = false;
        Index = EntryLo0 = EntryLo1 = PageMask = Wired = Cause = LlAddr = WatchLo = WatchHi = TagLo = TagHi = ParityError = CacheError = 0;
        Context = BadVAddr = EntryHi = Epc = XContext = ErrorEpc = Cop0Latch = 0;
        Status = 0x34000000 | StatusErl | StatusBev; // CU0, CU1 and FR as IPL1 leaves them (n64brew "IPL3")
        Config = 0x0006E463; // big-endian, KSEG0 cached (n64brew "IPL3": IPL1's value)
        Compare = 0;
        CountBase = _m.Cycles;
        Array.Clear(TlbMask); Array.Clear(TlbHi); Array.Clear(TlbLo0); Array.Clear(TlbLo1);
        for (int i = 0; i < 32; i++) TlbHi[i] = 0x80000000u + (uint)i * 0x2000u; // unmatchable (KSEG0), distinct
        _branch = _delaySlot = false;
        ResetFpu();
        InvalidateDecode();
        FlushTlbCache();
        UpdateIrq();
    }

    /// <summary>Continues at <paramref name="pc"/> with no branch in flight.</summary>
    public void Jump(uint pc)
    {
        Pc = pc;
        NextPc = pc + 4;
        CurrentPc = pc;
        _branch = _delaySlot = false;
    }

    /// <summary>Forgets every decoded instruction (after a state load).</summary>
    public void InvalidateDecode() => Array.Clear(_opRam);

    /// <summary>An RDRAM word changed (DMA, a debugger poke): its decoded operation is dropped.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RamWritten(uint offset) => _opRam[(offset & (N64.RdramMax - 1)) >> 2] = 0;

    /// <summary>A block of RDRAM changed (DMA): the decoded operations of its words are dropped.</summary>
    internal void RamWritten(uint offset, int bytes)
    {
        if (bytes <= 0) return;
        long first = (offset & (N64.RdramMax - 1)) >> 2, last = Math.Min(((long)(offset & (N64.RdramMax - 1)) + bytes + 3) >> 2, _opRam.Length);
        if (last > first) Array.Clear(_opRam, (int)first, (int)(last - first));
    }

    // ------------------------------------------------------------------ interrupts and the timer

    public const uint StatusIe = 1, StatusExl = 2, StatusErl = 4, StatusBev = 1u << 22, StatusFr = 1u << 26, StatusCu1 = 1u << 29;

    /// <summary>An interrupt is pending and enabled: checked before every instruction.</summary>
    [NonState] bool _irq;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void UpdateIrq() => _irq = (Status & 7) == 1 && (Status & Cause & 0xFF00) != 0;

    /// <summary>Sets or clears interrupt line <paramref name="ip"/> (2: the RCP through MI, 3: the cartridge, 4: pre-NMI, 7: the
    /// timer) in Cause.</summary>
    internal void SetIp(int ip, bool on)
    {
        if (on) Cause |= 1u << (8 + ip);
        else Cause &= ~(1u << (8 + ip));
        UpdateIrq();
    }

    /// <summary>The Count register now.</summary>
    public uint Count => (uint)((_m.Cycles - CountBase) >> 1);

    /// <summary>The cycle at which Count next equals Compare.</summary>
    internal long NextCompareCycle()
    {
        uint delta = Compare - Count;
        long at = CountBase + (((_m.Cycles - CountBase) >> 1) + (delta == 0 ? 1L << 32 : delta)) * 2;
        return at;
    }

    /// <summary>Count reached Compare: the timer interrupt (IP7) until Compare is written.</summary>
    internal void CompareReached() => SetIp(7, true);

    /// <summary>The Random register: counts down from 31 to Wired, once per instruction (computed from the clock).</summary>
    public uint Random
    {
        get
        {
            uint w = Wired & 31;
            if (w >= 31) return 31;
            uint span = 32 - w;
            return 31 - (uint)((ulong)(_m.Cycles - CountBase) % span);
        }
    }

    // ------------------------------------------------------------------ exceptions

    /// <summary>Exception codes (Cause bits 2-6).</summary>
    public const int ExcInt = 0, ExcMod = 1, ExcTlbl = 2, ExcTlbs = 3, ExcAdel = 4, ExcAdes = 5, ExcIbe = 6, ExcDbe = 7, ExcSys = 8,
        ExcBp = 9, ExcRi = 10, ExcCpu = 11, ExcOv = 12, ExcTr = 13, ExcFpe = 15, ExcWatch = 23;

    /// <summary>Takes an exception for the instruction at <see cref="CurrentPc"/>. EPC and Cause.BD are only set when EXL was
    /// clear; the TLB refill vector (offset 0) is used for a refill outside an exception, the general vector (180h) otherwise;
    /// BEV moves both to BFC00200h.</summary>
    internal void Exception(int code, int coprocessor = 0, bool refill = false)
    {
        bool exl = (Status & StatusExl) != 0;
        if (code != ExcInt) _m.Trace?.Invoke($"exception {code} at {CurrentPc:X8} (EXL {(exl ? 1 : 0)}, BadVAddr {(uint)BadVAddr:X8})");
        Cause = (Cause & ~0xB000007Cu) | (uint)(code << 2) | (uint)(coprocessor << 28);
        if (!exl)
        {
            if (_delaySlot)
            {
                Epc = SignExtend(CurrentPc - 4);
                Cause |= 0x80000000;
            }
            else Epc = SignExtend(CurrentPc);
        }
        Status |= StatusExl;
        uint vectorBase = (Status & StatusBev) != 0 ? 0xBFC00200u : 0x80000000u;
        Pc = vectorBase + (refill && !exl ? 0u : 0x180u);
        NextPc = Pc + 4;
        _branch = false;
        UpdateIrq();
        ExceptionCount++;
        ExceptionsByCode[code & 31]++;
        if (FirstFaultCode < 0 && code is ExcAdel or ExcAdes or ExcIbe or ExcDbe or ExcRi or ExcBp)
        {
            FirstFaultCode = code;
            FirstFaultPc = CurrentPc;
            FirstFaultAddress = (uint)BadVAddr;
        }
    }

    /// <summary>The first address error, bus error, reserved instruction or break since power on: its code (-1: none), the
    /// instruction's address and BadVAddr (the compatibility sweep's diagnosis).</summary>
    [NonState] public int FirstFaultCode = -1;
    /// <summary>See <see cref="FirstFaultCode"/>.</summary>
    [NonState] public uint FirstFaultPc, FirstFaultAddress;

    /// <summary>Exceptions taken since power on (the debugger and the boot check).</summary>
    [NonState] public long ExceptionCount;
    /// <summary>Exceptions taken since power on, by code (the compatibility sweep's reason: a reserved instruction or an address
    /// error is a game that has crashed into its fault handler).</summary>
    [NonState] public readonly long[] ExceptionsByCode = new long[32];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static ulong SignExtend(uint v) => (ulong)(long)(int)v;

    void AddressError(uint va, bool store)
    {
        BadVAddr = SignExtend(va);
        Context = (Context & ~0x7FFFF0UL) | ((va >> 13) << 4 & 0x7FFFF0);
        Exception(store ? ExcAdes : ExcAdel);
    }

    // ------------------------------------------------------------------ the TLB

    /// <summary>Drops every cached translation (a TLB write, an ASID change, a state load).</summary>
    internal void FlushTlbCache()
    {
        if (_tlbFilledCount > _tlbFilled.Length) Array.Clear(_tlbCache);
        else for (int i = 0; i < _tlbFilledCount; i++) _tlbCache[_tlbFilled[i]] = 0;
        _tlbFilledCount = 0;
        _fetchPage = 0xFFFFFFFF;
    }

    /// <summary>Translates a mapped address through the TLB (KUSEG, KSSEG, KSEG3). On a miss, an invalid entry or a write to
    /// a clean page the exception is taken and false returned.</summary>
    bool TlbTranslate(uint va, bool write, out uint pa)
    {
        uint cached = _tlbCache[va >> 12];
        if ((cached & (write ? 2u : 1u)) != 0) { pa = (cached & 0xFFFFF000) | (va & 0xFFF); return true; }
        uint asid = (uint)EntryHi & 0xFF;
        for (int i = 0; i < 32; i++)
        {
            uint mask = TlbMask[i] | 0x1FFF;
            ulong hi = TlbHi[i];
            if ((((uint)hi ^ va) & ~mask) != 0) continue;
            bool global = (hi & 0x1000) != 0;
            if (!global && ((uint)hi & 0xFF) != asid) continue;
            // the odd page when the address's bit above the page offset is set
            uint half = (mask + 1) >> 1;
            uint lo = (va & half) != 0 ? TlbLo1[i] : TlbLo0[i];
            if ((lo & 2) == 0) { TlbException(va, write, false); pa = 0; return false; }
            if (write && (lo & 4) == 0) { TlbException(va, write, false, modified: true); pa = 0; return false; }
            uint pfn = ((lo >> 6) & 0xFFFFF) << 12;
            uint offsetMask = half - 1;
            pa = (pfn & ~offsetMask) | (va & offsetMask);
            if (_tlbFilledCount < _tlbFilled.Length)
            {
                _tlbCache[va >> 12] = (pa & 0xFFFFF000) | 1 | ((lo & 4) != 0 ? 2u : 0u);
                _tlbFilled[_tlbFilledCount++] = (int)(va >> 12);
            }
            else _tlbFilledCount = _tlbFilled.Length + 1; // too many: the next flush clears the whole table
            return true;
        }
        TlbException(va, write, true);
        pa = 0;
        return false;
    }

    void TlbException(uint va, bool write, bool refill, bool modified = false)
    {
        BadVAddr = SignExtend(va);
        Context = (Context & ~0x7FFFF0UL) | (((ulong)(va >> 13) << 4) & 0x7FFFF0);
        XContext = (XContext & ~0x1FFFFFFF0UL) | (((ulong)(va >> 13) << 4) & 0x7FFFFFF0);
        EntryHi = (EntryHi & 0xFF) | SignExtend(va & 0xFFFFE000);
        Exception(modified ? ExcMod : write ? ExcTlbs : ExcTlbl, 0, refill);
    }

    /// <summary>Writes TLB entry <paramref name="i"/> from PageMask, EntryHi and EntryLo0/1 (G is the AND of both G bits).</summary>
    void TlbWrite(int i)
    {
        i &= 31;
        TlbMask[i] = PageMask & 0x01FFE000;
        bool g = (EntryLo0 & EntryLo1 & 1) != 0;
        TlbHi[i] = (EntryHi & ~0x1FFFUL & ~(ulong)TlbMask[i]) | (EntryHi & 0xFF) | (g ? 0x1000UL : 0);
        TlbLo0[i] = EntryLo0 & 0x03FFFFFE;
        TlbLo1[i] = EntryLo1 & 0x03FFFFFE;
        FlushTlbCache();
    }

    void TlbRead()
    {
        int i = (int)(Index & 31);
        PageMask = TlbMask[i];
        ulong hi = TlbHi[i];
        EntryHi = hi & ~0x1FFFUL | (hi & 0xFF);
        uint g = (hi & 0x1000) != 0 ? 1u : 0u;
        EntryLo0 = TlbLo0[i] | g;
        EntryLo1 = TlbLo1[i] | g;
    }

    void TlbProbe()
    {
        uint asid = (uint)EntryHi & 0xFF;
        Index = 0x80000000;
        for (int i = 0; i < 32; i++)
        {
            uint mask = TlbMask[i] | 0x1FFF;
            ulong hi = TlbHi[i];
            if ((((uint)hi ^ (uint)EntryHi) & ~mask) != 0) continue;
            if ((hi & 0x1000) == 0 && ((uint)hi & 0xFF) != asid) continue;
            Index = (uint)i;
            return;
        }
    }

    // ------------------------------------------------------------------ memory

    /// <summary>The physical address of a data access, or false (the exception taken) when it cannot be translated.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool Translate(uint va, bool write, out uint pa)
    {
        if ((va & 0xC0000000) == 0x80000000) { pa = va & 0x1FFFFFFF; return true; }
        return TlbTranslate(va, write, out pa);
    }

    bool Load8(uint va, out uint v)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(va, 0, false, 1);
        if (!Translate(va, false, out uint p)) { v = 0; return false; }
        if (p < N64.RdramMax)
        {
            if (p >= _m.RdramSize) { v = 0; return true; }
            _fence.BeforeRead(p);
            v = _ram[p];
            return true;
        }
        uint w = _m.Read32(p & ~3u);
        v = (w >> (int)((3 - (p & 3)) * 8)) & 0xFF;
        return true;
    }

    bool Load16(uint va, out uint v)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(va, 0, false, 2);
        if ((va & 1) != 0) { AddressError(va, false); v = 0; return false; }
        if (!Translate(va, false, out uint p)) { v = 0; return false; }
        if (p < N64.RdramMax)
        {
            if (p >= _m.RdramSize) { v = 0; return true; }
            _fence.BeforeRead(p);
            v = BinaryPrimitives.ReadUInt16BigEndian(_ram.AsSpan((int)p));
            return true;
        }
        uint w = _m.Read32(p & ~3u);
        v = (w >> (int)((2 - (p & 2)) * 8)) & 0xFFFF;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool Load32(uint va, out uint v)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(va, 0, false, 4);
        if ((va & 3) != 0) { AddressError(va, false); v = 0; return false; }
        if (!Translate(va, false, out uint p)) { v = 0; return false; }
        if (p < _m.RdramSize) { _fence.BeforeRead(p); v = BinaryPrimitives.ReadUInt32BigEndian(_ram.AsSpan((int)p)); return true; }
        v = _m.Read32(p);
        return true;
    }

    bool Load64(uint va, out ulong v)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(va, 0, false, 8);
        if ((va & 7) != 0) { AddressError(va, false); v = 0; return false; }
        if (!Translate(va, false, out uint p)) { v = 0; return false; }
        if (p < _m.RdramSize) { _fence.BeforeRead(p); v = BinaryPrimitives.ReadUInt64BigEndian(_ram.AsSpan((int)p)); return true; }
        v = (ulong)_m.Read32(p) << 32 | _m.Read32(p + 4);
        return true;
    }

    /// <summary>Stores the bytes of <paramref name="v"/> selected by <paramref name="mask"/> into the aligned word at
    /// <paramref name="va"/> (the word's lanes as the bus has them).</summary>
    bool StoreMasked(uint va, uint v, uint mask, int size)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(va, (int)v, true, size);
        if (!Translate(va, true, out uint p)) return false;
        p &= ~3u;
        if (p < N64.RdramMax)
        {
            if (p >= _m.RdramSize) return true;
            _fence.BeforeWrite(p);
            var span = _ram.AsSpan((int)p, 4);
            uint old = BinaryPrimitives.ReadUInt32BigEndian(span);
            BinaryPrimitives.WriteUInt32BigEndian(span, (old & ~mask) | (v & mask));
            _opRam[p >> 2] = 0;
            return true;
        }
        _m.Write32(p, v, mask);
        return true;
    }

    bool Store8(uint va, uint v)
    {
        int sh = (int)((3 - (va & 3)) * 8);
        return StoreMasked(va, (v & 0xFF) << sh, 0xFFu << sh, 1);
    }

    bool Store16(uint va, uint v)
    {
        if ((va & 1) != 0) { AddressError(va, true); return false; }
        int sh = (int)((2 - (va & 2)) * 8);
        return StoreMasked(va, (v & 0xFFFF) << sh, 0xFFFFu << sh, 2);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    bool Store32(uint va, uint v)
    {
        if ((va & 3) != 0) { AddressError(va, true); return false; }
        if (Debug == null && (va & 0xC0000000) == 0x80000000)
        {
            uint p = va & 0x1FFFFFFF;
            if (p < _m.RdramSize)
            {
                _fence.BeforeWrite(p);
                BinaryPrimitives.WriteUInt32BigEndian(_ram.AsSpan((int)p), v);
                _opRam[p >> 2] = 0;
                return true;
            }
        }
        return StoreMasked(va, v, 0xFFFFFFFF, 4);
    }

    bool Store64(uint va, ulong v)
    {
        if ((va & 7) != 0) { AddressError(va, true); return false; }
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(va, (int)v, true, 8);
        if (!Translate(va, true, out uint p)) return false;
        if (p < N64.RdramMax)
        {
            if (p >= _m.RdramSize) return true;
            _fence.BeforeWrite(p);
            BinaryPrimitives.WriteUInt64BigEndian(_ram.AsSpan((int)p), v);
            _opRam[p >> 2] = 0;
            _opRam[(p >> 2) + 1] = 0;
            return true;
        }
        _m.Write32(p, (uint)(v >> 32), 0xFFFFFFFF);
        _m.Write32(p + 4, (uint)v, 0xFFFFFFFF);
        return true;
    }

    // ------------------------------------------------------------------ instruction fetch

    // the last fetched page (virtual 4 KB page and its physical base) so that a run of instructions translates once
    [NonState] uint _fetchPage = 0xFFFFFFFF, _fetchBase;

    /// <summary>Fetches the instruction at <paramref name="pc"/> and returns its decoded operation, or -1 when the fetch took
    /// an exception.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    int Fetch(uint pc, out uint instr)
    {
        uint p;
        if ((pc & 0xFFFFF000) == _fetchPage) p = _fetchBase | (pc & 0xFFF);
        else
        {
            if ((pc & 0xC0000000) == 0x80000000) p = pc & 0x1FFFFFFF;
            else if (!TlbTranslate(pc, false, out p)) { instr = 0; return -1; }
            _fetchPage = pc & 0xFFFFF000;
            _fetchBase = p & 0xFFFFF000;
        }
        if (p < _m.RdramSize)
        {
            instr = BinaryPrimitives.ReadUInt32BigEndian(_ram.AsSpan((int)p));
            if (!DecodeCache) return Decode(instr);
            int k = _opRam[p >> 2];
            if (k == 0) _opRam[p >> 2] = (byte)(k = Decode(instr));
            return k;
        }
        instr = _m.Read32(p); // SP memory (IPL3), the cartridge: decoded each time
        _m.Cycles += 1;
        return Decode(instr);
    }

    /// <summary>Runs instructions until the clock reaches <paramref name="until"/> (or the bus asks to stop). An event an
    /// instruction schedules before then (a Compare write, an RSP start) runs at the end of the run, not at its own time:
    /// stopping at it instead made Ocarina of Time hang at its start (why is not known yet).</summary>
    public void Run(long until)
    {
        var m = _m;
        _until = until;
        while (m.Cycles < until && !m.StopCpu) Step();
        _until = 0;
    }

    // ------------------------------------------------------------------ COP0

    ulong ReadCop0(int reg) => reg switch
    {
        0 => Index,
        1 => Random,
        2 => EntryLo0,
        3 => EntryLo1,
        4 => Context,
        5 => PageMask,
        6 => Wired,
        8 => BadVAddr,
        9 => Count,
        10 => EntryHi,
        11 => Compare,
        12 => Status,
        13 => Cause,
        14 => Epc,
        15 => 0x00000B22, // PRId: VR4300, revision 2.2
        16 => Config,
        17 => LlAddr,
        18 => WatchLo,
        19 => WatchHi,
        20 => XContext,
        26 => ParityError,
        27 => CacheError,
        28 => TagLo,
        29 => TagHi,
        30 => ErrorEpc,
        _ => Cop0Latch,
    };

    void WriteCop0(int reg, ulong v)
    {
        Cop0Latch = v;
        uint w = (uint)v;
        switch (reg)
        {
            case 0: Index = (Index & 0x80000000) | (w & 0x3F); break;
            case 2: EntryLo0 = w & 0x3FFFFFFF; break;
            case 3: EntryLo1 = w & 0x3FFFFFFF; break;
            case 4: Context = (Context & 0x7FFFF0) | (v & ~0x7FFFFFUL); break;
            case 5: PageMask = w & 0x01FFE000; break;
            case 6: Wired = w & 0x3F; break;
            case 9: CountBase = _m.Cycles - (long)w * 2; _m.ScheduleCompare(); break;
            case 10:
                {
                    ulong old = EntryHi;
                    EntryHi = v & 0xC00000FFFFFFE0FFUL;
                    if ((old & 0xFF) != (EntryHi & 0xFF)) FlushTlbCache();
                    break;
                }
            case 11: Compare = w; SetIp(7, false); _m.ScheduleCompare(); break;
            case 12:
                {
                    bool frChanged = ((Status ^ w) & StatusFr) != 0;
                    Status = w & 0xFF57FFFF;
                    if (frChanged) FprModeChanged();
                    UpdateIrq();
                    break;
                }
            case 13: Cause = (Cause & ~0x300u) | (w & 0x300); UpdateIrq(); break;
            case 14: Epc = v; break;
            case 16: Config = (Config & ~0x0F00800Fu) | (w & 0x0F00800F); break;
            case 17: LlAddr = w; break;
            case 18: WatchLo = w & 0xFFFFFFFB; break;
            case 19: WatchHi = w & 0xF; break;
            case 20: XContext = (XContext & 0x1FFFFFFF0UL) | (v & ~0x1FFFFFFFFUL); break;
            case 26: ParityError = w & 0xFF; break;
            case 28: TagLo = w & 0x0FFFFFC0; break;
            case 29: TagHi = 0; break;
            case 30: ErrorEpc = v; break;
        }
    }
}
