using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Ps1Core;

/// <summary>
/// The PlayStation's CPU, an LSI CW33300 (MIPS R3000A): 32 registers, HI / LO, the load delay slot (a loaded value reaches
/// its register after the next instruction; LWL / LWR merge with a load still in flight), the branch delay slot, the
/// system control coprocessor (COP0: SR, CAUSE, EPC, BadVaddr, the debug registers) with its exceptions and the interrupt
/// line, and the GTE as coprocessor 2 (<see cref="Gte"/>). The 4 KB instruction cache is kept as tags for timing (hits cost
/// one cycle, a miss fills the line from the missed word to its end); the data cache is the 1 KB scratchpad.
/// <para>A cached interpreter (docs/site/feasibility.md): each instruction word of RAM and BIOS is decoded once into an
/// operation number kept beside it (<see cref="_opRam"/>, <see cref="_opBios"/>), and a store to RAM clears its entry. The
/// interpreter then switches on one byte instead of decoding the opcode fields again.</para>
/// <para>Sources: psx-spx "CPU Specifications" (opcodes, load / branch delays, COP0, exceptions, interrupts vs GTE
/// commands) and "Memory Map" (segments, i-cache, scratchpad). docs/cleanroom/PS1.md.</para>
/// </summary>
public sealed partial class R3000A
{
    /// <summary>The general registers (R[0] reads 0).</summary>
    public readonly uint[] R = new uint[32];
    public uint Hi, Lo;
    /// <summary>The address of the next instruction to run, and of the one after it (a branch sets the second).</summary>
    public uint Pc, NextPc;
    /// <summary>The address of the instruction now running (exceptions and the debugger).</summary>
    public uint CurrentPc;

    // COP0
    public uint Sr, Cause, Epc, BadVaddr, Bpc, Bda, Bdam, Bpcm, Dcic, Tar;

    // the load in flight: its register (0 = none) and value, applied after the instruction that follows the load
    int _loadReg;
    uint _loadVal;
    int _newLoadReg;
    uint _newLoadVal;
    // this instruction is a branch / jump (the next one is its delay slot); this instruction is in a delay slot
    bool _branch, _delaySlot, _branchTaken;
    // the multiply / divide unit is busy until this cycle (MFHI / MFLO wait for it)
    long _mulDivReady;

    /// <summary>Instruction cache tags: physical address bits 12-31 and, in bits 0-3, which words of the line are valid.</summary>
    public readonly uint[] ICacheTag = new uint[256];

    /// <summary>The GTE (coprocessor 2).</summary>
    public Gte Gte { get; } = new();

    [NonState] readonly Psx _m;
    [NonState] readonly byte[] _ram, _bios, _scratch;
    // decoded operation per instruction word (0 = not decoded yet)
    [NonState] readonly byte[] _opRam = new byte[Psx.RamSize / 4];
    [NonState] readonly byte[] _opBios = new byte[Psx.BiosSize / 4];

    /// <summary>A hook called before every instruction while a debugger is attached (null otherwise: one test per instruction).</summary>
    [NonState] public Func<uint, bool>? BeforeInstruction;
    /// <summary>The processor debugger's hook (Playstation.Debug.cs): told of every instruction and, while it watches them, of
    /// every load and store (null otherwise).</summary>
    [NonState] public NesCore.Inspect.Cpu.CpuDebugHook? Debug;

    // KUSEG, KSEG0, KSEG1, KSEG2 masks by the top three address bits
    static readonly uint[] SegmentMask = [0x1FFFFFFF, 0x1FFFFFFF, 0x1FFFFFFF, 0x1FFFFFFF, 0x1FFFFFFF, 0x1FFFFFFF, 0xFFFFFFFF, 0xFFFFFFFF];

    internal R3000A(Psx m)
    {
        _m = m;
        _ram = m.Ram;
        _bios = m.Bios;
        _scratch = m.Scratch;
    }

    /// <summary>The physical address of a CPU address (KUSEG, KSEG0 and KSEG1 mirror the first 512 MB; KSEG2 is itself).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint Physical(uint a) => a & SegmentMask[a >> 29];

