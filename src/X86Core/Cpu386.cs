using NesCore;

namespace X86Core;

/// <summary>
/// The Intel 80386 (DX): real mode, protected mode with paging, virtual-8086 mode, task switching, call / interrupt / trap / task
/// gates, the I/O permission bitmap, debug and test registers as storage, and the 80387 FPU (<see cref="Fpu387"/>) on the
/// coprocessor opcodes. An instruction-stepped interpreter: <see cref="Step"/> runs one instruction (or takes one interrupt) and
/// adds its clocks, from Intel's published 386 instruction timings (including the "m" of transfers: the components of the next
/// instruction), to <see cref="Cycles"/>. Sources: Intel 80386 Programmer's Reference Manual (1986), 80386 Hardware Reference
/// Manual, 80387 Programmer's Reference Manual; checked against the public SingleStepTests 80386 suite
/// (docs/cleanroom/FMTOWNS.md).
/// </summary>
/// <remarks>
/// Faults (a limit, privilege, page or opcode exception) are thrown out of the instruction as <see cref="CpuFault"/> and caught at
/// the instruction boundary: EIP, ESP and EFLAGS go back to their values at the start of the instruction, and the exception is
/// delivered. Instructions read every operand and check every descriptor before they change a register, so a fault leaves
/// nothing half done. Physical memory the board maps with <see cref="MapMemory"/> is read and written directly; everything else
/// goes to <see cref="IX86Bus"/>.
/// </remarks>
public sealed partial class Cpu386
{
    /// <summary>EFLAGS bits.</summary>
    public const uint CF = 1, PF = 4, AF = 0x10, ZF = 0x40, SF = 0x80, TF = 0x100, IF = 0x200, DF = 0x400, OF = 0x800,
        IoplMask = 0x3000, NT = 0x4000, RF = 0x10000, VM = 0x20000;
    /// <summary>The bits of EFLAGS the 386 implements (bit 1 always reads 1).</summary>
    public const uint FlagsMask = 0x37FD7;
    /// <summary>Segment register numbers, in the order of the ModR/M reg field.</summary>
    public const int ES = 0, CS = 1, SS = 2, DS = 3, FS = 4, GS = 5;
    /// <summary>General register numbers, in the order of the ModR/M reg field.</summary>
    public const int EAX = 0, ECX = 1, EDX = 2, EBX = 3, ESP = 4, EBP = 5, ESI = 6, EDI = 7;
    /// <summary>CR0 bits.</summary>
    public const uint CrPE = 1, CrMP = 2, CrEM = 4, CrTS = 8, CrET = 0x10, CrPG = 0x80000000;

    [NonState] IX86Bus _bus;

    /// <summary>EAX, ECX, EDX, EBX, ESP, EBP, ESI, EDI.</summary>
    public readonly uint[] Regs = new uint[8];
    /// <summary>The instruction pointer (offset in CS).</summary>
    public uint Eip;
    /// <summary>EFLAGS; write it through <see cref="SetFlags"/> from outside the CPU.</summary>
    public uint Eflags = 2;
    /// <summary>Control registers CR0, CR2 (page-fault address), CR3 (page directory base).</summary>
    public uint Cr0 = CrET, Cr2, Cr3;
    /// <summary>Debug registers DR0-DR7 (stored; breakpoints are not raised).</summary>
    public readonly uint[] Dr = new uint[8];
    /// <summary>Test registers TR6, TR7 (stored).</summary>
    public readonly uint[] Tr = new uint[8];
    /// <summary>The current privilege level (0 in real mode, 3 in virtual-8086 mode).</summary>
    public int Cpl;
    /// <summary>Clocks run since power on.</summary>
    public long Cycles;
    /// <summary>The Lua hook (NesCore.Scripting); null when no script hooks this processor.</summary>
    [NonState] public NesCore.Scripting.ScriptCpuHook? Script;
    /// <summary>The INTR line from the interrupt controller (level, sampled at instruction boundaries while IF is set).</summary>
    public bool Intr;
    /// <summary>HLT is waiting for an interrupt.</summary>
    public bool Halted;
    /// <summary>A rising edge on NMI waits to be taken.</summary>
    public bool NmiPending;
    /// <summary>NMI is being handled (blocks further NMIs until IRET).</summary>
    bool _inNmi;
    /// <summary>Interrupts are held off for one instruction (after STI, MOV SS, POP SS).</summary>
    bool _shadow;
    /// <summary>The instruction was a software interrupt (it saved TF and cleared it: no single-step trap after it).</summary>
    [NonState] bool _noTrap;
    /// <summary>A taken transfer adds the next instruction's components to its time ("m" in Intel's tables).</summary>
    bool _addM;

