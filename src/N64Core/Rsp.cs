using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace N64Core;

/// <summary>
/// The RSP: a 32-bit MIPS scalar unit without multiply, divide or exceptions, running from its 4 KB IMEM on data in its 4 KB
/// DMEM, the SP registers (DMA between RDRAM and SP memory in rows with a skip, the status bits and signals, the semaphore),
/// the DP command registers through COP0, and the vector unit as COP2 (<c>Rsp.Vector.cs</c>). It runs the game's own
/// microcode (graphics and audio): nothing is replaced by a high-level version. It is stepped in slices of RSP time between
/// the CPU's (2 RSP cycles to 3 CPU cycles), one instruction a cycle.
/// <para>A decode cache like the CPU's: each IMEM word's operation is decoded once and kept beside it; a write to IMEM (a
/// store, a DMA) drops it.</para>
/// <para>Sources: n64brew "Reality Signal Processor", "RSP CPU Core", "SP registers". docs/cleanroom/N64.md.</para>
/// </summary>
public sealed partial class Rsp
{
    /// <summary>DMEM (0-FFFh) and IMEM (1000h-1FFFh), big-endian.</summary>
    public readonly byte[] Mem = new byte[0x2000];
    /// <summary>The scalar registers (R[0] reads 0).</summary>
    public readonly uint[] R = new uint[32];
    /// <summary>The next instruction (IMEM offset, 12 bits) and the one after it.</summary>
    public uint Pc, NextPc;
    public uint CurrentPc;

    // SP registers
    public uint MemAddr, DramAddr, RdLen, WrLen, Status = 1, Semaphore;
    public const uint StHalt = 1, StBroke = 2, StSstep = 0x20, StIntBreak = 0x40;

    /// <summary>RSP instructions run since power on (the speed report).</summary>
    [NonState] public long Instructions;
    /// <summary>RSP cycles owed to the slice (the CPU-to-RSP ratio's remainder).</summary>
    public long Owed;

    [NonState] readonly N64 _m;
    [NonState] readonly byte[] _op = new byte[1024];
    /// <summary>The decode cache is used.</summary>
    [NonState] public bool DecodeCache = true;
    /// <summary>The processor debugger's hook (Nintendo64.Debug.cs), or null.</summary>
    [NonState] public NesCore.Inspect.Cpu.CpuDebugHook? Debug;

    /// <summary>CPU cycles between RSP slices while it runs.</summary>
    public const int SliceCpuCycles = 600;

    internal Rsp(N64 m) => _m = m;

    public void Reset()
    {
        Array.Clear(Mem);
        Array.Clear(R);
        Pc = 0; NextPc = 4; CurrentPc = 0;
        MemAddr = DramAddr = RdLen = WrLen = Semaphore = 0;
        Status = StHalt;
        Owed = 0;
        ResetVector();
        Array.Clear(_op);
    }

    internal void AfterStateLoad() => Array.Clear(_op);

    // ------------------------------------------------------------------ the CPU's view

    public uint ReadMem(uint p) => BinaryPrimitives.ReadUInt32BigEndian(Mem.AsSpan((int)(p & 0x1FFC)));

    public void WriteMem(uint p, uint v, uint mask)
    {
        int o = (int)(p & 0x1FFC);
        var span = Mem.AsSpan(o, 4);
        BinaryPrimitives.WriteUInt32BigEndian(span, (BinaryPrimitives.ReadUInt32BigEndian(span) & ~mask) | (v & mask));
        if (o >= 0x1000) _op[(o - 0x1000) >> 2] = 0;
    }

    internal void PokeMem(uint o, byte v)
    {
        Mem[o & 0x1FFF] = v;
        if ((o & 0x1000) != 0) _op[(o & 0xFFF) >> 2] = 0;
    }

    public uint ReadReg(uint p)
    {
        if (p >= 0x04080000) return (p & 0xF) == 0 ? Pc & 0xFFC : 0; // SP_PC (SP_IBIST at 4h)
        return Reg((int)((p >> 2) & 7));
    }

    public void WriteReg(uint p, uint v)
    {
        if (p >= 0x04080000)
        {
            if ((p & 0xF) == 0)
            {
                Pc = v & 0xFFC;
                NextPc = Pc + 4;
                _m.Trace?.Invoke($"SP_PC = {v:X8} (status {Status:X4})");
            }
            return;
        }
        SetReg((int)((p >> 2) & 7), v);
    }

