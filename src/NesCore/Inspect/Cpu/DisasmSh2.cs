using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Hitachi SH-2 (SH7604) of the 32X, from the SH-1/SH-2 Programming Manual's instruction code tables: every instruction one
/// 16-bit big-endian word, operands in Hitachi's order (source first, "MOV.L @(4,R1),R2"). The displacements are shown scaled to
/// bytes; PC-relative loads and MOVA show the address they read, (PC + 4 rounded down to a long for .L and MOVA) + displacement,
/// and the branches their target, PC + 4 + 2 x the displacement. BSR, BSRF, JSR and TRAPA are calls, RTS and RTE returns. The
/// delayed branches (BRA, BSR, BRAF, BSRF, JMP, JSR, RTS, RTE, BT/S, BF/S) run the next instruction first; the processor runs it
/// together with the branch, so a call comes back 4 bytes on. Undefined codes decode to a two-byte "dw". No mode bits.
/// </summary>
public sealed class DisasmSh2 : IDisassembler
{
    public static readonly DisasmSh2 Instance = new();

    public string Name => "SH-2";
    public int MaxLength => 2;

    static readonly string?[] Group2 = ["MOV.B Rm,@Rn", "MOV.W Rm,@Rn", "MOV.L Rm,@Rn", null, "MOV.B Rm,@-Rn", "MOV.W Rm,@-Rn", "MOV.L Rm,@-Rn",
        "DIV0S Rm,Rn", "TST Rm,Rn", "AND Rm,Rn", "XOR Rm,Rn", "OR Rm,Rn", "CMP/STR Rm,Rn", "XTRCT Rm,Rn", "MULU.W Rm,Rn", "MULS.W Rm,Rn"];
    static readonly string?[] Group3 = ["CMP/EQ Rm,Rn", null, "CMP/HS Rm,Rn", "CMP/GE Rm,Rn", "DIV1 Rm,Rn", "DMULU.L Rm,Rn", "CMP/HI Rm,Rn",
        "CMP/GT Rm,Rn", "SUB Rm,Rn", null, "SUBC Rm,Rn", "SUBV Rm,Rn", "ADD Rm,Rn", "DMULS.L Rm,Rn", "ADDC Rm,Rn", "ADDV Rm,Rn"];
    static readonly string[] Group6 = ["MOV.B @Rm,Rn", "MOV.W @Rm,Rn", "MOV.L @Rm,Rn", "MOV Rm,Rn", "MOV.B @Rm+,Rn", "MOV.W @Rm+,Rn",
        "MOV.L @Rm+,Rn", "NOT Rm,Rn", "SWAP.B Rm,Rn", "SWAP.W Rm,Rn", "NEGC Rm,Rn", "NEG Rm,Rn", "EXTU.B Rm,Rn", "EXTU.W Rm,Rn",
        "EXTS.B Rm,Rn", "EXTS.W Rm,Rn"];
    static readonly string[] Control = ["SR", "GBR", "VBR"];
    static readonly string[] SysRegs = ["MACH", "MACL", "PR"];

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        int op = (code.Length > 0 ? code[0] << 8 : 0) | (code.Length > 1 ? code[1] : 0);
        int n = op >> 8 & 15, m = op >> 4 & 15, d4 = op & 15, d8 = op & 0xFF;
        string Rmn(string f) => f.Replace("Rm", string.Create(c, $"R{m}"), StringComparison.Ordinal).Replace("Rn", string.Create(c, $"R{n}"), StringComparison.Ordinal);
        DisasmLine L(string text, DisasmFlow flow = DisasmFlow.None, long target = -1) => new(2, text, flow, target);
        string undefined = string.Create(c, $"dw ${op:X4}");
        long Branch(int disp) => (pc + 4 + 2L * disp) & 0xFFFFFFFFL;
        switch (op >> 12)
        {
            case 0x0:
                switch (d4)
                {
                    case 2 when m < 3: return L(string.Create(c, $"STC {Control[m]},R{n}"));
                    case 3 when m == 0: return L(string.Create(c, $"BSRF R{n}"), DisasmFlow.Call);
                    case 3 when m == 2: return L(string.Create(c, $"BRAF R{n}"), DisasmFlow.Jump);
                    case 4: return L(Rmn("MOV.B Rm,@(R0,Rn)"));
                    case 5: return L(Rmn("MOV.W Rm,@(R0,Rn)"));
                    case 6: return L(Rmn("MOV.L Rm,@(R0,Rn)"));
                    case 7: return L(Rmn("MUL.L Rm,Rn"));
                    case 8 when n == 0 && m < 3: return L(m switch { 0 => "CLRT", 1 => "SETT", _ => "CLRMAC" });
                    case 9 when n == 0 && m < 2: return L(m == 0 ? "NOP" : "DIV0U");
                    case 9 when m == 2: return L(string.Create(c, $"MOVT R{n}"));
                    case 0xA when m < 3: return L(string.Create(c, $"STS {SysRegs[m]},R{n}"));
                    case 0xB when n == 0 && m == 0: return L("RTS", DisasmFlow.Return);
                    case 0xB when n == 0 && m == 1: return L("SLEEP");
                    case 0xB when n == 0 && m == 2: return L("RTE", DisasmFlow.Return);
                    case 0xC: return L(Rmn("MOV.B @(R0,Rm),Rn"));
                    case 0xD: return L(Rmn("MOV.W @(R0,Rm),Rn"));
                    case 0xE: return L(Rmn("MOV.L @(R0,Rm),Rn"));
                    case 0xF: return L(Rmn("MAC.L @Rm+,@Rn+"));
                }
                return L(undefined);
            case 0x1: return L(string.Create(c, $"MOV.L R{m},@({d4 * 4},R{n})"));
            case 0x2: return L(Group2[d4] is { } g2 ? Rmn(g2) : undefined);
            case 0x3: return L(Group3[d4] is { } g3 ? Rmn(g3) : undefined);
            case 0x4:
            {
                int low = op & 0xFF;
                string? text = low switch
                {
                    0x00 => "SHLL", 0x10 => "DT", 0x20 => "SHAL", 0x01 => "SHLR", 0x21 => "SHAR", 0x11 => "CMP/PZ", 0x15 => "CMP/PL",
                    0x04 => "ROTL", 0x24 => "ROTCL", 0x05 => "ROTR", 0x25 => "ROTCR", 0x08 => "SHLL2", 0x18 => "SHLL8", 0x28 => "SHLL16",
                    0x09 => "SHLR2", 0x19 => "SHLR8", 0x29 => "SHLR16",
                    _ => null,
                };
                if (text != null) return L(string.Create(c, $"{text} R{n}"));
                switch (low)
                {
                    case 0x0B: return L(string.Create(c, $"JSR @R{n}"), DisasmFlow.Call);
                    case 0x2B: return L(string.Create(c, $"JMP @R{n}"), DisasmFlow.Jump);
                    case 0x1B: return L(string.Create(c, $"TAS.B @R{n}"));
                    case 0x0E or 0x1E or 0x2E: return L(string.Create(c, $"LDC R{n},{Control[m]}"));
                    case 0x07 or 0x17 or 0x27: return L(string.Create(c, $"LDC.L @R{n}+,{Control[m]}"));
                    case 0x03 or 0x13 or 0x23: return L(string.Create(c, $"STC.L {Control[m]},@-R{n}"));
                    case 0x0A or 0x1A or 0x2A: return L(string.Create(c, $"LDS R{n},{SysRegs[m]}"));
                    case 0x06 or 0x16 or 0x26: return L(string.Create(c, $"LDS.L @R{n}+,{SysRegs[m]}"));
                    case 0x02 or 0x12 or 0x22: return L(string.Create(c, $"STS.L {SysRegs[m]},@-R{n}"));
                }
                if (d4 == 0xF) return L(Rmn("MAC.W @Rm+,@Rn+"));
                return L(undefined);
            }
            case 0x5: return L(string.Create(c, $"MOV.L @({d4 * 4},R{m}),R{n}"));
            case 0x6: return L(Rmn(Group6[d4]));
            case 0x7: return L(string.Create(c, $"ADD #{(sbyte)d8},R{n}"));
            case 0x8:
                switch (n)
                {
                    case 0x0: return L(string.Create(c, $"MOV.B R0,@({d4},R{m})"));
                    case 0x1: return L(string.Create(c, $"MOV.W R0,@({d4 * 2},R{m})"));
                    case 0x4: return L(string.Create(c, $"MOV.B @({d4},R{m}),R0"));
                    case 0x5: return L(string.Create(c, $"MOV.W @({d4 * 2},R{m}),R0"));
                    case 0x8: return L(string.Create(c, $"CMP/EQ #{(sbyte)d8},R0"));
                    case 0x9 or 0xB or 0xD or 0xF:
                    {
                        long t = Branch((sbyte)d8);
                        string name = n switch { 0x9 => "BT", 0xB => "BF", 0xD => "BT/S", _ => "BF/S" };
                        return L(string.Create(c, $"{name} ${t:X8}"), DisasmFlow.Jump | DisasmFlow.Conditional, t);
                    }
                }
                return L(undefined);
            case 0x9: return L(string.Create(c, $"MOV.W @(${(pc + 4 + d8 * 2) & 0xFFFFFFFFL:X8},PC),R{n}"));
            case 0xA or 0xB:
            {
                long t = Branch(op << 20 >> 20);
                return L(string.Create(c, $"{(op >> 12 == 0xA ? "BRA" : "BSR")} ${t:X8}"), op >> 12 == 0xA ? DisasmFlow.Jump : DisasmFlow.Call, t);
            }
            case 0xC:
                switch (n)
                {
                    case 0x0: return L(string.Create(c, $"MOV.B R0,@({d8},GBR)"));
                    case 0x1: return L(string.Create(c, $"MOV.W R0,@({d8 * 2},GBR)"));
                    case 0x2: return L(string.Create(c, $"MOV.L R0,@({d8 * 4},GBR)"));
                    case 0x3: return L(string.Create(c, $"TRAPA #${d8:X2}"), DisasmFlow.Call);
                    case 0x4: return L(string.Create(c, $"MOV.B @({d8},GBR),R0"));
                    case 0x5: return L(string.Create(c, $"MOV.W @({d8 * 2},GBR),R0"));
                    case 0x6: return L(string.Create(c, $"MOV.L @({d8 * 4},GBR),R0"));
                    case 0x7: return L(string.Create(c, $"MOVA @(${((pc + 4) & ~3L) + d8 * 4 & 0xFFFFFFFFL:X8},PC),R0"));
                    default:
                    {
                        string[] names = ["TST", "AND", "XOR", "OR", "TST.B", "AND.B", "XOR.B", "OR.B"];
                        return L(string.Create(c, $"{names[n - 8]} #${d8:X2},{(n < 12 ? "R0" : "@(R0,GBR)")}"));
                    }
                }
            case 0xD: return L(string.Create(c, $"MOV.L @(${((pc + 4) & ~3L) + d8 * 4 & 0xFFFFFFFFL:X8},PC),R{n}"));
            case 0xE: return L(string.Create(c, $"MOV #{(sbyte)d8},R{n}"));
            default: return L(undefined);
        }
    }

    /// <summary>Where a call at <paramref name="pc"/> comes back to: TRAPA's next instruction, the delayed calls' 4 bytes on (after
    /// their delay slot).</summary>
    public static long ReturnAddress(long pc, DisasmLine line) =>
        line.Text.StartsWith("TRAPA", StringComparison.Ordinal) ? pc + 2 : pc + 4;
}
