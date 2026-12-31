using NesCore;

namespace SnesCore;

/// <summary>What the 65C816 sees of the machine: one call per bus cycle. <see cref="Read"/> and <see cref="Write"/> are cycles
/// with VDA or VPA active (a memory access the system decodes); <see cref="Idle"/> is an internal operation cycle (no access).
/// The implementer adds the cycle's time (on the Super NES: 6, 8 or 12 master clocks by address, 6 for an internal cycle).</summary>
public interface ICpuBus
{
    /// <summary>A read cycle at a 24-bit address.</summary>
    byte Read(uint address);
    /// <summary>A write cycle at a 24-bit address.</summary>
    void Write(uint address, byte value);
    /// <summary>An internal operation cycle.</summary>
    void Idle();
}

/// <summary>
/// The WDC 65C816 (the Super NES's 5A22 core): native and emulation modes, 8/16-bit accumulator and index registers, decimal
/// mode, every addressing mode with the cycle pattern of the WDC datasheet (one <see cref="ICpuBus"/> call per cycle, so the
/// system's per-address memory speeds give the exact time), WAI and STP, and the interrupts (NMI, IRQ, BRK, COP, ABORT).
/// Interrupt lines are sampled before each instruction. Written from the WDC W65C816S datasheet and the 6502.org tutorials;
/// checked cycle by cycle against the SingleStepTests 65816 suite (NesTest snestest).
/// </summary>
public sealed partial class Cpu65816
{
    public const byte FlagC = 0x01, FlagZ = 0x02, FlagI = 0x04, FlagD = 0x08, FlagX = 0x10, FlagM = 0x20, FlagV = 0x40, FlagN = 0x80;

    /// <summary>Accumulator (C: B in the high byte), index registers, stack pointer, direct page, program counter.</summary>
    public ushort A, X, Y, S, D, PC;
    /// <summary>Data bank, program bank, processor status.</summary>
    public byte DBR, PBR, P;
    /// <summary>Emulation mode (6502 compatible: 8-bit registers, stack in page 1).</summary>
    public bool E;
    /// <summary>STP executed: only a reset restarts the CPU.</summary>
    public bool Stopped;
    /// <summary>WAI executed: waiting for an interrupt line (an IRQ wakes it even with I set, without being taken).</summary>
    public bool Waiting;
    /// <summary>An NMI edge was seen and not yet taken (the system sets it).</summary>
    public bool NmiPending;
    /// <summary>An NMI edge made by the instruction just run, taken after the next one: fullsnes ("4210h - RDNMI") says an NMI
    /// raised by enabling it ($4200 bit 7) while the vblank flag is set is executed "around after the next opcode". Mega Man
    /// Soccer enables it with STA $4200 and saves the value to its copy with the next instruction; its NMI handler writes $4200
    /// from that copy, so an NMI taken between the two switched the NMI off for good.</summary>
    public bool NmiAfterNext;
    /// <summary>The IRQ line is asserted (level; the system sets and clears it).</summary>
    public bool IrqLine;
    /// <summary>An ABORT was requested for the next instruction boundary (unused on the Super NES, kept for completeness).</summary>
    public bool AbortPending;
    /// <summary>The instruction just run was CLI: an IRQ is taken only after the next one, as the 6502 family looks at the I
    /// flag before the instruction that clears it takes effect (unverified for the 65C816: neither fullsnes nor the Development
    /// Manual says). Marko's Magic Football ends its NMI handler with PLP, CLI, RTI; an IRQ that came during the handler was
    /// taken before the RTI, with the main program's data bank, so the IRQ handler missed $4211, was taken again at every CLI
    /// and ran the stack down until the CPU ran into data (snestest --part irq).</summary>
    public bool IrqAfterCli;

    [NonState] readonly ICpuBus _bus;

    /// <summary>Called after a WDM instruction with the address of its signature byte (PC already past it), when set: a
    /// built-in add-on BIOS (Sufami Turbo, Satellaview) uses WDM as its trap into C#. No game is known to execute WDM.</summary>
    [NonState] public Action<uint>? WdmHook;

    // the effective address of the current instruction and how its second byte is found
    uint _ea;
    /// <summary>0 = linear 24-bit (absolute, long, indirect data), 1 = 16-bit wrap in bank 0 (direct page / stack in native
    /// mode), 2 = wrap inside the 256-byte page (direct page in emulation mode with DL = 0).</summary>
    byte _eaWrap;

