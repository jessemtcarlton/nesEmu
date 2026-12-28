namespace GbCore;

/// <summary>
/// The Sharp SM83 CPU core. Every memory access and every internal cycle of an instruction is one M-cycle on the bus
/// (<see cref="GameBoy.CpuRead"/>, <see cref="GameBoy.CpuWrite"/>, <see cref="GameBoy.CpuIdle"/>), in the order given by the
/// per-instruction timing tables of Gekkio's "Game Boy: Complete Technical Reference" (GBCTR) chapter 7. The opcode fetch that
/// the hardware overlaps with the last cycle of the previous instruction is counted at the start of each instruction here,
/// which gives the same cycle sequence on the bus.
/// </summary>
public sealed partial class Sm83
{
    readonly GameBoy _gb;

    public byte A, F, B, C, D, E, H, L;
    public ushort SP, PC;
    /// <summary>Interrupt master enable.</summary>
    public bool Ime;
    /// <summary>EI was executed: IME becomes 1 before the next instruction (Pan Docs "Interrupts": the effect of ei is delayed by one instruction).</summary>
    bool _imePending;
    /// <summary>IME was turned on by an EI right before the current instruction: a HALT there still sees IME = 0 (halt bug + ei, Pan Docs "halt").</summary>
    bool _imeJustEnabled;
    /// <summary>In HALT mode (waiting for IE &amp; IF != 0).</summary>
    public bool Halted;
    /// <summary>The next opcode fetch does not increment PC (Pan Docs "halt bug").</summary>
    bool _haltBug;
    /// <summary>In STOP mode (waiting for a joypad line to go low).</summary>
    public bool Stopped;
    /// <summary>Executed an opcode that locks the CPU (0xD3, 0xDB, ...): it stays locked until reset (TCAGBD 3.9).</summary>
    public bool Locked;

    const byte FlagZ = 0x80, FlagN = 0x40, FlagH = 0x20, FlagC = 0x10;

    public Sm83(GameBoy gb) { _gb = gb; }

    public ushort AF { get => (ushort)(A << 8 | F); set { A = (byte)(value >> 8); F = (byte)(value & 0xF0); } }
    public ushort BC { get => (ushort)(B << 8 | C); set { B = (byte)(value >> 8); C = (byte)value; } }
    public ushort DE { get => (ushort)(D << 8 | E); set { D = (byte)(value >> 8); E = (byte)value; } }
    public ushort HL { get => (ushort)(H << 8 | L); set { H = (byte)(value >> 8); L = (byte)value; } }

    /// <summary>Power-on / reset of the core itself (registers are set by the boot ROM or <see cref="GameBoy"/>'s post-boot state).</summary>
    public void Reset()
    {
        A = F = B = C = D = E = H = L = 0;
        SP = 0; PC = 0;
        Ime = _imePending = _imeJustEnabled = Halted = _haltBug = Stopped = Locked = false;
    }

    /// <summary>Runs one instruction, one interrupt dispatch, or one M-cycle of HALT / STOP / lock-up.</summary>
    public void Step()
    {
        var gb = _gb;
        if (Halted)
        {
            gb.CpuIdle();
            // HALT mode ends as soon as IE & IF != 0, whatever IME is (TCAGBD 3.4)
            if ((gb.IE & gb.IF & 0x1F) != 0) Halted = false;
            return;
        }
        if (Stopped || Locked)
        {
            gb.StoppedCycle();
            return;
        }
        if (gb.HdmaPending)
        {
            gb.RunPendingHdma(); // an HBlank DMA block runs between instructions, while the CPU waits
            return;
        }
        if (Ime && (gb.IE & (gb.IF | gb.Timer.PendingInterrupt) & 0x1F) != 0)
        {
            Dispatch();
            return;
        }
        _imeJustEnabled = false;
        if (_imePending) { _imePending = false; Ime = true; _imeJustEnabled = true; }
        Debug?.Exec(PC);
        if (gb.HookExec is { } exec && exec[PC]) gb.HookOpcode(PC); // Lua exec hooks (GameBoy.Scripting.cs)
        byte op = gb.CpuRead(PC);
        if (_haltBug) _haltBug = false; else PC++;
        Execute(op);
    }

