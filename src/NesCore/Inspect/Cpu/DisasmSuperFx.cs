using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Super FX (GSU-1, GSU-2) of the Super NES cartridges, from fullsnes's "GSU Opcodes" tables. Every opcode is one byte, with
/// one or two bytes of operand for the branches, IBT, IWT, LMS, SMS, LM and SM. The prefixes are opcodes of their own on the chip,
/// but they only choose what the next opcode does, so one line here is the prefixes together with the opcode they apply to: ALT1,
/// ALT2 and ALT3 (3Dh-3Fh) pick the opcode's variant (an ALT3 the opcode has no variant for acts as ALT1, a prefix it has no
/// variant for is ignored, as on the chip), and TO, FROM and WITH are shown before it ("FROM R1; TO R2; ADD R3"), WITH followed by
/// TO or FROM being MOVE and MOVES. Addresses are the program bank and R15 (bank &lt;&lt; 16 | address); a branch lands in the same
/// bank. LINK #n is a call (step over runs to the address it puts in R11), JMP R11 a return. No mode bits.
/// </summary>
public sealed class DisasmSuperFx : IDisassembler
{
    public static readonly DisasmSuperFx Instance = new();

    public string Name => "Super FX";

    /// <summary>Up to four prefixes, the opcode and two bytes of operand.</summary>
    public int MaxLength => 8;

    const int MaxPrefixes = 5;

    static readonly string[] Branches = ["BRA", "BGE", "BLT", "BNE", "BEQ", "BPL", "BMI", "BCC", "BCS", "BVC", "BVS"];

    /// <summary>The variant the ALT prefixes select (the same rule as the chip: SnesSuperFx.ResolveAlt).</summary>
    static int Variant(int alt, int op)
    {
        if (alt == 3)
        {
            if (HasAlt3(op)) return 3;
            alt = 1;
        }
        if (alt == 1) return HasAlt1(op) ? 1 : 0;
        if (alt == 2) return HasAlt2(op) ? 2 : 0;
        return 0;
    }

    static bool HasAlt1(int op) => op is (>= 0x30 and <= 0x3B) or (>= 0x40 and <= 0x4B) or 0x4C or 0x4E or (>= 0x50 and <= 0x6F)
        or (>= 0x71 and <= 0x7F) or (>= 0x80 and <= 0x8F) or 0x96 or (>= 0x98 and <= 0x9D) or 0x9F or (>= 0xA0 and <= 0xAF)
        or (>= 0xC1 and <= 0xCF) or 0xEF or (>= 0xF0 and <= 0xFF);

    static bool HasAlt2(int op) => op is (>= 0x50 and <= 0x6F) or (>= 0x71 and <= 0x7F) or (>= 0x80 and <= 0x8F) or (>= 0xA0 and <= 0xAF)
        or (>= 0xC1 and <= 0xCF) or 0xDF or 0xEF or (>= 0xF0 and <= 0xFF);

