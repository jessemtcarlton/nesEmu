using NesCore;

namespace AtariCore;

/// <summary>
/// The Jaguar's RISC processor, as the GPU in Tom and the DSP in Jerry (Atari's Jaguar Technical Reference Manual, revision 8,
/// "Graphics Processor Subsystem", "Instruction Set" and "Digital Sound Processor"; docs/cleanroom/JAGUAR.md): sixteen-bit
/// instructions (6-bit opcode, reg1 = source, reg2 = destination), two banks of 32 registers (IMASK forces bank 0, else
/// REGPAGE picks), Z / C / N flags, a delay slot after every jump, MOVEI's two immediate words low word first, a 16-bit
/// multiplier with an accumulator (40 bits on the DSP), a divide unit with a 16.16 mode, interrupts that push the address of the
/// last instruction on R31 and call the local RAM base + 16 x the number. The DSP replaces the GPU's unsigned saturations,
/// pixel pack and phrase loads with ADDQMOD / SUBQMOD (D_MOD), SAT16S / SAT32S and MIRROR.
/// </summary>
/// <remarks>
/// Instructions run one at a time; the pipeline's scoreboard is not modelled (results are ready at once, which is what the
/// manual's correct code sees). A taken jump runs the next instruction before the transfer, as the manual says. Time: one clock
/// per instruction, plus <see cref="ExternalCost"/> for an access outside the processor's own local bus.
/// </remarks>
public sealed partial class JaguarRisc
{
    [NonState] readonly Jaguar _bus;
    [NonState] readonly bool _dsp;
    [NonState] readonly uint _ramBase, _ramEnd, _regBase;
    [NonState] readonly int _irqCount;

    /// <summary>Both register banks: bank 0 in 0-31, bank 1 in 32-63.</summary>
    public readonly uint[] R = new uint[64];
    /// <summary>Local RAM, one 32-bit long per entry (GPU 4 KB at F03000h, DSP 8 KB at F1B000h).</summary>
    public readonly uint[] Ram;
    /// <summary>The address of the next instruction.</summary>
    public uint Pc;
    /// <summary>GPUGO / DSPGO.</summary>
    public bool Running;
    /// <summary>The ALU flags, 0 or 1 each.</summary>
    public uint Z, C, N;
    /// <summary>The interrupt mask (set on entry to a service routine, cleared by writing 0 to it).</summary>
    public bool Imask;
    /// <summary>REGPAGE: bank 1 is selected while IMASK is clear.</summary>
    public bool RegPage;
    /// <summary>Interrupt enables (bits 0-4, DSP 0-5) and request latches.</summary>
    public int IrqEnable, IrqLatch;
    /// <summary>G_HIDATA: the other half of a phrase load or store.</summary>
    public uint HiData;
    /// <summary>The divide unit's remainder (G_REMAIN) and the 16.16 mode (DIV_OFFSET).</summary>
    public uint Remain;
    public bool DivOffset;
    /// <summary>The multiply / accumulate result register (32 bits on the GPU, 40 on the DSP).</summary>
    public long Acc;
    /// <summary>G_MTXC / G_MTXA (matrix width and column order, matrix address) and the DSP's D_MOD.</summary>
    public uint MatrixControl, MatrixAddress, Modulo;
    /// <summary>The data organisation register (G_END / D_END), kept for reading back.</summary>
    public uint End;
    /// <summary>The processor's own clock, in system clocks.</summary>
    public long Clock;
    /// <summary>A GPU object stopped the Object Processor until the GPU writes OBF (Tom watches this).</summary>
    [NonState] public bool StopOnObf;
    /// <summary>Called with each instruction's address and opcode before it runs (tests' tracing; null normally).</summary>
    [NonState] public Action<uint, uint>? Trace;

    /// <summary>The extra clocks of a load or store outside the processor's local bus (an estimate of the bus latency).</summary>
    public const int ExternalCost = 6;

    int _bank; // 0 or 32: the bank instructions see

