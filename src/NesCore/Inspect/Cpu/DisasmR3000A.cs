using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The MIPS R3000A (the PlayStation's CW33300) with its system coprocessor (COP0) and the GTE (COP2), from psx-spx "CPU
/// Specifications" (the opcode encoding tables, the COP0 register names and the GTE command list): every instruction one 32-bit
/// little-endian word, operands in MIPS order (destination first, "addiu sp,sp,-$20"; loads and stores "lw a0,$10(sp)"). The
/// registers go by their usual MIPS names (zero, at, v0-v1, a0-a3, t0-t9, s0-s7, k0-k1, gp, sp, fp, ra). Branches show their target
/// (the delay slot's address + 4 x the offset), J and JAL theirs (the delay slot's top four bits with the 26-bit index). JAL, JALR,
/// BLTZAL, BGEZAL and SYSCALL are calls, "jr ra" and RFE returns; the jumps and branches run their delay slot first, so a call comes
/// back 8 bytes on. "nop" is SLL zero,zero,0. Undefined words decode to a four-byte "dw". No mode bits.
/// </summary>
public sealed class DisasmR3000A : IDisassembler
{
    public static readonly DisasmR3000A Instance = new();

    public string Name => "R3000A";
    public int MaxLength => 4;

    /// <summary>The general registers' names, by number.</summary>
    public static readonly string[] Registers =
    [
        "zero", "at", "v0", "v1", "a0", "a1", "a2", "a3", "t0", "t1", "t2", "t3", "t4", "t5", "t6", "t7",
        "s0", "s1", "s2", "s3", "s4", "s5", "s6", "s7", "t8", "t9", "k0", "k1", "gp", "sp", "fp", "ra",
    ];

    /// <summary>The COP0 registers the R3000A has (psx-spx "COP0 - Register Summary"), by number; null where there is none.</summary>
    public static readonly string?[] Cop0Registers =
    [
        null, null, null, "BPC", null, "BDA", "JUMPDEST", "DCIC", "BadVaddr", "BDAM", null, "BPCM", "SR", "CAUSE", "EPC", "PRID",
    ];

    /// <summary>The GTE commands by their function number (psx-spx "GTE Command Summary"); null where there is none.</summary>
    static readonly string?[] GteCommands = MakeGte();

    static string?[] MakeGte()
    {
        var t = new string?[64];
        t[0x01] = "RTPS"; t[0x06] = "NCLIP"; t[0x0C] = "OP"; t[0x10] = "DPCS"; t[0x11] = "INTPL"; t[0x12] = "MVMVA"; t[0x13] = "NCDS";
        t[0x14] = "CDP"; t[0x16] = "NCDT"; t[0x1B] = "NCCS"; t[0x1C] = "CC"; t[0x1E] = "NCS"; t[0x20] = "NCT"; t[0x28] = "SQR";
        t[0x29] = "DCPL"; t[0x2A] = "DPCT"; t[0x2D] = "AVSZ3"; t[0x2E] = "AVSZ4"; t[0x30] = "RTPT"; t[0x3D] = "GPF"; t[0x3E] = "GPL";
        t[0x3F] = "NCCT";
        return t;
    }

    static readonly string?[] Special = MakeSpecial();

    static string?[] MakeSpecial()
    {
        var t = new string?[64];
        t[0x00] = "sll"; t[0x02] = "srl"; t[0x03] = "sra"; t[0x04] = "sllv"; t[0x06] = "srlv"; t[0x07] = "srav"; t[0x08] = "jr";
        t[0x09] = "jalr"; t[0x0C] = "syscall"; t[0x0D] = "break"; t[0x10] = "mfhi"; t[0x11] = "mthi"; t[0x12] = "mflo"; t[0x13] = "mtlo";
        t[0x18] = "mult"; t[0x19] = "multu"; t[0x1A] = "div"; t[0x1B] = "divu"; t[0x20] = "add"; t[0x21] = "addu"; t[0x22] = "sub";
        t[0x23] = "subu"; t[0x24] = "and"; t[0x25] = "or"; t[0x26] = "xor"; t[0x27] = "nor"; t[0x2A] = "slt"; t[0x2B] = "sltu";
        return t;
    }

    static readonly string?[] Memory = MakeMemory();

    static string?[] MakeMemory()
    {
        var t = new string?[64];
        t[0x20] = "lb"; t[0x21] = "lh"; t[0x22] = "lwl"; t[0x23] = "lw"; t[0x24] = "lbu"; t[0x25] = "lhu"; t[0x26] = "lwr";
        t[0x28] = "sb"; t[0x29] = "sh"; t[0x2A] = "swl"; t[0x2B] = "sw"; t[0x2E] = "swr"; t[0x32] = "lwc2"; t[0x3A] = "swc2";
        return t;
    }

    static string Signed(int v) => v < 0 ? string.Create(CultureInfo.InvariantCulture, $"-${-v:X}") : string.Create(CultureInfo.InvariantCulture, $"${v:X}");

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        uint w = 0;
        for (int i = 0; i < 4 && i < code.Length; i++) w |= (uint)code[i] << (i * 8);
        int op = (int)(w >> 26), rs = (int)(w >> 21) & 31, rt = (int)(w >> 16) & 31, rd = (int)(w >> 11) & 31, sa = (int)(w >> 6) & 31;
        int fn = (int)(w & 63);
        short imm = (short)w;
        string S = Registers[rs], T = Registers[rt], D = Registers[rd];
        long branch = (pc + 4 + imm * 4L) & 0xFFFFFFFFL;
        DisasmLine L(string text, DisasmFlow flow = DisasmFlow.None, long target = -1) => new(4, text, flow, target);
        string undefined = string.Create(c, $"dw ${w:X8}");
        switch (op)
        {
            case 0x00:
            {
                if (w == 0) return L("nop");
                if (Special[fn] is not { } name) return L(undefined);
                return fn switch
                {
                    0x00 or 0x02 or 0x03 => L(string.Create(c, $"{name} {D},{T},{sa}")),
                    0x04 or 0x06 or 0x07 => L(string.Create(c, $"{name} {D},{T},{S}")),
                    0x08 => L(string.Create(c, $"jr {S}"), rs == 31 ? DisasmFlow.Return : DisasmFlow.Jump),
                    0x09 => L(rd == 31 ? string.Create(c, $"jalr {S}") : string.Create(c, $"jalr {D},{S}"), DisasmFlow.Call),
                    0x0C => L(string.Create(c, $"syscall ${(w >> 6) & 0xFFFFF:X}"), DisasmFlow.Call),
                    0x0D => L(string.Create(c, $"break ${(w >> 6) & 0xFFFFF:X}")),
                    0x10 or 0x12 => L(string.Create(c, $"{name} {D}")),
                    0x11 or 0x13 => L(string.Create(c, $"{name} {S}")),
                    0x18 or 0x19 or 0x1A or 0x1B => L(string.Create(c, $"{name} {S},{T}")),
                    _ => L(string.Create(c, $"{name} {D},{S},{T}")),
                };
            }
            case 0x01:
            {
                // REGIMM: psx-spx, rt bit 0 picks GEZ, rt bits 1-4 = 8 the linking forms
                bool gez = (rt & 1) != 0, link = (rt & 0x1E) == 0x10;
                if (rt is not (0 or 1 or 0x10 or 0x11)) return L(undefined);
                string name = (gez ? "bgez" : "bltz") + (link ? "al" : "");
                return L(string.Create(c, $"{name} {S},${branch:X8}"), link ? DisasmFlow.Call : DisasmFlow.Jump | DisasmFlow.Conditional, branch);
            }
            case 0x02 or 0x03:
            {
                long target = ((pc + 4) & 0xF0000000L) | (w & 0x3FFFFFFL) << 2;
                return L(string.Create(c, $"{(op == 2 ? "j" : "jal")} ${target:X8}"), op == 2 ? DisasmFlow.Jump : DisasmFlow.Call, target);
            }
            case 0x04 or 0x05:
            {
                string name = op == 4 ? "beq" : "bne";
                if (op == 4 && rs == 0 && rt == 0) return L(string.Create(c, $"b ${branch:X8}"), DisasmFlow.Jump, branch);
                return L(string.Create(c, $"{name} {S},{T},${branch:X8}"), DisasmFlow.Jump | DisasmFlow.Conditional, branch);
            }
            case 0x06 or 0x07:
                if (rt != 0) return L(undefined);
                return L(string.Create(c, $"{(op == 6 ? "blez" : "bgtz")} {S},${branch:X8}"), DisasmFlow.Jump | DisasmFlow.Conditional, branch);
            case 0x08: return L(string.Create(c, $"addi {T},{S},{Signed(imm)}"));
            case 0x09: return L(rs == 0 ? string.Create(c, $"li {T},{Signed(imm)}") : string.Create(c, $"addiu {T},{S},{Signed(imm)}"));
            case 0x0A: return L(string.Create(c, $"slti {T},{S},{Signed(imm)}"));
            case 0x0B: return L(string.Create(c, $"sltiu {T},{S},{Signed(imm)}"));
            case 0x0C: return L(string.Create(c, $"andi {T},{S},${(ushort)imm:X}"));
            case 0x0D: return L(string.Create(c, $"ori {T},{S},${(ushort)imm:X}"));
            case 0x0E: return L(string.Create(c, $"xori {T},{S},${(ushort)imm:X}"));
            case 0x0F: return rs != 0 ? L(undefined) : L(string.Create(c, $"lui {T},${(ushort)imm:X}"));
            case 0x10:
                if (rs == 0x10 && fn == 0x10) return L("rfe", DisasmFlow.Return);
                if (rs is 0 or 4)
                {
                    string reg = Cop0Registers.Length > rd && Cop0Registers[rd] is { } n ? n : string.Create(c, $"cop0r{rd}");
                    return L(string.Create(c, $"{(rs == 0 ? "mfc0" : "mtc0")} {T},{reg}"));
                }
                return L(undefined);
            case 0x12:
                if ((w & 0x02000000) != 0)
                {
                    // a GTE command: its name, then the fields psx-spx lists (sf: shift 12, lm: saturate to 0; MVMVA's matrix,
                    // vector and translation)
                    if (GteCommands[fn] is not { } cmd) return L(undefined);
                    var text = new System.Text.StringBuilder(cmd);
                    if (fn == 0x12)
                        text.Append(c, $" mx{(w >> 17) & 3},v{(w >> 15) & 3},cv{(w >> 13) & 3}");
                    if ((w & 0x80000) != 0) text.Append(" sf");
                    if ((w & 0x400) != 0) text.Append(" lm");
                    return L(text.ToString());
                }
                return rs switch
                {
                    0 => L(string.Create(c, $"mfc2 {T},gd{rd}")),
                    2 => L(string.Create(c, $"cfc2 {T},gc{rd}")),
                    4 => L(string.Create(c, $"mtc2 {T},gd{rd}")),
                    6 => L(string.Create(c, $"ctc2 {T},gc{rd}")),
                    _ => L(undefined),
                };
        }
        if (Memory[op] is { } mem)
        {
            string reg = op is 0x32 or 0x3A ? string.Create(c, $"gd{rt}") : T;
            return L(string.Create(c, $"{mem} {reg},{Signed(imm)}({S})"));
        }
        return L(undefined);
    }

    /// <summary>Where a call at <paramref name="pc"/> comes back to: SYSCALL's next instruction (the handler returns past it), the
    /// other calls 8 bytes on (after their delay slot).</summary>
    public static long ReturnAddress(long pc, DisasmLine line) =>
        line.Text.StartsWith("syscall", StringComparison.Ordinal) ? pc + 4 : pc + 8;
}