    /// <summary>Power-on: the reset vector, kernel mode with the boot exception vectors.</summary>
    public void Reset()
    {
        Array.Clear(R);
        Hi = Lo = 0;
        Pc = 0xBFC00000;
        NextPc = Pc + 4;
        CurrentPc = Pc;
        Sr = 0x00400000; // BEV
        Cause = Epc = BadVaddr = Bpc = Bda = Bdam = Bpcm = Dcic = Tar = 0;
        _loadReg = _newLoadReg = 0;
        _branch = _delaySlot = _branchTaken = false;
        _mulDivReady = 0;
        Array.Clear(ICacheTag);
        Gte.Reset();
        InvalidateDecode();
    }

    /// <summary>Continues at <paramref name="pc"/> with no load or branch in flight (starting a program in place of the shell).</summary>
    public void Jump(uint pc)
    {
        Pc = pc;
        NextPc = pc + 4;
        CurrentPc = pc;
        _loadReg = _newLoadReg = 0;
        _branch = _delaySlot = _branchTaken = false;
    }

    /// <summary>Forgets every decoded instruction (after a state load or a BIOS change).</summary>
    public void InvalidateDecode()
    {
        Array.Clear(_opRam);
        Array.Clear(_opBios);
    }

    /// <summary>A RAM word changed (a DMA transfer, a debugger poke): its decoded operation is dropped.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal void RamWritten(uint ramOffset) => _opRam[(ramOffset & (Psx.RamSize - 1)) >> 2] = 0;

    /// <summary>A block of RAM changed (DMA): the decoded operations of its words are dropped.</summary>
    internal void RamWritten(uint ramOffset, int bytes)
    {
        uint w = (ramOffset & (Psx.RamSize - 1)) >> 2;
        int n = (bytes + 3) >> 2;
        if (w + n <= _opRam.Length) Array.Clear(_opRam, (int)w, n);
        else for (int i = 0; i < n; i++) _opRam[(w + i) & (_opRam.Length - 1)] = 0;
    }

    /// <summary>The interrupt line (I_STAT AND I_MASK not zero) as CAUSE bit 10.</summary>
    internal void SetInterruptLine(bool on)
    {
        if (on) Cause |= 0x400;
        else Cause &= ~0x400u;
    }

    // ------------------------------------------------------------------ exceptions

    /// <summary>Exception codes (CAUSE bits 2-6).</summary>
    public const int ExcInt = 0, ExcAdEL = 4, ExcAdES = 5, ExcIbe = 6, ExcDbe = 7, ExcSys = 8, ExcBp = 9, ExcRi = 10, ExcCpU = 11, ExcOv = 12;

    /// <summary>Takes an exception for the instruction at <see cref="CurrentPc"/>: the mode bits are pushed, CAUSE gets the
    /// code (and BD when the instruction was in a delay slot, EPC then pointing at the branch), and the CPU continues at the
    /// general vector (80000080h, or BFC00180h with BEV).</summary>
    void Exception(int code, int coprocessor = 0)
    {
        Sr = (Sr & ~0x3Fu) | ((Sr << 2) & 0x3F);
        Cause = (Cause & ~0xF000007Cu) | (uint)(code << 2) | (uint)(coprocessor << 28);
        if (_delaySlot)
        {
            Epc = CurrentPc - 4;
            Cause |= 0x80000000;
            if (_branchTaken) { Cause |= 0x40000000; Tar = Pc; }
        }
        else Epc = CurrentPc;
        Pc = (Sr & 0x00400000) != 0 ? 0xBFC00180 : 0x80000080;
        NextPc = Pc + 4;
        _branch = false;
        _m.ExceptionTaken(code);
    }

    // ------------------------------------------------------------------ memory