    /// <summary>The 80387.</summary>
    public readonly Fpu387 Fpu = new();
    /// <summary>A 387 is fitted (ESC opcodes otherwise raise #NM when CR0.EM is set, else are ignored).</summary>
    [NonState] public bool HasFpu = true;

    // ------------------------------------------------------------- decode state of the instruction being run
    [NonState] bool _o32, _a32;
    [NonState] int _segOvr;
    [NonState] int _rep;
    [NonState] bool _lock;
    [NonState] int _mod, _reg, _rm;
    [NonState] uint _ea;
    [NonState] int _eaSeg;
    [NonState] uint _startEip, _startEsp, _startFlags;
    [NonState] int _comp;

    /// <summary>The one fault object this CPU throws (per instance: cores on other threads have their own).</summary>
    [NonState] readonly CpuFault _fault = new();
    /// <summary>Sees each fault an instruction raises (vector, error code; CS:EIP still point at the instruction): the
    /// investigation tools' hook, null normally.</summary>
    [NonState] public Action<int, uint>? FaultHook;
    /// <summary>Called before each instruction (the investigation tools' execution trace; null normally).</summary>
    [NonState] public Action? StepHook;

    /// <summary>Makes a CPU wired to <paramref name="bus"/>, in the reset state.</summary>
    public Cpu386(IX86Bus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        Reset();
    }

    /// <summary>Connects the CPU to another bus (tests).</summary>
    public void Attach(IX86Bus bus) => _bus = bus ?? throw new ArgumentNullException(nameof(bus));

    /// <summary>The RESET line: real mode at F000:FFF0 with CS's base at FFFF0000h, EDX holding the component and revision id
    /// (0303h: a 386DX of the D-step), the FPU initialised.</summary>
    public void Reset()
    {
        Array.Clear(Regs);
        Regs[EDX] = 0x0303;
        Eflags = 2;
        Cr0 = CrET; Cr2 = Cr3 = 0;
        Array.Clear(Dr);
        Dr[6] = 0xFFFF0FF0; Dr[7] = 0x400;
        Cpl = 0;
        for (int s = 0; s < 6; s++) SetSegReal(s, 0, 0, 0xFFFF);
        SetSegReal(CS, 0xF000, 0xFFFF0000, 0xFFFF);
        Eip = 0xFFF0;
        GdtBase = 0; GdtLimit = 0xFFFF;
        IdtBase = 0; IdtLimit = 0x3FF;
        LdtSel = 0; LdtBase = 0; LdtLimit = 0xFFFF;
        TrSel = 0; TrBase = 0; TrLimit = 0xFFFF; TrType = 3;
        Halted = NmiPending = _inNmi = _shadow = _addM = false;
        Fpu.Init();
        FlushTlb();
    }

    /// <summary>Sets up a real-mode register state for a test rig: general registers in the order EAX, EBX, ECX, EDX, ESI, EDI,
    /// EBP, ESP; selectors ES, CS, SS, DS, FS, GS (bases = selector x 16, 64 KB limits).</summary>
    public void LoadRealModeTest(uint cr0, ReadOnlySpan<uint> gp, ReadOnlySpan<uint> segs, uint eip, uint eflags)
    {
        Cr0 = (cr0 & (CrMP | CrEM | CrTS)) | CrET;
        Regs[EAX] = gp[0]; Regs[EBX] = gp[1]; Regs[ECX] = gp[2]; Regs[EDX] = gp[3];
        Regs[ESI] = gp[4]; Regs[EDI] = gp[5]; Regs[EBP] = gp[6]; Regs[ESP] = gp[7];
        for (int s = 0; s < 6; s++) SetSegReal(s, (ushort)segs[s], (segs[s] & 0xFFFF) << 4, 0xFFFF);
        Eip = eip;
        SetFlags(eflags);
        FlushTlb();
    }

    /// <summary>Protected mode is on (CR0.PE).</summary>
    public bool Protected => (Cr0 & CrPE) != 0;
    /// <summary>Virtual-8086 mode (EFLAGS.VM in protected mode).</summary>
    public bool V86 => (Eflags & VM) != 0;
    /// <summary>The I/O privilege level.</summary>
    public int Iopl => (int)((Eflags >> 12) & 3);

    /// <summary>Writes EFLAGS (the reserved bits keep their fixed values).</summary>
    public void SetFlags(uint value) => Eflags = (value & FlagsMask) | 2;

    /// <summary>Raises NMI (edge).</summary>
    public void Nmi() => NmiPending = true;

