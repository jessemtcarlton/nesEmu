using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Z80 (Master System, Game Gear, SG-1000, MSX, ColecoVision, the Mega Drive's sound CPU), decoded by the fields of the opcode
/// byte (x = bits 7-6, y = 5-3, z = 2-0, p = 5-4, q = 3) as Zilog's user manual tables lay them out, with the CB, ED, DD and FD
/// prefixes and the DDCB/FDCB forms. Undocumented forms print with the names commonly used for them (SLL, IXH, IXL).
/// No mode bits.
/// </summary>
public sealed class DisasmZ80 : IDisassembler
{
    public static readonly DisasmZ80 Instance = new();

    public string Name => "Z80";
    public int MaxLength => 4;

    static readonly string[] R = ["B", "C", "D", "E", "H", "L", "(HL)", "A"];
    static readonly string[] Rp = ["BC", "DE", "HL", "SP"];
    static readonly string[] Rp2 = ["BC", "DE", "HL", "AF"];
    static readonly string[] Cc = ["NZ", "Z", "NC", "C", "PO", "PE", "P", "M"];
    static readonly string[] Alu = ["ADD A,", "ADC A,", "SUB ", "SBC A,", "AND ", "XOR ", "OR ", "CP "];
    static readonly string[] Rot = ["RLC", "RRC", "RL", "RR", "SLA", "SRA", "SLL", "SRL"];
    static readonly string[] X0z7 = ["RLCA", "RRCA", "RLA", "RRA", "DAA", "CPL", "SCF", "CCF"];

    public DisasmLine Decode(ReadOnlySpan<byte> bytes, long pc, int mode)
    {
        byte[] code = bytes.ToArray(); // the local functions below read it
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        int at = 0;
        int B(int i) => i < code.Length ? code[i] : 0;
        string? index = null; // "IX" or "IY"
        int op = B(at++);
        if (op is 0xDD or 0xFD)
        {
            index = op == 0xDD ? "IX" : "IY";
            int next = B(at);
            if (next is 0xDD or 0xFD or 0xED) return new DisasmLine(1, "NOP*", DisasmFlow.None, -1); // a prefix with no effect
            op = B(at++);
        }
        var flow = DisasmFlow.None;
        long target = -1;
        string text;
        int disp = 0;

        string Reg(int r)
        {
            if (index == null) return R[r];
            if (r == 6) { return disp >= 0 ? string.Create(c, $"({index}+${disp:X2})") : string.Create(c, $"({index}-${-disp:X2})"); }
            return r == 4 ? index + "H" : r == 5 ? index + "L" : R[r];
        }
        string Pair(int p) => p == 2 && index != null ? index : Rp[p];
        string Pair2(int p) => p == 2 && index != null ? index : Rp2[p];
        string N() => string.Create(c, $"${B(at++):X2}");
        string NN() { int w = B(at) | B(at + 1) << 8; at += 2; return string.Create(c, $"${w:X4}"); }
        int Word() { int w = B(at) | B(at + 1) << 8; at += 2; return w; }

        if (op == 0xCB)
        {
            if (index != null)
            {
                disp = (sbyte)B(at++);
                int o = B(at++);
                string m = disp >= 0 ? string.Create(c, $"({index}+${disp:X2})") : string.Create(c, $"({index}-${-disp:X2})");
                int xx = o >> 6, yy = o >> 3 & 7, zz = o & 7;
                string copy = zz == 6 ? "" : "," + R[zz];
                text = xx switch
                {
                    0 => $"{Rot[yy]} {m}{copy}",
                    1 => $"BIT {yy},{m}",
                    2 => $"RES {yy},{m}{copy}",
                    _ => $"SET {yy},{m}{copy}",
                };
            }
            else
            {
                int o = B(at++);
                int xx = o >> 6, yy = o >> 3 & 7, zz = o & 7;
                text = xx switch
                {
                    0 => $"{Rot[yy]} {R[zz]}",
                    1 => $"BIT {yy},{R[zz]}",
                    2 => $"RES {yy},{R[zz]}",
                    _ => $"SET {yy},{R[zz]}",
                };
            }
            return new DisasmLine(at, text, DisasmFlow.None, -1);
        }
        if (op == 0xED)
        {
            int o = B(at++);
            int xx = o >> 6, yy = o >> 3 & 7, zz = o & 7, p = yy >> 1, q = yy & 1;
            text = "NOP*";
            if (xx == 1)
            {
                switch (zz)
                {
                    case 0: text = yy == 6 ? "IN (C)" : $"IN {R[yy]},(C)"; break;
                    case 1: text = yy == 6 ? "OUT (C),0" : $"OUT (C),{R[yy]}"; break;
                    case 2: text = q == 0 ? $"SBC HL,{Rp[p]}" : $"ADC HL,{Rp[p]}"; break;
                    case 3: { string a = NN(); text = q == 0 ? $"LD ({a}),{Rp[p]}" : $"LD {Rp[p]},({a})"; break; }
                    case 4: text = "NEG"; break;
                    case 5: text = yy == 1 ? "RETI" : "RETN"; flow = DisasmFlow.Return; break;
                    case 6: text = "IM " + (yy & 3) switch { 0 or 1 => (yy & 3) == 1 ? "0/1" : "0", 2 => "1", _ => "2" }; break;
                    default: text = yy switch { 0 => "LD I,A", 1 => "LD R,A", 2 => "LD A,I", 3 => "LD A,R", 4 => "RRD", 5 => "RLD", _ => "NOP*" }; break;
                }
            }
            else if (xx == 2 && zz <= 3 && yy >= 4)
            {
                string[][] blk =
                [
                    ["LDI", "CPI", "INI", "OUTI"], ["LDD", "CPD", "IND", "OUTD"], ["LDIR", "CPIR", "INIR", "OTIR"], ["LDDR", "CPDR", "INDR", "OTDR"],
                ];
                text = blk[yy - 4][zz];
            }
            return new DisasmLine(at, text, flow, -1);
        }

        int x = op >> 6, y = op >> 3 & 7, z = op & 7, pp = y >> 1, qq = y & 1;
        // an indexed (HL) form carries a displacement byte right after the opcode
        bool memOperand = index != null && (
            x == 0 && (op is 0x34 or 0x35 or 0x36) ||
            x == 1 && (z == 6 || y == 6) && op != 0x76 ||
            x == 2 && z == 6);
        if (memOperand) disp = (sbyte)B(at++);
        switch (x)
        {
            case 0:
                switch (z)
                {
                    case 0:
                        switch (y)
                        {
                            case 0: text = "NOP"; break;
                            case 1: text = "EX AF,AF'"; break;
                            default:
                            {
                                int rel = (sbyte)B(at++);
                                target = (pc + at + rel) & 0xFFFF;
                                string t = string.Create(c, $"${target:X4}");
                                text = y switch { 2 => "DJNZ " + t, 3 => "JR " + t, _ => $"JR {Cc[y - 4]},{t}" };
                                flow = y == 3 ? DisasmFlow.Jump : DisasmFlow.Jump | DisasmFlow.Conditional;
                                break;
                            }
                        }
                        break;
                    case 1: text = qq == 0 ? $"LD {Pair(pp)},{NN()}" : $"ADD {Pair(2)},{Pair(pp)}"; break;
                    case 2:
                        text = (qq, pp) switch
                        {
                            (0, 0) => "LD (BC),A",
                            (0, 1) => "LD (DE),A",
                            (0, 2) => $"LD ({NN()}),{Pair(2)}",
                            (0, _) => $"LD ({NN()}),A",
                            (1, 0) => "LD A,(BC)",
                            (1, 1) => "LD A,(DE)",
                            (1, 2) => $"LD {Pair(2)},({NN()})",
                            _ => $"LD A,({NN()})",
                        };
                        break;
                    case 3: text = (qq == 0 ? "INC " : "DEC ") + Pair(pp); break;
                    case 4: text = "INC " + Reg(y); break;
                    case 5: text = "DEC " + Reg(y); break;
                    case 6: { string r = Reg(y); text = $"LD {r},{N()}"; break; }
                    default: text = X0z7[y]; break;
                }
                break;
            case 1:
                if (op == 0x76) { text = "HALT"; break; }
                // with an index prefix only the (HL) side is indexed; the other register stays H or L
                if (index != null && (y == 6 || z == 6))
                    text = y == 6 ? $"LD {Reg(6)},{R[z]}" : $"LD {R[y]},{Reg(6)}";
                else text = $"LD {Reg(y)},{Reg(z)}";
                break;
            case 2:
                text = Alu[x == 2 ? y : 0] + Reg(z);
                break;
            default:
                switch (z)
                {
                    case 0: text = "RET " + Cc[y]; flow = DisasmFlow.Return | DisasmFlow.Conditional; break;
                    case 1:
                        if (qq == 0) text = "POP " + Pair2(pp);
                        else
                        {
                            switch (pp)
                            {
                                case 0: text = "RET"; flow = DisasmFlow.Return; break;
                                case 1: text = "EXX"; break;
                                case 2: text = $"JP ({Pair(2)})"; flow = DisasmFlow.Jump; break;
                                default: text = $"LD SP,{Pair(2)}"; break;
                            }
                        }
                        break;
                    case 2: target = Word(); text = string.Create(c, $"JP {Cc[y]},${target:X4}"); flow = DisasmFlow.Jump | DisasmFlow.Conditional; break;
                    case 3:
                        switch (y)
                        {
                            case 0: target = Word(); text = string.Create(c, $"JP ${target:X4}"); flow = DisasmFlow.Jump; break;
                            case 2: text = $"OUT ({N()}),A"; break;
                            case 3: text = $"IN A,({N()})"; break;
                            case 4: text = $"EX (SP),{Pair(2)}"; break;
                            case 5: text = "EX DE,HL"; break;
                            case 6: text = "DI"; break;
                            case 7: text = "EI"; break;
                            default: text = "?"; break; // CB handled above
                        }
                        break;
                    case 4: target = Word(); text = string.Create(c, $"CALL {Cc[y]},${target:X4}"); flow = DisasmFlow.Call | DisasmFlow.Conditional; break;
                    case 5:
                        if (qq == 0) text = "PUSH " + Pair2(pp);
                        else if (pp == 0) { target = Word(); text = string.Create(c, $"CALL ${target:X4}"); flow = DisasmFlow.Call; }
                        else text = "?"; // DD, ED, FD handled above
                        break;
                    case 6: text = Alu[y] + N(); break;
                    default: target = y * 8; text = string.Create(c, $"RST ${target:X2}"); flow = DisasmFlow.Call; break;
                }
                break;
        }
        return new DisasmLine(at, text, flow, flow == DisasmFlow.None || (flow & DisasmFlow.Return) != 0 ? -1 : target);
    }
}
