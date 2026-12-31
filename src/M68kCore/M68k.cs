using NesCore;

namespace M68kCore;

/// <summary>
/// The Motorola 68000, instruction-stepped with exact clock totals: every instruction and addressing mode, the two-word prefetch
/// queue (IR / IRC), group 0 exceptions (address error with its 7-word stack frame), group 1 and 2 exceptions (trace,
/// interrupts with autovectors or vectors, illegal and unimplemented opcodes, privilege violation, TRAP, TRAPV, CHK, divide by
/// zero), STOP, RESET and the double-fault halt. Sources: Motorola's M68000 programmer's reference manual and user's manual
/// (instruction timing tables) and the public SingleStepTests 680x0 data (docs/cleanroom/MDCORE.md).
/// </summary>
/// <remarks>
/// <see cref="Step"/> runs one instruction (or takes one exception) and returns its clocks; <see cref="Cycles"/> advances by each
/// bus cycle's length (4 clocks plus the device's wait states) before the bus sees that cycle, and by internal cycles between
/// them, so devices can catch up on access. Between instructions <see cref="IR"/> holds the opcode at <see cref="PC"/> and
/// <see cref="IRC"/> the word after it, as the real prefetch queue does; code that changes memory under the queue sees the
/// stale words, as on the chip.
/// </remarks>
public sealed partial class M68k
{
    const ushort FlagC = 1, FlagV = 2, FlagZ = 4, FlagN = 8, FlagX = 16, FlagS = 0x2000, FlagT = 0x8000;
    const ushort SrMask = 0xA71F;

    [NonState] IM68kBus _bus;

    /// <summary>Data registers D0-D7.</summary>
    public readonly uint[] D = new uint[8];
    /// <summary>Address registers A0-A7; A7 is the active stack pointer (the supervisor one while S is set, else the user one).</summary>
    public readonly uint[] A = new uint[8];
    /// <summary>The user stack pointer while the CPU is in supervisor mode (in user mode the live one is A7 and this is stale).</summary>
    public uint USP;
    /// <summary>The supervisor stack pointer while the CPU is in user mode (in supervisor mode the live one is A7 and this is stale).</summary>
    public uint SSP;
    /// <summary>The status register (T, S, interrupt mask, X N Z V C). Write it through <see cref="SetSR"/> to switch stacks.</summary>
    public ushort SR;
    /// <summary>The address of the next instruction to run (the one in <see cref="IR"/>).</summary>
    public uint PC;
    /// <summary>The prefetch queue: the opcode at <see cref="PC"/> and the word at PC + 2.</summary>
    public ushort IR, IRC;
    /// <summary>Clocks run since power on.</summary>
    public long Cycles;
    /// <summary>The interrupt priority level on the IPL lines (0 = none, 7 = non-maskable, taken on its rising edge).</summary>
    public int IrqLevel;
    /// <summary>STOP is waiting for an interrupt (or trace).</summary>
    public bool Stopped;
    /// <summary>A bus or address error during group 0 exception processing (a double fault) halted the CPU until reset.</summary>
    public bool Halted;
    /// <summary>TAS writes its result back. The Mega Drive's bus does not complete TAS's write cycle, so it sets this false.</summary>
    [NonState] public bool TasWriteBack = true;
    /// <summary>Called for a line-A opcode (Axxxh) with the opcode and its address before the line-A exception is taken: a built-in
    /// firmware implements its routines in C# behind such opcodes (the Sega CD BIOS calls). <see cref="LineAResult.Exception"/>
    /// takes the exception as usual (a game's own line-A use).</summary>
    [NonState] public Func<ushort, uint, LineAResult>? LineAHook;

    /// <summary>The previous interrupt level seen at an instruction boundary, for the level-7 edge.</summary>
    int _lastIrq;
    /// <summary>A rising edge to level 7 waits to be taken.</summary>
    bool _nmiEdge;
    /// <summary>The interrupt level rose during the instruction just run, too late in it to be seen at its end: the level is
    /// first looked at after the next instruction (<see cref="IrqRoseLate"/>).</summary>
    bool _irqLate;

    /// <summary>The device raising the IPL lines did so in the instruction's last bus cycle (a write that enables an interrupt
    /// already pending): the 68000 samples the lines before that cycle ends, so it takes the interrupt only after the next
    /// instruction.</summary>
    public void IrqRoseLate() => _irqLate = true;

