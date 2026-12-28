using System.Runtime.CompilerServices;

namespace NesCore;

/// <summary>
/// Ricoh 2A03 CPU core (NMOS 6502, binary-only ADC/SBC). Cycle accurate: every bus cycle goes through
/// Nes.CpuRead/CpuWrite. Interrupt detection (PollInterrupts, called by the bus at the end of each cycle) and dispatch
/// follow docs/cleanroom/SPEC.md section 6.
/// </summary>
public sealed class Cpu
{
    readonly Nes _nes;
    public ushort PC;
    public byte A, X, Y, SP, P;
    public bool Jammed;
    /// <summary>Debugger aid: set to 1 (NMI) / 2 (IRQ) when an interrupt sequence ran; cleared by the debugger.</summary>
    [NonState] public byte IntrKind;

    // helpers for unstable store opcodes
    byte _baseHi;
    bool _crossed;

    const byte FC = 0x01, FZ = 0x02, FI = 0x04, FD = 0x08, FB = 0x10, FU = 0x20, FV = 0x40, FN = 0x80;

    // Addressing mode per opcode.
    // i=implied (dummy read) m=immediate z=zp s=zp,X t=zp,Y a=abs j=(abs) b=abs,X(r) c=abs,X(w) d=abs,Y(r) e=abs,Y(w)
    // f=(zp,X) g=(zp),Y(r) h=(zp),Y(w) r=relative k=self-handled
    static readonly byte[] Modes = BuildModes();

    /// <summary>The addressing mode letter of <paramref name="op"/> in the table above (strict mode's dummy-read check).</summary>
    internal static char ModeOf(byte op) => (char)Modes[op];

    static byte[] BuildModes()
    {
        const string rows =
            "kfkfzzzzimimaaaa" + "rgkhssssidiebbcc" +
            "kfkfzzzzimimaaaa" + "rgkhssssidiebbcc" +
            "kfkfzzzzimimaaaa" + "rgkhssssidiebbcc" +
            "kfkfzzzzimimjaaa" + "rgkhssssidiebbcc" +
            "mfmfzzzzimimaaaa" + "rhkhssttieieccee" +
            "mfmfzzzzimimaaaa" + "rgkgssttididbbdd" +
            "mfmfzzzzimimaaaa" + "rgkhssssidiebbcc" +
            "mfmfzzzzimimaaaa" + "rgkhssssidiebbcc";
        var t = new byte[256];
        for (int i = 0; i < 256; i++) t[i] = (byte)rows[i];
        return t;
    }

    public Cpu(Nes nes) { _nes = nes; }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    byte Rd(ushort a) => _nes.CpuRead(a);
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Wr(ushort a, byte v) => _nes.CpuWrite(a, v);

    public void Reset(bool hard)
    {
        Jammed = false;
        ResetInterrupts();
        if (hard) { A = X = Y = 0; SP = 0; P = 0x24; }
        else P |= FI;
        Rd(PC);
        Rd(PC);
        for (int i = 0; i < 3; i++) { Rd((ushort)(0x100 | SP)); SP--; }
        int lo = Rd(0xFFFC);
        int hi = Rd(0xFFFD);
        PC = (ushort)(lo | hi << 8);
        P |= FI;
    }

    // ---------------------------------------------------------------- interrupts
    //
    // NESdev "CPU interrupts": the NMI input is edge-detected every cycle and the detection latches until the NMI is serviced;
    // the IRQ input is a level, masked by I, that only counts for the cycle it is seen in. An instruction acts on what was
    // detected at the end of its second-to-last cycle. So each cycle end shifts "this cycle's view" into "previous cycle's
    // view", and the end of an instruction looks at the previous one.