    /// <summary>The scoreboard (the manual's "Register Score-Boarding" and "Register Write-Back"): the register (0-63) the last
    /// instruction writes back, or -1; the last instruction set the flags; the divide unit's quotient register and the clock it is
    /// ready at.</summary>
    public int PendingReg = -1, DivReg = -1;
    public bool PendingFlags;
    public long DivReady;

    // what each instruction does with its operands, for the scoreboard: reads the source register (1), the destination (2),
    // writes the destination (4), sets the flags (8), reads the flags (16); the DSP's own instructions at 32, 42, 48 in DspUse
    const byte Rs = 1, Rd = 2, Wd = 4, Sf = 8, Uf = 16;
    static readonly byte[] GpuUse =
    [
        Rs | Rd | Wd | Sf, Rs | Rd | Wd | Sf | Uf, Rd | Wd | Sf, Rd | Wd, Rs | Rd | Wd | Sf, Rs | Rd | Wd | Sf | Uf, Rd | Wd | Sf, Rd | Wd, // 0-7
        Rd | Wd | Sf, Rs | Rd | Wd | Sf, Rs | Rd | Wd | Sf, Rs | Rd | Wd | Sf, Rd | Wd | Sf, Rd | Sf, Rd | Wd | Sf, Rd | Wd | Sf, // 8-15
        Rs | Rd | Wd | Sf, Rs | Rd | Wd | Sf, Rs | Rd | Sf, Wd, Rs | Rd, Rs | Rd, Rd | Wd | Sf, Rs | Rd | Wd | Sf, // 16-23 (DIV: see Divide)
        Rd | Wd | Sf, Rd | Wd | Sf, Rs | Rd | Wd | Sf, Rd | Wd | Sf, Rs | Rd | Wd | Sf, Rd | Wd | Sf, Rs | Rd | Sf, Rd | Sf, // 24-31
        Rd | Wd | Sf, Rd | Wd | Sf, Rs | Wd, Wd, Rs, Wd, Wd, Rs | Wd, // 32-39 (MOVETA writes the other bank; MOVEFA reads it)
        Rs | Wd, Rs | Wd, Rs | Wd, Wd, Wd, Rs | Rd, Rs | Rd, Rs | Rd, // 40-47
        Rs | Rd, Rd, Rd, Wd, Rs | Uf, Uf, Rs | Wd, Rs | Wd | Sf, // 48-55
        Rs | Wd | Sf, 0, Rs | Wd, Rs | Wd, Rs | Rd, Rs | Rd, Rd | Wd | Sf, Rd | Wd, // 56-63
    ];
    static readonly byte[] DspUse = MakeDspUse();

    static byte[] MakeDspUse()
    {
        var t = (byte[])GpuUse.Clone();
        t[32] = Rd | Wd | Sf; // SUBQMOD
        t[42] = Rd | Wd | Sf; // SAT32S
        t[48] = Rd | Wd | Sf; // MIRROR
        t[63] = Rd | Wd | Sf; // ADDQMOD
        return t;
    }

    /// <summary>The wait states the scoreboard holds an instruction for, and its own write-back noted: one tick when it reads the
    /// register the instruction before it computes (or the flags, for a conditional jump or ADDC / SUBC), else one tick when it
    /// reads two registers while the one before writes back a third (the register file has two ports); a read of a divide's
    /// quotient waits for the divide unit.</summary>
    void Scoreboard(uint op)
    {
        int opc = (int)(op >> 10), s = (int)(op >> 5) & 31, d = (int)op & 31;
        int u = (_dsp ? DspUse : GpuUse)[opc];
        int rs = opc == 37 ? (_bank ^ 32) + s : _bank + s, rd = _bank + d;
        int p = PendingReg;
        bool wait = false;
        if (p >= 0)
        {
            if ((u & Rs) != 0 && rs == p || (u & Rd) != 0 && rd == p) wait = true;
            else if ((u & (Rs | Rd)) == (Rs | Rd)) wait = true;
        }
        if ((u & Uf) != 0 && PendingFlags && (opc is not (52 or 53) || d != 0)) wait = true;
        if (wait) Clock++;
        if (DivReg >= 0 && Clock < DivReady && ((u & Rs) != 0 && rs == DivReg || (u & Rd) != 0 && rd == DivReg || opc == 21))
        {
            Clock = DivReady;
            DivReg = -1;
        }
        PendingReg = (u & Wd) == 0 ? -1 : opc == 36 ? (_bank ^ 32) + d : rd;
        PendingFlags = (u & Sf) != 0;
    }