    public Cpu65816(ICpuBus bus) => _bus = bus;

    bool M8 => (P & FlagM) != 0;
    bool X8 => (P & FlagX) != 0;

    /// <summary>Power on, before the reset sequence (<see cref="Reset"/>): the registers that sequence leaves as they were (A, X,
    /// Y, the low byte of S, the N V Z C flags) and the addressing scratch get fixed values, so a power cycle does not depend
    /// on what ran before it. Hardware leaves them undefined; S is taken as $01FF because some games never set it, and a low
    /// value would put their stack into the direct page they clear. A movie recorded from power on replayed differently on a
    /// core that had run other frames first (gilyon's spctest reads Y before writing it; coretest's movie check).</summary>
    public void PowerOn()
    {
        A = X = Y = 0; S = 0x01FF; P = 0;
        _ea = 0; _eaWrap = 0;
    }

    /// <summary>The reset sequence: emulation mode, D = 0, DBR = PBR = 0, S in page 1, I set, PC from the reset vector.</summary>
    public void Reset()
    {
        E = true;
        P = (byte)((P | FlagM | FlagX | FlagI) & ~FlagD);
        D = 0; DBR = 0; PBR = 0;
        S = (ushort)(0x100 | (S & 0xFF));
        X &= 0xFF; Y &= 0xFF;
        Stopped = false; Waiting = false; NmiPending = false; NmiAfterNext = false; AbortPending = false; IrqAfterCli = false;
        // the reset sequence spends cycles like an interrupt whose pushes are reads
        _bus.Idle(); _bus.Idle(); _bus.Idle(); _bus.Idle(); _bus.Idle();
        byte lo = _bus.Read(0xFFFC), hi = _bus.Read(0xFFFD);
        PC = (ushort)(lo | hi << 8);
    }

    /// <summary>Runs one instruction (or takes a pending interrupt, or spends one idle cycle while stopped or waiting).</summary>
    public void Step()
    {
        if (Stopped) { _bus.Idle(); return; }
        bool armed = NmiAfterNext; // set by an earlier instruction (a write to $4200): taken once this one has run
        bool cliJust = IrqAfterCli;
        IrqAfterCli = false;
        if (Waiting)
        {
            // A write to $4200 while the CPU waits: an HDMA channel set to B-to-A with $4200 as its A-bus address writes it at a
            // line start during the WAI (the core lets the A bus reach $4200; whether hardware DMA can is unverified). No
            // instruction follows, so the NMI is taken as the wait ends.
            if (armed) { NmiAfterNext = false; NmiPending = true; armed = false; }
            if (!NmiPending && !IrqLine) { _bus.Idle(); return; }
            Waiting = false;
            _bus.Idle();
        }
        if (NmiPending) { NmiPending = false; NmiAfterNext = false; Interrupt(E ? 0xFFFAu : 0xFFEAu, false); return; } // one NMI flag
        if (IrqLine && (P & FlagI) == 0 && !cliJust) { Interrupt(E ? 0xFFFEu : 0xFFEEu, false); return; }
        if (AbortPending) { AbortPending = false; Interrupt(E ? 0xFFF8u : 0xFFE8u, false); return; }
        Debug?.Exec((long)PBR << 16 | PC);
        Script?.Exec((long)PBR << 16 | PC);
        Execute(Fetch8());
        if (armed) { NmiAfterNext = false; NmiPending = true; }
    }

    // ---------------------------------------------------------------- bus helpers

    byte Fetch8()
    {
        byte v = _bus.Read((uint)PBR << 16 | PC);
        PC++;
        return v;
    }

    ushort Fetch16()
    {
        byte lo = Fetch8();
        return (ushort)(lo | Fetch8() << 8);
    }

    uint Fetch24()
    {
        uint lo = Fetch16();
        return lo | (uint)Fetch8() << 16;
    }