    /// <summary>Address of the next word the prefetch reads (PC + 4 between instructions).</summary>
    [NonState] uint _fp;
    /// <summary>Group 0 exception processing (stacking and vector fetch) is running: another fault halts the CPU.</summary>
    [NonState] bool _inGroup0;
    /// <summary>The instruction ended in an exception that suppresses the trace of that instruction.</summary>
    [NonState] bool _noTrace;
    /// <summary>The faulting access of an address error: address, read (not write), program space (instruction fetch).</summary>
    [NonState] uint _faultAddr;
    [NonState] bool _faultRead, _faultProgram;
    /// <summary>The opcode being executed (IR moves on to the next one at the instruction's last prefetch).</summary>
    [NonState] ushort _ird;

    static readonly AddressFault Fault = new();

    /// <summary>Thrown out of an instruction by an access at an odd address; the CPU catches it at the instruction boundary and
    /// takes the address error exception. Preallocated: address errors are rare, and normal execution never throws.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1064", Justification = "never leaves the CPU: thrown and caught inside Step")]
    sealed class AddressFault : Exception
    {
        public AddressFault() : base("68000 address error") { }
    }

    public M68k(IM68kBus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        _codePages = bus as IM68kCodePages;
    }

    /// <summary>Connects the CPU to another bus (tests, a console that rebuilds its bus, a state load) and forgets the code
    /// pages (M68k.Code.cs).</summary>
    public void Attach(IM68kBus bus)
    {
        _bus = bus ?? throw new ArgumentNullException(nameof(bus));
        _codePages = bus as IM68kCodePages;
        InvalidateCode();
    }

    /// <summary>The supervisor stack pointer, whichever register holds it now.</summary>
    public uint SupervisorSp
    {
        get => (SR & FlagS) != 0 ? A[7] : SSP;
        set { if ((SR & FlagS) != 0) A[7] = value; else SSP = value; }
    }

    /// <summary>The user stack pointer, whichever register holds it now.</summary>
    public uint UserSp
    {
        get => (SR & FlagS) != 0 ? USP : A[7];
        set { if ((SR & FlagS) != 0) USP = value; else A[7] = value; }
    }

    /// <summary>Writes the status register (unused bits read 0); a change of the S bit swaps A7 with the other stack pointer.</summary>
    public void SetSR(ushort value)
    {
        value &= SrMask;
        if (((SR ^ value) & FlagS) != 0)
        {
            if ((value & FlagS) != 0) { USP = A[7]; A[7] = SSP; }
            else { SSP = A[7]; A[7] = USP; }
        }
        SR = value;
    }

    /// <summary>The reset exception (power on or the /RESET and /HALT lines): supervisor mode, trace off, interrupt mask 7, the
    /// supervisor stack pointer from vector 0 and PC from vector 1, then the prefetch from PC: 40 clocks (6 reads).</summary>
    public void Reset()
    {
        InvalidateCode();
        Halted = Stopped = false;
        _nmiEdge = _irqLate = false;
        _lastIrq = 0;
        SetSR((ushort)(FlagS | 0x0700 | (SR & 0x1F)));
        Cycles += 16;
        uint ssp = (uint)_bus.Read16(0) << 16; Cycles += 4;
        ssp |= _bus.Read16(2); Cycles += 4;
        uint pc = (uint)_bus.Read16(4) << 16; Cycles += 4;
        pc |= _bus.Read16(6); Cycles += 4;
        A[7] = ssp;
        _inGroup0 = true;
        try { Jump(pc); }
        catch (AddressFault) { Halted = true; }
        _inGroup0 = false;
        PC = _fp - 4;
    }

    /// <summary>Loads the prefetch queue from memory at <see cref="PC"/> without timing (debuggers and tests that set PC).</summary>
    public void Refill()
    {
        IR = _bus.Read16(PC & 0xFFFFFE);
        IRC = _bus.Read16((PC + 2) & 0xFFFFFE);
    }

    /// <summary>Runs one instruction, or takes one pending interrupt, and returns the clocks used (also added to
    /// <see cref="Cycles"/>). A stopped or halted CPU idles 4 clocks per call.</summary>
    public int Step()
    {
        long start = Cycles;
        if (Halted) { Cycles += 4; return 4; }
        int level = IrqLevel;
        if (_irqLate) { _irqLate = false; level = _lastIrq; }
        if (level == 7 && _lastIrq != 7) _nmiEdge = true;
        _lastIrq = level;
        if (level > ((SR >> 8) & 7) || (level == 7 && _nmiEdge))
        {
            if (level == 7) _nmiEdge = false;
            Stopped = false;
            _fp = PC + 4;
            _ird = IR;
            try { Interrupt(level); }
            catch (AddressFault) { AddressError(); }
            PC = _fp - 4;
            return (int)(Cycles - start);
        }
        if (Stopped) { Cycles += 4; return 4; }
        Debug?.Exec(PC & 0xFFFFFF);
        Script?.Exec(PC & 0xFFFFFF);
        bool trace = (SR & FlagT) != 0;
        _noTrace = false;
        _fp = PC + 4;
        _ird = IR;
        try
        {
            Execute(IR);
            if (trace && !_noTrace) Group12(9, _fp - 4, 4);
        }
        catch (AddressFault) { AddressError(); }
        PC = _fp - 4;
        return (int)(Cycles - start);
    }

