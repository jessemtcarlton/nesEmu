using System.Globalization;
using NesCore.Inspect.Cpu;

namespace N64Core;

/// <summary>
/// The MIPS III VR4300 (the Nintendo 64's CPU) and the RSP's scalar and vector units, from NEC's VR4300 user's manual (the
/// opcode tables, COP0 and COP1) and n64brew "RSP CPU Core" (COP2 and the vector loads and stores): every instruction one
/// 32-bit big-endian word, operands in MIPS order ("addiu sp,sp,-$20", "lw a0,$10(sp)"), the usual register names. Branches
/// show their target (the delay slot's address + 4 x the offset); the likely forms end in "l". JAL, JALR, BLTZAL / BGEZAL and
/// SYSCALL are calls, "jr ra" and ERET returns. "nop" is SLL zero,zero,0. Undefined words decode to a four-byte "dw".
/// <see cref="Rsp"/> gives the RSP's set (no HI / LO, no FPU, COP2 vector operations with their element field).
/// </summary>
public sealed class DisasmVr4300 : IDisassembler
{
    public static readonly DisasmVr4300 Instance = new(false);
    /// <summary>The RSP's instruction set.</summary>
    public static readonly DisasmVr4300 Rsp = new(true);

    readonly bool _rsp;

    DisasmVr4300(bool rsp) => _rsp = rsp;

    public string Name => _rsp ? "RSP" : "VR4300";
    public int MaxLength => 4;

    /// <summary>The general registers' names, by number.</summary>
    public static readonly string[] Registers =
    [
        "zero", "at", "v0", "v1", "a0", "a1", "a2", "a3", "t0", "t1", "t2", "t3", "t4", "t5", "t6", "t7",
        "s0", "s1", "s2", "s3", "s4", "s5", "s6", "s7", "t8", "t9", "k0", "k1", "gp", "sp", "fp", "ra",
    ];

    /// <summary>The COP0 registers by number (VR4300 manual, chapter 5).</summary>
    public static readonly string[] Cop0Registers =
    [
        "Index", "Random", "EntryLo0", "EntryLo1", "Context", "PageMask", "Wired", "cop0r7", "BadVAddr", "Count", "EntryHi", "Compare",
        "Status", "Cause", "EPC", "PRId", "Config", "LLAddr", "WatchLo", "WatchHi", "XContext", "cop0r21", "cop0r22", "cop0r23",
        "cop0r24", "cop0r25", "PErr", "CacheErr", "TagLo", "TagHi", "ErrorEPC", "cop0r31",
    ];

    /// <summary>The RSP's COP0 registers: the SP and DP registers.</summary>
    public static readonly string[] RspCop0Registers =
    [
        "SP_MEM_ADDR", "SP_DRAM_ADDR", "SP_RD_LEN", "SP_WR_LEN", "SP_STATUS", "SP_DMA_FULL", "SP_DMA_BUSY", "SP_SEMAPHORE",
        "DPC_START", "DPC_END", "DPC_CURRENT", "DPC_STATUS", "DPC_CLOCK", "DPC_BUFBUSY", "DPC_PIPEBUSY", "DPC_TMEM",
        "cop0r16", "cop0r17", "cop0r18", "cop0r19", "cop0r20", "cop0r21", "cop0r22", "cop0r23", "cop0r24", "cop0r25", "cop0r26", "cop0r27",
        "cop0r28", "cop0r29", "cop0r30", "cop0r31",
    ];

    static readonly string?[] Special = MakeSpecial();