    /// <summary>
    /// Interrupt dispatch, 5 M-cycles (Pan Docs "Interrupt handling"): the aborted opcode fetch, an internal cycle in which SP is
    /// decremented, the pushes of PC's high and low byte, and the jump. The interrupt to serve is chosen after the high byte is
    /// pushed, so a push that lands on IE (SP = 0x0000) can change it or cancel it, which jumps to 0x0000 (Mooneye ie_push).
    /// </summary>
    void Dispatch()
    {
        var gb = _gb;
        Ime = false;
        _imePending = false;
        // after EI; HALT the bugged fetch would not have advanced PC, so the handler returns to the HALT itself
        if (_haltBug) { _haltBug = false; PC--; }
        gb.CpuIdle();
        gb.CpuIdle(); gb.OamBugIdu(SP);
        SP--;
        gb.CpuWrite(SP, (byte)(PC >> 8));
        SP--;
        int pending = gb.IE & gb.IF & 0x1F;
        gb.CpuWrite(SP, (byte)PC);
        if (pending == 0) PC = 0;
        else
        {
            int bit = System.Numerics.BitOperations.TrailingZeroCount(pending);
            gb.IF = (byte)(gb.IF & ~(1 << bit));
            PC = (ushort)(0x40 + bit * 8);
        }
        gb.CpuIdle();
    }

    // ---------------------------------------------------------------- operand helpers

    byte Imm8()
    {
        byte v = _gb.CpuRead(PC);
        PC++;
        return v;
    }

    ushort Imm16()
    {
        byte lo = Imm8();
        byte hi = Imm8();
        return (ushort)(hi << 8 | lo);
    }

    /// <summary>Register by its 3-bit opcode field; 6 is (HL), which costs a read cycle.</summary>
    byte GetR(int r) => r switch
    {
        0 => B, 1 => C, 2 => D, 3 => E, 4 => H, 5 => L, 6 => _gb.CpuRead(HL), _ => A,
    };

    void SetR(int r, byte v)
    {
        switch (r)
        {
            case 0: B = v; break;
            case 1: C = v; break;
            case 2: D = v; break;
            case 3: E = v; break;
            case 4: H = v; break;
            case 5: L = v; break;
            case 6: _gb.CpuWrite(HL, v); break;
            default: A = v; break;
        }
    }

    /// <summary>16-bit register pair by its 2-bit field (BC, DE, HL, SP).</summary>
    ushort GetRR(int p) => p switch { 0 => BC, 1 => DE, 2 => HL, _ => SP };

    void SetRR(int p, ushort v)
    {
        switch (p)
        {
            case 0: BC = v; break;
            case 1: DE = v; break;
            case 2: HL = v; break;
            default: SP = v; break;
        }
    }

    bool Cond(int cc) => cc switch
    {
        0 => (F & FlagZ) == 0,
        1 => (F & FlagZ) != 0,
        2 => (F & FlagC) == 0,
        _ => (F & FlagC) != 0,
    };

    void Push(ushort v)
    {
        var gb = _gb;
        gb.CpuIdle(); gb.OamBugIdu(SP);
        SP--;
        gb.CpuWrite(SP, (byte)(v >> 8));
        SP--;
        gb.CpuWrite(SP, (byte)v);
    }

    ushort Pop()
    {
        var gb = _gb;
        byte lo = gb.CpuReadIdu(SP);
        SP++;
        byte hi = gb.CpuRead(SP);
        SP++;
        return (ushort)(hi << 8 | lo);
    }

    // ---------------------------------------------------------------- ALU

    void Add(byte v, int carry)
    {
        int r = A + v + carry;
        F = (byte)(((byte)r == 0 ? FlagZ : 0) | ((A & 0xF) + (v & 0xF) + carry > 0xF ? FlagH : 0) | (r > 0xFF ? FlagC : 0));
        A = (byte)r;
    }

    byte Sub(byte v, int carry)
    {
        int r = A - v - carry;
        F = (byte)(((byte)r == 0 ? FlagZ : 0) | FlagN | ((A & 0xF) - (v & 0xF) - carry < 0 ? FlagH : 0) | (r < 0 ? FlagC : 0));
        return (byte)r;
    }

