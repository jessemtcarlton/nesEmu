using NesCore;

namespace Mos6502Core;

/// <summary>
/// The MOS 6502 family: the NMOS 6502 (and its 6507 / 6510 packages) with decimal mode and every undocumented opcode, the
/// 65SC02, and the Rockwell and WDC 65C02. Cycle by cycle on the bus: every cycle is one <see cref="IMos6502Bus.Read"/> or
/// <see cref="IMos6502Bus.Write"/>, dummy accesses included, in the chip's order. Sources: the MOS and WDC data sheets and the
/// public documents listed in docs/cleanroom/MOS6502.md.
/// </summary>
/// <remarks>
/// <see cref="Step"/> runs one instruction (or one interrupt, reset or halted cycle) and returns the cycles it took. Interrupts
/// are sampled at the end of every cycle; an instruction takes an interrupt that was asserted by the end of its next-to-last
/// cycle (so CLI / SEI / PLP change the I flag one instruction late and RTI at once, and a taken branch that stays on its page
/// does not look again in its last cycle). NMI is edge-triggered (<see cref="NmiLine"/> going active), IRQ is a level
/// (<see cref="IrqLine"/>). <see cref="Rdy"/> low stops the CPU on its next read cycle, repeating that read until it is high
/// again (writes go ahead, as on the NMOS chip). <see cref="SetOverflow"/> is the SO pin.
/// </remarks>
public sealed partial class Mos6502
{
    public const byte FlagC = 0x01, FlagZ = 0x02, FlagI = 0x04, FlagD = 0x08, FlagB = 0x10, FlagU = 0x20, FlagV = 0x40, FlagN = 0x80;

    [NonState] IMos6502Bus _bus;
    [NonState] readonly Mos6502Variant _variant;
    [NonState] readonly bool _cmos, _bitOps, _wdc;

    public byte A, X, Y, S, P;
    public ushort PC;
    /// <summary>The Lua hook (NesCore.Scripting); null when no script hooks this processor. Every bus read is reported (opcode
    /// and dummy reads too), as on the NES.</summary>
    [NonState] public NesCore.Scripting.ScriptCpuHook? Script;
    /// <summary>The maskable interrupt line, active when true (the OR of the devices that pull /IRQ low).</summary>
    public bool IrqLine;
    /// <summary>The non-maskable interrupt line, active when true; going active is latched as <see cref="NmiPending"/>.</summary>
    public bool NmiLine;
    /// <summary>An NMI edge that has not been taken yet.</summary>
    public bool NmiPending;
    /// <summary>The RDY input: false stops the CPU on its next read cycle.</summary>
    public bool Rdy = true;
    /// <summary>The NMOS CPU executed a halting opcode (KIL / JAM): only a reset starts it again.</summary>
    public bool Jammed;
    /// <summary>The 65C02 executed WAI and waits for an interrupt.</summary>
    public bool Waiting;
    /// <summary>The WDC 65C02 executed STP: only a reset starts it again.</summary>
    public bool Stopped;
    /// <summary>Cycles run since power on.</summary>
    public long Cycles;

    bool _nmiLast, _irqPrev, _irqCur, _nmiPrev, _nmiCur, _resetPending;