    public JaguarRisc(Jaguar bus, bool dsp)
    {
        _bus = bus;
        _dsp = dsp;
        _ramBase = dsp ? 0xF1B000u : 0xF03000u;
        _ramEnd = dsp ? 0xF1D000u : 0xF04000u;
        _regBase = dsp ? 0xF1A100u : 0xF02100u;
        _irqCount = dsp ? 6 : 5;
        Ram = new uint[dsp ? 2048 : 1024];
    }

    /// <summary>The DSP (Jerry) rather than the GPU (Tom).</summary>
    public bool IsDsp => _dsp;

    /// <summary>Power on: registers cleared, stopped. The manual leaves R31 and the RAM undefined; BeamRacer clears them so a
    /// power-on is the same everywhere.</summary>
    public void PowerOn()
    {
        Array.Clear(R);
        Array.Clear(Ram);
        Pc = _ramBase;
        Running = false;
        Z = C = N = 0;
        Imask = RegPage = false;
        IrqEnable = IrqLatch = 0;
        HiData = Remain = 0;
        DivOffset = false;
        Acc = 0;
        MatrixControl = MatrixAddress = Modulo = End = 0;
        _bank = 0;
        StopOnObf = false;
        PendingReg = DivReg = -1;
        PendingFlags = false;
        DivReady = 0;
    }

    /// <summary>Rebuilds what is derived from saved fields (after a state load).</summary>
    public void AfterLoad() => UpdateBank();

    void UpdateBank() => _bank = !Imask && RegPage ? 32 : 0;

    // ---------------------------------------------------------------- the flags and control registers

    /// <summary>G_FLAGS / D_FLAGS as read.</summary>
    public uint Flags =>
        Z | C << 1 | N << 2 | (Imask ? 8u : 0) | (uint)(IrqEnable & 0x1F) << 4 | (RegPage ? 1u << 14 : 0)
        | (_dsp ? (uint)(IrqEnable >> 5 & 1) << 16 : 0);

    /// <summary>A write to G_FLAGS / D_FLAGS: flags, IMASK (only cleared by writing 0), the enables, latch clears, REGPAGE.</summary>
    public void WriteFlags(uint v)
    {
        Z = v & 1; C = v >> 1 & 1; N = v >> 2 & 1;
        if ((v & 8) == 0) Imask = false;
        int ena = (int)(v >> 4 & 0x1F), clr = (int)(v >> 9 & 0x1F);
        if (_dsp) { ena |= (int)(v >> 16 & 1) << 5; clr |= (int)(v >> 17 & 1) << 5; }
        IrqEnable = ena;
        IrqLatch &= ~clr;
        RegPage = (v & 0x4000) != 0;
        UpdateBank();
    }

    /// <summary>G_CTRL / D_CTRL as read: GO, the latches in bits 6-10 (DSP bit 16 too), version 2 in bits 12-15.</summary>
    public uint Control =>
        (Running ? 1u : 0) | (uint)(IrqLatch & 0x1F) << 6 | 2u << 12 | (_dsp ? (uint)(IrqLatch >> 5 & 1) << 16 : 0);

    /// <summary>A write to G_CTRL / D_CTRL: GO, an interrupt of the 68000 (CPUINT), interrupt 0 (FORCEINT0).</summary>
    public void WriteControl(uint v)
    {
        bool go = (v & 1) != 0;
        if (go && !Running && Clock < _bus.Clock) Clock = _bus.Clock; // a stopped processor's time stands still
        Running = go;
        if ((v & 2) != 0) _bus.RiscInterruptsCpu(_dsp);
        if ((v & 4) != 0) Raise(0);
    }

