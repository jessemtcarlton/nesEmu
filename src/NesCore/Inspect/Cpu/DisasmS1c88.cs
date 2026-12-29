using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Epson S1C88 in its maximum mode (the Pokémon mini's CPU), from the S1C88 Core CPU Manual's instruction list and operation
/// code maps (Appendix A, maps 1-3: the first page, then the pages after the prefixes CEh and CFh). Epson's syntax: destination
/// first ("LD A,[HL]", "ADD A,#$12"), data addressed by [HL], [hhll], [BR:ll], [IX], [IY], [IX+dd], [IX+L], [SP+dd]. Operands
/// follow the opcode, low byte first. Addresses are the console's 24-bit physical ones: 0000h-7FFFh is bank 0 and the code bank
/// at 8000h-FFFFh is (CB &lt;&lt; 15) + offset, so a relative branch's target is put in the bank the instruction is in (a branch
/// from bank 0 into 8000h-FFFFh goes to the bank the code selects, shown here as bank 1). Relative displacements count from the
/// instruction's last byte. The calls (CARS, CARL, CALL, INT) push the address after them; RET, RETE and RETS are returns. The
/// undefined codes decode as "db"; FEh (the built-in BIOS's trap) as one byte. No mode bits.
/// </summary>
public sealed class DisasmS1c88 : IDisassembler
{
    /// <summary>The disassembler (it keeps no state).</summary>
    public static readonly DisasmS1c88 Instance = new();

    /// <inheritdoc/>
    public string Name => "S1C88";

    /// <inheritdoc/>
    public int MaxLength => 4;

    static readonly string[] Alu = ["ADD", "ADC", "SUB", "SBC", "AND", "OR", "CP", "XOR"];
    static readonly string[] AluSrc = ["A", "B", "#", "[HL]", "[BR:", "[", "[IX]", "[IY]"];
    static readonly string[] LdSrc = ["A", "B", "L", "H", "[BR:", "[HL]", "[IX]", "[IY]"];
    static readonly string[] R8 = ["A", "B", "L", "H"];
    static readonly string[] Rp = ["BA", "HL", "IX", "IY"];
    static readonly string[] Shifts = ["SLA", "SLL", "SRA", "SRL", "RL", "RLC", "RR", "RRC"];
    static readonly string[] Short = ["C", "NC", "Z", "NZ"];
    static readonly string[] Long = ["LT", "LE", "GT", "GE", "V", "NV", "P", "M", "F0", "F1", "F2", "F3", "NF0", "NF1", "NF2", "NF3"];
    static readonly string[] Stack = ["BA", "HL", "IX", "IY", "BR", "EP", "IP", "SC"];

    static int B(ReadOnlySpan<byte> code, int i) => i < code.Length ? code[i] : 0;
    static int W(ReadOnlySpan<byte> code, int i) => B(code, i) | B(code, i + 1) << 8;

    static string H2(int v) => "$" + v.ToString("X2", CultureInfo.InvariantCulture);
    static string H4(int v) => "$" + v.ToString("X4", CultureInfo.InvariantCulture);

    /// <summary>A signed displacement as "+$05" or "-$05".</summary>
    static string Disp(int d) => (d < 0 ? "-$" : "+$") + Math.Abs(d).ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>The physical address of logical <paramref name="target"/>, reached from physical <paramref name="pc"/>.</summary>
    static long Physical(long pc, int target)
    {
        target &= 0xFFFF;
        if (target < 0x8000 || pc < 0x8000) return target;
        return (pc & ~0x7FFFL) | (uint)(target & 0x7FFF);
    }

    /// <summary>The logical (16-bit) address of physical <paramref name="pc"/>.</summary>
    static int Logical(long pc) => pc < 0x8000 ? (int)pc : 0x8000 | (int)(pc & 0x7FFF);

    /// <inheritdoc/>
    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        int op = B(code, 0);
        if (op == 0xCE) return Ce(code, pc);
        if (op == 0xCF) return Cf(code, pc);
        int n1 = B(code, 1), w1 = W(code, 1);
        if (op < 0x40)
        {
            int s = op & 7;
            var (src, len) = AluOperand(s, n1, w1);
            return Line(len, $"{Alu[op >> 3]} A,{src}");
        }
        if (op < 0x60)
        {
            int s = op & 7;
            return s == 4 ? Line(2, $"LD {R8[op >> 3 & 3]},[BR:{H2(n1)}]") : Line(1, $"LD {R8[op >> 3 & 3]},{LdSrc[s]}");
        }
        if (op < 0x80)
        {
            if (op == 0x7C) return Line(1, "db " + H2(op));
            int s = op & 7;
            if (op >= 0x78)
                return s == 4 ? Line(1, "db " + H2(op)) : Line(2, $"LD [BR:{H2(n1)}],{LdSrc[s]}");
            string dest = op < 0x68 ? "[IX]" : op < 0x70 ? "[HL]" : "[IY]";
            return s == 4 ? Line(2, $"LD {dest},[BR:{H2(n1)}]") : Line(1, $"LD {dest},{LdSrc[s]}");
        }
        int lg = Logical(pc);
        switch (op)
        {
            case < 0x90:
            {
                string name = op < 0x88 ? "INC" : "DEC";
                return (op & 7) switch
                {
                    4 => Line(1, name + " BR"),
                    5 => Line(2, $"{name} [BR:{H2(n1)}]"),
                    6 => Line(1, name + " [HL]"),
                    7 => Line(1, name + " SP"),
                    _ => Line(1, $"{name} {R8[op & 3]}"),
                };
            }
            case < 0x94: return Line(1, "INC " + Rp[op & 3]);
            case 0x94: return Line(1, "BIT A,B");
            case 0x95: return Line(2, $"BIT [HL],#{H2(n1)}");
            case 0x96: return Line(2, $"BIT A,#{H2(n1)}");
            case 0x97: return Line(2, $"BIT B,#{H2(n1)}");
            case < 0x9C: return Line(1, "DEC " + Rp[op & 3]);
            case < 0xA0: return Line(2, $"{(op switch { 0x9C => "AND", 0x9D => "OR", 0x9E => "XOR", _ => "LD" })} SC,#{H2(n1)}");
            case < 0xA8: return Line(1, "PUSH " + Stack[op & 7]);
            case < 0xB0: return Line(1, "POP " + Stack[op & 7]);
            case < 0xB4: return Line(2, $"LD {R8[op & 3]},#{H2(n1)}");
            case 0xB4: return Line(2, $"LD BR,#{H2(n1)}");
            case < 0xB8: return Line(2, $"LD {(op == 0xB5 ? "[HL]" : op == 0xB6 ? "[IX]" : "[IY]")},#{H2(n1)}");
            case < 0xBC: return Line(3, $"LD {Rp[op & 3]},[{H4(w1)}]");
            case < 0xC0: return Line(3, $"LD [{H4(w1)}],{Rp[op & 3]}");
            case < 0xC4: return Line(3, $"ADD {Rp[op & 3]},#{H4(w1)}");
            case < 0xC8: return Line(3, $"LD {Rp[op & 3]},#{H4(w1)}");
            case < 0xCC: return Line(1, "EX BA," + (op switch { 0xC8 => "HL", 0xC9 => "IX", 0xCA => "IY", _ => "SP" }));
            case 0xCC: return Line(1, "EX A,B");
            case 0xCD: return Line(1, "EX A,[HL]");
            case < 0xD4: return Line(3, $"SUB {Rp[op & 3]},#{H4(w1)}");
            case < 0xD8: return Line(3, $"CP {Rp[op & 3]},#{H4(w1)}");
            case < 0xDE:
            {
                string name = op switch { 0xD8 => "AND", 0xD9 => "OR", 0xDA => "XOR", 0xDB => "CP", 0xDC => "BIT", _ => "LD" };
                return Line(3, $"{name} [BR:{H2(n1)}],#{H2(B(code, 2))}");
            }
            case 0xDE: return Line(1, "PACK");
            case 0xDF: return Line(1, "UPCK");
            case < 0xE4: return Branch(pc, lg, 2, (sbyte)n1, $"CARS {Short[op & 3]},", DisasmFlow.Call | DisasmFlow.Conditional);
            case < 0xE8: return Branch(pc, lg, 2, (sbyte)n1, $"JRS {Short[op & 3]},", DisasmFlow.Jump | DisasmFlow.Conditional);
            case < 0xEC: return Branch(pc, lg, 3, (short)w1, $"CARL {Short[op & 3]},", DisasmFlow.Call | DisasmFlow.Conditional);
            case < 0xF0: return Branch(pc, lg, 3, (short)w1, $"JRL {Short[op & 3]},", DisasmFlow.Jump | DisasmFlow.Conditional);
            case 0xF0: return Branch(pc, lg, 2, (sbyte)n1, "CARS ", DisasmFlow.Call);
            case 0xF1: return Branch(pc, lg, 2, (sbyte)n1, "JRS ", DisasmFlow.Jump);
            case 0xF2: return Branch(pc, lg, 3, (short)w1, "CARL ", DisasmFlow.Call);
            case 0xF3: return Branch(pc, lg, 3, (short)w1, "JRL ", DisasmFlow.Jump);
            case 0xF4: return new DisasmLine(1, "JP HL", DisasmFlow.Jump, -1);
            case 0xF5: return Branch(pc, lg, 2, (sbyte)n1, "DJR NZ,", DisasmFlow.Jump | DisasmFlow.Conditional);
            case 0xF6: return Line(1, "SWAP A");
            case 0xF7: return Line(1, "SWAP [HL]");
            case 0xF8: return new DisasmLine(1, "RET", DisasmFlow.Return, -1);
            case 0xF9: return new DisasmLine(1, "RETE", DisasmFlow.Return, -1);
            case 0xFA: return new DisasmLine(1, "RETS", DisasmFlow.Return, -1);
            case 0xFB: return new DisasmLine(3, $"CALL [{H4(w1)}]", DisasmFlow.Call, -1);
            case 0xFC: return new DisasmLine(2, $"INT [{H2(n1)}]", DisasmFlow.Call, -1);
            case 0xFD: return new DisasmLine(2, $"JP [{H2(n1)}]", DisasmFlow.Jump, -1);
            case 0xFE: return Line(1, "db $FE");
            default: return Line(1, "NOP");
        }
    }

    static (string Text, int Length) AluOperand(int s, int n1, int w1) => s switch
    {
        2 => ("#" + H2(n1), 2),
        4 => ($"[BR:{H2(n1)}]", 2),
        5 => ($"[{H4(w1)}]", 3),
        _ => (AluSrc[s], 1),
    };

    static DisasmLine Line(int length, string text) => new(length, text, DisasmFlow.None, -1);

    static DisasmLine Branch(long pc, int logical, int length, int disp, string text, DisasmFlow flow)
    {
        long target = Physical(pc, logical + length - 1 + disp);
        return new DisasmLine(length, text + "$" + target.ToString("X6", CultureInfo.InvariantCulture), flow, target);
    }

    /// <summary>The indexed operand of a CEh code's column (<paramref name="k"/>): [IX+dd], [IY+dd], [IX+L], [IY+L]; its bytes.</summary>
    static (string Text, int Bytes) Indexed(int k, int dd) => k switch
    {
        0 => ($"[IX{Disp((sbyte)dd)}]", 1),
        1 => ($"[IY{Disp((sbyte)dd)}]", 1),
        2 => ("[IX+L]", 0),
        _ => ("[IY+L]", 0),
    };

    static DisasmLine Ce(ReadOnlySpan<byte> code, long pc)
    {
        int op = B(code, 1), n2 = B(code, 2), w2 = W(code, 2);
        DisasmLine Undefined() => Line(2, "db $CE," + H2(op));
        if (op < 0x40)
        {
            string name = Alu[op >> 3];
            switch (op & 7)
            {
                case < 4: { var (t, b) = Indexed(op & 3, n2); return Line(2 + b, $"{name} A,{t}"); }
                case 4: return Line(2, name + " [HL],A");
                case 5: return Line(3, $"{name} [HL],#{H2(n2)}");
                case 6: return Line(2, name + " [HL],[IX]");
                default: return Line(2, name + " [HL],[IY]");
            }
        }
        if (op < 0x60)
        {
            var (t, b) = Indexed(op & 3, n2);
            string r = R8[op >> 3 & 3];
            return (op & 4) == 0 ? Line(2 + b, $"LD {r},{t}") : Line(2 + b, $"LD {t},{r}");
        }
        if (op < 0x80)
        {
            if ((op & 4) != 0 || op is >= 0x70 and < 0x78) return Undefined();
            var (t, b) = Indexed(op & 3, n2);
            string dest = op < 0x68 ? "[HL]" : op < 0x70 ? "[IX]" : "[IY]";
            return Line(2 + b, $"LD {dest},{t}");
        }
        if (op < 0xA8)
        {
            string name = op < 0xA0 ? Shifts[(op - 0x80) >> 2] : op < 0xA4 ? "CPL" : "NEG";
            return (op & 3) switch
            {
                0 => Line(2, name + " A"),
                1 => Line(2, name + " B"),
                2 => Line(3, $"{name} [BR:{H2(n2)}]"),
                _ => Line(2, name + " [HL]"),
            };
        }
        int lg = Logical(pc);
        switch (op)
        {
            case 0xA8: return Line(2, "SEP");
            case 0xAE: return Line(2, "HALT");
            case 0xAF: return Line(2, "SLP");
            case >= 0xB0 and < 0xBF when (op & 3) != 3:
                return Line(3, $"{(op >> 2 & 3) switch { 0 => "AND", 1 => "OR", 2 => "XOR", _ => "CP" }} {(op & 3) switch { 0 => "B", 1 => "L", _ => "H" }},#{H2(n2)}");
            case 0xBF: return Line(3, $"CP BR,#{H2(n2)}");
            case 0xC0: return Line(2, "LD A,BR");
            case 0xC1: return Line(2, "LD A,SC");
            case 0xC2: return Line(2, "LD BR,A");
            case 0xC3: return Line(2, "LD SC,A");
            case < 0xC8: return Line(3, $"LD {(op switch { 0xC4 => "NB", 0xC5 => "EP", 0xC6 => "XP", _ => "YP" })},#{H2(n2)}");
            case < 0xCC: return Line(2, "LD A," + (op switch { 0xC8 => "NB", 0xC9 => "EP", 0xCA => "XP", _ => "YP" }));
            case < 0xD0: return Line(2, $"LD {(op switch { 0xCC => "NB", 0xCD => "EP", 0xCE => "XP", _ => "YP" })},A");
            case < 0xD4: return Line(4, $"LD {R8[op & 3]},[{H4(w2)}]");
            case < 0xD8: return Line(4, $"LD [{H4(w2)}],{R8[op & 3]}");
            case 0xD8: return Line(2, "MLT");
            case 0xD9: return Line(2, "DIV");
            case >= 0xE0 and < 0xF0: return Branch(pc, lg, 3, (sbyte)n2, $"JRS {Long[op & 15]},", DisasmFlow.Jump | DisasmFlow.Conditional);
            case >= 0xF0: return Branch(pc, lg, 3, (sbyte)n2, $"CARS {Long[op & 15]},", DisasmFlow.Call | DisasmFlow.Conditional);
            default: return Undefined();
        }
    }

    static DisasmLine Cf(ReadOnlySpan<byte> code, long pc)
    {
        _ = pc;
        int op = B(code, 1), n2 = B(code, 2), w2 = W(code, 2);
        string[] k16 = ["ADD", "ADC", "SUB", "SBC"];
        switch (op)
        {
            case < 0x10: return Line(2, $"{k16[op >> 2]} BA,{Rp[op & 3]}");
            case >= 0x18 and < 0x1C: return Line(2, "CP BA," + Rp[op & 3]);
            case >= 0x20 and < 0x30: return Line(2, $"{k16[op >> 2 & 3]} HL,{Rp[op & 3]}");
            case >= 0x38 and < 0x3C: return Line(2, "CP HL," + Rp[op & 3]);
            case >= 0x40 and < 0x46: return Line(2, $"ADD {(op < 0x42 ? "IX" : op < 0x44 ? "IY" : "SP")},{((op & 1) == 0 ? "BA" : "HL")}");
            case >= 0x48 and < 0x4E: return Line(2, $"SUB {(op < 0x4A ? "IX" : op < 0x4C ? "IY" : "SP")},{((op & 1) == 0 ? "BA" : "HL")}");
            case 0x5C: return Line(2, "CP SP,BA");
            case 0x5D: return Line(2, "CP SP,HL");
            case 0x60: return Line(4, $"ADC BA,#{H4(w2)}");
            case 0x61: return Line(4, $"ADC HL,#{H4(w2)}");
            case 0x62: return Line(4, $"SBC BA,#{H4(w2)}");
            case 0x63: return Line(4, $"SBC HL,#{H4(w2)}");
            case 0x68: return Line(4, $"ADD SP,#{H4(w2)}");
            case 0x6A: return Line(4, $"SUB SP,#{H4(w2)}");
            case 0x6C: return Line(4, $"CP SP,#{H4(w2)}");
            case 0x6E: return Line(4, $"LD SP,#{H4(w2)}");
            case >= 0x70 and < 0x74: return Line(3, $"LD {Rp[op & 3]},[SP{Disp((sbyte)n2)}]");
            case >= 0x74 and < 0x78: return Line(3, $"LD [SP{Disp((sbyte)n2)}],{Rp[op & 3]}");
            case 0x78: return Line(4, $"LD SP,[{H4(w2)}]");
            case 0x7C: return Line(4, $"LD [{H4(w2)}],SP");
            case >= 0xB0 and < 0xB4: return Line(2, "PUSH " + R8[op & 3]);
            case >= 0xB4 and < 0xB8: return Line(2, "POP " + R8[op & 3]);
            case 0xB8: return Line(2, "PUSH ALL");
            case 0xB9: return Line(2, "PUSH ALE");
            case 0xBC: return Line(2, "POP ALL");
            case 0xBD: return Line(2, "POP ALE");
            case >= 0xC0 and < 0xC4: return Line(2, $"LD {Rp[op & 3]},[HL]");
            case >= 0xC4 and < 0xC8: return Line(2, $"LD [HL],{Rp[op & 3]}");
            case >= 0xD0 and < 0xD4: return Line(2, $"LD {Rp[op & 3]},[IX]");
            case >= 0xD4 and < 0xD8: return Line(2, $"LD [IX],{Rp[op & 3]}");
            case >= 0xD8 and < 0xDC: return Line(2, $"LD {Rp[op & 3]},[IY]");
            case >= 0xDC and < 0xE0: return Line(2, $"LD [IY],{Rp[op & 3]}");
            case >= 0xE0 and < 0xF0: return Line(2, $"LD {Rp[op >> 2 & 3]},{Rp[op & 3]}");
            case >= 0xF0 and < 0xF4: return Line(2, "LD SP," + Rp[op & 3]);
            case 0xF4: return Line(2, "LD HL,SP");
            case 0xF5: return Line(2, "LD HL,PC");
            case 0xF8: return Line(2, "LD BA,SP");
            case 0xF9: return Line(2, "LD BA,PC");
            case 0xFA: return Line(2, "LD IX,SP");
            case 0xFE: return Line(2, "LD IY,SP");
            default: return Line(2, "db $CF," + H2(op));
        }
    }
}