    void Alu(int op, byte v)
    {
        int c = (F & FlagC) != 0 ? 1 : 0;
        switch (op)
        {
            case 0: Add(v, 0); break;
            case 1: Add(v, c); break;
            case 2: A = Sub(v, 0); break;
            case 3: A = Sub(v, c); break;
            case 4: A &= v; F = (byte)((A == 0 ? FlagZ : 0) | FlagH); break;
            case 5: A ^= v; F = A == 0 ? FlagZ : (byte)0; break;
            case 6: A |= v; F = A == 0 ? FlagZ : (byte)0; break;
            default: Sub(v, 0); break; // CP
        }
    }

    byte Inc(byte v)
    {
        byte r = (byte)(v + 1);
        F = (byte)((F & FlagC) | (r == 0 ? FlagZ : 0) | ((v & 0xF) == 0xF ? FlagH : 0));
        return r;
    }

    byte Dec(byte v)
    {
        byte r = (byte)(v - 1);
        F = (byte)((F & FlagC) | (r == 0 ? FlagZ : 0) | FlagN | ((v & 0xF) == 0 ? FlagH : 0));
        return r;
    }

    /// <summary>SP + signed e with the flags of ADD SP,e and LD HL,SP+e (H and C from the low byte addition, Z = N = 0).</summary>
    ushort SpPlus(sbyte e)
    {
        int u = (byte)e;
        F = (byte)(((SP & 0xF) + (u & 0xF) > 0xF ? FlagH : 0) | ((SP & 0xFF) + u > 0xFF ? FlagC : 0));
        return (ushort)(SP + e);
    }

    void Daa()
    {
        int a = A;
        bool n = (F & FlagN) != 0, h = (F & FlagH) != 0, c = (F & FlagC) != 0;
        if (!n)
        {
            if (c || a > 0x99) { a += 0x60; c = true; }
            if (h || (a & 0x0F) > 0x09) a += 0x06;
        }
        else
        {
            if (c) a -= 0x60;
            if (h) a -= 0x06;
        }
        A = (byte)a;
        F = (byte)((A == 0 ? FlagZ : 0) | (n ? FlagN : 0) | (c ? FlagC : 0));
    }

    /// <summary>The CB-prefixed rotate / shift / swap group (op = bits 5-3 of the CB opcode).</summary>
    byte Shift(int op, byte v)
    {
        int c = (F & FlagC) != 0 ? 1 : 0;
        int r, cout;
        switch (op)
        {
            case 0: cout = v >> 7; r = v << 1 | cout; break;          // RLC
            case 1: cout = v & 1; r = v >> 1 | cout << 7; break;      // RRC
            case 2: cout = v >> 7; r = v << 1 | c; break;             // RL
            case 3: cout = v & 1; r = v >> 1 | c << 7; break;         // RR
            case 4: cout = v >> 7; r = v << 1; break;                 // SLA
            case 5: cout = v & 1; r = v >> 1 | (v & 0x80); break;     // SRA
            case 6: cout = 0; r = v >> 4 | v << 4; break;             // SWAP
            default: cout = v & 1; r = v >> 1; break;                 // SRL
        }
        byte b = (byte)r;
        F = (byte)((b == 0 ? FlagZ : 0) | (cout != 0 ? FlagC : 0));
        return b;
    }

    void ExecuteCb()
    {
        byte op = Imm8();
        int r = op & 7, b = op >> 3 & 7;
        switch (op >> 6)
        {
            case 0:
                SetR(r, Shift(b, GetR(r)));
                break;
            case 1: // BIT b: (HL) takes only the read
                byte v = GetR(r);
                F = (byte)((F & FlagC) | FlagH | ((v >> b & 1) == 0 ? FlagZ : 0));
                break;
            case 2:
                SetR(r, (byte)(GetR(r) & ~(1 << b)));
                break;
            default:
                SetR(r, (byte)(GetR(r) | 1 << b));
                break;
        }
    }

    /// <summary>Called by the bus when the CPU has finished STOP (a selected joypad line went low).</summary>
    internal void Wake() => Stopped = false;

    /// <summary>A save state was loaded: nothing to rebuild (every field is state).</summary>
    internal bool StateIsConsistent() => true;
}
