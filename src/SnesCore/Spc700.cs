using NesCore;

namespace SnesCore;

/// <summary>What the SPC700 sees of the sound unit: one call per CPU cycle (1.024 MHz). Dummy reads are real reads (they
/// reach the I/O ports, so a dummy read of a timer output clears it).</summary>
public interface ISpcBus
{
    byte Read(ushort address);
    void Write(ushort address, byte value);
    /// <summary>A cycle without a memory access.</summary>
    void Idle();
}

/// <summary>
/// The Sony SPC700 (the S-SMP's CPU): A, X, Y, SP, PSW, every instruction with its cycle-by-cycle bus pattern (reads, dummy
/// reads, writes and internal cycles). Written from the fullsnes instruction tables and flag notes (DIV's overflow behaviour
/// included) and checked against the SingleStepTests SPC700 suite (NesTest snestest).
/// </summary>
public sealed partial class Spc700
{
    public const byte FlagC = 0x01, FlagZ = 0x02, FlagI = 0x04, FlagH = 0x08, FlagB = 0x10, FlagP = 0x20, FlagV = 0x40, FlagN = 0x80;

    public byte A, X, Y, SP, Psw;
    public ushort PC;
    /// <summary>SLEEP or STOP executed (nothing in the Super NES wakes it).</summary>
    public bool Halted;

    [NonState] readonly ISpcBus _bus;

    public Spc700(ISpcBus bus) => _bus = bus;

    /// <summary>Reset: PC from the vector at FFFE (the IPL ROM is mapped there after reset), flags cleared.</summary>
    public void Reset()
    {
        A = X = Y = 0; SP = 0xEF; Psw = 0x02;
        Halted = false;
        _made = 0; Array.Clear(_madeReads); // what a stopped instruction had read: nothing of it survives a reset
        PC = (ushort)(_bus.Read(0xFFFE) | _bus.Read(0xFFFF) << 8);
    }

    /// <summary>Runs one instruction (or one idle cycle while halted), the rest of it when <see cref="StepWithin"/> stopped
    /// partway through.</summary>
    public void Step()
    {
        if (_made != 0) { StepWithin(int.MaxValue); return; }
        if (Halted) { _bus.Idle(); return; }
        StepHook?.Invoke();
        Debug?.Exec(PC);
        Script?.Exec(PC);
        Execute(Fetch());
    }

    /// <summary>Diagnostics: called before every instruction when set (snesrun --spctrace); once per instruction, also one
    /// run in parts by <see cref="StepWithin"/>.</summary>
    [NonState] public Action? StepHook;

    byte Fetch() => Read(PC++);
    ushort Fetch16()
    {
        byte lo = Fetch();
        return (ushort)(lo | Fetch() << 8);
    }