    void Idle() => _bus.Idle();
    byte Read(uint a)
    {
        byte v = _bus.Read(a & 0xFFFFFF);
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, v, false);
        if (Script is { Access: true } s) v = (byte)s.Read(a & 0xFFFFFF, v);
        return v;
    }
    void Write(uint a, byte v)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, v, true);
        if (Script is { Access: true } s) s.Write(a & 0xFFFFFF, v);
        _bus.Write(a & 0xFFFFFF, v);
    }

    /// <summary>The address after <paramref name="a"/> for the second byte of a 16-bit operand, by <see cref="_eaWrap"/>.</summary>
    uint Next(uint a) => _eaWrap switch
    {
        0 => (a + 1) & 0xFFFFFF,
        1 => (a + 1) & 0xFFFF,
        _ => (a & 0xFFFF00) | ((a + 1) & 0xFF),
    };

    byte ReadEa8() => Read(_ea);

    ushort ReadEa16()
    {
        byte lo = Read(_ea);
        return (ushort)(lo | Read(Next(_ea)) << 8);
    }

    ushort ReadEaM() => M8 ? ReadEa8() : ReadEa16();
    ushort ReadEaX() => X8 ? ReadEa8() : ReadEa16();

    void WriteEa(ushort v, bool eight)
    {
        Write(_ea, (byte)v);
        if (!eight) Write(Next(_ea), (byte)(v >> 8));
    }

    // stack: emulation mode keeps S in page 1; the 65C816's own instructions run with a 16-bit S and fix it up afterwards
    void Push(byte v)
    {
        Write(S, v);
        S = E ? (ushort)(0x100 | ((S - 1) & 0xFF)) : (ushort)(S - 1);
    }

    byte Pull()
    {
        S = E ? (ushort)(0x100 | ((S + 1) & 0xFF)) : (ushort)(S + 1);
        return Read(S);
    }

    void PushLong(byte v)
    {
        Write(S, v);
        S--;
    }

    byte PullLong()
    {
        S++;
        return Read(S);
    }

    void FixStack()
    {
        if (E) S = (ushort)(0x100 | (S & 0xFF));
    }

    // ---------------------------------------------------------------- flags

    void SetNZ8(int v) => P = (byte)((P & ~(FlagN | FlagZ)) | (v & 0x80) | ((v & 0xFF) == 0 ? FlagZ : 0));
    void SetNZ16(int v) => P = (byte)((P & ~(FlagN | FlagZ)) | ((v >> 8) & 0x80) | ((v & 0xFFFF) == 0 ? FlagZ : 0));
    void SetC(bool c) => P = c ? (byte)(P | FlagC) : (byte)(P & ~FlagC);
    void SetV(bool v) => P = v ? (byte)(P | FlagV) : (byte)(P & ~FlagV);
    void SetZ(bool z) => P = z ? (byte)(P | FlagZ) : (byte)(P & ~FlagZ);

    /// <summary>Writes P: in emulation mode M and X stay set; setting X clears the index registers' high bytes.</summary>
    void SetP(byte v)
    {
        if (E) v |= FlagM | FlagX;
        P = v;
        if ((P & FlagX) != 0) { X &= 0xFF; Y &= 0xFF; }
    }

    void LoadA(ushort v)
    {
        if (M8) { A = (ushort)((A & 0xFF00) | (v & 0xFF)); SetNZ8(v); }
        else { A = v; SetNZ16(v); }
    }

    ushort LoadIndex(ushort v)
    {
        if (X8) { v &= 0xFF; SetNZ8(v); }
        else SetNZ16(v);
        return v;
    }

    // ---------------------------------------------------------------- interrupts

    /// <summary>Hardware interrupt or BRK/COP (<paramref name="software"/>: the signature byte was already fetched).</summary>
    void Interrupt(uint vector, bool software, bool brk = false)
    {
        if (!software)
        {
            // the cycles of the opcode fetch that the interrupt replaces
            _bus.Read((uint)PBR << 16 | PC);
            Idle();
        }
        if (!E) PushLong(PBR);
        if (E)
        {
            Push((byte)(PC >> 8)); Push((byte)PC);
            Push((byte)(brk ? P | 0x30 : (P & ~0x10) | 0x20));
        }
        else
        {
            PushLong((byte)(PC >> 8)); PushLong((byte)PC); PushLong(P);
        }
        P = (byte)((P | FlagI) & ~FlagD);
        PBR = 0;
        byte lo = Read(vector);
        PC = (ushort)(lo | Read(vector + 1) << 8);
    }
}