    /// <summary>An interrupt request: the latch is set while its enable is on (BeamRacer's choice: a disabled source leaves no
    /// stale request behind; unverified).</summary>
    public void Raise(int n)
    {
        if ((IrqEnable >> n & 1) != 0) IrqLatch |= 1 << n;
    }

    // ---------------------------------------------------------------- memory

    uint Fetch(uint a)
    {
        uint off = a - _ramBase;
        if (off < (uint)(Ram.Length * 4))
        {
            uint l = Ram[off >> 2];
            return (a & 2) == 0 ? l >> 16 : l & 0xFFFF;
        }
        Clock += 2;
        return _bus.Read16(a & 0xFFFFFE);
    }

    bool Local(uint a) => a >= _regBase - 0x100 && a < _ramEnd || _dsp && a >= 0xF1D000 && a < 0xF1E000;

    uint Load32(uint a)
    {
        a &= 0xFFFFFF;
        uint off = a - _ramBase;
        if (off < (uint)(Ram.Length * 4)) return Ram[off >> 2];
        if (Local(a)) return LocalRead(a & ~3u);
        External();
        uint v = _bus.Read32(a & ~3u);
        return v;
    }

    void Store32(uint a, uint v)
    {
        a &= 0xFFFFFF;
        uint off = a - _ramBase;
        if (off < (uint)(Ram.Length * 4)) { Ram[off >> 2] = v; return; }
        if (Local(a)) { LocalWrite(a & ~3u, v); return; }
        External();
        _bus.Write32(a & ~3u, v);
    }

    /// <summary>An access outside the local bus: the bus's wait (Jaguar.RiscBusAccess), then its time.</summary>
    void External() => Clock = _bus.RiscBusAccess(Clock) + ExternalCost;

    uint LocalRead(uint a) => _bus.ReadLocal32(this, a);

    void LocalWrite(uint a, uint v) => _bus.WriteLocal32(this, a, v);

    /// <summary>A read of this processor's register block at <paramref name="a"/> (G_FLAGS .. G_REMAIN, D_* and D_MACHI).</summary>
    public uint ReadRegister(uint a) => (a - _regBase) switch
    {
        0x00 => Flags,
        0x10 => Pc,
        0x14 => Control,
        0x18 => _dsp ? 0 : HiData,
        0x1C => Remain,
        0x20 => _dsp ? (uint)(int)(sbyte)(Acc >> 32) : 0,
        _ => 0,
    };

    /// <summary>A write of this processor's register block.</summary>
    public void WriteRegister(uint a, uint v)
    {
        switch (a - _regBase)
        {
            case 0x00: WriteFlags(v); break;
            case 0x04: MatrixControl = v & 0x1F; break;
            case 0x08: MatrixAddress = v & 0xFFC; break;
            case 0x0C: End = v; break;
            case 0x10: Pc = v & 0xFFFFFE; break;
            case 0x14: WriteControl(v); break;
            case 0x18: if (_dsp) Modulo = v; else HiData = v; break;
            case 0x1C: DivOffset = (v & 1) != 0; break;
        }
    }

    // ---------------------------------------------------------------- running

    /// <summary>Runs until <see cref="Clock"/> reaches <paramref name="until"/>, the processor stops, or (for the GPU serving a
    /// GPU object) the Object Processor is released.</summary>
    public void Run(long until)
    {
        while (Clock < until)
        {
            if (!Running) { Clock = until; return; }
            if ((IrqLatch & IrqEnable) != 0 && !Imask) TakeInterrupt();
            Debug?.Exec(Pc); // the processor debugger (JaguarRisc.Debug.cs)
            uint op = Fetch(Pc);
            Trace?.Invoke(Pc, op);
            Pc += 2;
            Execute(op);
            Clock++;
            if (StopOnObf && !_bus.Tom.WaitingForGpu) return;
        }
    }

