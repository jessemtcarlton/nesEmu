using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Sharp SM83 (LR35902) of the Game Boy and Game Boy Color, from the opcode tables of the Pan Docs ("CPU Instruction Set").
/// Same field decoding as the Z80, with the Game Boy's own row of LDH, LD (a16),SP, ADD SP,e, STOP and RETI, and the SWAP of the
/// CB table. Undefined opcodes ($D3, $DB, $DD, $E3, $E4, $EB-$ED, $F4, $FC, $FD) decode to "db". No mode bits.
/// </summary>
public sealed class DisasmSm83 : IDisassembler
{
    public static readonly DisasmSm83 Instance = new();

    public string Name => "SM83";
    public int MaxLength => 3;

    static readonly string[] R = ["B", "C", "D", "E", "H", "L", "(HL)", "A"];
    static readonly string[] Rp = ["BC", "DE", "HL", "SP"];
    static readonly string[] Rp2 = ["BC", "DE", "HL", "AF"];
    static readonly string[] Cc = ["NZ", "Z", "NC", "C"];
    static readonly string[] Alu = ["ADD A,", "ADC A,", "SUB ", "SBC A,", "AND ", "XOR ", "OR ", "CP "];
    static readonly string[] Rot = ["RLC", "RRC", "RL", "RR", "SLA", "SRA", "SWAP", "SRL"];
    static readonly string[] X0z7 = ["RLCA", "RRCA", "RLA", "RRA", "DAA", "CPL", "SCF", "CCF"];

    /// <summary>Bytes of the instruction with opcode <paramref name="op"/>.</summary>
    public static int Length(byte op)
    {
        Span<byte> b = [op, 0, 0];
        return Instance.Decode(b, 0, 0).Length;
    }

    public DisasmLine Decode(ReadOnlySpan<byte> bytes, long pc, int mode)
    {
        byte[] code = bytes.ToArray(); // the local functions below read it
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        int at = 1;
        int B(int i) => i < code.Length ? code[i] : 0;
        string N() => string.Create(c, $"${B(at++):X2}");
        int Word() { int w = B(at) | B(at + 1) << 8; at += 2; return w; }
        string NN() => string.Create(c, $"${Word():X4}");
        int op = B(0);
        var flow = DisasmFlow.None;
        long target = -1;
        string text;
        if (op == 0xCB)
        {
            int o = B(at++);
            int xx = o >> 6, yy = o >> 3 & 7, zz = o & 7;
            text = xx switch { 0 => $"{Rot[yy]} {R[zz]}", 1 => $"BIT {yy},{R[zz]}", 2 => $"RES {yy},{R[zz]}", _ => $"SET {yy},{R[zz]}" };
            return new DisasmLine(at, text, flow, -1);
        }
        int x = op >> 6, y = op >> 3 & 7, z = op & 7, p = y >> 1, q = y & 1;
        string Rel()
        {
            int rel = (sbyte)B(at++);
            target = (pc + at + rel) & 0xFFFF;
            return string.Create(c, $"${target:X4}");
        }
        switch (x)
        {
            case 0:
                switch (z)
                {
                    case 0:
                        switch (y)
                        {
                            case 0: text = "NOP"; break;
                            case 1: text = $"LD ({NN()}),SP"; break;
                            case 2: text = "STOP"; at++; break; // STOP is followed by a byte the CPU skips
                            case 3: text = "JR " + Rel(); flow = DisasmFlow.Jump; break;
                            default: { string t = Rel(); text = $"JR {Cc[y - 4]},{t}"; flow = DisasmFlow.Jump | DisasmFlow.Conditional; break; }
                        }
                        break;
                    case 1: text = q == 0 ? $"LD {Rp[p]},{NN()}" : $"ADD HL,{Rp[p]}"; break;
                    case 2:
                        string[] ind = ["(BC)", "(DE)", "(HL+)", "(HL-)"];
                        text = q == 0 ? $"LD {ind[p]},A" : $"LD A,{ind[p]}";
                        break;
                    case 3: text = (q == 0 ? "INC " : "DEC ") + Rp[p]; break;
                    case 4: text = "INC " + R[y]; break;
                    case 5: text = "DEC " + R[y]; break;
                    case 6: text = $"LD {R[y]},{N()}"; break;
                    default: text = X0z7[y]; break;
                }
                break;
            case 1: text = op == 0x76 ? "HALT" : $"LD {R[y]},{R[z]}"; break;
            case 2: text = Alu[y] + R[z]; break;
            default:
                switch (z)
                {
                    case 0:
                        if (y < 4) { text = "RET " + Cc[y]; flow = DisasmFlow.Return | DisasmFlow.Conditional; }
                        else text = y switch
                        {
                            4 => $"LDH (${0xFF00 | B(at++):X4}),A",
                            5 => string.Create(c, $"ADD SP,{(sbyte)B(at++)}"),
                            6 => $"LDH A,(${0xFF00 | B(at++):X4})",
                            _ => string.Create(c, $"LD HL,SP{(sbyte)B(at++):+0;-0}"),
                        };
                        break;
                    case 1:
                        if (q == 0) text = "POP " + Rp2[p];
                        else
                        {
                            switch (p)
                            {
                                case 0: text = "RET"; flow = DisasmFlow.Return; break;
                                case 1: text = "RETI"; flow = DisasmFlow.Return; break;
                                case 2: text = "JP HL"; flow = DisasmFlow.Jump; break;
                                default: text = "LD SP,HL"; break;
                            }
                        }
                        break;
                    case 2:
                        if (y < 4) { target = Word(); text = string.Create(c, $"JP {Cc[y]},${target:X4}"); flow = DisasmFlow.Jump | DisasmFlow.Conditional; }
                        else text = y switch { 4 => "LD ($FF00+C),A", 5 => $"LD ({NN()}),A", 6 => "LD A,($FF00+C)", _ => $"LD A,({NN()})" };
                        break;
                    case 3:
                        switch (y)
                        {
                            case 0: target = Word(); text = string.Create(c, $"JP ${target:X4}"); flow = DisasmFlow.Jump; break;
                            case 6: text = "DI"; break;
                            case 7: text = "EI"; break;
                            default: text = string.Create(c, $"db ${op:X2}"); break;
                        }
                        break;
                    case 4:
                        if (y < 4) { target = Word(); text = string.Create(c, $"CALL {Cc[y]},${target:X4}"); flow = DisasmFlow.Call | DisasmFlow.Conditional; }
                        else text = string.Create(c, $"db ${op:X2}");
                        break;
                    case 5:
                        if (q == 0) text = "PUSH " + Rp2[p];
                        else if (p == 0) { target = Word(); text = string.Create(c, $"CALL ${target:X4}"); flow = DisasmFlow.Call; }
                        else text = string.Create(c, $"db ${op:X2}");
                        break;
                    case 6: text = Alu[y] + N(); break;
                    default: target = y * 8; text = string.Create(c, $"RST ${target:X2}"); flow = DisasmFlow.Call; break;
                }
                break;
        }
        return new DisasmLine(at, text, flow, flow == DisasmFlow.None || (flow & DisasmFlow.Return) != 0 ? -1 : target);
    }
}
