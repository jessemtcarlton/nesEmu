using NesCore;

namespace PmCore;

/// <summary>
/// The Pokémon Mini's CPU ("Minx"): an Epson S1C88 core in its maximum mode, at 4 MHz. Registers A, B (BA), H, L (HL), IX, IY,
/// SP, PC, the base register BR, the page registers EP (for HL, absolute and BR addressing), XP (IX) and YP (IY), the code bank
/// CB and the new code bank NB, and the system condition flags SC (Z C V N D U I0 I1). The Pokémon Mini documentation names
/// them N (BR), I (EP), XI, YI, V (CB), U (NB) and F (SC). Cycle counts are the 4 MHz clocks of the Pokémon Mini instruction
/// set tables; semantics (flags, decimal and unpack modes, banking, stack frames, interrupts) follow the S1C88 Core CPU Manual.
/// Sources: docs/cleanroom/PMCORE.md.
/// </summary>
public sealed partial class Minx
{
    /// <summary>SC flag bits.</summary>
    public const byte FlagZ = 0x01, FlagC = 0x02, FlagV = 0x04, FlagN = 0x08, FlagD = 0x10, FlagU = 0x20, FlagI0 = 0x40, FlagI1 = 0x80;

    /// <summary>Data registers.</summary>
    public byte A, B, H, L;
    /// <summary>Index registers, stack pointer and program counter (logical, 16 bits).</summary>
    public ushort IX, IY, SP, PC;
    /// <summary>Base register (upper byte of [BR:ll]) and page registers.</summary>
    public byte BR, EP, XP, YP;
    /// <summary>Code bank (the bank at 8000h-FFFFh now) and new code bank (taken by the next branch).</summary>
    public byte CB, NB;
    /// <summary>System condition flags.</summary>
    public byte SC;
    /// <summary>Clocks run since power on.</summary>
    public long Cycles;
    /// <summary>Stopped by HALT or SLP until an interrupt it accepts.</summary>
    public bool Halted;
    /// <summary>The last instruction wrote NB or SC: interrupts wait one instruction (S1C88 manual 3.5.3).</summary>
    public bool IrqInhibit;