    /// <summary>NMI input level at the end of the last cycle (for the edge detector).</summary>
    bool _nmiLineSeen;
    /// <summary>An NMI edge was detected and the NMI has not been serviced yet.</summary>
    bool _nmiLatched;
    /// <summary><see cref="_nmiLatched"/> and the unmasked IRQ level as of the end of the previous cycle.</summary>
    bool _nmiAtPrevCycle, _irqAtPrevCycle;
    /// <summary>Unmasked IRQ level as of the end of the current (last completed) cycle.</summary>
    bool _irqAtCycle;
    /// <summary>IRQ seen at a taken branch's first poll point (before cycle 2).</summary>
    bool _irqAtBranchPoll;
    /// <summary>How the current instruction decides on an IRQ: 0 = normal (second-to-last cycle), 1 = taken branch
    /// (first poll only), 2 = taken page-crossing branch (first poll or the one before cycle 4).</summary>
    byte _branchIrqRule;

    /// <summary>Clears the interrupt detection state (power on and reset).</summary>
    void ResetInterrupts()
    {
        _nmiLineSeen = _nmiLatched = _nmiAtPrevCycle = false;
        _irqAtPrevCycle = _irqAtCycle = _irqAtBranchPoll = false;
        _branchIrqRule = 0;
    }

    /// <summary>Called by the bus at the end of every CPU cycle (after the PPU/APU/mapper have been clocked for it): samples
    /// <see cref="Nes.NmiLine"/> and <see cref="Nes.IrqLine"/>.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void PollInterrupts()
    {
        _nmiAtPrevCycle = _nmiLatched;
        bool nmi = _nes.NmiLine;
        if (nmi && !_nmiLineSeen) _nmiLatched = true;
        _nmiLineSeen = nmi;
        _irqAtPrevCycle = _irqAtCycle;
        // A DMC IRQ raised by this very cycle's DMC fetch is set after the CPU sampled its IRQ input, so it counts from the
        // next cycle on: an IRQ from a fetch that halts an instruction's last read is taken one instruction later (the
        // dpcmletterbox baseline). IRQs raised by others during DMA cycles are seen as usual (Batman Returns baseline).
        _irqAtCycle = (P & FI) == 0 && (_nes.DmcIrqJustRaised ? _nes.IrqLineWithoutDmc : _nes.IrqLine);
    }

    /// <summary>At the end of an instruction (not BRK): true when an NMI or IRQ must be serviced now.</summary>
    bool InterruptPending()
    {
        bool irq = _branchIrqRule switch
        {
            0 => _irqAtPrevCycle,
            1 => _irqAtBranchPoll,
            _ => _irqAtBranchPoll | _irqAtPrevCycle,
        };
        _branchIrqRule = 0;
        return _nmiAtPrevCycle | irq;
    }

    /// <summary>Called by BRK and the interrupt sequence at their vector-selection point (after the PCL push, before the status
    /// push; NESdev "CPU interrupts": the vector is chosen after cycle 4): returns the
    /// vector address to fetch ($FFFA for NMI, $FFFE otherwise) and acknowledges a taken NMI.</summary>
    ushort SelectVector()
    {
        if (!_nmiLatched) return 0xFFFE;
        // NMI hijack: an NMI detected by now takes the vector of a BRK or IRQ sequence (cpu_interrupts_v2 2/3)
        _nmiLatched = false;
        return 0xFFFA;
    }

    /// <summary>Called by a taken branch before its extra cycle(s); <paramref name="pageCross"/>: the branch crosses a page.</summary>
    void OnBranchTaken(bool pageCross)
    {
        // IRQ only (docs/cleanroom/SPEC.md section 6): the branch polls before cycle 2 but not before cycle 3, and a
        // page-crossing branch polls again before cycle 4 (cpu_interrupts_v2 5-branch_delays_irq; AccuracyCoin "Interrupt
        // Flag Latency" A: an IRQ raised by a DMC DMA that halts cycle 3 is not seen either).
        _irqAtBranchPoll = _irqAtPrevCycle;
        _branchIrqRule = pageCross ? (byte)2 : (byte)1;
    }

    // ---------------------------------------------------------------- helpers

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void SetZN(byte v) => P = (byte)((P & 0x7D) | (v & 0x80) | (v == 0 ? FZ : 0));

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    void Push(byte v) { Wr((ushort)(0x100 | SP), v); SP--; }

