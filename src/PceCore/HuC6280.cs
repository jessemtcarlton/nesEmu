using NesCore;

namespace PceCore;

/// <summary>
/// The Hudson HuC6280: a 65C02-family core (the Rockwell bit instructions included) with an 8-entry memory mapper (MPR0-7: eight
/// 8 KB logical pages onto a 2 MB physical space), the T flag (ADC / AND / EOR / ORA on the zero-page byte at X instead of A),
/// block transfers, swaps and clears, two speeds (7.16 and 1.79 MHz) and its own cycle counts: no page-crossing penalties, no
/// dummy reads or writes, zero page and stack at logical 2000h / 2100h. The timer and interrupt controller live in the console
/// (<see cref="Pce"/>), which drives <see cref="IrqLines"/> and <see cref="IrqDisable"/>.
/// Written from the HuC6280 notes in Charles MacDonald's pcetech.txt and the archaicpixels instruction reference
/// (docs/cleanroom/PCENGINE.md).
/// </summary>
public sealed partial class HuC6280
{
    /// <summary>Status register bits.</summary>
    public const byte FlagC = 0x01, FlagZ = 0x02, FlagI = 0x04, FlagD = 0x08, FlagB = 0x10, FlagT = 0x20, FlagV = 0x40, FlagN = 0x80;
    /// <summary>Interrupt request bits (<see cref="IrqLines"/>, <see cref="IrqDisable"/>; the layout of 1402h / 1403h).</summary>
    public const byte Irq2 = 1, Irq1 = 2, IrqTimer = 4;

    public byte A, X, Y, S, P = FlagI | FlagB;
    public ushort PC;
    /// <summary>The memory mapper: logical page n (8 KB at n * 2000h) is physical page Mpr[n].</summary>
    public readonly byte[] Mpr = new byte[8];
    /// <summary>7.16 MHz (CSH) rather than 1.79 MHz (CSL; the speed at power on).</summary>
    public bool HighSpeed;
    /// <summary>Interrupt lines asserted now (IRQ2 = CD / BRK vector, IRQ1 = VDC, timer); set by the console.</summary>
    public byte IrqLines;
    /// <summary>1402h: interrupts the controller masks (a set bit disables that source).</summary>
    public byte IrqDisable;
    /// <summary>Cycles the bus added to the current instruction (the VDC / VCE access penalty); the console adds to it.</summary>
    [NonState] public int Penalty;
    /// <summary>Bus accesses (code, data, stack) the current instruction has made so far: where in the instruction an access falls,
    /// for the console's events that come during it (<see cref="Pce"/>'s VDC status reads).</summary>
    [NonState] public int BusAccesses;
    /// <summary>CLI or PLP just cleared I: interrupts are polled before the flag changes, so the next instruction runs before one
    /// is taken (an interrupt handler's "CLI, read the VDC status" acknowledges the VDC before it can interrupt again).</summary>
    bool _irqDelay;
    /// <summary>An instruction's last-cycle write unmasked an interrupt (the console's 1402h): as with CLI, interrupts were polled
    /// before the write, so the next instruction runs before one is taken (<see cref="Pce"/>).</summary>
    public void PollBeforeWrite() => _irqDelay = true;
    /// <summary>The value TMA #0 returns (the last value moved by TAM or TMA).</summary>
    byte _mprLatch;

    // a block transfer in progress (they cannot be interrupted; one byte per step so the rest of the console keeps time)
    byte _blockOp;
    ushort _blockSrc, _blockDst, _blockLen;
    bool _blockAlt;

    /// <summary>A block transfer is running (the console returns 0 for reads of 0800h-17FFh during one, as the hardware does).</summary>
    public bool InBlockTransfer => _blockOp != 0;

    [NonState] IHuC6280Bus _bus = null!;

    /// <summary>Called before each step (tests' instruction traces); null normally.</summary>
    [NonState] public Action<HuC6280>? Tracer;

    /// <summary>The bus the CPU reads and writes through (not saved: the owner sets it after loading a state).</summary>
    public void Attach(IHuC6280Bus bus) => _bus = bus ?? throw new ArgumentNullException(nameof(bus));