    /// <summary>The Lua hook (NesCore.Scripting); null when no script hooks this processor.</summary>
    [NonState] public NesCore.Scripting.ScriptCpuHook? Script;
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu, Pm.Debug.cs); null when no debugger is open.</summary>
    [NonState] public NesCore.Inspect.Cpu.CpuDebugHook? Debug;

    /// <summary>The highest interrupt priority level requested now (0 = none, 1-3), and its vector number; set by the console.</summary>
    [NonState] public int IrqLevel;
    [NonState] public int IrqVector;

    /// <summary>The console (bus, BIOS traps).</summary>
    [NonState] readonly Pm _pm;

    internal Minx(Pm pm) => _pm = pm;

    /// <summary>BA as one register.</summary>
    public ushort BA
    {
        get => (ushort)(B << 8 | A);
        set { A = (byte)value; B = (byte)(value >> 8); }
    }

    /// <summary>HL as one register.</summary>
    public ushort HL
    {
        get => (ushort)(H << 8 | L);
        set { L = (byte)value; H = (byte)(value >> 8); }
    }

    /// <summary>The reset exception: SC = I1 I0 set, NB = 1 loaded into CB, the page registers 0, PC from the vector at 0.</summary>
    public void Reset()
    {
        SC = FlagI0 | FlagI1;
        NB = CB = 1;
        EP = XP = YP = 0;
        Halted = false;
        IrqInhibit = false;
        PC = Read16(0);
    }

    // ---------------------------------------------------------------- bus

    /// <summary>The physical address of a logical program address: 0000h-7FFFh is bank 0, 8000h-FFFFh the bank in CB.</summary>
    uint CodeAddress(ushort pc) => pc < 0x8000 ? pc : (uint)CB << 15 | (uint)(pc & 0x7FFF);

    /// <summary>The physical address of the instruction about to run.</summary>
    public uint PhysicalPC => CodeAddress(PC);

    byte Fetch8() => _pm.CpuRead(CodeAddress(PC++));

    ushort Fetch16()
    {
        int lo = Fetch8();
        return (ushort)(lo | Fetch8() << 8);
    }

    byte Read8(uint a)
    {
        byte v = _pm.CpuRead(a & 0xFFFFFF);
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, v, false, 1);
        return Script is { Access: true } s ? (byte)s.Read(a & 0xFFFFFF, v) : v;
    }
    void Write8(uint a, byte v)
    {
        if (Debug is { WatchesAccess: true } d) d.Access(a & 0xFFFFFF, v, true, 1);
        if (Script is { Access: true } s) s.Write(a & 0xFFFFFF, v);
        _pm.CpuWrite(a & 0xFFFFFF, v);
    }

    /// <summary>A 16-bit read: low byte first, the high byte at the next address of the same page.</summary>
    ushort Read16(uint a)
    {
        int lo = Read8(a);
        return (ushort)(lo | Read8((a & 0xFF0000) | ((a + 1) & 0xFFFF)) << 8);
    }

    void Write16(uint a, ushort v)
    {
        Write8(a, (byte)v);
        Write8((a & 0xFF0000) | ((a + 1) & 0xFFFF), (byte)(v >> 8));
    }

    // Data addressing (S1C88 manual 4.1): EP pages [HL], [hhll] and [BR:ll]; XP pages IX, YP pages IY; the stack is in page 0.
    uint AddrHL => (uint)EP << 16 | HL;
    uint AddrIX => (uint)XP << 16 | IX;
    uint AddrIY => (uint)YP << 16 | IY;
    uint AddrBR(byte ll) => (uint)EP << 16 | (uint)BR << 8 | ll;
    uint AddrAbs(ushort hhll) => (uint)EP << 16 | hhll;
    uint AddrIXd(byte dd) => (uint)XP << 16 | (ushort)(IX + (sbyte)dd);
    uint AddrIYd(byte dd) => (uint)YP << 16 | (ushort)(IY + (sbyte)dd);
    static uint AddrSP(ushort sp) => sp;

    void Push8(byte v) => Write8(AddrSP(--SP), v);
    byte Pop8() => Read8(AddrSP(SP++));

    void Push16(ushort v)
    {
        Push8((byte)(v >> 8));
        Push8((byte)v);
    }

    ushort Pop16()
    {
        int lo = Pop8();
        return (ushort)(lo | Pop8() << 8);
    }

    // ---------------------------------------------------------------- running

    /// <summary>Runs one instruction (or takes an interrupt, or idles while halted); returns the clocks it took.</summary>
    public int Step()
    {
        int c;
        if (IrqLevel > SC >> 6 && !IrqInhibit && NB == CB)
        {
            Halted = false;
            c = TakeInterrupt(IrqVector, IrqLevel);
        }
        else
        {
            IrqInhibit = false;
            if (!Halted) Debug?.Exec(PhysicalPC); // the processor debugger, at the physical address
            if (!Halted) Script?.Exec(PhysicalPC); // Lua exec hooks (NesCore.Scripting), at the physical address
            c = Halted ? 16 : Execute(Fetch8());
        }
        Cycles += c;
        return c;
    }

    /// <summary>Exception processing (S1C88 manual 3.5.4): CB, PC and SC pushed, I1 I0 set to the accepted level, PC from the
    /// vector at 2 x <paramref name="vector"/> in bank 0.</summary>
    int TakeInterrupt(int vector, int level)
    {
        Push8(CB);
        Push16(PC);
        Push8(SC);
        SC = (byte)((SC & 0x3F) | level << 6);
        PC = Read16((uint)vector * 2);
        return 20;
    }

    /// <summary>The zero-division exception (vector 1); the interrupt level does not change.</summary>
    void ZeroDivide()
    {
        Push8(CB);
        Push16(PC);
        Push8(SC);
        PC = Read16(2);
    }

    // ---------------------------------------------------------------- branches

    /// <summary>A call from the built-in BIOS to a 23-bit program address with one more byte pushed after the return address
    /// (system call 3Eh).</summary>
    internal void CallWithByte(uint target, byte value)
    {
        Push8(CB);
        Push16(PC);
        Push8(value);
        if (target < 0x8000) PC = (ushort)target;
        else
        {
            CB = NB = (byte)(target >> 15);
            PC = (ushort)(0x8000 | (target & 0x7FFF));
        }
    }

    /// <summary>A taken branch: the new bank in NB becomes the code bank.</summary>
    void JumpTo(ushort target)
    {
        CB = NB;
        PC = target;
    }

    /// <summary>A branch not taken: NB returns to the current bank (S1C88 manual 2.3.3).</summary>
    void NotTaken() => NB = CB;

    /// <summary>A relative branch: the displacement counts from the instruction's last byte.</summary>
    void JumpRel(int disp) => JumpTo((ushort)(PC - 1 + disp));

    void CallTo(ushort target)
    {
        Push8(CB);
        Push16(PC);
        JumpTo(target);
    }

    void CallRel(int disp) => CallTo((ushort)(PC - 1 + disp));

    void Return()
    {
        PC = Pop16();
        CB = NB = Pop8();
    }

    /// <summary>S1C88 condition codes of the CE-page JRS / CARS: LT LE GT GE V NV P M F0-F3 NF0-NF3. The customise flags F0-F3
    /// are not connected on the Pokémon Mini (read as 0).</summary>
    bool Condition(int code)
    {
        bool z = (SC & FlagZ) != 0, v = (SC & FlagV) != 0, n = (SC & FlagN) != 0;
        return code switch
        {
            0 => n != v,
            1 => (n != v) || z,
            2 => !(n != v) && !z,
            3 => n == v,
            4 => v,
            5 => !v,
            6 => !n,
            7 => n,
            >= 8 and < 12 => false,
            _ => true,
        };
    }

    bool ShortCondition(int code) => code switch
    {
        0 => (SC & FlagC) != 0,
        1 => (SC & FlagC) == 0,
        2 => (SC & FlagZ) != 0,
        _ => (SC & FlagZ) == 0,
    };
}