    /// <summary>Runs exactly one instruction (tests).</summary>
    public void Step()
    {
        if ((IrqLatch & IrqEnable) != 0 && !Imask) TakeInterrupt();
        uint op = Fetch(Pc);
        Pc += 2;
        Execute(op);
        Clock++;
    }

    void TakeInterrupt()
    {
        int pending = IrqLatch & IrqEnable, n = _irqCount - 1;
        while ((pending >> n & 1) == 0) n--;
        Imask = true;
        UpdateBank();
        R[31] -= 4;
        Store32(R[31], Pc - 2);
        R[30] = _ramBase + (uint)(n * 16); // the manual: R30 is corrupted on entry (what it holds is not documented)
        Pc = _ramBase + (uint)(n * 16);
        Clock += 3;
    }

    /// <summary>The bits of a long in reverse order (MIRROR).</summary>
    public static uint Mirror(uint v)
    {
        v = (v >> 1 & 0x55555555) | (v & 0x55555555) << 1;
        v = (v >> 2 & 0x33333333) | (v & 0x33333333) << 2;
        v = (v >> 4 & 0x0F0F0F0F) | (v & 0x0F0F0F0F) << 4;
        return System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(v);
    }

    static uint Quick(int f) => f == 0 ? 32u : (uint)f;

    void Nz(uint v) { Z = v == 0 ? 1u : 0; N = v >> 31; }

    bool Condition(int cc)
    {
        if ((cc & 1) != 0 && Z != 0) return false;
        if ((cc & 2) != 0 && Z == 0) return false;
        uint f = (cc & 0x10) != 0 ? N : C;
        if ((cc & 4) != 0 && f != 0) return false;
        if ((cc & 8) != 0 && f == 0) return false;
        return true;
    }

    /// <summary>A taken jump: the next instruction runs first (the delay slot), then the transfer.</summary>
    void Branch(uint target)
    {
        uint op = Fetch(Pc);
        Pc += 2;
        Execute(op);
        Clock += 3;
        Pc = target & 0xFFFFFE;
    }