    void Adc(byte v)
    {
        int r = A + v + (P & FC);
        P = (byte)(P & ~(FC | FV));
        if (r > 0xFF) P |= FC;
        if ((~(A ^ v) & (A ^ r) & 0x80) != 0) P |= FV;
        A = (byte)r;
        SetZN(A);
    }

    void Cmp(byte reg, byte v)
    {
        P = (byte)(P & ~FC);
        if (reg >= v) P |= FC;
        SetZN((byte)(reg - v));
    }

    byte Asl(byte v) { P = (byte)((P & ~FC) | (v >> 7)); v <<= 1; SetZN(v); return v; }
    byte Lsr(byte v) { P = (byte)((P & ~FC) | (v & 1)); v >>= 1; SetZN(v); return v; }
    byte Rol(byte v) { int c = P & FC; P = (byte)((P & ~FC) | (v >> 7)); v = (byte)((v << 1) | c); SetZN(v); return v; }
    byte Ror(byte v) { int c = P & FC; P = (byte)((P & ~FC) | (v & 1)); v = (byte)((v >> 1) | (c << 7)); SetZN(v); return v; }

    /// <summary>RMW first half: read, dummy write of the original value.</summary>
    byte Rmw(ushort a) { byte v = Rd(a); Wr(a, v); return v; }

    void Branch(bool cond, ushort off)
    {
        if (!cond) return;
        ushort np = (ushort)(PC + (sbyte)off);
        bool cross = (np & 0xFF00) != (PC & 0xFF00);
        OnBranchTaken(cross);
        Rd(PC);
        if (cross) Rd((ushort)((PC & 0xFF00) | (np & 0xFF)));
        PC = np;
    }

    void StoreUnstable(ushort a, byte val)
    {
        // SHA/SHX/SHY/SHS write val & (H+1). If a DMA halted the CPU on the dummy read just before the write
        // (RDY low), the "& (H+1)" term drops out and the plain register value is written
        // (NESdev wiki "Programming with unofficial opcodes"; AccuracyCoin SH* error 7).
        bool dmaBefore = _nes.DmaEndCycle == _nes.CycleCount - 1;
        byte v = dmaBefore ? val : (byte)(val & (_baseHi + 1));
        if (_crossed) a = (ushort)((v << 8) | (a & 0xFF));
        Wr(a, v);
    }

    ushort GetAddr(byte mode)
    {
        switch (mode)
        {
            case (byte)'i': Rd(PC); return 0;
            case (byte)'m': return PC++;
            case (byte)'z': return Rd(PC++);
            case (byte)'s': { byte b = Rd(PC++); Rd(b); return (byte)(b + X); }
            case (byte)'t': { byte b = Rd(PC++); Rd(b); return (byte)(b + Y); }
            case (byte)'a':
            case (byte)'j': { int lo = Rd(PC++); int hi = Rd(PC++); return (ushort)(lo | hi << 8); }
            case (byte)'b':
            case (byte)'c':
            case (byte)'d':
            case (byte)'e':
            {
                int lo = Rd(PC++); int hi = Rd(PC++);
                int idx = (mode == (byte)'b' || mode == (byte)'c') ? X : Y;
                bool write = mode == (byte)'c' || mode == (byte)'e';
                int sum = lo + idx;
                _baseHi = (byte)hi;
                _crossed = sum > 0xFF;
                ushort addr = (ushort)(((hi << 8) + sum) & 0xFFFF);
                if (_crossed || write) Rd((ushort)((hi << 8) | (sum & 0xFF)));
                return addr;
            }
            case (byte)'f':
            {
                byte zp = Rd(PC++); Rd(zp);
                byte p = (byte)(zp + X);
                int lo = Rd(p); int hi = Rd((byte)(p + 1));
                return (ushort)(lo | hi << 8);
            }
            case (byte)'g':
            case (byte)'h':
            {
                byte zp = Rd(PC++);
                int lo = Rd(zp); int hi = Rd((byte)(zp + 1));
                int sum = lo + Y;
                _baseHi = (byte)hi;
                _crossed = sum > 0xFF;
                ushort addr = (ushort)(((hi << 8) + sum) & 0xFFFF);
                if (_crossed || mode == (byte)'h') Rd((ushort)((hi << 8) | (sum & 0xFF)));
                return addr;
            }
            case (byte)'r': return Rd(PC++);
            default: return 0;
        }
    }

