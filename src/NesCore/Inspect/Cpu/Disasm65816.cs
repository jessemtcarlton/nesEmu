using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The 65816 (the Super NES's main CPU and the SA-1), from the opcode matrix of WDC's W65C816S data sheet. Mode bits: 1 = M (an
/// 8-bit accumulator), 2 = X (8-bit index registers), 4 = E (emulation mode, which also makes both 8-bit). Operands print as the
/// processor reads them; a long address as $bb:aaaa.
/// </summary>
public sealed class Disasm65816 : IDisassembler
{
    /// <summary>The one instance (the decoder has no state).</summary>
    public static readonly Disasm65816 Instance = new();

    public string Name => "65816";
    public int MaxLength => 4;

    // mode codes: i implied, A accumulator, M #imm (M), X #imm (X), b #imm8, d dp, D dp,X, Y dp,Y, n (dp), x (dp,X), y (dp),Y,
    // l [dp], L [dp],Y, a abs, B abs,X, C abs,Y, F long, G long,X, j (abs), J (abs,X), k [abs], s sr,S, S (sr,S),Y, r rel8,
    // R rel16, m block move, e #imm16 (PEA)
    static readonly string[] Ops =
    [
        "BRK b", "ORA x", "COP b", "ORA s", "TSB d", "ORA d", "ASL d", "ORA l", "PHP i", "ORA M", "ASL A", "PHD i", "TSB a", "ORA a", "ASL a", "ORA F",
        "BPL r", "ORA y", "ORA n", "ORA S", "TRB d", "ORA D", "ASL D", "ORA L", "CLC i", "ORA C", "INC A", "TCS i", "TRB a", "ORA B", "ASL B", "ORA G",
        "JSR a", "AND x", "JSL F", "AND s", "BIT d", "AND d", "ROL d", "AND l", "PLP i", "AND M", "ROL A", "PLD i", "BIT a", "AND a", "ROL a", "AND F",
        "BMI r", "AND y", "AND n", "AND S", "BIT D", "AND D", "ROL D", "AND L", "SEC i", "AND C", "DEC A", "TSC i", "BIT B", "AND B", "ROL B", "AND G",
        "RTI i", "EOR x", "WDM b", "EOR s", "MVP m", "EOR d", "LSR d", "EOR l", "PHA i", "EOR M", "LSR A", "PHK i", "JMP a", "EOR a", "LSR a", "EOR F",
        "BVC r", "EOR y", "EOR n", "EOR S", "MVN m", "EOR D", "LSR D", "EOR L", "CLI i", "EOR C", "PHY i", "TCD i", "JML F", "EOR B", "LSR B", "EOR G",
        "RTS i", "ADC x", "PER R", "ADC s", "STZ d", "ADC d", "ROR d", "ADC l", "PLA i", "ADC M", "ROR A", "RTL i", "JMP j", "ADC a", "ROR a", "ADC F",
        "BVS r", "ADC y", "ADC n", "ADC S", "STZ D", "ADC D", "ROR D", "ADC L", "SEI i", "ADC C", "PLY i", "TDC i", "JMP J", "ADC B", "ROR B", "ADC G",
        "BRA r", "STA x", "BRL R", "STA s", "STY d", "STA d", "STX d", "STA l", "DEY i", "BIT M", "TXA i", "PHB i", "STY a", "STA a", "STX a", "STA F",
        "BCC r", "STA y", "STA n", "STA S", "STY D", "STA D", "STX Y", "STA L", "TYA i", "STA C", "TXS i", "TXY i", "STZ a", "STA B", "STZ B", "STA G",
        "LDY X", "LDA x", "LDX X", "LDA s", "LDY d", "LDA d", "LDX d", "LDA l", "TAY i", "LDA M", "TAX i", "PLB i", "LDY a", "LDA a", "LDX a", "LDA F",
        "BCS r", "LDA y", "LDA n", "LDA S", "LDY D", "LDA D", "LDX Y", "LDA L", "CLV i", "LDA C", "TSX i", "TYX i", "LDY B", "LDA B", "LDX C", "LDA G",
        "CPY X", "CMP x", "REP b", "CMP s", "CPY d", "CMP d", "DEC d", "CMP l", "INY i", "CMP M", "DEX i", "WAI i", "CPY a", "CMP a", "DEC a", "CMP F",
        "BNE r", "CMP y", "CMP n", "CMP S", "PEI n", "CMP D", "DEC D", "CMP L", "CLD i", "CMP C", "PHX i", "STP i", "JML k", "CMP B", "DEC B", "CMP G",
        "CPX X", "SBC x", "SEP b", "SBC s", "CPX d", "SBC d", "INC d", "SBC l", "INX i", "SBC M", "NOP i", "XBA i", "CPX a", "SBC a", "INC a", "SBC F",
        "BEQ r", "SBC y", "SBC n", "SBC S", "PEA e", "SBC D", "INC D", "SBC L", "SED i", "SBC C", "PLX i", "XCE i", "JSR J", "SBC B", "INC B", "SBC G",
    ];

    /// <summary>The length of the instruction with opcode <paramref name="op"/> in <paramref name="mode"/>.</summary>
    public static int Length(byte op, int mode)
    {
        char m = Ops[op][4];
        return m switch
        {
            'i' or 'A' => 1,
            'M' => (mode & 5) != 0 ? 2 : 3,
            'X' => (mode & 6) != 0 ? 2 : 3,
            'b' or 'd' or 'D' or 'Y' or 'n' or 'x' or 'y' or 'l' or 'L' or 's' or 'S' or 'r' => 2,
            'F' or 'G' => 4,
            _ => 3,
        };
    }

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        byte op = code[0];
        string name = Ops[op][..3];
        char m = Ops[op][4];
        int len = Length(op, mode);
        int b1 = code.Length > 1 ? code[1] : 0, b2 = code.Length > 2 ? code[2] : 0, b3 = code.Length > 3 ? code[3] : 0;
        int w = b1 | b2 << 8;
        long bank = pc & 0xFF0000;
        long target = -1;
        var c = CultureInfo.InvariantCulture;
        string operand = m switch
        {
            'i' => "",
            'A' => "A",
            'M' or 'X' => len == 2 ? string.Create(c, $"#${b1:X2}") : string.Create(c, $"#${w:X4}"),
            'b' => string.Create(c, $"#${b1:X2}"),
            'e' => string.Create(c, $"${w:X4}"),
            'd' => string.Create(c, $"${b1:X2}"),
            'D' => string.Create(c, $"${b1:X2},X"),
            'Y' => string.Create(c, $"${b1:X2},Y"),
            'n' => string.Create(c, $"(${b1:X2})"),
            'x' => string.Create(c, $"(${b1:X2},X)"),
            'y' => string.Create(c, $"(${b1:X2}),Y"),
            'l' => string.Create(c, $"[${b1:X2}]"),
            'L' => string.Create(c, $"[${b1:X2}],Y"),
            'a' => string.Create(c, $"${w:X4}"),
            'B' => string.Create(c, $"${w:X4},X"),
            'C' => string.Create(c, $"${w:X4},Y"),
            'F' => string.Create(c, $"${b3:X2}:{w:X4}"),
            'G' => string.Create(c, $"${b3:X2}:{w:X4},X"),
            'j' => string.Create(c, $"(${w:X4})"),
            'J' => string.Create(c, $"(${w:X4},X)"),
            'k' => string.Create(c, $"[${w:X4}]"),
            's' => string.Create(c, $"${b1:X2},S"),
            'S' => string.Create(c, $"(${b1:X2},S),Y"),
            'm' => string.Create(c, $"${b2:X2},${b1:X2}"),
            _ => "",
        };
        if (m == 'r') { target = bank | ((pc + 2 + (sbyte)b1) & 0xFFFF); operand = string.Create(c, $"${target & 0xFFFF:X4}"); }
        if (m == 'R') { target = bank | ((pc + 3 + (short)w) & 0xFFFF); operand = string.Create(c, $"${target & 0xFFFF:X4}"); }
        var flow = DisasmFlow.None;
        switch (name)
        {
            case "JSR" or "JSL":
                flow = DisasmFlow.Call;
                target = m == 'a' ? bank | (uint)w : m == 'F' ? (long)(b3 << 16 | w) : -1;
                break;
            case "BRK" or "COP": flow = DisasmFlow.Call; break;
            case "RTS" or "RTL" or "RTI": flow = DisasmFlow.Return; break;
            case "JMP" or "JML":
                flow = DisasmFlow.Jump;
                target = m == 'a' ? bank | (uint)w : m == 'F' ? (long)(b3 << 16 | w) : -1;
                break;
            case "BRA" or "BRL": flow = DisasmFlow.Jump; break;
            case "PER": target = -1; break;
            default:
                if (m == 'r') flow = DisasmFlow.Jump | DisasmFlow.Conditional;
                break;
        }
        return new DisasmLine(len, operand.Length == 0 ? name : name + " " + operand, flow, target);
    }
}