    /// <summary>SP register <paramref name="r"/> (0-7), as the CPU and the RSP's COP0 read it.</summary>
    uint Reg(int r)
    {
        switch (r)
        {
            case 0: return MemAddr;
            case 1: return DramAddr;
            case 2: return RdLen;
            case 3: return WrLen;
            case 4: return Status;
            case 5: return 0; // DMA full: transfers end at once here
            case 6: return 0; // DMA busy
            default:
                {
                    uint s = Semaphore;
                    Semaphore = 1;
                    return s;
                }
        }
    }

    void SetReg(int r, uint v)
    {
        switch (r)
        {
            case 0: MemAddr = v & 0x1FF8; break;
            case 1: DramAddr = v & 0xFFFFF8; break;
            case 2: RdLen = v; Dma(true, v); break;
            case 3: WrLen = v; Dma(false, v); break;
            case 4: WriteStatus(v); break;
            case 7: Semaphore = 0; break;
        }
    }

    void WriteStatus(uint v)
    {
        _m.Trace?.Invoke($"SP_STATUS <- {v:X8} (was {Status:X4}, PC {Pc:X3})");
        bool wasHalted = (Status & StHalt) != 0;
        if ((v & 0x1) != 0) Status &= ~StHalt;
        if ((v & 0x2) != 0) Status |= StHalt;
        if ((v & 0x4) != 0) Status &= ~StBroke;
        if ((v & 0x8) != 0) _m.ClearIrq(N64.IntrSp);
        if ((v & 0x10) != 0) _m.Irq(N64.IntrSp);
        if ((v & 0x20) != 0) Status &= ~StSstep;
        if ((v & 0x40) != 0) Status |= StSstep;
        if ((v & 0x80) != 0) Status &= ~StIntBreak;
        if ((v & 0x100) != 0) Status |= StIntBreak;
        for (int i = 0; i < 8; i++)
        {
            if ((v & (0x200u << (i * 2))) != 0) Status &= ~(0x80u << i);
            if ((v & (0x400u << (i * 2))) != 0) Status |= 0x80u << i;
        }
        if (wasHalted && (Status & StHalt) == 0)
        {
            NextPc = (Pc + 4) & 0xFFC;
            _m.Schedule(N64.EvRsp, _m.Cycles + 1);
        }
    }

    /// <summary>A DMA between RDRAM and SP memory: (length + 1) bytes (rounded up to 8) per row, (count + 1) rows, RDRAM
    /// skipping <c>skip</c> bytes between rows; SP memory wraps within its 4 KB bank. It ends at once.</summary>
    void Dma(bool toSp, uint v)
    {
        int len = (int)((v & 0xFFF) | 7) + 1, count = (int)((v >> 12) & 0xFF) + 1, skip = (int)(v >> 20) & 0xFFF;
        uint mem = MemAddr & 0x1FF8, bank = mem & 0x1000, dram = DramAddr & 0xFFFFF8;
        if (_m.Trace != null)
        {
            uint sum = 0;
            for (int i = 0; i < len * count && i < 0x2000; i++) sum += (dram + (uint)i) < _m.RdramSize ? _m.Rdram[dram + (uint)i] : 0u;
            _m.Trace($"SP DMA {(toSp ? "RDRAM->SP" : "SP->RDRAM")} mem {mem:X4} dram {dram:X6} len {len} count {count} skip {skip} (RDRAM byte sum {sum:X})");
        }
        var ram = _m.Rdram;
        bool imem = bank != 0;
        _m.Fence.BeforeRange(dram, (long)count * (len + skip), write: !toSp);
        for (int row = 0; row < count; row++)
        {
            for (int i = 0; i < len; i++)
            {
                uint sp = bank | ((mem + (uint)i) & 0xFFF);
                uint d = (dram + (uint)i) & (N64.RdramMax - 1);
                if (toSp) Mem[sp] = d < _m.RdramSize ? ram[d] : (byte)0;
                else if (d < _m.RdramSize) ram[d] = Mem[sp];
            }
            if (!toSp) _m.RdramWritten(dram, len);
            mem = bank | ((mem + (uint)len) & 0xFFF);
            dram += (uint)(len + skip);
        }
        if (toSp && imem) Array.Clear(_op);
        MemAddr = mem;
        DramAddr = dram & 0xFFFFF8;
        // the length registers read back FF8h in the length field after a transfer, the count and skip kept
        uint after = (v & 0xFFF00000) | 0xFF8;
        if (toSp) RdLen = after; else WrLen = after;
    }