    public Mos6502(IMos6502Bus bus, Mos6502Variant variant = Mos6502Variant.Nmos)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        _variant = variant;
        _cmos = variant != Mos6502Variant.Nmos;
        _bitOps = variant is Mos6502Variant.Rockwell65C02 or Mos6502Variant.Wdc65C02;
        _wdc = variant == Mos6502Variant.Wdc65C02;
        PowerOn();
    }

    /// <summary>Which 6502 this is.</summary>
    public Mos6502Variant Variant => _variant;

    /// <summary>Connects the CPU to another bus (tests).</summary>
    public void Attach(IMos6502Bus bus) => _bus = bus ?? throw new ArgumentNullException(nameof(bus));

    /// <summary>Power on: registers cleared (undefined on the chip; fixed here so emulation repeats), then the reset sequence
    /// runs at the next <see cref="Step"/>.</summary>
    public void PowerOn()
    {
        A = X = Y = 0;
        S = 0;
        P = FlagU | FlagI;
        PC = 0;
        IrqLine = NmiLine = NmiPending = _nmiLast = false;
        Rdy = true;
        Cycles = 0;
        Reset();
    }

    /// <summary>The /RESET line: the CPU runs its 7-cycle reset sequence at the next <see cref="Step"/> (three stack reads that
    /// move S down by 3, I set, the vector at FFFCh; the CMOS parts also clear D).</summary>
    public void Reset()
    {
        _resetPending = true;
        Jammed = Waiting = Stopped = false;
        _irqPrev = _irqCur = _nmiPrev = _nmiCur = false;
    }

    /// <summary>The SO pin's falling edge: sets V.</summary>
    public void SetOverflow() => P |= FlagV;

    /// <summary>Starts executing at <paramref name="pc"/> without the reset sequence (tests, and the built-in firmware
    /// replacements that set up the post-boot state themselves).</summary>
    public void Jump(ushort pc)
    {
        PC = pc;
        _resetPending = false;
        Jammed = Waiting = Stopped = false;
    }

    /// <summary>Runs one instruction, or one interrupt / reset sequence, or one cycle of a halted CPU; returns the cycles taken.</summary>
    public int Step()
    {
        long start = Cycles;
        if (_resetPending)
        {
            _resetPending = false;
            RunReset();
        }
        else if (Jammed || Stopped)
        {
            Read(0xFFFF);
        }
        else if (Waiting)
        {
            // WAI: the CPU idles until an interrupt line is active; with I set an IRQ only wakes it (no interrupt is taken)
            Read(PC);
            if (NmiPending || IrqLine) Waiting = false;
        }
        else if (_nmiPrev || _irqPrev)
        {
            Interrupt(false);
        }
        else
        {
            Debug?.Exec(PC); // Mos6502.Debug.cs: breakpoints, stepping, the trace
            Script?.Exec(PC); // Lua exec hooks (NesCore.Scripting)
            Execute(Fetch());
        }
        return (int)(Cycles - start);
    }

    // ---------------------------------------------------------------- bus cycles

    byte Read(ushort address)
    {
        while (!Rdy)
        {
            Cycles++;
            _bus.Read(address);
            Poll();
        }
        Cycles++;
        byte v = _bus.Read(address);
        Poll();
        if (Script is { Access: true } s) v = (byte)s.Read(address, v);
        if (Debug is { WatchesAccess: true } d) d.Access(address, v, false);
        return v;
    }

    void Write(ushort address, byte value)
    {
        Cycles++;
        if (Script is { Access: true } s) s.Write(address, value);
        if (Debug is { WatchesAccess: true } d) d.Access(address, value, true);
        _bus.Write(address, value);
        Poll();
    }

    /// <summary>Samples the interrupt lines at the end of a cycle; an instruction looks at the samples of its next-to-last cycle.</summary>
    void Poll()
    {
        _irqPrev = _irqCur;
        _irqCur = IrqLine && (P & FlagI) == 0;
        if (NmiLine && !_nmiLast) NmiPending = true;
        _nmiLast = NmiLine;
        _nmiPrev = _nmiCur;
        _nmiCur = NmiPending;
    }

    byte Fetch() => Read(PC++);

    ushort FetchWord()
    {
        byte lo = Read(PC++);
        return (ushort)(lo | Read(PC++) << 8);
    }

    void Push(byte v) => Write((ushort)(0x100 | S--), v);
    byte Pull() => Read((ushort)(0x100 | ++S));

    // ---------------------------------------------------------------- reset and interrupts

    void RunReset()
    {
        Read(PC);
        Read(PC);
        Read((ushort)(0x100 | S--));
        Read((ushort)(0x100 | S--));
        Read((ushort)(0x100 | S--));
        P |= FlagI;
        if (_cmos) P &= unchecked((byte)~FlagD);
        byte lo = Read(0xFFFC);
        PC = (ushort)(lo | Read(0xFFFD) << 8);
        _irqPrev = _irqCur = _nmiPrev = _nmiCur = false;
    }

    /// <summary>The 7-cycle interrupt sequence: BRK (<paramref name="brk"/>, its signature byte already fetched) or a hardware
    /// IRQ / NMI (two dummy reads of PC). The vector is chosen when P is pushed, so an NMI that arrives during a BRK or IRQ
    /// sequence takes it over.</summary>
    void Interrupt(bool brk)
    {
        if (!brk)
        {
            Read(PC);
            Read(PC);
        }
        Push((byte)(PC >> 8));
        Push((byte)PC);
        bool nmi = NmiPending;
        if (nmi) NmiPending = false;
        Push((byte)(P | FlagU | (brk ? FlagB : 0)));
        P |= FlagI;
        if (_cmos) P &= unchecked((byte)~FlagD);
        ushort vector = nmi ? (ushort)0xFFFA : (ushort)0xFFFE;
        byte lo = Read(vector);
        PC = (ushort)(lo | Read((ushort)(vector + 1)) << 8);
        // the first instruction of the handler always runs before the next interrupt
        _irqPrev = _irqCur = _nmiPrev = _nmiCur = false;
    }

    // ---------------------------------------------------------------- flags

    void SetNz(byte v) => P = (byte)(P & ~(FlagN | FlagZ) | (v & FlagN) | (v == 0 ? FlagZ : 0));

    bool Flag(byte f) => (P & f) != 0;

    void SetFlag(byte f, bool on) => P = on ? (byte)(P | f) : (byte)(P & ~f);
}