    void Execute(uint op)
    {
        Scoreboard(op);
        int s = (int)(op >> 5) & 31, d = (int)op & 31;
        int b = _bank;
        uint[] r = R;
        switch (op >> 10)
        {
            case 0: { uint x = r[b + d], y = r[b + s], v = x + y; C = v < x ? 1u : 0; r[b + d] = v; Nz(v); break; } // ADD
            case 1: // ADDC
            {
                ulong v = (ulong)r[b + d] + r[b + s] + C;
                C = (uint)(v >> 32); r[b + d] = (uint)v; Nz((uint)v); break;
            }
            case 2: { uint x = r[b + d], v = x + Quick(s); C = v < x ? 1u : 0; r[b + d] = v; Nz(v); break; } // ADDQ
            case 3: r[b + d] += Quick(s); break; // ADDQT
            case 4: { uint x = r[b + d], y = r[b + s]; C = x < y ? 1u : 0; uint v = x - y; r[b + d] = v; Nz(v); break; } // SUB
            case 5: // SUBC
            {
                uint x = r[b + d], y = r[b + s];
                ulong v = (ulong)x - y - C;
                C = (uint)(v >> 63); r[b + d] = (uint)v; Nz((uint)v); break;
            }
            case 6: { uint x = r[b + d], y = Quick(s); C = x < y ? 1u : 0; uint v = x - y; r[b + d] = v; Nz(v); break; } // SUBQ
            case 7: r[b + d] -= Quick(s); break; // SUBQT
            case 8: { uint x = r[b + d]; C = x != 0 ? 1u : 0; uint v = 0 - x; r[b + d] = v; Nz(v); break; } // NEG
            case 9: { uint v = r[b + d] & r[b + s]; r[b + d] = v; Nz(v); break; } // AND
            case 10: { uint v = r[b + d] | r[b + s]; r[b + d] = v; Nz(v); break; } // OR
            case 11: { uint v = r[b + d] ^ r[b + s]; r[b + d] = v; Nz(v); break; } // XOR
            case 12: { uint v = ~r[b + d]; r[b + d] = v; Nz(v); break; } // NOT
            case 13: Z = (r[b + d] >> s & 1) == 0 ? 1u : 0; break; // BTST
            case 14: { uint v = r[b + d] | 1u << s; r[b + d] = v; Nz(v); break; } // BSET
            case 15: { uint v = r[b + d] & ~(1u << s); r[b + d] = v; Nz(v); break; } // BCLR
            case 16: { uint v = (r[b + d] & 0xFFFF) * (r[b + s] & 0xFFFF); r[b + d] = v; Nz(v); break; } // MULT
            case 17: { uint v = (uint)((short)r[b + d] * (short)r[b + s]); r[b + d] = v; Nz(v); break; } // IMULT
            case 18: { int v = (short)r[b + d] * (short)r[b + s]; Acc = v; Nz((uint)v); break; } // IMULTN
            case 19: r[b + d] = (uint)Acc; break; // RESMAC
            case 20: Acc = Accumulate(Acc + (short)r[b + d] * (short)r[b + s]); break; // IMACN
            case 21: Divide(b + s, b + d); break; // DIV
            case 22: // ABS
            {
                uint x = r[b + d];
                C = x >> 31;
                uint v = (int)x < 0 && x != 0x80000000 ? 0 - x : x;
                r[b + d] = v; Z = v == 0 ? 1u : 0; N = v == 0x80000000 ? 1u : 0; break;
            }
            case 23: Shift(b + d, (int)r[b + s], false); break; // SH
            case 24: { uint x = r[b + d]; int n = 32 - s; C = x >> 31; uint v = n >= 32 ? 0 : x << n; r[b + d] = v; Nz(v); break; } // SHLQ
            case 25: { uint x = r[b + d]; int n = (int)Quick(s); C = x & 1; uint v = n >= 32 ? 0 : x >> n; r[b + d] = v; Nz(v); break; } // SHRQ
            case 26: Shift(b + d, (int)r[b + s], true); break; // SHA
            case 27: { uint x = r[b + d]; int n = (int)Quick(s); C = x & 1; uint v = (uint)((int)x >> Math.Min(n, 31)); r[b + d] = v; Nz(v); break; } // SHARQ
            case 28: { uint x = r[b + d]; C = x >> 31; uint v = uint.RotateRight(x, (int)(r[b + s] & 31)); r[b + d] = v; Nz(v); break; } // ROR
            case 29: { uint x = r[b + d]; C = x >> 31; uint v = uint.RotateRight(x, s); r[b + d] = v; Nz(v); break; } // RORQ (count 32 = 0)
            case 30: { uint x = r[b + d], y = r[b + s]; C = x < y ? 1u : 0; Nz(x - y); break; } // CMP
            case 31: { uint x = r[b + d], y = (uint)(s << 27 >> 27); C = x < y ? 1u : 0; Nz(x - y); break; } // CMPQ
            case 32:
                if (_dsp) // SUBQMOD
                {
                    uint x = r[b + d], y = Quick(s); C = x < y ? 1u : 0;
                    uint v = x & Modulo | x - y & ~Modulo; r[b + d] = v; Nz(v);
                }
                else { uint v = (uint)Math.Clamp((int)r[b + d], 0, 255); r[b + d] = v; Z = v == 0 ? 1u : 0; N = 0; } // SAT8
                break;
            case 33:
                if (_dsp) { uint v = (uint)Math.Clamp((int)r[b + d], -32768, 32767); r[b + d] = v; Nz(v); } // SAT16S
                else { uint v = (uint)Math.Clamp((int)r[b + d], 0, 65535); r[b + d] = v; Z = v == 0 ? 1u : 0; N = 0; } // SAT16
                break;
            case 34: r[b + d] = r[b + s]; break; // MOVE
            case 35: r[b + d] = (uint)s; break; // MOVEQ
            case 36: r[(b ^ 32) + d] = r[b + s]; break; // MOVETA
            case 37: r[b + d] = r[(b ^ 32) + s]; break; // MOVEFA
            case 38: // MOVEI: low word first
            {
                uint lo = Fetch(Pc), hi = Fetch(Pc + 2);
                Pc += 4;
                r[b + d] = hi << 16 | lo;
                Clock += 2;
                break;
            }
            case 39: r[b + d] = ReadB(r[b + s]); break; // LOADB
            case 40: r[b + d] = ReadW(r[b + s]); break; // LOADW
            case 41: r[b + d] = ReadL(r[b + s]); break; // LOAD
            case 42:
                if (_dsp) Sat32(b + d); // SAT32S
                else r[b + d] = ReadP(r[b + s]); // LOADP
                break;
            case 43: r[b + d] = ReadL(r[b + 14] + Quick(s) * 4); Clock += 2; break; // LOAD (R14+n)
            case 44: r[b + d] = ReadL(r[b + 15] + Quick(s) * 4); Clock += 2; break; // LOAD (R15+n)
            case 45: WriteB(r[b + s], r[b + d]); break; // STOREB
            case 46: WriteW(r[b + s], r[b + d]); break; // STOREW
            case 47: WriteL(r[b + s], r[b + d]); break; // STORE
            case 48:
                if (_dsp) { uint v = Mirror(r[b + d]); r[b + d] = v; Nz(v); } // MIRROR
                else WriteP(r[b + s], r[b + d]); // STOREP
                break;
            case 49: WriteL(r[b + 14] + Quick(s) * 4, r[b + d]); Clock += 2; break; // STORE (R14+n)
            case 50: WriteL(r[b + 15] + Quick(s) * 4, r[b + d]); Clock += 2; break; // STORE (R15+n)
            case 51: r[b + d] = Pc - 2; break; // MOVE PC: the address of this instruction
            case 52: if (Condition(d)) Branch(r[b + s]); break; // JUMP
            case 53: if (Condition(d)) Branch(Pc + (uint)(s << 27 >> 26)); break; // JR: next instruction + words
            case 54: MatrixMultiply(b + s, b + d); break; // MMULT
            case 55: // MTOI
            {
                uint x = r[b + s];
                uint m = (x & 0x7FFFFF) | 0x800000;
                uint v = (x & 0x80000000) != 0 ? 0 - m : m;
                r[b + d] = v; Nz(v); break;
            }
            case 56: // NORMI
            {
                uint x = r[b + s];
                uint v = x == 0 ? 0 : (uint)(31 - (int)uint.LeadingZeroCount(x) - 23);
                r[b + d] = v; Nz(v); break;
            }
            case 57: break; // NOP
            case 58: r[b + d] = ReadL(r[b + 14] + r[b + s]); Clock += 2; break; // LOAD (R14+Rn)
            case 59: r[b + d] = ReadL(r[b + 15] + r[b + s]); Clock += 2; break; // LOAD (R15+Rn)
            case 60: WriteL(r[b + 14] + r[b + s], r[b + d]); Clock += 2; break; // STORE (R14+Rn)
            case 61: WriteL(r[b + 15] + r[b + s], r[b + d]); Clock += 2; break; // STORE (R15+Rn)
            case 62:
                if (!_dsp) { uint v = (uint)Math.Clamp((int)r[b + d], 0, 0xFFFFFF); r[b + d] = v; Z = v == 0 ? 1u : 0; N = 0; } // SAT24
                break;
            default: // 63
                if (_dsp) // ADDQMOD
                {
                    uint x = r[b + d], v0 = x + Quick(s); C = v0 < x ? 1u : 0;
                    uint v = x & Modulo | v0 & ~Modulo; r[b + d] = v; Nz(v);
                }
                else if (s == 0) // PACK
                {
                    uint x = r[b + d];
                    r[b + d] = (x >> 10 & 0xF000) | (x >> 5 & 0x0F00) | (x & 0xFF);
                }
                else // UNPACK
                {
                    uint x = r[b + d];
                    r[b + d] = (x & 0xF000) << 10 | (x & 0x0F00) << 5 | (x & 0xFF);
                }
                break;
        }
    }