    // ---------------------------------------------------------------- bus

    /// <summary>Raises an address error for an odd word or long access.</summary>
    void Odd(uint address, bool read, bool program)
    {
        _faultAddr = address;
        _faultRead = read;
        _faultProgram = program;
        throw Fault;
    }

    byte ReadB(uint a)
    {
        Cycles += 4;
        byte v = _bus.Read8(a & 0xFFFFFF);
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, v, false, 1);
        if (Script is { Access: true } s) v = (byte)s.Read(a & 0xFFFFFF, v, 1);
        return v;
    }

    ushort ReadW(uint a)
    {
        if ((a & 1) != 0) Odd(a, true, false);
        Cycles += 4;
        ushort v = _bus.Read16(a & 0xFFFFFF);
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, v, false, 2);
        if (Script is { Access: true } s) v = (ushort)s.Read(a & 0xFFFFFF, v, 2);
        return v;
    }

    uint ReadL(uint a)
    {
        if ((a & 1) != 0) Odd(a, true, false);
        Cycles += 4;
        uint hi = _bus.Read16(a & 0xFFFFFF);
        Cycles += 4;
        uint v = hi << 16 | _bus.Read16((a + 2) & 0xFFFFFF);
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, (int)v, false, 4);
        if (Script is { Access: true } s) v = (uint)s.Read(a & 0xFFFFFF, (int)v, 4);
        return v;
    }

    void WriteB(uint a, uint v)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, (int)v, true, 1);
        if (Script is { Access: true } s) s.Write(a & 0xFFFFFF, (int)v, 1);
        Cycles += 4;
        _bus.Write8(a & 0xFFFFFF, (byte)v);
    }

    void WriteW(uint a, uint v)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, (int)v, true, 2);
        if (Script is { Access: true } s) s.Write(a & 0xFFFFFF, (int)v, 2);
        if ((a & 1) != 0) Odd(a, false, false);
        Cycles += 4;
        _bus.Write16(a & 0xFFFFFF, (ushort)v);
    }

    /// <summary>A long write, high word first.</summary>
    void WriteL(uint a, uint v)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, (int)v, true, 4);
        if (Script is { Access: true } s) s.Write(a & 0xFFFFFF, (int)v, 4);
        if ((a & 1) != 0) Odd(a, false, false);
        Cycles += 4;
        _bus.Write16(a & 0xFFFFFF, (ushort)(v >> 16));
        Cycles += 4;
        _bus.Write16((a + 2) & 0xFFFFFF, (ushort)v);
    }

    /// <summary>A long write, low word first (pushes and -(An) destinations).</summary>
    void WriteLDown(uint a, uint v)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, (int)v, true, 4);
        if (Script is { Access: true } s) s.Write(a & 0xFFFFFF, (int)v, 4);
        if ((a & 1) != 0) Odd(a + 2, false, false);
        Cycles += 4;
        _bus.Write16((a + 2) & 0xFFFFFF, (ushort)v);
        Cycles += 4;
        _bus.Write16(a & 0xFFFFFF, (ushort)(v >> 16));
    }

    /// <summary>Takes the extension word in IRC and refills it from the next address.</summary>
    ushort FetchExt()
    {
        ushort v = IRC;
        IRC = ReadProgram(_fp);
        _fp += 2;
        return v;
    }

    /// <summary>The prefetch that ends an instruction: IR gets IRC, IRC the next word.</summary>
    void Prefetch()
    {
        IR = IRC;
        IRC = ReadProgram(_fp);
        _fp += 2;
    }

    /// <summary>Continues at <paramref name="target"/>: two fetches fill the queue.</summary>
    void Jump(uint target)
    {
        _fp = target;
        IR = ReadProgram(_fp);
        _fp += 2;
        IRC = ReadProgram(_fp);
        _fp += 2;
    }

    /// <summary>JSR and BSR: the first fetch from the target comes before the return address is pushed (a target at an odd
    /// address faults with nothing pushed), then the second.</summary>
    void JumpPush(uint target, uint ret)
    {
        _fp = target;
        ushort first = ReadProgram(_fp);
        _fp += 2;
        uint sp = A[7] - 4;
        A[7] = sp;
        WriteLDown(sp, ret);
        IR = first;
        IRC = ReadProgram(_fp);
        _fp += 2;
    }

    // ---------------------------------------------------------------- exceptions

    /// <summary>Enters supervisor mode with trace off and returns the SR from before.</summary>
    ushort EnterSupervisor()
    {
        ushort old = SR;
        SetSR((ushort)((SR | FlagS) & ~FlagT));
        return old;
    }

    /// <summary>A group 1 or 2 exception: <paramref name="before"/> internal clocks, the 3-word frame (SR, then the return
    /// <paramref name="pc"/>), the vector, then the prefetch from the handler (30 clocks after <paramref name="before"/>).</summary>
    void Group12(int vector, uint pc, int before)
    {
        Stopped = false;
        ushort old = EnterSupervisor();
        Cycles += before + 2;
        Push3(old, pc);
        Jump(ReadL((uint)vector << 2));
    }

    void Push3(ushort sr, uint pc)
    {
        uint sp = A[7] - 6;
        A[7] = sp;
        WriteW(sp + 4, pc);
        WriteW(sp, sr);
        WriteW(sp + 2, pc >> 16);
    }

    /// <summary>Interrupt acknowledge: 44 clocks with an immediate acknowledge.</summary>
    void Interrupt(int level)
    {
        ushort old = EnterSupervisor();
        SR = (ushort)((SR & 0xF8FF) | (level << 8));
        Cycles += 6;
        Cycles += 4;
        int v = _bus.InterruptAck(level);
        if (v < 0) v = 24 + level;
        Cycles += 4;
        Push3(old, PC);
        Cycles += 2;
        Jump(ReadL((uint)v << 2));
    }

    /// <summary>The address error exception: the 7-word group 0 frame (access information, access address, the instruction
    /// register, SR, PC), vector 3. A second fault while that runs halts the CPU.</summary>
    void AddressError()
    {
        if (_inGroup0) { Halted = true; _inGroup0 = false; return; }
        _inGroup0 = true;
        try
        {
            uint addr = _faultAddr;
            bool super = (SR & FlagS) != 0;
            int fc = (super ? 4 : 0) | (_faultProgram ? 2 : 1);
            ushort info = (ushort)((_ird & 0xFFE0) | (_faultRead ? 0x10 : 0) | (_faultProgram ? 0x08 : 0) | fc);
            uint pc = FaultPc;
            ushort old = EnterSupervisor();
            Cycles += 6;
            uint sp = A[7] - 14;
            A[7] = sp;
            WriteW(sp + 12, pc);
            WriteW(sp + 8, old);
            WriteW(sp + 10, pc >> 16);
            WriteW(sp + 6, _ird);
            WriteW(sp + 4, addr);
            WriteW(sp, info);
            WriteW(sp + 2, addr >> 16);
            Jump(ReadL(3 << 2));
        }
        catch (AddressFault) { Halted = true; }
        _inGroup0 = false;
        _noTrace = true;
    }

    /// <summary>The PC an address error stacks: the address the prefetch had reached, less 2.</summary>
    uint FaultPc => _fp - 4;

    // ---------------------------------------------------------------- flags and helpers

    static uint Mask(int size) => size == 0 ? 0xFFu : size == 1 ? 0xFFFFu : 0xFFFFFFFFu;
    static uint Msb(int size) => size == 0 ? 0x80u : size == 1 ? 0x8000u : 0x80000000u;

    /// <summary>N and Z from a result, V and C cleared, X kept (moves and logic operations).</summary>
    void SetLogic(uint value, int size)
    {
        int f = SR & (0xFFE0 | FlagX);
        if ((value & Mask(size)) == 0) f |= FlagZ;
        if ((value & Msb(size)) != 0) f |= FlagN;
        SR = (ushort)f;
    }

    bool Condition(int cc)
    {
        int sr = SR;
        bool c = (sr & FlagC) != 0, v = (sr & FlagV) != 0, z = (sr & FlagZ) != 0, n = (sr & FlagN) != 0;
        return cc switch
        {
            0 => true,
            1 => false,
            2 => !c && !z,
            3 => c || z,
            4 => !c,
            5 => c,
            6 => !z,
            7 => z,
            8 => !v,
            9 => v,
            10 => !n,
            11 => n,
            12 => n == v,
            13 => n != v,
            14 => !z && n == v,
            _ => z || n != v,
        };
    }

    /// <summary>Writes the low byte, word or all of data register <paramref name="r"/>.</summary>
    void SetD(int r, uint v, int size)
    {
        uint m = Mask(size);
        D[r] = (D[r] & ~m) | (v & m);
    }
}
