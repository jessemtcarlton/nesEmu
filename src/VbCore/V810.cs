using NesCore;

namespace VbCore;

/// <summary>
/// The NVC: NEC's V810 with Nintendo's additions, the Virtual Boy's 20 MHz CPU. 32 program registers (r0 always zero), the
/// program counter, PSW and the system registers; instructions of 16 and 32 bits in seven formats; exceptions, interrupts with
/// levels 0-4, duplexed and fatal exceptions, HALT, the address trap; integer, floating-point (IEEE single), bit-string and the
/// Nintendo instructions. Cycle counts are the documented ones, plus the bus's wait states. Source: the Virtual Boy Sacred Tech
/// Scroll's CPU chapters (docs/cleanroom/VBCORE.md).
/// </summary>
public sealed partial class V810
{
    /// <summary>PSW bits.</summary>
    public const uint FlagZ = 1, FlagS = 2, FlagOV = 4, FlagCY = 8, FlagFPR = 0x10, FlagFUD = 0x20, FlagFOV = 0x40, FlagFZD = 0x80,
        FlagFIV = 0x100, FlagFRO = 0x200, FlagID = 0x1000, FlagAE = 0x2000, FlagEP = 0x4000, FlagNP = 0x8000;
    /// <summary>The PSW bits that exist (the rest read as zero and cannot be written).</summary>
    public const uint PswMask = 0x000FF3FF;
    /// <summary>TKCW's fixed value: invalid operation, zero division and overflow traps on, round to nearest.</summary>
    public const uint Tkcw = 0x000000E0;
    /// <summary>PIR's fixed value (processor type 5346h).</summary>
    public const uint Pir = 0x00005346;

    [NonState] readonly Vb _bus;

    /// <summary>Program registers r0-r31 (r0 reads zero).</summary>
    public readonly uint[] R = new uint[32];
    /// <summary>Address of the next instruction.</summary>
    public uint PC;
    public uint Psw;
    public uint Eipc, Eipsw, Fepc, Fepsw, Ecr, Adtre;
    /// <summary>CHCW as read back: only the instruction cache enable bit (ICE) is kept.</summary>
    public uint Chcw;
    /// <summary>System register 29 (read / write, meaning unknown) and the value last written to system register 31 (reads give
    /// its absolute value).</summary>
    public uint Sr29, Sr31;
    /// <summary>CPU cycles since power on.</summary>
    public long Cycles;
    /// <summary>The Lua hook (NesCore.Scripting); null when no script hooks this processor.</summary>
    [NonState] public NesCore.Scripting.ScriptCpuHook? Script;
    /// <summary>The debugger's hook (NesCore.Inspect.Cpu, Vb.Debug.cs); null when no debugger is open.</summary>
    [NonState] public NesCore.Inspect.Cpu.CpuDebugHook? Debug;
    /// <summary>HALT is waiting for an interrupt.</summary>
    public bool Halted;
    /// <summary>A fatal exception stopped the CPU until reset.</summary>
    public bool Fatal;
    /// <summary>The level (0-4) of the highest interrupt the hardware requests, or -1; the console sets it.</summary>
    public int IrqLevel = -1;

    // load / store pipelining: a load right after a load takes 4 cycles instead of 5; the third store in a row and later take 4
    bool _lastLoad;
    int _storeRun;

    public V810(Vb bus) => _bus = bus;

    /// <summary>The CPU as after the reset signal (System Reset: PC FFFFFFF0h, PSW with only NP set, ECR FFF0h).</summary>
    public void Reset()
    {
        Array.Clear(R);
        PC = 0xFFFFFFF0;
        Psw = FlagNP;
        Ecr = 0x0000FFF0;
        Eipc = Eipsw = Fepc = Fepsw = Adtre = Chcw = Sr29 = Sr31 = 0;
        Halted = Fatal = false;
        _lastLoad = false;
        _storeRun = 0;
    }

    /// <summary>Runs instructions until <see cref="Cycles"/> reaches the console's stop time (<see cref="Vb.StopAt"/>, which a
    /// register write may move earlier).</summary>
    public void Run()
    {
        while (Cycles < _bus.StopAt)
        {
            int irq = IrqLevel;
            if (irq >= 0 && (Psw & (FlagID | FlagEP | FlagNP)) == 0 && irq >= (int)((Psw >> 16) & 15))
            {
                Halted = false;
                // interrupts restore to the next instruction; within a bit-string instruction PC has not moved yet, so its own
                // address is used, as documented
                Raise((uint)(0xFE00 | irq << 4), 0xFFFFFE00 | (uint)irq << 4, PC, irq);
                Cycles += 4;
                continue;
            }
            if (Halted || Fatal)
            {
                Cycles = _bus.StopAt;
                return;
            }
            if ((Psw & FlagAE) != 0 && PC == Adtre)
            {
                Raise(0xFFC0, 0xFFFFFFC0, PC, -1);
                Cycles += 4;
                continue;
            }
            Debug?.Exec(PC & 0x07FFFFFF); // the processor debugger (Vb.Debug.cs)
            Script?.Exec(PC & 0x07FFFFFF); // Lua exec hooks (NesCore.Scripting)
            Execute();
        }
    }