    void Interrupt()
    {
        // PAL: the interrupt sequence's first read also lets a pending DMA start (see Nes.ProcessPendingDma)
        if (_nes.Region == Region.Pal) _nes.ProcessPendingDma(PC, true);
        Rd(PC);
        Rd(PC);
        Push((byte)(PC >> 8));
        Push((byte)PC);
        ushort vec = SelectVector();
        IntrKind = vec == 0xFFFA ? (byte)1 : (byte)2;
        Push((byte)((P & ~FB) | FU));
        P |= FI;
        int lo = Rd(vec);
        int hi = Rd((ushort)(vec + 1));
        PC = (ushort)(lo | hi << 8);
    }

    // ---------------------------------------------------------------- execute

    public void Step()
    {
        if (Jammed) { Rd(PC); return; }

        byte op = _nes.CpuReadOpcode(PC++);
        ushort a = GetAddr(Modes[op]);

        switch (op)
        {
            // ---- loads
            case 0xA9: case 0xA5: case 0xB5: case 0xAD: case 0xBD: case 0xB9: case 0xA1: case 0xB1:
                A = Rd(a); SetZN(A); break;
            case 0xA2: case 0xA6: case 0xB6: case 0xAE: case 0xBE:
                X = Rd(a); SetZN(X); break;
            case 0xA0: case 0xA4: case 0xB4: case 0xAC: case 0xBC:
                Y = Rd(a); SetZN(Y); break;
            case 0xA7: case 0xB7: case 0xAF: case 0xBF: case 0xA3: case 0xB3: // LAX
                A = X = Rd(a); SetZN(A); break;
            case 0xAB: // LXA
                A = X = (byte)((A | 0xFF) & Rd(a)); SetZN(A); break;
            case 0xBB: // LAS
                A = X = SP = (byte)(Rd(a) & SP); SetZN(A); break;

            // ---- stores
            case 0x85: case 0x95: case 0x8D: case 0x9D: case 0x99: case 0x81: case 0x91: Wr(a, A); break;
            case 0x86: case 0x96: case 0x8E: Wr(a, X); break;
            case 0x84: case 0x94: case 0x8C: Wr(a, Y); break;
            case 0x87: case 0x97: case 0x8F: case 0x83: Wr(a, (byte)(A & X)); break; // SAX
            case 0x93: case 0x9F: StoreUnstable(a, (byte)(A & X)); break;             // SHA
            case 0x9E: StoreUnstable(a, X); break;                                    // SHX
            case 0x9C: StoreUnstable(a, Y); break;                                    // SHY
            case 0x9B: SP = (byte)(A & X); StoreUnstable(a, SP); break;               // TAS

            // ---- transfers
            case 0xAA: X = A; SetZN(X); break;
            case 0xA8: Y = A; SetZN(Y); break;
            case 0x8A: A = X; SetZN(A); break;
            case 0x98: A = Y; SetZN(A); break;
            case 0xBA: X = SP; SetZN(X); break;
            case 0x9A: SP = X; break;

            // ---- logic
            case 0x29: case 0x25: case 0x35: case 0x2D: case 0x3D: case 0x39: case 0x21: case 0x31:
                A &= Rd(a); SetZN(A); break;
            case 0x09: case 0x05: case 0x15: case 0x0D: case 0x1D: case 0x19: case 0x01: case 0x11:
                A |= Rd(a); SetZN(A); break;
            case 0x49: case 0x45: case 0x55: case 0x4D: case 0x5D: case 0x59: case 0x41: case 0x51:
                A ^= Rd(a); SetZN(A); break;
            case 0x24: case 0x2C:
            {
                byte v = Rd(a);
                P = (byte)((P & ~(FZ | FV | FN)) | (v & (FV | FN)) | ((A & v) == 0 ? FZ : 0));
                break;
            }

            // ---- arithmetic
            case 0x69: case 0x65: case 0x75: case 0x6D: case 0x7D: case 0x79: case 0x61: case 0x71:
                Adc(Rd(a)); break;
            case 0xE9: case 0xEB: case 0xE5: case 0xF5: case 0xED: case 0xFD: case 0xF9: case 0xE1: case 0xF1:
                Adc((byte)~Rd(a)); break;
            case 0xC9: case 0xC5: case 0xD5: case 0xCD: case 0xDD: case 0xD9: case 0xC1: case 0xD1:
                Cmp(A, Rd(a)); break;
            case 0xE0: case 0xE4: case 0xEC: Cmp(X, Rd(a)); break;
            case 0xC0: case 0xC4: case 0xCC: Cmp(Y, Rd(a)); break;
            case 0xE8: X++; SetZN(X); break;
            case 0xC8: Y++; SetZN(Y); break;
            case 0xCA: X--; SetZN(X); break;
            case 0x88: Y--; SetZN(Y); break;

            // ---- shifts / RMW
            case 0x0A: A = Asl(A); break;
            case 0x4A: A = Lsr(A); break;
            case 0x2A: A = Rol(A); break;
            case 0x6A: A = Ror(A); break;
            case 0x06: case 0x16: case 0x0E: case 0x1E: { byte v = Rmw(a); Wr(a, Asl(v)); break; }
            case 0x46: case 0x56: case 0x4E: case 0x5E: { byte v = Rmw(a); Wr(a, Lsr(v)); break; }
            case 0x26: case 0x36: case 0x2E: case 0x3E: { byte v = Rmw(a); Wr(a, Rol(v)); break; }
            case 0x66: case 0x76: case 0x6E: case 0x7E: { byte v = Rmw(a); Wr(a, Ror(v)); break; }
            case 0xE6: case 0xF6: case 0xEE: case 0xFE: { byte v = (byte)(Rmw(a) + 1); SetZN(v); Wr(a, v); break; }
            case 0xC6: case 0xD6: case 0xCE: case 0xDE: { byte v = (byte)(Rmw(a) - 1); SetZN(v); Wr(a, v); break; }

            // ---- unofficial RMW combos
            case 0x03: case 0x07: case 0x0F: case 0x13: case 0x17: case 0x1B: case 0x1F: // SLO
            { byte v = Asl(Rmw(a)); Wr(a, v); A |= v; SetZN(A); break; }
            case 0x23: case 0x27: case 0x2F: case 0x33: case 0x37: case 0x3B: case 0x3F: // RLA
            { byte v = Rol(Rmw(a)); Wr(a, v); A &= v; SetZN(A); break; }
            case 0x43: case 0x47: case 0x4F: case 0x53: case 0x57: case 0x5B: case 0x5F: // SRE
            { byte v = Lsr(Rmw(a)); Wr(a, v); A ^= v; SetZN(A); break; }
            case 0x63: case 0x67: case 0x6F: case 0x73: case 0x77: case 0x7B: case 0x7F: // RRA
            { byte v = Ror(Rmw(a)); Wr(a, v); Adc(v); break; }
            case 0xC3: case 0xC7: case 0xCF: case 0xD3: case 0xD7: case 0xDB: case 0xDF: // DCP
            { byte v = (byte)(Rmw(a) - 1); Wr(a, v); Cmp(A, v); break; }
            case 0xE3: case 0xE7: case 0xEF: case 0xF3: case 0xF7: case 0xFB: case 0xFF: // ISC
            { byte v = (byte)(Rmw(a) + 1); Wr(a, v); Adc((byte)~v); break; }

            // ---- unofficial immediates
            case 0x0B: case 0x2B: // ANC
                A &= Rd(a); SetZN(A); P = (byte)((P & ~FC) | (A >> 7)); break;
            case 0x4B: // ALR
                A = Lsr((byte)(A & Rd(a))); break;
            case 0x6B: // ARR
            {
                byte v = (byte)(A & Rd(a));
                A = (byte)((v >> 1) | ((P & FC) << 7));
                SetZN(A);
                P = (byte)((P & ~(FC | FV)) | ((A >> 6) & 1) | ((((A >> 6) ^ (A >> 5)) & 1) << 6));
                break;
            }
            case 0xCB: // AXS
            {
                byte v = Rd(a);
                int t = (A & X);
                P = (byte)(P & ~FC);
                if (t >= v) P |= FC;
                X = (byte)(t - v);
                SetZN(X);
                break;
            }
            case 0x8B: // XAA
                A = (byte)((A | 0xEE) & X & Rd(a)); SetZN(A); break;

            // ---- NOPs
            case 0xEA: case 0x1A: case 0x3A: case 0x5A: case 0x7A: case 0xDA: case 0xFA: break;
            case 0x80: case 0x82: case 0x89: case 0xC2: case 0xE2:
            case 0x04: case 0x44: case 0x64: case 0x14: case 0x34: case 0x54: case 0x74: case 0xD4: case 0xF4:
            case 0x0C: case 0x1C: case 0x3C: case 0x5C: case 0x7C: case 0xDC: case 0xFC:
                Rd(a); break;

            // ---- flags
            case 0x18: P = (byte)(P & ~FC); break;
            case 0x38: P |= FC; break;
            case 0x58: P = (byte)(P & ~FI); break;
            case 0x78: P |= FI; break;
            case 0xB8: P = (byte)(P & ~FV); break;
            case 0xD8: P = (byte)(P & ~FD); break;
            case 0xF8: P |= FD; break;

            // ---- branches
            case 0x10: Branch((P & FN) == 0, a); break;
            case 0x30: Branch((P & FN) != 0, a); break;
            case 0x50: Branch((P & FV) == 0, a); break;
            case 0x70: Branch((P & FV) != 0, a); break;
            case 0x90: Branch((P & FC) == 0, a); break;
            case 0xB0: Branch((P & FC) != 0, a); break;
            case 0xD0: Branch((P & FZ) == 0, a); break;
            case 0xF0: Branch((P & FZ) != 0, a); break;

            // ---- jumps / stack
            case 0x4C: PC = a; break;
            case 0x6C:
            {
                int lo = Rd(a);
                int hi = Rd((ushort)((a & 0xFF00) | ((a + 1) & 0xFF)));
                PC = (ushort)(lo | hi << 8);
                break;
            }
            case 0x20: // JSR
            {
                int lo = Rd(PC++);
                Rd((ushort)(0x100 | SP));
                Push((byte)(PC >> 8));
                Push((byte)PC);
                int hi = Rd(PC);
                PC = (ushort)(lo | hi << 8);
                break;
            }
            case 0x60: // RTS
            {
                Rd(PC);
                Rd((ushort)(0x100 | SP));
                int lo = Rd((ushort)(0x100 | ++SP));
                int hi = Rd((ushort)(0x100 | ++SP));
                PC = (ushort)(lo | hi << 8);
                Rd(PC);
                PC++;
                break;
            }
            case 0x40: // RTI
            {
                Rd(PC);
                Rd((ushort)(0x100 | SP));
                P = (byte)((Rd((ushort)(0x100 | ++SP)) & 0xCF) | FU);
                int lo = Rd((ushort)(0x100 | ++SP));
                int hi = Rd((ushort)(0x100 | ++SP));
                PC = (ushort)(lo | hi << 8);
                break;
            }
            case 0x00: // BRK
            {
                Rd(PC++);
                Push((byte)(PC >> 8));
                Push((byte)PC);
                ushort vec = SelectVector();
                Push((byte)(P | FB | FU));
                P |= FI;
                int lo = Rd(vec);
                int hi = Rd((ushort)(vec + 1));
                PC = (ushort)(lo | hi << 8);
                return; // no interrupt check right after BRK
            }
            case 0x48: Push(A); break;
            case 0x08: Push((byte)(P | FB | FU)); break;
            case 0x68:
                Rd((ushort)(0x100 | SP));
                A = Rd((ushort)(0x100 | ++SP)); SetZN(A); break;
            case 0x28:
                Rd((ushort)(0x100 | SP));
                P = (byte)((Rd((ushort)(0x100 | ++SP)) & 0xCF) | FU); break;

            default: // KIL
                Jammed = true; break;
        }

        if (InterruptPending()) Interrupt();
    }
}