    static bool HasAlt3(int op) => op is (>= 0x50 and <= 0x6F) or (>= 0x71 and <= 0x7F) or (>= 0x80 and <= 0x8F) or (>= 0xC1 and <= 0xCF)
        or 0xDF or 0xEF;

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        int at = 0, alt = 0, with = -1, prefixes = 0;
        int B(ReadOnlySpan<byte> b, int i) => i < b.Length ? b[i] : 0;
        string pre = "";
        long bank = pc & ~0xFFFFL;
        int op;
        while (true)
        {
            op = B(code, at++);
            if (prefixes >= MaxPrefixes) break;
            if (op is 0x3D or 0x3E or 0x3F) { alt |= op - 0x3C; prefixes++; continue; }
            if (op is >= 0x20 and <= 0x2F) { with = op & 15; prefixes++; continue; }
            if (with < 0 && op is >= 0x10 and <= 0x1F) { pre += string.Create(c, $"TO R{op & 15}; "); prefixes++; continue; }
            if (with < 0 && op is >= 0xB0 and <= 0xBF) { pre += string.Create(c, $"FROM R{op & 15}; "); prefixes++; continue; }
            break;
        }
        // WITH Rn, then TO Rd: MOVE Rd,Rn; then FROM Rs: MOVES Rn,Rs (fullsnes "GSU MOV Opcodes")
        if (with >= 0 && op is >= 0x10 and <= 0x1F) return new DisasmLine(at, string.Create(c, $"{pre}MOVE R{op & 15},R{with}"), Jumps(op & 15), -1);
        if (with >= 0 && op is >= 0xB0 and <= 0xBF) return new DisasmLine(at, string.Create(c, $"{pre}MOVES R{with},R{op & 15}"), Jumps(with), -1);
        if (with >= 0) pre += string.Create(c, $"WITH R{with}; ");
        int n = op & 15;
        int v = Variant(alt, op);
        var flow = DisasmFlow.None;
        long target = -1;
        string text;
        switch (op >> 4)
        {
            case 0x0:
                if (op <= 4) { text = op switch { 0 => "STOP", 1 => "NOP", 2 => "CACHE", 3 => "LSR", _ => "ROL" }; break; }
                {
                    int e = (sbyte)B(code, at++);
                    target = bank | ((pc + at + e) & 0xFFFF);
                    text = string.Create(c, $"{Branches[op - 5]} ${target & 0xFFFF:X4}");
                    flow = op == 5 ? DisasmFlow.Jump : DisasmFlow.Jump | DisasmFlow.Conditional;
                }
                break;
            case 0x3:
                if (n < 12) text = string.Create(c, $"{(v == 1 ? "STB" : "STW")} (R{n})");
                else if (n == 12) { text = "LOOP"; flow = DisasmFlow.Jump | DisasmFlow.Conditional; }
                else text = "ALT" + (n - 12); // reached only past the prefix limit
                break;
            case 0x4:
                text = n switch
                {
                    < 12 => string.Create(c, $"{(v == 1 ? "LDB" : "LDW")} (R{n})"),
                    12 => v == 1 ? "RPIX" : "PLOT",
                    13 => "SWAP",
                    14 => v == 1 ? "CMODE" : "COLOR",
                    _ => "NOT",
                };
                break;
            case 0x5: text = Alu(c, v, "ADD", "ADC", "ADD", "ADC", n); break;
            case 0x6: text = Alu(c, v, "SUB", "SBC", "SUB", "CMP", n); break;
            case 0x7: text = n == 0 ? "MERGE" : Alu(c, v, "AND", "BIC", "AND", "BIC", n); break;
            case 0x8: text = Alu(c, v, "MULT", "UMULT", "MULT", "UMULT", n); break;
            case 0x9:
                switch (n)
                {
                    case 0: text = "SBK"; break;
                    case <= 4:
                        // R11 = the address after LINK + n: where the call comes back (Target)
                        text = string.Create(c, $"LINK #{n}");
                        flow = DisasmFlow.Call;
                        target = bank | ((pc + at + n) & 0xFFFF);
                        break;
                    case 5: text = "SEX"; break;
                    case 6: text = v == 1 ? "DIV2" : "ASR"; break;
                    case 7: text = "ROR"; break;
                    case <= 13:
                        text = string.Create(c, $"{(v == 1 ? "LJMP" : "JMP")} R{n}");
                        flow = v != 1 && n == 11 ? DisasmFlow.Return : DisasmFlow.Jump;
                        break;
                    case 14: text = "LOB"; break;
                    default: text = v == 1 ? "LMULT" : "FMULT"; break;
                }
                break;
            case 0xA:
            {
                int k = B(code, at++);
                if (v == 1) text = string.Create(c, $"LMS R{n},(${k * 2:X3})");
                else if (v == 2) text = string.Create(c, $"SMS (${k * 2:X3}),R{n}");
                else
                {
                    text = string.Create(c, $"IBT R{n},#${k:X2}");
                    if (n == 15) { flow = DisasmFlow.Jump; ushort to = unchecked((ushort)(sbyte)k); target = bank | to; }
                }
                break;
            }
            case 0xC: text = n == 0 ? "HIB" : Alu(c, v, "OR", "XOR", "OR", "XOR", n); break;
            case 0xD: text = n < 15 ? string.Create(c, $"INC R{n}") : v switch { 2 => "RAMB", 3 => "ROMB", _ => "GETC" }; break;
            case 0xE: text = n < 15 ? string.Create(c, $"DEC R{n}") : v switch { 1 => "GETBH", 2 => "GETBL", 3 => "GETBS", _ => "GETB" }; break;
            case 0xF:
            {
                int w = B(code, at) | B(code, at + 1) << 8;
                at += 2;
                if (v == 1) text = string.Create(c, $"LM R{n},(${w:X4})");
                else if (v == 2) text = string.Create(c, $"SM (${w:X4}),R{n}");
                else
                {
                    text = string.Create(c, $"IWT R{n},#${w:X4}");
                    if (n == 15) { flow = DisasmFlow.Jump; target = bank | (uint)w; }
                }
                break;
            }
            // 1n, 2n, Bn: prefixes, reached here only past the prefix limit
            case 0x1: text = string.Create(c, $"TO R{n}"); break;
            case 0x2: text = string.Create(c, $"WITH R{n}"); break;
            default: text = string.Create(c, $"FROM R{n}"); break;
        }
        return new DisasmLine(at, pre + text, flow, target);
    }

    /// <summary>A MOVE or MOVES to R15 is a jump.</summary>
    static DisasmFlow Jumps(int dest) => dest == 15 ? DisasmFlow.Jump : DisasmFlow.None;

    /// <summary>An ALU opcode: plain, ALT1, ALT2 (immediate) or ALT3 (CMP's register form, the others' immediate).</summary>
    static string Alu(CultureInfo c, int v, string plain, string alt1, string alt2, string alt3, int n) => v switch
    {
        0 => string.Create(c, $"{plain} R{n}"),
        1 => string.Create(c, $"{alt1} R{n}"),
        2 => string.Create(c, $"{alt2} #{n}"),
        _ => alt3 == "CMP" ? string.Create(c, $"CMP R{n}") : string.Create(c, $"{alt3} #{n}"),
    };
}