    /// <summary>Runs instructions until <see cref="Cycles"/> reaches <paramref name="until"/> (or past it by the last instruction).</summary>
    public void Run(long until)
    {
        while (Cycles < until) Step();
    }

    /// <summary>Runs one instruction or takes one interrupt; returns the clocks it took.</summary>
    public int Step()
    {
        long start = Cycles;
        if (!_shadow)
        {
            if (NmiPending && !_inNmi)
            {
                NmiPending = false; _inNmi = true; Halted = false;
                ExternalInterrupt(2);
                return (int)(Cycles - start);
            }
            if (Intr && (Eflags & IF) != 0)
            {
                Halted = false;
                byte vector = _bus.InterruptAck();
                ExternalInterrupt(vector);
                return (int)(Cycles - start);
            }
        }
        if (Halted)
        {
            Cycles += 4;
            return 4;
        }
        _shadow = false;
        bool trap = (Eflags & TF) != 0;
        _startEip = Eip; _startEsp = Regs[ESP]; _startFlags = Eflags;
        _noTrap = false;
        StepHook?.Invoke();
        Debug?.Exec(SegBase[CS] + Eip); // the processor debugger (Cpu386.Debug.cs), at linear addresses
        Script?.Exec(SegBase[CS] + Eip); // Lua exec hooks (NesCore.Scripting), at linear addresses
        try
        {
            Execute();
            if (trap && !_noTrap) DebugTrap();
        }
        catch (CpuFault f)
        {
            Eip = _startEip; Regs[ESP] = _startEsp; Eflags = _startFlags;
            FaultHook?.Invoke(f.Vector, f.Error);
            DeliverException(f.Vector, f.HasError, f.Error);
        }
        return (int)(Cycles - start);
    }

    void DebugTrap()
    {
        Dr[6] |= 0x4000;
        try { Interrupt(1, IntKind.Exception, false, 0); }
        catch (CpuFault f) { DeliverException(f.Vector, f.HasError, f.Error); }
    }

    void ExternalInterrupt(int vector)
    {
        _startEip = Eip; _startEsp = Regs[ESP]; _startFlags = Eflags;
        try { Interrupt(vector, IntKind.External, false, 0); }
        catch (CpuFault f)
        {
            Eip = _startEip; Regs[ESP] = _startEsp; Eflags = _startFlags;
            DeliverException(f.Vector, f.HasError, f.Error);
        }
    }

    /// <summary>Delivers an exception, turning a second fault during its delivery into a double fault and a fault during the
    /// double fault into shutdown (the board resets the CPU).</summary>
    void DeliverException(int vector, bool hasError, uint error)
    {
        for (int tries = 0; tries < 3; tries++)
        {
            try
            {
                Interrupt(vector, IntKind.Exception, hasError, error);
                return;
            }
            catch (CpuFault f)
            {
                Eip = _startEip; Regs[ESP] = _startEsp; Eflags = _startFlags;
                if (vector == 8) break;
                bool firstContrib = vector is 0 or 10 or 11 or 12 or 13;
                bool secondContrib = f.Vector is 0 or 10 or 11 or 12 or 13;
                if (firstContrib && secondContrib || vector == 14 && (secondContrib || f.Vector == 14))
                {
                    vector = 8; hasError = true; error = 0;
                }
                else
                {
                    vector = f.Vector; hasError = f.HasError; error = f.Error;
                }
            }
        }
        Halted = true;
        Eflags &= ~IF;
        _bus.Shutdown();
    }

    // ------------------------------------------------------------- faults

    /// <summary>Raises exception <paramref name="vector"/> without an error code.</summary>
    CpuFault Exc(int vector)
    {
        _fault.Vector = vector; _fault.HasError = false; _fault.Error = 0;
        return _fault;
    }

    /// <summary>Raises exception <paramref name="vector"/> with an error code.</summary>
    CpuFault Exc(int vector, uint error)
    {
        _fault.Vector = vector; _fault.HasError = true; _fault.Error = error;
        return _fault;
    }

    /// <summary>#GP with an error code (a selector or 0).</summary>
    CpuFault Gp(uint error = 0) => Exc(13, error);

    /// <summary>#UD, invalid opcode.</summary>
    CpuFault Ud() => Exc(6);
}

/// <summary>A processor exception thrown out of the instruction being run; caught in <see cref="Cpu386.Step"/>. One preallocated
/// instance: exceptions are rare and the normal path never throws.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1064", Justification = "never leaves the CPU: thrown and caught inside Step")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Design", "CA1032", Justification = "internal control-flow exception with fixed fields")]
sealed class CpuFault : Exception
{
    public int Vector;
    public bool HasError;
    public uint Error;

    public CpuFault() : base("386 exception") { }
}