    internal static void DmaEvent() { }

    // ------------------------------------------------------------------ running

    /// <summary>A slice of RSP time: the RSP runs the RSP cycles the CPU's time gave it.</summary>
    internal void SliceEvent()
    {
        if ((Status & StHalt) != 0) return;
        long t0 = global::System.Diagnostics.Stopwatch.GetTimestamp();
        Owed += SliceCpuCycles * 2 / 3;
        if (Debug == null && DecodeCache) RunSlice();
        while (Owed > 0 && (Status & StHalt) == 0)
        {
            Step();
            Owed--;
        }
        if ((Status & StHalt) == 0) _m.Schedule(N64.EvRsp, _m.EventTime + SliceCpuCycles);
        else Owed = 0;
        Ticks += global::System.Diagnostics.Stopwatch.GetTimestamp() - t0;
    }

    /// <summary>The slice's instructions without the debugger: <see cref="Step"/> with the counters kept in locals (nothing
    /// an instruction runs reads or changes <see cref="Owed"/> or <see cref="Instructions"/>).</summary>
    void RunSlice()
    {
        long owed = Owed, n = 0;
        var ops = _op;
        var mem = Mem;
        while (owed > 0 && (Status & StHalt) == 0)
        {
            uint pc = Pc & 0xFFC;
            CurrentPc = pc;
            int i = (int)(pc >> 2);
            uint instr = BinaryPrimitives.ReadUInt32BigEndian(mem.AsSpan(0x1000 + (int)pc));
            int k = ops[i];
            if (k == 0) ops[i] = (byte)(k = Decode(instr));
            Pc = NextPc & 0xFFC;
            NextPc = (Pc + 4) & 0xFFC;
            Execute(k, instr);
            R[0] = 0;
            if ((Status & StSstep) != 0 && (Status & StHalt) == 0) Status |= StHalt; // single step: one instruction, then halt
            owed--;
            n++;
        }
        Owed = owed;
        Instructions += n;
    }

    /// <summary>The time spent running RSP code, in Stopwatch ticks (the speed report).</summary>
    [NonState] public long Ticks;

