using NesCore.Inspect.Cpu;

namespace Ps1Core;

// The processor debugger's view of the PlayStation (NesCore.Inspect.Cpu): the R3000A at its CPU addresses (KUSEG / KSEG0 /
// KSEG1 / KSEG2 as the program uses them; reads through the debugger's bus view, Psx.Peek8), one delay slot after every jump,
// the return address in RA, and among the registers the coprocessor 0 registers the kernel uses and the GTE's 64 registers.
// No code/data logger: the games run from RAM, loaded from the disc.
public sealed partial class Playstation : ICpuDebugger, IDebugRaster
{
    [NonState] DebugCpu[]? _debugCpus;

    // where each group starts in DebugRegisterNames
    const int RegPc = 32, RegHi = 33, RegLo = 34, RegCop0 = 35, Cop0Count = 10, RegGteData = RegCop0 + Cop0Count, RegGteControl = RegGteData + 32;

    static readonly string[] Cop0Names = ["SR", "CAUSE", "EPC", "BADV", "BPC", "BDA", "TAR", "DCIC", "BDAM", "BPCM"];

    static readonly string[] GteDataNames =
    [
        "VXY0", "VZ0", "VXY1", "VZ1", "VXY2", "VZ2", "RGBC", "OTZ", "IR0", "IR1", "IR2", "IR3", "SXY0", "SXY1", "SXY2", "SXYP",
        "SZ0", "SZ1", "SZ2", "SZ3", "RGB0", "RGB1", "RGB2", "RES1", "MAC0", "MAC1", "MAC2", "MAC3", "IRGB", "ORGB", "LZCS", "LZCR",
    ];

    static readonly string[] GteControlNames =
    [
        "RT11RT12", "RT13RT21", "RT22RT23", "RT31RT32", "RT33", "TRX", "TRY", "TRZ", "L11L12", "L13L21", "L22L23", "L31L32", "L33",
        "RBK", "GBK", "BBK", "LR1LR2", "LR3LG1", "LG2LG3", "LB1LB2", "LB3", "RFC", "GFC", "BFC", "OFX", "OFY", "H", "DQA", "DQB",
        "ZSF3", "ZSF4", "FLAG",
    ];

    /// <summary>The registers the debugger shows: the 32 general ones, PC, HI, LO, coprocessor 0's, the GTE's data and control
    /// registers (psx-spx's names).</summary>
    public static readonly string[] DebugRegisterNames = BuildRegisterNames();

    static string[] BuildRegisterNames()
    {
        var n = new List<string>(DisasmR3000A.Registers) { "pc", "hi", "lo" };
        n.AddRange(Cop0Names);
        n.AddRange(GteDataNames);
        n.AddRange(GteControlNames);
        return [.. n];
    }

    uint Cop0(int i)
    {
        var c = Machine.Cpu;
        return i switch { 0 => c.Sr, 1 => c.Cause, 2 => c.Epc, 3 => c.BadVaddr, 4 => c.Bpc, 5 => c.Bda, 6 => c.Tar, 7 => c.Dcic, 8 => c.Bdam, _ => c.Bpcm };
    }

    long DebugRegister(int i)
    {
        var c = Machine.Cpu;
        return i switch
        {
            < 32 => c.R[i],
            RegPc => c.Pc,
            RegHi => c.Hi,
            RegLo => c.Lo,
            < RegGteData => Cop0(i - RegCop0),
            < RegGteControl => c.Gte.ReadData(i - RegGteData),
            _ => c.Gte.ReadControl(i - RegGteControl),
        };
    }

    /// <summary>The debugger writes the general registers, HI, LO and the GTE's (PC, coprocessor 0's go through the processor's
    /// own rules: not written here).</summary>
    bool SetDebugRegister(int i, long value)
    {
        var c = Machine.Cpu;
        uint v = (uint)value;
        switch (i)
        {
            case 0: return false; // r0 is always zero
            case < 32: c.R[i] = v; return true;
            case RegHi: c.Hi = v; return true;
            case RegLo: c.Lo = v; return true;
            case >= RegGteData and < RegGteControl: c.Gte.WriteData(i - RegGteData, v); return true;
            case >= RegGteControl when i < DebugRegisterNames.Length: c.Gte.WriteControl(i - RegGteControl, v); return true;
            default: return false;
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<DebugCpu> DebugCpus => _debugCpus ??=
    [
        new DebugCpuOf("R3000A", DisasmR3000A.Instance, 32, DebugRegisterNames, DebugRegister,
            () => Machine.Cpu.Pc, () => Machine.Cpu.R[29], () => Machine.Cycles,
            a => Machine.Peek8((uint)a), h => Machine.Cpu.Debug = h,
            flags: () => FlagsText(Machine.Cpu.Sr),
            setRegister: SetDebugRegister,
            linkRegister: true, delaySlots: 1, returnAddress: DisasmR3000A.ReturnAddress, stepsOverDelaySlots: true),
    ];

    /// <summary>The status register's state: interrupts on (IEc), user mode (KUc), the cache isolated, the boot exception
    /// vectors, the GTE on, and the interrupt mask.</summary>
    static string FlagsText(uint sr) =>
        ((sr & 1) != 0 ? "IE " : "ie ") + ((sr & 2) != 0 ? "USER " : "kernel ") + ((sr & 0x10000) != 0 ? "ISC " : "") + ((sr & 0x400000) != 0 ? "BEV " : "")
        + ((sr & 0x40000000) != 0 ? "GTE " : "") + "IM" + ((sr >> 8) & 0xFF).ToString("X2", global::System.Globalization.CultureInfo.InvariantCulture);

    long IDebugRaster.DebugFrame => Frames;
    int IDebugRaster.DebugScanline => Machine.Gpu.Line;
}