    static string?[] MakeSpecial()
    {
        var t = new string?[64];
        t[0x00] = "sll"; t[0x02] = "srl"; t[0x03] = "sra"; t[0x04] = "sllv"; t[0x06] = "srlv"; t[0x07] = "srav"; t[0x08] = "jr";
        t[0x09] = "jalr"; t[0x0C] = "syscall"; t[0x0D] = "break"; t[0x0F] = "sync"; t[0x10] = "mfhi"; t[0x11] = "mthi"; t[0x12] = "mflo";
        t[0x13] = "mtlo"; t[0x14] = "dsllv"; t[0x16] = "dsrlv"; t[0x17] = "dsrav"; t[0x18] = "mult"; t[0x19] = "multu"; t[0x1A] = "div";
        t[0x1B] = "divu"; t[0x1C] = "dmult"; t[0x1D] = "dmultu"; t[0x1E] = "ddiv"; t[0x1F] = "ddivu"; t[0x20] = "add"; t[0x21] = "addu";
        t[0x22] = "sub"; t[0x23] = "subu"; t[0x24] = "and"; t[0x25] = "or"; t[0x26] = "xor"; t[0x27] = "nor"; t[0x2A] = "slt";
        t[0x2B] = "sltu"; t[0x2C] = "dadd"; t[0x2D] = "daddu"; t[0x2E] = "dsub"; t[0x2F] = "dsubu"; t[0x30] = "tge"; t[0x31] = "tgeu";
        t[0x32] = "tlt"; t[0x33] = "tltu"; t[0x34] = "teq"; t[0x36] = "tne"; t[0x38] = "dsll"; t[0x3A] = "dsrl"; t[0x3B] = "dsra";
        t[0x3C] = "dsll32"; t[0x3E] = "dsrl32"; t[0x3F] = "dsra32";
        return t;
    }

    static readonly string?[] Memory = MakeMemory();

    static string?[] MakeMemory()
    {
        var t = new string?[64];
        t[0x1A] = "ldl"; t[0x1B] = "ldr"; t[0x20] = "lb"; t[0x21] = "lh"; t[0x22] = "lwl"; t[0x23] = "lw"; t[0x24] = "lbu"; t[0x25] = "lhu";
        t[0x26] = "lwr"; t[0x27] = "lwu"; t[0x28] = "sb"; t[0x29] = "sh"; t[0x2A] = "swl"; t[0x2B] = "sw"; t[0x2C] = "sdl"; t[0x2D] = "sdr";
        t[0x2E] = "swr"; t[0x2F] = "cache"; t[0x30] = "ll"; t[0x31] = "lwc1"; t[0x34] = "lld"; t[0x35] = "ldc1"; t[0x37] = "ld";
        t[0x38] = "sc"; t[0x39] = "swc1"; t[0x3C] = "scd"; t[0x3D] = "sdc1"; t[0x3F] = "sd";
        return t;
    }

    static readonly string[] FpuOps = MakeFpu();

    static string[] MakeFpu()
    {
        var t = new string[64];
        string[] names = ["add", "sub", "mul", "div", "sqrt", "abs", "mov", "neg", "round.l", "trunc.l", "ceil.l", "floor.l", "round.w", "trunc.w", "ceil.w", "floor.w"];
        for (int i = 0; i < names.Length; i++) t[i] = names[i];
        t[32] = "cvt.s"; t[33] = "cvt.d"; t[36] = "cvt.w"; t[37] = "cvt.l";
        string[] cond = ["f", "un", "eq", "ueq", "olt", "ult", "ole", "ule", "sf", "ngle", "seq", "ngl", "lt", "nge", "le", "ngt"];
        for (int i = 0; i < 16; i++) t[48 + i] = "c." + cond[i];
        return t;
    }

    static readonly string?[] VectorOps = MakeVector();

    static string?[] MakeVector()
    {
        var t = new string?[64];
        string[] a = ["vmulf", "vmulu", "vrndp", "vmulq", "vmudl", "vmudm", "vmudn", "vmudh", "vmacf", "vmacu", "vrndn", "vmacq", "vmadl", "vmadm", "vmadn", "vmadh",
            "vadd", "vsub", null!, "vabs", "vaddc", "vsubc"];
        for (int i = 0; i < a.Length; i++) t[i] = a[i];
        t[0x1D] = "vsar";
        string[] b = ["vlt", "veq", "vne", "vge", "vcl", "vch", "vcr", "vmrg", "vand", "vnand", "vor", "vnor", "vxor", "vnxor"];
        for (int i = 0; i < b.Length; i++) t[0x20 + i] = b[i];
        string[] c = ["vrcp", "vrcpl", "vrcph", "vmov", "vrsq", "vrsql", "vrsqh", "vnop"];
        for (int i = 0; i < c.Length; i++) t[0x30 + i] = c[i];
        t[0x3F] = "vnull";
        return t;
    }