    /// <summary>Reads a word for the CPU (RAM, scratchpad and BIOS directly, the rest through the bus), with its wait states.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint Load32(uint a)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(a, 0, false, 32 / 8); // the debugger's read breakpoints (the value is not read twice)
        uint p = Physical(a);
        if (p < 0x00800000) { _m.Cycles += 4; return BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan((int)(p & 0x1FFFFC))); }
        if ((p & 0xFFFFFC00) == 0x1F800000 && a < 0xA0000000) return BinaryPrimitives.ReadUInt32LittleEndian(_scratch.AsSpan((int)(p & 0x3FC)));
        return _m.Read32(p);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint Load16(uint a)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(a, 0, false, 16 / 8); // the debugger's read breakpoints (the value is not read twice)
        uint p = Physical(a);
        if (p < 0x00800000) { _m.Cycles += 4; return BinaryPrimitives.ReadUInt16LittleEndian(_ram.AsSpan((int)(p & 0x1FFFFE))); }
        if ((p & 0xFFFFFC00) == 0x1F800000 && a < 0xA0000000) return BinaryPrimitives.ReadUInt16LittleEndian(_scratch.AsSpan((int)(p & 0x3FE)));
        return _m.Read16(p);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint Load8(uint a)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(a, 0, false, 8 / 8); // the debugger's read breakpoints (the value is not read twice)
        uint p = Physical(a);
        if (p < 0x00800000) { _m.Cycles += 4; return _ram[p & 0x1FFFFF]; }
        if ((p & 0xFFFFFC00) == 0x1F800000 && a < 0xA0000000) return _scratch[p & 0x3FF];
        return _m.Read8(p);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Store32(uint a, uint v)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(a, (int)v, true, 32 / 8);
        if ((Sr & 0x10000) != 0) { IsolatedStore(a); return; }
        uint p = Physical(a);
        if (p < 0x00800000)
        {
            uint o = p & 0x1FFFFC;
            BinaryPrimitives.WriteUInt32LittleEndian(_ram.AsSpan((int)o), v);
            _opRam[o >> 2] = 0;
            return;
        }
        if ((p & 0xFFFFFC00) == 0x1F800000 && a < 0xA0000000) { BinaryPrimitives.WriteUInt32LittleEndian(_scratch.AsSpan((int)(p & 0x3FC)), v); return; }
        _m.Write32(p, v);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Store16(uint a, uint v)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(a, (int)v, true, 16 / 8);
        if ((Sr & 0x10000) != 0) { IsolatedStore(a); return; }
        uint p = Physical(a);
        if (p < 0x00800000)
        {
            uint o = p & 0x1FFFFE;
            BinaryPrimitives.WriteUInt16LittleEndian(_ram.AsSpan((int)o), (ushort)v);
            _opRam[o >> 2] = 0;
            return;
        }
        if ((p & 0xFFFFFC00) == 0x1F800000 && a < 0xA0000000) { BinaryPrimitives.WriteUInt16LittleEndian(_scratch.AsSpan((int)(p & 0x3FE)), (ushort)v); return; }
        _m.Write16(p, v); // the whole register goes on the bus: 32-bit I/O registers take it (psx-spx, 8/16-bit writes)
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Store8(uint a, uint v)
    {
        if (Debug is { WatchesAccess: true } dbg) dbg.Access(a, (int)v, true, 8 / 8);
        if ((Sr & 0x10000) != 0) { IsolatedStore(a); return; }
        uint p = Physical(a);
        if (p < 0x00800000)
        {
            uint o = p & 0x1FFFFF;
            _ram[o] = (byte)v;
            _opRam[o >> 2] = 0;
            return;
        }
        if ((p & 0xFFFFFC00) == 0x1F800000 && a < 0xA0000000) { _scratch[p & 0x3FF] = (byte)v; return; }
        _m.Write8(p, v);
    }

    /// <summary>A store with the cache isolated (SR bit 16) reaches the instruction cache, not memory: the kernel flushes the
    /// cache this way, so the line's valid bits are cleared.</summary>
    void IsolatedStore(uint a) => ICacheTag[(a >> 4) & 0xFF] &= ~0xFu;

    /// <summary>Fetches the instruction at <paramref name="pc"/> with its timing and returns its decoded operation.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    int Fetch(uint pc, out uint instr)
    {
        uint p = Physical(pc);
        if (p < 0x00800000)
        {
            uint o = p & 0x1FFFFC;
            instr = BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan((int)o));
            if (pc < 0xA0000000 && (_m.CacheControl & 0x800) != 0) ICacheAccess(pc, p);
            else _m.Cycles += 5;
            int k = _opRam[o >> 2];
            if (k == 0) _opRam[o >> 2] = (byte)(k = Decode(instr));
            return k;
        }
        if ((p & 0xFFF80000) == 0x1FC00000)
        {
            uint o = p & 0x7FFFC;
            instr = BinaryPrimitives.ReadUInt32LittleEndian(_bios.AsSpan((int)o));
            if (pc < 0xA0000000 && (_m.CacheControl & 0x800) != 0) ICacheAccess(pc, p);
            else _m.Cycles += 22; // the 8-bit ROM: four reads at the boot delay setting
            int k = _opBios[o >> 2];
            if (k == 0) _opBios[o >> 2] = (byte)(k = Decode(instr));
            return k;
        }
        instr = _m.Read32(p); // expansion ROM or a bus error area: decoded each time
        _m.Cycles += 1;
        return Decode(instr);
    }

    /// <summary>Instruction cache timing: one cycle on a hit; a miss fills the line from the missed word to its end.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void ICacheAccess(uint pc, uint phys)
    {
        int line = (int)((pc >> 4) & 0xFF);
        int word = (int)((pc >> 2) & 3);
        uint tag = ICacheTag[line];
        uint want = phys & 0xFFFFF000;
        if ((tag & 0xFFFFF000) == want && (tag & (1u << word)) != 0) { _m.Cycles += 1; return; }
        uint valid = (tag & 0xFFFFF000) == want ? tag & 0xF : 0;
        valid |= (0xFu << word) & 0xF;
        ICacheTag[line] = want | valid;
        bool bios = (phys & 0xFFF80000) == 0x1FC00000;
        _m.Cycles += (bios ? 22 : 4) + (4 - word) * (bios ? 6 : 1);
    }

    // ------------------------------------------------------------------ registers

    /// <summary>Writes a register as an instruction's result: a load in flight to the same register is cancelled.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Set(int r, uint v)
    {
        R[r] = v;
        if (_loadReg == r) _loadReg = 0;
    }

    /// <summary>Starts a load: <paramref name="v"/> reaches <paramref name="r"/> after the next instruction.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Delay(int r, uint v)
    {
        _newLoadReg = r;
        _newLoadVal = v;
    }

    /// <summary>The value an LWL / LWR merges into: a load still in flight to the same register counts.</summary>
    uint MergeBase(int rt) => _loadReg == rt && rt != 0 ? _loadVal : R[rt];

    /// <summary>Runs instructions until the clock reaches <paramref name="until"/> (or the bus asks to stop).</summary>
    public void Run(long until)
    {
        var m = _m;
        while (m.Cycles < until && !m.StopCpu) Step();
    }

    /// <summary>A read of COP0 register <paramref name="reg"/> (MFC0).</summary>
    uint ReadCop0(int reg, out bool ok)
    {
        ok = true;
        switch (reg)
        {
            case 3: return Bpc;
            case 5: return Bda;
            case 6: return Tar;
            case 7: return Dcic;
            case 8: return BadVaddr;
            case 9: return Bdam;
            case 11: return Bpcm;
            case 12: return Sr;
            case 13: return Cause;
            case 14: return Epc;
            case 15: return 0x00000002;
            case >= 16: return 0; // garbage on the hardware (psx-spx): reads give zero here
            default: ok = false; return 0;
        }
    }

    void WriteCop0(int reg, uint v)
    {
        switch (reg)
        {
            case 3: Bpc = v; break;
            case 5: Bda = v; break;
            case 7: Dcic = v; break;
            case 9: Bdam = v; break;
            case 11: Bpcm = v; break;
            case 12: Sr = v; break;
            case 13: Cause = (Cause & ~0x300u) | (v & 0x300); break; // the software interrupt bits
        }
    }
}
