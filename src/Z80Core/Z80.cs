using NesCore;

namespace Z80Core;

/// <summary>
/// The Zilog Z80 (NMOS), instruction-stepped with exact T-state totals: every documented and undocumented opcode (the index
/// register halves, SLL, the DD CB / FD CB copies into a register, the ED mirrors, IN F,(C) and OUT (C),0), the X and Y flag
/// bits (bits 3 and 5) everywhere, the internal MEMPTR (WZ) register and its leak into BIT n,(HL), the Q latch behind SCF / CCF,
/// the block instructions' flags when they repeat, the R register, HALT, interrupt modes 0 / 1 / 2, NMI, the EI delay and the
/// LD A,I / LD A,R parity-flag quirk. Sources: Zilog's Z80 user manual and "The Undocumented Z80 Documented" (docs/cleanroom/SMSCORE.md).
/// </summary>
/// <remarks>
/// <see cref="Step"/> runs one instruction (or accepts one interrupt) and returns its T-states; <see cref="Cycles"/> advances by
/// each machine cycle's length before the bus sees that cycle, so peripherals can catch up on access. The register fields are
/// public for the console, the debugger and the single-step tests.
/// </remarks>
public sealed partial class Z80
{
    // Flag bits
    const byte FlagC = 0x01, FlagN = 0x02, FlagPV = 0x04, FlagX = 0x08, FlagH = 0x10, FlagY = 0x20, FlagZ = 0x40, FlagS = 0x80;

    [NonState] IZ80Bus _bus;

    public byte A, B, C, D, E, H, L, I, R;
    byte _f;
    /// <summary>The flag register. Writing it marks the instruction as one that changed the flags (the Q latch).</summary>
    public byte F { get => _f; set { _f = value; _flagsWritten = true; } }
    /// <summary>The alternate register set (AF', BC', DE', HL').</summary>
    public ushort AF2, BC2, DE2, HL2;
    public ushort IX, IY, SP, PC;
    /// <summary>The internal MEMPTR register: set by jumps, calls, indexed addressing and several loads; visible only through
    /// the X / Y flags of BIT n,(HL).</summary>
    public ushort WZ;
    public bool Iff1, Iff2;
    /// <summary>Interrupt mode 0, 1 or 2.</summary>
    public byte IM;
    /// <summary>The CPU executed HALT and waits for an interrupt (it keeps fetching without advancing PC).</summary>
    public bool Halted;
    /// <summary>The last instruction was EI: a maskable interrupt is not accepted before the next instruction.</summary>
    public bool EiDelay;
    /// <summary>The flags as the last instruction left them if it changed the flags, else 0 (SCF and CCF take X and Y from
    /// <c>(Q xor F) or A</c>).</summary>
    public byte Q;
    /// <summary>The last instruction was LD A,I or LD A,R: an interrupt accepted now clears the parity flag it copied from IFF2.</summary>
    public bool LastLdAir;
    /// <summary>The maskable interrupt line (level-triggered, held by the device until it is acknowledged in its own way).</summary>
    public bool IrqLine;
    /// <summary>A falling edge on NMI is waiting to be taken.</summary>
    public bool NmiPending;
    /// <summary>T-states run since power on.</summary>
    public long Cycles;

    /// <summary>Wait states the machine adds to every M1 cycle (opcode and prefix fetches, interrupt acknowledge): 0 on the Sega
    /// consoles, 1 on the MSX, whose bus logic stretches each M1 by one T-state.</summary>
    [NonState] public int M1Wait;

    [NonState] bool _flagsWritten;
    [NonState] byte _prevQ;
    /// <summary>0 = HL, 1 = IX, 2 = IY: the prefix of the instruction being decoded.</summary>
    [NonState] int _idx;

    public Z80(IZ80Bus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
        Reset();
    }

    /// <summary>Connects the CPU to another bus (tests).</summary>
    public void Attach(IZ80Bus bus) => _bus = bus ?? throw new ArgumentNullException(nameof(bus));

    /// <summary>The /RESET line: PC, I, R, IFF1/2 and the interrupt mode cleared; AF and SP set to FFFFh (the other registers
    /// keep what they had, which on power on is undefined).</summary>
    public void Reset()
    {
        PC = 0; I = 0; R = 0; IM = 0; Iff1 = Iff2 = false; Halted = false; EiDelay = false; LastLdAir = false;
        A = 0xFF; _f = 0xFF; SP = 0xFFFF; Q = 0; WZ = 0; NmiPending = false;
    }

    /// <summary>Power on: <see cref="Reset"/>, and the registers <see cref="Reset"/> leaves alone set to FFFFh as well (on the
    /// chip they are undefined; a fixed value keeps emulation repeatable), the interrupt lines released.</summary>
    public void PowerOn()
    {
        Reset();
        B = C = D = E = H = L = 0xFF;
        AF2 = BC2 = DE2 = HL2 = IX = IY = 0xFFFF;
        IrqLine = false;
    }