    /// <summary>The reset line: MPR7 = 0 (the first ROM page at E000h, where the vector is), low speed, I set, PC from FFFEh.</summary>
    public void Reset()
    {
        Mpr[7] = 0;
        HighSpeed = false;
        P = FlagI | FlagB;
        IrqDisable = 0;
        _blockOp = 0;
        PC = (ushort)(Read(0xFFFE) | Read(0xFFFF) << 8);
    }

    /// <summary>Physical address of logical address <paramref name="a"/>.</summary>
    public int Physical(int a) => Mpr[(a >> 13) & 7] << 13 | (a & 0x1FFF);

    byte Read(int a)
    {
        BusAccesses++;
        byte v = _bus.Read(Mpr[(a >> 13) & 7] << 13 | (a & 0x1FFF));
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFF, v, false); // HuC6280.Debug.cs: read breakpoints
        if (Script is { Access: true } s) v = (byte)s.Read(a & 0xFFFF, v); // Lua hooks (NesCore.Scripting)
        return v;
    }
    void Write(int a, byte v)
    {
        BusAccesses++;
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFF, v, true);
        if (Script is { Access: true } s) s.Write(a & 0xFFFF, v);
        _bus.Write(Mpr[(a >> 13) & 7] << 13 | (a & 0x1FFF), v);
    }
    // opcode and operand bytes: not data reads (no read breakpoint stops on them)
    byte ReadCode(int a) { BusAccesses++; return _bus.Read(Mpr[(a >> 13) & 7] << 13 | (a & 0x1FFF)); }
    byte ReadZp(int z) => Read(0x2000 | (z & 0xFF));
    void Push(byte v) { Write(0x2100 | S, v); S--; }
    byte Pull() { S++; return Read(0x2100 | S); }
    byte Fetch() => ReadCode(PC++);
    int Fetch16() { int lo = ReadCode(PC++); return lo | ReadCode(PC++) << 8; }
    int ZpPointer(int z) => ReadZp(z) | ReadZp(z + 1) << 8;

    void SetNz(int v)
    {
        P = (byte)((P & ~(FlagN | FlagZ)) | (v & 0x80) | ((v & 0xFF) == 0 ? FlagZ : 0));
    }

    /// <summary>
    /// Runs one instruction (or one byte of a block transfer, or the start of an interrupt) and returns the CPU cycles it took,
    /// including the bus's penalty cycles. The console multiplies by 3 (high speed) or 12 (low speed) for master clocks.
    /// </summary>
    public int Step()
    {
        int cycles = StepOnce();
        Cycles += cycles;
        return cycles;
    }

    int StepOnce()
    {
        Penalty = 0;
        BusAccesses = 0;
        Tracer?.Invoke(this);
        if (_blockOp != 0) return BlockStep() + Penalty;
        bool delay = _irqDelay;
        _irqDelay = false;
        if (!delay && (P & FlagI) == 0 && (IrqLines & ~IrqDisable & 7) != 0)
        {
            int pending = IrqLines & ~IrqDisable;
            ushort vector = (pending & IrqTimer) != 0 ? (ushort)0xFFFA : (pending & Irq1) != 0 ? (ushort)0xFFF8 : (ushort)0xFFF6;
            Push((byte)(PC >> 8));
            Push((byte)PC);
            Push((byte)(P & ~FlagB)); // an interrupt pushes B clear (BRK and PHP push it set); D and T as they are
            P = (byte)((P | FlagI) & ~(FlagD | FlagT));
            PC = (ushort)(Read(vector) | Read(vector + 1) << 8);
            return 8 + Penalty;
        }
        Debug?.Exec(PC); // HuC6280.Debug.cs: breakpoints, stepping, the trace
        Script?.Exec(PC); // Lua exec hooks
        byte op = Fetch();
        bool t = (P & FlagT) != 0;
        P &= unchecked((byte)~FlagT); // T applies to the one instruction after SET (or after a PLP / RTI that loaded it)
        return Execute(op, t) + Penalty;
    }
}