    /// <summary>Runs RSP instructions until it halts or <paramref name="max"/> have run (tests).</summary>
    public int RunUntilHalt(int max)
    {
        int n = 0;
        while ((Status & StHalt) == 0 && n < max) { Step(); n++; }
        return n;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    uint Fetch(uint pc, out int op)
    {
        uint instr = BinaryPrimitives.ReadUInt32BigEndian(Mem.AsSpan(0x1000 + (int)(pc & 0xFFC)));
        if (!DecodeCache) { op = Decode(instr); return instr; }
        int k = _op[(pc & 0xFFC) >> 2];
        if (k == 0) _op[(pc & 0xFFC) >> 2] = (byte)(k = Decode(instr));
        op = k;
        return instr;
    }

    /// <summary>Runs one instruction.</summary>
    public void Step()
    {
        uint pc = Pc & 0xFFC;
        CurrentPc = pc;
        Debug?.Exec(0x1000 | pc); // the processor debugger (IMEM addresses as the RSP's 1000h-1FFFh): may stop here until it resumes
        uint instr = Fetch(pc, out int op);
        Pc = NextPc & 0xFFC;
        NextPc = (Pc + 4) & 0xFFC;
        Instructions++;
        Execute(op, instr);
        R[0] = 0;
        if ((Status & StSstep) != 0 && (Status & StHalt) == 0) Status |= StHalt; // single step: one instruction, then halt
    }

    // decoded operations (as the CPU's: SPECIAL 1 + funct, REGIMM 65 + rt, primary 97 + op; 255 reserved)
    const int Sp = 1, Ri = 65, Pr = 97, OpReserved = 255;
    const int OpSll = Sp + 0, OpSrl = Sp + 2, OpSra = Sp + 3, OpSllv = Sp + 4, OpSrlv = Sp + 6, OpSrav = Sp + 7, OpJr = Sp + 8,
        OpJalr = Sp + 9, OpBreak = Sp + 13, OpAdd = Sp + 32, OpAddu = Sp + 33, OpSub = Sp + 34, OpSubu = Sp + 35, OpAnd = Sp + 36,
        OpOr = Sp + 37, OpXor = Sp + 38, OpNor = Sp + 39, OpSlt = Sp + 42, OpSltu = Sp + 43;
    const int OpBltz = Ri + 0, OpBgez = Ri + 1, OpBltzal = Ri + 16, OpBgezal = Ri + 17;
    const int OpJ = Pr + 2, OpJal = Pr + 3, OpBeq = Pr + 4, OpBne = Pr + 5, OpBlez = Pr + 6, OpBgtz = Pr + 7, OpAddi = Pr + 8,
        OpAddiu = Pr + 9, OpSlti = Pr + 10, OpSltiu = Pr + 11, OpAndi = Pr + 12, OpOri = Pr + 13, OpXori = Pr + 14, OpLui = Pr + 15,
        OpCop0 = Pr + 16, OpCop2 = Pr + 18, OpLb = Pr + 32, OpLh = Pr + 33, OpLw = Pr + 35, OpLbu = Pr + 36, OpLhu = Pr + 37,
        OpLwu = Pr + 39, OpSb = Pr + 40, OpSh = Pr + 41, OpSw = Pr + 43, OpLwc2 = Pr + 50, OpSwc2 = Pr + 58;

    static readonly byte[] SpecialOps = Table(64, Sp, [0, 2, 3, 4, 6, 7, 8, 9, 13, 32, 33, 34, 35, 36, 37, 38, 39, 42, 43]);
    static readonly byte[] RegimmOps = Table(32, Ri, [0, 1, 16, 17]);
    static readonly byte[] PrimaryOps = Table(64, Pr, [2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 18, 32, 33, 35, 36, 37, 39, 40, 41, 43, 50, 58]);

    static byte[] Table(int n, int bias, int[] valid)
    {
        var t = new byte[n];
        Array.Fill(t, (byte)OpReserved);
        foreach (int v in valid) t[v] = (byte)(bias + v);
        return t;
    }

    static int Decode(uint instr)
    {
        uint op = instr >> 26;
        return op switch
        {
            0 => SpecialOps[instr & 0x3F],
            1 => RegimmOps[(instr >> 16) & 0x1F],
            _ => PrimaryOps[op],
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Branch(bool taken, uint instr)
    {
        if (taken) NextPc = (Pc + ((uint)(short)instr << 2)) & 0xFFC;
    }

    // DMEM access: any alignment, the address wraps within the 4 KB
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    byte D(uint a) => Mem[a & 0xFFF];

    void Execute(int k, uint instr)
    {
        var r = R;
        int rs = (int)(instr >> 21) & 31, rt = (int)(instr >> 16) & 31, rd = (int)(instr >> 11) & 31, sa = (int)(instr >> 6) & 31;
        uint imm = (uint)(short)instr;
        switch (k)
        {
            case OpSll: r[rd] = r[rt] << sa; break;
            case OpSrl: r[rd] = r[rt] >> sa; break;
            case OpSra: r[rd] = (uint)((int)r[rt] >> sa); break;
            case OpSllv: r[rd] = r[rt] << (int)(r[rs] & 31); break;
            case OpSrlv: r[rd] = r[rt] >> (int)(r[rs] & 31); break;
            case OpSrav: r[rd] = (uint)((int)r[rt] >> (int)(r[rs] & 31)); break;
            case OpJr: NextPc = r[rs] & 0xFFC; break;
            case OpJalr: { uint t = r[rs]; r[rd] = (Pc + 4) & 0xFFC; NextPc = t & 0xFFC; break; }
            case OpBreak:
                Status |= StHalt | StBroke;
                if ((Status & StIntBreak) != 0) _m.Irq(N64.IntrSp);
                break;
            case OpAdd: case OpAddu: r[rd] = r[rs] + r[rt]; break; // no overflow exception on the RSP
            case OpSub: case OpSubu: r[rd] = r[rs] - r[rt]; break;
            case OpAnd: r[rd] = r[rs] & r[rt]; break;
            case OpOr: r[rd] = r[rs] | r[rt]; break;
            case OpXor: r[rd] = r[rs] ^ r[rt]; break;
            case OpNor: r[rd] = ~(r[rs] | r[rt]); break;
            case OpSlt: r[rd] = (int)r[rs] < (int)r[rt] ? 1u : 0; break;
            case OpSltu: r[rd] = r[rs] < r[rt] ? 1u : 0; break;
            case OpBltz: Branch((int)r[rs] < 0, instr); break;
            case OpBgez: Branch((int)r[rs] >= 0, instr); break;
            case OpBltzal: { bool t = (int)r[rs] < 0; r[31] = (Pc + 4) & 0xFFC; Branch(t, instr); break; }
            case OpBgezal: { bool t = (int)r[rs] >= 0; r[31] = (Pc + 4) & 0xFFC; Branch(t, instr); break; }
            case OpJ: NextPc = (instr << 2) & 0xFFC; break;
            case OpJal: r[31] = (Pc + 4) & 0xFFC; NextPc = (instr << 2) & 0xFFC; break;
            case OpBeq: Branch(r[rs] == r[rt], instr); break;
            case OpBne: Branch(r[rs] != r[rt], instr); break;
            case OpBlez: Branch((int)r[rs] <= 0, instr); break;
            case OpBgtz: Branch((int)r[rs] > 0, instr); break;
            case OpAddi: case OpAddiu: r[rt] = r[rs] + imm; break;
            case OpSlti: r[rt] = (int)r[rs] < (int)imm ? 1u : 0; break;
            case OpSltiu: r[rt] = r[rs] < imm ? 1u : 0; break;
            case OpAndi: r[rt] = r[rs] & (instr & 0xFFFF); break;
            case OpOri: r[rt] = r[rs] | (instr & 0xFFFF); break;
            case OpXori: r[rt] = r[rs] ^ (instr & 0xFFFF); break;
            case OpLui: r[rt] = instr << 16; break;
            case OpCop0:
                {
                    uint fmt = (instr >> 21) & 31;
                    if (fmt == 0) r[rt] = rd < 8 ? Reg(rd) : _m.Rdp.ReadReg(0x04100000u + (uint)(rd - 8) * 4);
                    else if (fmt == 4)
                    {
                        if (rd < 8) SetReg(rd, r[rt]);
                        else _m.Rdp.WriteReg(0x04100000u + (uint)(rd - 8) * 4, r[rt]);
                    }
                    break;
                }
            case OpCop2: Cop2(instr); break;
            case OpLb: { uint a = r[rs] + imm; r[rt] = (uint)(sbyte)D(a); break; }
            case OpLbu: { uint a = r[rs] + imm; r[rt] = D(a); break; }
            case OpLh: { uint a = r[rs] + imm; r[rt] = (uint)(short)(D(a) << 8 | D(a + 1)); break; }
            case OpLhu: { uint a = r[rs] + imm; r[rt] = (uint)(D(a) << 8 | D(a + 1)); break; }
            case OpLw: case OpLwu: { uint a = r[rs] + imm; r[rt] = (uint)(D(a) << 24 | D(a + 1) << 16 | D(a + 2) << 8 | D(a + 3)); break; }
            case OpSb: Mem[(r[rs] + imm) & 0xFFF] = (byte)r[rt]; break;
            case OpSh: { uint a = r[rs] + imm, v = r[rt]; Mem[a & 0xFFF] = (byte)(v >> 8); Mem[(a + 1) & 0xFFF] = (byte)v; break; }
            case OpSw:
                {
                    uint a = r[rs] + imm, v = r[rt];
                    Mem[a & 0xFFF] = (byte)(v >> 24); Mem[(a + 1) & 0xFFF] = (byte)(v >> 16);
                    Mem[(a + 2) & 0xFFF] = (byte)(v >> 8); Mem[(a + 3) & 0xFFF] = (byte)v;
                    break;
                }
            case OpLwc2: VectorLoad(instr); break;
            case OpSwc2: VectorStore(instr); break;
            default: break; // a reserved instruction does nothing on the RSP (unverified)
        }
    }
}