    // Every bus cycle of an instruction goes through these three, so that StepWithin can stop it at any cycle (Spc700.Stop.cs).
    byte Read(int a)
    {
        byte v = _bounded ? BoundedRead(a) : _bus.Read((ushort)a);
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFF, v, false);
        if (Script is { Access: true } s) v = (byte)s.Read(a & 0xFFFF, v);
        return v;
    }
    void Write(int a, byte v)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFF, v, true);
        if (Script is { Access: true } s) s.Write(a & 0xFFFF, v);
        if (_bounded) BoundedWrite(a, v); else _bus.Write((ushort)a, v);
    }
    void Idle() { if (_bounded) BoundedIdle(); else _bus.Idle(); }
    /// <summary>The dummy read of the byte after the opcode that one-byte instructions do.</summary>
    void DummyFetch() => Read(PC);

    int Page => (Psw & FlagP) != 0 ? 0x100 : 0;
    int Dp(int off) => Page | (off & 0xFF);

    void Push(byte v) { Write(0x100 | SP, v); SP--; }
    byte Pull() { SP++; return Read(0x100 | SP); }

    void SetNZ(int v) => Psw = (byte)((Psw & ~(FlagN | FlagZ)) | (v & 0x80) | ((v & 0xFF) == 0 ? FlagZ : 0));
    void SetFlag(byte f, bool on) => Psw = on ? (byte)(Psw | f) : (byte)(Psw & ~f);
    bool Flag(byte f) => (Psw & f) != 0;

    // ---------------------------------------------------------------- ALU

    byte Adc(byte a, byte b)
    {
        int c = Psw & FlagC;
        int r = a + b + c;
        SetFlag(FlagH, ((a & 0x0F) + (b & 0x0F) + c) > 0x0F);
        SetFlag(FlagV, (~(a ^ b) & (a ^ r) & 0x80) != 0);
        SetFlag(FlagC, r > 0xFF);
        SetNZ(r);
        return (byte)r;
    }

    byte Sbc(byte a, byte b) => Adc(a, (byte)~b);

    void Cmp(byte a, byte b)
    {
        int r = a - b;
        SetFlag(FlagC, r >= 0);
        SetNZ(r);
    }

    /// <summary>The ALU operation of the opcode group (OR, AND, EOR, CMP, ADC, SBC = 0..5); returns the value to store (the
    /// first operand unchanged for CMP).</summary>
    byte Alu(int group, byte a, byte b)
    {
        switch (group)
        {
            case 0: a |= b; SetNZ(a); return a;
            case 1: a &= b; SetNZ(a); return a;
            case 2: a ^= b; SetNZ(a); return a;
            case 3: Cmp(a, b); return a;
            case 4: return Adc(a, b);
            default: return Sbc(a, b);
        }
    }

    byte Shift(int group, byte v)
    {
        int r;
        switch (group)
        {
            case 0: SetFlag(FlagC, (v & 0x80) != 0); r = v << 1; break;
            case 1: r = v << 1 | (Psw & FlagC); SetFlag(FlagC, (v & 0x80) != 0); break;
            case 2: SetFlag(FlagC, (v & 1) != 0); r = v >> 1; break;
            case 3: r = v >> 1 | (Psw & FlagC) << 7; SetFlag(FlagC, (v & 1) != 0); break;
            case 4: r = v - 1; break;
            default: r = v + 1; break;
        }
        SetNZ(r);
        return (byte)r;
    }

    void Branch(bool take)
    {
        sbyte off = (sbyte)Fetch();
        if (!take) return;
        Idle(); Idle();
        PC = (ushort)(PC + off);
    }

    int YA => Y << 8 | A;
    void SetYA(int v) { A = (byte)v; Y = (byte)(v >> 8); }
    void SetNZ16(int v) => Psw = (byte)((Psw & ~(FlagN | FlagZ)) | ((v >> 8) & 0x80) | ((v & 0xFFFF) == 0 ? FlagZ : 0));

    /// <summary>The 13-bit address and bit number of the mem.bit instructions.</summary>
    (int Addr, int Bit) FetchBitAddress()
    {
        ushort w = Fetch16();
        return (w & 0x1FFF, w >> 13);
    }

    /// <summary>Operand address of the ALU and MOV groups by the opcode's low five bits, with the mode's cycles.</summary>
    int AluSourceAddress(int low)
    {
        switch (low)
        {
            case 0x04: return Dp(Fetch());
            case 0x05: return Fetch16();
            case 0x06: DummyFetch(); return Dp(X);
            case 0x07: { byte o = Fetch(); Idle(); int p = Dp(o + X); byte lo = Read(p); return lo | Read(Dp(o + X + 1)) << 8; }
            case 0x14: { byte o = Fetch(); Idle(); return Dp(o + X); }
            case 0x15: { ushort a = Fetch16(); Idle(); return (ushort)(a + X); }
            case 0x16: { ushort a = Fetch16(); Idle(); return (ushort)(a + Y); }
            default: { byte o = Fetch(); Idle(); byte lo = Read(Dp(o)); return (ushort)((lo | Read(Dp(o + 1)) << 8) + Y); } // 0x17
        }
    }
}