    static readonly string[] VectorMemory = ["bv", "sv", "lv", "dv", "qv", "rv", "pv", "uv", "hv", "fv", "wv", "tv"];
    static readonly string[] Elements = ["", "", "[0q]", "[1q]", "[0h]", "[1h]", "[2h]", "[3h]", "[0]", "[1]", "[2]", "[3]", "[4]", "[5]", "[6]", "[7]"];

    static string Signed(int v) => v < 0 ? string.Create(CultureInfo.InvariantCulture, $"-${-v:X}") : string.Create(CultureInfo.InvariantCulture, $"${v:X}");

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        uint w = 0;
        for (int i = 0; i < 4 && i < code.Length; i++) w = w << 8 | code[i];
        int op = (int)(w >> 26), rs = (int)(w >> 21) & 31, rt = (int)(w >> 16) & 31, rd = (int)(w >> 11) & 31, sa = (int)(w >> 6) & 31;
        int fn = (int)(w & 63);
        short imm = (short)w;
        string S = Registers[rs], T = Registers[rt], D = Registers[rd];
        long mask = _rsp ? 0xFFC : 0xFFFFFFFFL;
        long branch = (pc + 4 + imm * 4L) & mask;
        DisasmLine L(string text, DisasmFlow flow = DisasmFlow.None, long target = -1) => new(4, text, flow, target);
        string undefined = string.Create(c, $"dw ${w:X8}");
        switch (op)
        {
            case 0x00:
                {
                    if (w == 0) return L("nop");
                    if (Special[fn] is not { } name) return L(undefined);
                    if (_rsp && fn is 0x0C or 0x0F or >= 0x10 and <= 0x1F or >= 0x2C) return L(undefined);
                    return fn switch
                    {
                        0x00 or 0x02 or 0x03 or 0x38 or 0x3A or 0x3B or 0x3C or 0x3E or 0x3F => L(string.Create(c, $"{name} {D},{T},{sa}")),
                        0x04 or 0x06 or 0x07 or 0x14 or 0x16 or 0x17 => L(string.Create(c, $"{name} {D},{T},{S}")),
                        0x08 => L(string.Create(c, $"jr {S}"), rs == 31 ? DisasmFlow.Return : DisasmFlow.Jump),
                        0x09 => L(rd == 31 ? string.Create(c, $"jalr {S}") : string.Create(c, $"jalr {D},{S}"), DisasmFlow.Call),
                        0x0C => L(string.Create(c, $"syscall ${(w >> 6) & 0xFFFFF:X}"), DisasmFlow.Call),
                        0x0D => L(string.Create(c, $"break ${(w >> 6) & 0xFFFFF:X}")),
                        0x0F => L("sync"),
                        0x10 or 0x12 => L(string.Create(c, $"{name} {D}")),
                        0x11 or 0x13 => L(string.Create(c, $"{name} {S}")),
                        >= 0x18 and <= 0x1F or >= 0x30 and <= 0x36 => L(string.Create(c, $"{name} {S},{T}")),
                        _ => L(string.Create(c, $"{name} {D},{S},{T}")),
                    };
                }
            case 0x01:
                {
                    string? name = rt switch
                    {
                        0 => "bltz", 1 => "bgez", 2 => "bltzl", 3 => "bgezl", 8 => "tgei", 9 => "tgeiu", 10 => "tlti", 11 => "tltiu", 12 => "teqi",
                        14 => "tnei", 16 => "bltzal", 17 => "bgezal", 18 => "bltzall", 19 => "bgezall", _ => null,
                    };
                    if (name == null || (_rsp && rt is not (0 or 1 or 16 or 17))) return L(undefined);
                    if (rt is >= 8 and <= 14) return L(string.Create(c, $"{name} {S},{Signed(imm)}"));
                    bool link = rt >= 16;
                    return L(string.Create(c, $"{name} {S},${branch:X8}"), link ? DisasmFlow.Call : DisasmFlow.Jump | DisasmFlow.Conditional, branch);
                }
            case 0x02 or 0x03:
                {
                    long target = _rsp ? (w << 2) & 0xFFC : ((pc + 4) & 0xF0000000L) | (w & 0x3FFFFFFL) << 2;
                    return L(string.Create(c, $"{(op == 2 ? "j" : "jal")} ${target:X8}"), op == 2 ? DisasmFlow.Jump : DisasmFlow.Call, target);
                }
            case 0x04 or 0x05 or 0x14 or 0x15:
                {
                    if (_rsp && op >= 0x14) return L(undefined);
                    string name = (op & 1) == 0 ? "beq" : "bne";
                    if (op >= 0x14) name += "l";
                    if (op == 4 && rs == 0 && rt == 0) return L(string.Create(c, $"b ${branch:X8}"), DisasmFlow.Jump, branch);
                    return L(string.Create(c, $"{name} {S},{T},${branch:X8}"), DisasmFlow.Jump | DisasmFlow.Conditional, branch);
                }
            case 0x06 or 0x07 or 0x16 or 0x17:
                {
                    if (rt != 0 || (_rsp && op >= 0x16)) return L(undefined);
                    string name = ((op & 1) == 0 ? "blez" : "bgtz") + (op >= 0x16 ? "l" : "");
                    return L(string.Create(c, $"{name} {S},${branch:X8}"), DisasmFlow.Jump | DisasmFlow.Conditional, branch);
                }
            case 0x08: return L(string.Create(c, $"addi {T},{S},{Signed(imm)}"));
            case 0x09: return L(rs == 0 ? string.Create(c, $"li {T},{Signed(imm)}") : string.Create(c, $"addiu {T},{S},{Signed(imm)}"));
            case 0x0A: return L(string.Create(c, $"slti {T},{S},{Signed(imm)}"));
            case 0x0B: return L(string.Create(c, $"sltiu {T},{S},{Signed(imm)}"));
            case 0x0C: return L(string.Create(c, $"andi {T},{S},${(ushort)imm:X}"));
            case 0x0D: return L(string.Create(c, $"ori {T},{S},${(ushort)imm:X}"));
            case 0x0E: return L(string.Create(c, $"xori {T},{S},${(ushort)imm:X}"));
            case 0x0F: return rs != 0 ? L(undefined) : L(string.Create(c, $"lui {T},${(ushort)imm:X}"));
            case 0x18 or 0x19:
                return _rsp ? L(undefined) : L(string.Create(c, $"{(op == 0x18 ? "daddi" : "daddiu")} {T},{S},{Signed(imm)}"));
            case 0x10:
                {
                    var names = _rsp ? RspCop0Registers : Cop0Registers;
                    switch (rs)
                    {
                        case 0: return L(string.Create(c, $"mfc0 {T},{names[rd]}"));
                        case 1 when !_rsp: return L(string.Create(c, $"dmfc0 {T},{names[rd]}"));
                        case 4: return L(string.Create(c, $"mtc0 {T},{names[rd]}"));
                        case 5 when !_rsp: return L(string.Create(c, $"dmtc0 {T},{names[rd]}"));
                        case 16 when !_rsp:
                            return fn switch
                            {
                                0x01 => L("tlbr"),
                                0x02 => L("tlbwi"),
                                0x06 => L("tlbwr"),
                                0x08 => L("tlbp"),
                                0x18 => L("eret", DisasmFlow.Return),
                                _ => L(undefined),
                            };
                        default: return L(undefined);
                    }
                }
            case 0x11 when !_rsp:
                {
                    switch (rs)
                    {
                        case 0: return L(string.Create(c, $"mfc1 {T},f{rd}"));
                        case 1: return L(string.Create(c, $"dmfc1 {T},f{rd}"));
                        case 2: return L(string.Create(c, $"cfc1 {T},fcr{rd}"));
                        case 4: return L(string.Create(c, $"mtc1 {T},f{rd}"));
                        case 5: return L(string.Create(c, $"dmtc1 {T},f{rd}"));
                        case 6: return L(string.Create(c, $"ctc1 {T},fcr{rd}"));
                        case 8:
                            {
                                string name = (rt & 3) switch { 0 => "bc1f", 1 => "bc1t", 2 => "bc1fl", _ => "bc1tl" };
                                return L(string.Create(c, $"{name} ${branch:X8}"), DisasmFlow.Jump | DisasmFlow.Conditional, branch);
                            }
                        case 16 or 17 or 20 or 21:
                            {
                                string? name = FpuOps[fn];
                                if (name == null) return L(undefined);
                                char f = rs switch { 16 => 's', 17 => 'd', 20 => 'w', _ => 'l' };
                                int fd = sa;
                                if (fn >= 48) return L(string.Create(c, $"{name}.{f} f{rd},f{rt}"));
                                if (fn <= 3) return L(string.Create(c, $"{name}.{f} f{fd},f{rd},f{rt}"));
                                return L(string.Create(c, $"{name}.{f} f{fd},f{rd}"));
                            }
                        default: return L(undefined);
                    }
                }
            case 0x12 when _rsp:
                {
                    if ((w & 0x02000000) != 0)
                    {
                        if (VectorOps[fn] is not { } v) return L(undefined);
                        int e = (int)(w >> 21) & 15, vd = sa;
                        if (fn is >= 0x30 and <= 0x36) return L(string.Create(c, $"{v} $v{vd}[{rd & 7}],$v{rt}[{e & 7}]"));
                        if (fn is 0x37 or 0x3F) return L(v);
                        return L(string.Create(c, $"{v} $v{vd},$v{rd},$v{rt}{Elements[e]}"));
                    }
                    int el = (int)(w >> 7) & 15;
                    return rs switch
                    {
                        0 => L(string.Create(c, $"mfc2 {T},$v{rd}[{el}]")),
                        2 => L(string.Create(c, $"cfc2 {T},{(rd & 3) switch { 0 => "vco", 1 => "vcc", _ => "vce" }}")),
                        4 => L(string.Create(c, $"mtc2 {T},$v{rd}[{el}]")),
                        6 => L(string.Create(c, $"ctc2 {T},{(rd & 3) switch { 0 => "vco", 1 => "vcc", _ => "vce" }}")),
                        _ => L(undefined),
                    };
                }
            case 0x32 or 0x3A when _rsp:
                {
                    int vop = rd;
                    if (vop >= VectorMemory.Length) return L(undefined);
                    int size = vop switch { 0 => 1, 1 => 2, 2 => 4, 3 => 8, 6 or 7 => 8, _ => 16 };
                    int off = ((int)(w << 25) >> 25) * size;
                    int el = (int)(w >> 7) & 15;
                    return L(string.Create(c, $"{(op == 0x32 ? "l" : "s")}{VectorMemory[vop]} $v{rt}[{el}],{Signed(off)}({S})"));
                }
        }
        if (Memory[op] is { } mem)
        {
            if (_rsp && op is not (0x20 or 0x21 or 0x23 or 0x24 or 0x25 or 0x27 or 0x28 or 0x29 or 0x2B)) return L(undefined);
            if (op == 0x2F) return L(string.Create(c, $"cache ${rt:X},{Signed(imm)}({S})"));
            string reg = op is 0x31 or 0x35 or 0x39 or 0x3D ? string.Create(c, $"f{rt}") : T;
            return L(string.Create(c, $"{mem} {reg},{Signed(imm)}({S})"));
        }
        return L(undefined);
    }

    /// <summary>Where a call at <paramref name="pc"/> comes back to: SYSCALL's next instruction, the other calls 8 bytes on
    /// (after their delay slot).</summary>
    public static long ReturnAddress(long pc, DisasmLine line)
        => line.Text.StartsWith("syscall", StringComparison.Ordinal) ? pc + 4 : pc + 8;
}