    public ushort AF { get => (ushort)(A << 8 | _f); set { A = (byte)(value >> 8); _f = (byte)value; } }
    public ushort BC { get => (ushort)(B << 8 | C); set { B = (byte)(value >> 8); C = (byte)value; } }
    public ushort DE { get => (ushort)(D << 8 | E); set { D = (byte)(value >> 8); E = (byte)value; } }
    public ushort HL { get => (ushort)(H << 8 | L); set { H = (byte)(value >> 8); L = (byte)value; } }

    /// <summary>Runs one instruction, or accepts a pending interrupt; returns the T-states taken.</summary>
    public int Step()
    {
        long start = Cycles;
        if (NmiPending)
        {
            NmiPending = false;
            AcceptNmi();
        }
        else if (IrqLine && Iff1 && !EiDelay)
        {
            AcceptIrq();
        }
        else
        {
            EiDelay = false;
            _prevQ = Q;
            _flagsWritten = false;
            LastLdAir = false;
            _idx = 0;
            if (Halted)
            {
                // HALT executes NOPs: an opcode fetch that is ignored, R counting
                Fetch();
                PC--;
            }
            else { Debug?.Exec(PC); Script?.Exec(PC); Execute(Fetch()); }
            Q = _flagsWritten ? _f : (byte)0;
        }
        return (int)(Cycles - start);
    }

    /// <summary>HALT leaves PC after itself; the interrupt returns there.</summary>
    void LeaveHalt() => Halted = false;

    void AcceptNmi()
    {
        LeaveHalt();
        if (LastLdAir) _f &= unchecked((byte)~FlagPV);
        LastLdAir = false; EiDelay = false; Q = 0;
        IncR();
        Cycles += 5;
        Iff1 = false;
        Push(PC);
        PC = 0x0066; WZ = PC;
    }

    void AcceptIrq()
    {
        LeaveHalt();
        if (LastLdAir) _f &= unchecked((byte)~FlagPV);
        LastLdAir = false; Q = 0;
        Iff1 = Iff2 = false;
        IncR();
        Cycles += M1Wait;
        byte data = _bus.InterruptData();
        switch (IM)
        {
            case 2:
                Cycles += 7;
                Push(PC);
                ushort vec = (ushort)(I << 8 | data);
                PC = (ushort)(Rd(vec) | Rd((ushort)(vec + 1)) << 8);
                break;
            default:
                // Mode 1 is RST 38h. Mode 0 executes the byte on the bus; the Sega consoles leave it at FFh (RST 38h), and any
                // other RST is honoured; a non-RST byte is taken as RST 38h (no device of these systems drives one).
                Cycles += 7;
                Push(PC);
                PC = IM == 0 && (data & 0xC7) == 0xC7 ? (ushort)(data & 0x38) : (ushort)0x38;
                break;
        }
        WZ = PC;
    }

    void IncR() => R = (byte)((R & 0x80) | ((R + 1) & 0x7F));

    // ---------------------------------------------------------------- bus cycles

    /// <summary>An M1 cycle: 4 T-states (plus the machine's <see cref="M1Wait"/>), R counts.</summary>
    byte Fetch()
    {
        Cycles += 4 + M1Wait;
        IncR();
        return _bus.Read(PC++);
    }

    byte Rd(ushort a)
    {
        Cycles += 3;
        byte v = _bus.Read(a);
        if (Debug is { WatchesAccess: true } d) d.Access(a, v, false);
        if (Script is { Access: true } s) v = (byte)s.Read(a, v);
        return v;
    }
    void Wr(ushort a, byte v)
    {
        Cycles += 3;
        if (Debug is { WatchesAccess: true } d) d.Access(a, v, true);
        if (Script is { Access: true } s) s.Write(a, v);
        _bus.Write(a, v);
    }
    byte Imm() { Cycles += 3; return _bus.Read(PC++); }
    ushort Imm16() { byte lo = Imm(); return (ushort)(lo | Imm() << 8); }
    byte PortIn(ushort p) { Cycles += 4; return _bus.In(p); }
    void PortOut(ushort p, byte v) { Cycles += 4; _bus.Out(p, v); }

    void Push(ushort v)
    {
        Wr(--SP, (byte)(v >> 8));
        Wr(--SP, (byte)v);
    }

    ushort Pop()
    {
        byte lo = Rd(SP++);
        return (ushort)(lo | Rd(SP++) << 8);
    }

    // ---------------------------------------------------------------- flag tables

    /// <summary>S, Z, X, Y of a byte.</summary>
    static readonly byte[] Szxy = BuildSzxy(false);
    /// <summary>S, Z, X, Y and even parity of a byte.</summary>
    static readonly byte[] Szpxy = BuildSzxy(true);

    static byte[] BuildSzxy(bool parity)
    {
        var t = new byte[256];
        for (int i = 0; i < 256; i++)
        {
            int f = (i & (FlagS | FlagX | FlagY)) | (i == 0 ? FlagZ : 0);
            if (parity && (System.Numerics.BitOperations.PopCount((uint)i) & 1) == 0) f |= FlagPV;
            t[i] = (byte)f;
        }
        return t;
    }

    static bool EvenParity(int v) => (System.Numerics.BitOperations.PopCount((uint)(v & 0xFF)) & 1) == 0;
}