    long Accumulate(long v) => _dsp ? v << 24 >> 24 : (int)v;

    void Sat32(int reg)
    {
        long v = (long)(sbyte)(Acc >> 32) << 32 | R[reg];
        uint r = (uint)(int)Math.Clamp(v, int.MinValue, int.MaxValue);
        R[reg] = r;
        Nz(r);
    }

    void Shift(int reg, int count, bool arithmetic)
    {
        uint x = R[reg], v;
        if (count >= 0)
        {
            C = x & 1;
            v = arithmetic ? (uint)((int)x >> Math.Min(count, 31)) : count >= 32 ? 0 : x >> count;
        }
        else
        {
            C = x >> 31;
            int n = -count;
            v = n >= 32 ? 0 : x << n;
        }
        R[reg] = v;
        Nz(v);
    }

    void Divide(int src, int dst)
    {
        uint divisor = R[src];
        ulong dividend = DivOffset ? (ulong)R[dst] << 16 : R[dst];
        if (divisor == 0) { R[dst] = 0xFFFFFFFF; Remain = (uint)dividend; } // not documented (unverified)
        else
        {
            R[dst] = (uint)(dividend / divisor);
            Remain = (uint)(dividend % divisor);
        }
        // the divide unit works on, two bits a tick (the manual: "completes in sixteen ticks"); the quotient's reader waits
        DivReg = dst;
        DivReady = Clock + 16;
    }