    /// <summary>Exception processing (Exception Handling): fatal when NP is set, duplexed when EP is set, regular otherwise; an
    /// interrupt also raises the mask level to its own level + 1.</summary>
    void Raise(uint code, uint handler, uint restorePc, int irqLevel)
    {
        if ((Psw & FlagNP) != 0)
        {
            // fatal exception: debugging words to 0, 4 and 8, then the CPU stops until reset
            _bus.Write32(0, code | 0xFFFF0000);
            _bus.Write32(4, Psw);
            _bus.Write32(8, PC);
            Fatal = true;
            return;
        }
        if ((Psw & FlagEP) != 0)
        {
            Ecr = (Ecr & 0xFFFF) | code << 16;
            Fepsw = Psw;
            Fepc = restorePc;
            Psw |= FlagNP;
            PC = 0xFFFFFFD0;
        }
        else
        {
            Ecr = (Ecr & 0xFFFF0000) | code;
            Eipsw = Psw;
            Eipc = restorePc;
            Psw |= FlagEP;
            PC = handler;
        }
        if (irqLevel >= 0) Psw = (Psw & ~0xF0000u) | (uint)Math.Min(irqLevel + 1, 15) << 16;
        Psw = (Psw | FlagID) & ~FlagAE;
    }

    /// <summary>A condition of Bcond / SETF (Condition Numbers).</summary>
    bool Cond(int c)
    {
        uint p = Psw;
        bool z = (p & FlagZ) != 0, s = (p & FlagS) != 0, ov = (p & FlagOV) != 0, cy = (p & FlagCY) != 0;
        bool r = (c & 7) switch
        {
            0 => ov,
            1 => cy,
            2 => z,
            3 => cy || z,
            4 => s,
            5 => true,
            6 => ov ^ s,
            _ => (ov ^ s) || z,
        };
        return (c & 8) != 0 ? !r : r;
    }

    void SetZS(uint r) => Psw = (Psw & ~(FlagZ | FlagS | FlagOV)) | (r == 0 ? FlagZ : 0) | (r >> 31 << 1);

    uint Add(uint a, uint b)
    {
        uint r = a + b;
        Psw = (Psw & ~(FlagZ | FlagS | FlagOV | FlagCY)) | (r == 0 ? FlagZ : 0) | (r >> 31 << 1)
            | ((~(a ^ b) & (a ^ r)) >> 31 << 2) | (r < a ? FlagCY : 0);
        return r;
    }

    uint Sub(uint a, uint b)
    {
        uint r = a - b;
        Psw = (Psw & ~(FlagZ | FlagS | FlagOV | FlagCY)) | (r == 0 ? FlagZ : 0) | (r >> 31 << 1)
            | (((a ^ b) & (a ^ r)) >> 31 << 2) | (a < b ? FlagCY : 0);
        return r;
    }

    uint Shl(uint a, int n)
    {
        uint r = a << n;
        uint cy = n == 0 ? 0 : (a >> (32 - n)) & 1;
        Psw = (Psw & ~(FlagZ | FlagS | FlagOV | FlagCY)) | (r == 0 ? FlagZ : 0) | (r >> 31 << 1) | cy << 3;
        return r;
    }

    uint Shr(uint a, int n)
    {
        uint r = a >> n;
        uint cy = n == 0 ? 0 : (a >> (n - 1)) & 1;
        Psw = (Psw & ~(FlagZ | FlagS | FlagOV | FlagCY)) | (r == 0 ? FlagZ : 0) | (r >> 31 << 1) | cy << 3;
        return r;
    }

    uint Sar(uint a, int n)
    {
        uint r = (uint)((int)a >> n);
        uint cy = n == 0 ? 0 : (a >> (n - 1)) & 1;
        Psw = (Psw & ~(FlagZ | FlagS | FlagOV | FlagCY)) | (r == 0 ? FlagZ : 0) | (r >> 31 << 1) | cy << 3;
        return r;
    }

    /// <summary>System register read (STSR); reserved numbers read zero.</summary>
    public uint GetSystemRegister(int id) => id switch
    {
        0 => Eipc,
        1 => Eipsw,
        2 => Fepc,
        3 => Fepsw,
        4 => Ecr,
        5 => Psw,
        6 => Pir,
        7 => Tkcw,
        24 => Chcw,
        25 => Adtre,
        29 => Sr29,
        30 => 4,
        31 => (int)Sr31 < 0 ? (uint)-(int)Sr31 : Sr31,
        _ => 0,
    };

    /// <summary>System register write (LDSR); ECR, PIR, TKCW, 30 and reserved numbers ignore it.</summary>
    public void SetSystemRegister(int id, uint v)
    {
        switch (id)
        {
            case 0: Eipc = v & ~1u; break;
            case 1: Eipsw = v & PswMask; break;
            case 2: Fepc = v & ~1u; break;
            case 3: Fepsw = v & PswMask; break;
            case 5: Psw = v & PswMask; break;
            // the cache itself is not modelled (instructions always come from memory): only ICE is kept, which decides whether
            // fetches from the game pak pay its wait states
            case 24: Chcw = v & 2; break;
            case 25: Adtre = v & ~1u; break;
            case 29: Sr29 = v; break;
            case 31: Sr31 = v; break;
        }
    }

    static uint ReverseBits(uint v)
    {
        v = ((v >> 1) & 0x55555555) | ((v & 0x55555555) << 1);
        v = ((v >> 2) & 0x33333333) | ((v & 0x33333333) << 2);
        v = ((v >> 4) & 0x0F0F0F0F) | ((v & 0x0F0F0F0F) << 4);
        v = ((v >> 8) & 0x00FF00FF) | ((v & 0x00FF00FF) << 8);
        return (v >> 16) | (v << 16);
    }
}