    /// <summary>MMULT: a row of the matrix in the other bank (two 16-bit elements per register, the high word first; unverified)
    /// times a row or column of the matrix in local RAM at G_MTXA (one element per long, low word; unverified), width 3-15.</summary>
    void MatrixMultiply(int src, int dst)
    {
        int width = (int)(MatrixControl & 0xF);
        bool column = (MatrixControl & 0x10) != 0;
        int reg = (src - _bank) ^ 32;
        uint addr = MatrixAddress;
        long acc = 0;
        for (int i = 0; i < width; i++)
        {
            uint pair = R[(reg + i / 2) & 63];
            short a = (short)((i & 1) == 0 ? pair >> 16 : pair);
            uint m = Load32(_ramBase + (addr & 0xFFC));
            short bb = (short)m;
            acc += a * bb;
            addr += column ? (uint)(width * 4) : 4u;
        }
        Acc = Accumulate(acc);
        uint v = (uint)Acc;
        R[dst] = v;
        Nz(v);
        Clock += width;
    }

    uint LoadByte(uint a)
    {
        a &= 0xFFFFFF;
        if (Local(a)) return Load32(a);
        External();
        return _bus.Read8(a);
    }

    uint LoadWord(uint a)
    {
        a &= 0xFFFFFE;
        if (Local(a)) return Load32(a);
        External();
        return _bus.Read16(a);
    }

    uint LoadPhrase(uint a)
    {
        a &= 0xFFFFF8;
        if (Local(a)) return Load32(a);
        External();
        HiData = _bus.Read32(a);
        return _bus.Read32(a + 4);
    }

    void StoreByte(uint a, uint v)
    {
        a &= 0xFFFFFF;
        if (Local(a)) { Store32(a, v); return; }
        External();
        _bus.Write8(a, (byte)v);
    }

    void StoreWord(uint a, uint v)
    {
        a &= 0xFFFFFE;
        if (Local(a)) { Store32(a, v); return; }
        External();
        _bus.Write16(a, (ushort)v);
    }

    void StorePhrase(uint a, uint v)
    {
        a &= 0xFFFFF8;
        if (Local(a)) { Store32(a, v); return; }
        External();
        _bus.Write32(a, HiData);
        _bus.Write32(a + 4, v);
    }
}
