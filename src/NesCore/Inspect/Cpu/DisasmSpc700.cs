using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The SPC700 (the Super NES's sound CPU), from the opcode table in fullsnes ("SNES APU SPC700 CPU Overview"). Operand tokens:
/// d a direct-page byte, a a 16-bit address (!a), i an immediate, r a relative branch, m.b a 13-bit address with a bit number,
/// u the PCALL page offset. No mode bits (the direct page flag P is shown as written, $00xx).
/// </summary>
public sealed class DisasmSpc700 : IDisassembler
{
    public static readonly DisasmSpc700 Instance = new();

    public string Name => "SPC700";
    public int MaxLength => 3;

    static readonly string[] Ops =
    [
        "NOP", "TCALL 0", "SET1 d.0", "BBS d.0,r", "OR A,d", "OR A,!a", "OR A,(X)", "OR A,[d+X]", "OR A,#i", "OR D,S", "OR1 C,m.b", "ASL d", "ASL !a", "PUSH PSW", "TSET1 !a", "BRK",
        "BPL r", "TCALL 1", "CLR1 d.0", "BBC d.0,r", "OR A,d+X", "OR A,!a+X", "OR A,!a+Y", "OR A,[d]+Y", "OR d,#i", "OR (X),(Y)", "DECW d", "ASL d+X", "ASL A", "DEC X", "CMP X,!a", "JMP [!a+X]",
        "CLRP", "TCALL 2", "SET1 d.1", "BBS d.1,r", "AND A,d", "AND A,!a", "AND A,(X)", "AND A,[d+X]", "AND A,#i", "AND D,S", "OR1 C,/m.b", "ROL d", "ROL !a", "PUSH A", "CBNE d,r", "BRA r",
        "BMI r", "TCALL 3", "CLR1 d.1", "BBC d.1,r", "AND A,d+X", "AND A,!a+X", "AND A,!a+Y", "AND A,[d]+Y", "AND d,#i", "AND (X),(Y)", "INCW d", "ROL d+X", "ROL A", "INC X", "CMP X,d", "CALL !a",
        "SETP", "TCALL 4", "SET1 d.2", "BBS d.2,r", "EOR A,d", "EOR A,!a", "EOR A,(X)", "EOR A,[d+X]", "EOR A,#i", "EOR D,S", "AND1 C,m.b", "LSR d", "LSR !a", "PUSH X", "TCLR1 !a", "PCALL u",
        "BVC r", "TCALL 5", "CLR1 d.2", "BBC d.2,r", "EOR A,d+X", "EOR A,!a+X", "EOR A,!a+Y", "EOR A,[d]+Y", "EOR d,#i", "EOR (X),(Y)", "CMPW YA,d", "LSR d+X", "LSR A", "MOV X,A", "CMP Y,!a", "JMP !a",
        "CLRC", "TCALL 6", "SET1 d.3", "BBS d.3,r", "CMP A,d", "CMP A,!a", "CMP A,(X)", "CMP A,[d+X]", "CMP A,#i", "CMP D,S", "AND1 C,/m.b", "ROR d", "ROR !a", "PUSH Y", "DBNZ d,r", "RET",
        "BVS r", "TCALL 7", "CLR1 d.3", "BBC d.3,r", "CMP A,d+X", "CMP A,!a+X", "CMP A,!a+Y", "CMP A,[d]+Y", "CMP d,#i", "CMP (X),(Y)", "ADDW YA,d", "ROR d+X", "ROR A", "MOV A,X", "CMP Y,d", "RETI",
        "SETC", "TCALL 8", "SET1 d.4", "BBS d.4,r", "ADC A,d", "ADC A,!a", "ADC A,(X)", "ADC A,[d+X]", "ADC A,#i", "ADC D,S", "EOR1 C,m.b", "DEC d", "DEC !a", "MOV Y,#i", "POP PSW", "MOV d,#i",
        "BCC r", "TCALL 9", "CLR1 d.4", "BBC d.4,r", "ADC A,d+X", "ADC A,!a+X", "ADC A,!a+Y", "ADC A,[d]+Y", "ADC d,#i", "ADC (X),(Y)", "SUBW YA,d", "DEC d+X", "DEC A", "MOV X,SP", "DIV YA,X", "XCN A",
        "EI", "TCALL 10", "SET1 d.5", "BBS d.5,r", "SBC A,d", "SBC A,!a", "SBC A,(X)", "SBC A,[d+X]", "SBC A,#i", "SBC D,S", "MOV1 C,m.b", "INC d", "INC !a", "CMP Y,#i", "POP A", "MOV (X)+,A",
        "BCS r", "TCALL 11", "CLR1 d.5", "BBC d.5,r", "SBC A,d+X", "SBC A,!a+X", "SBC A,!a+Y", "SBC A,[d]+Y", "SBC d,#i", "SBC (X),(Y)", "MOVW YA,d", "INC d+X", "INC A", "MOV SP,X", "DAS A", "MOV A,(X)+",
        "DI", "TCALL 12", "SET1 d.6", "BBS d.6,r", "MOV d,A", "MOV !a,A", "MOV (X),A", "MOV [d+X],A", "CMP X,#i", "MOV !a,X", "MOV1 m.b,C", "MOV d,Y", "MOV !a,Y", "MOV X,#i", "POP X", "MUL YA",
        "BNE r", "TCALL 13", "CLR1 d.6", "BBC d.6,r", "MOV d+X,A", "MOV !a+X,A", "MOV !a+Y,A", "MOV [d]+Y,A", "MOV d,X", "MOV d+Y,X", "MOVW d,YA", "MOV d+X,Y", "DEC Y", "MOV A,Y", "CBNE d+X,r", "DAA A",
        "CLRV", "TCALL 14", "SET1 d.7", "BBS d.7,r", "MOV A,d", "MOV A,!a", "MOV A,(X)", "MOV A,[d+X]", "MOV A,#i", "MOV X,!a", "NOT1 m.b", "MOV Y,d", "MOV Y,!a", "NOTC", "POP Y", "SLEEP",
        "BEQ r", "TCALL 15", "CLR1 d.7", "BBC d.7,r", "MOV A,d+X", "MOV A,!a+X", "MOV A,!a+Y", "MOV A,[d]+Y", "MOV X,d", "MOV X,d+Y", "MOV D,S", "MOV Y,d+X", "INC Y", "MOV Y,A", "DBNZ Y,r", "STOP",
    ];

    static readonly byte[] Lengths = MakeLengths();

    static byte[] MakeLengths()
    {
        var l = new byte[256];
        Span<byte> zero = stackalloc byte[3];
        for (int op = 0; op < 256; op++) { zero[0] = (byte)op; l[op] = (byte)Walk(zero, 0, null, out _); }
        return l;
    }

    /// <summary>Bytes of the instruction with opcode <paramref name="op"/>.</summary>
    public static int Length(byte op) => Lengths[op];

    static bool IsToken(string s, int k) =>
        k > 0 && s[k - 1] is ' ' or ',' or '[' or '(' or '+' or '#' && (k + 1 == s.Length || !char.IsLetter(s[k + 1]));

    // Reads the operands in byte order; writes the text to sb when given; returns the length.
    static int Walk(ReadOnlySpan<byte> code, long pc, System.Text.StringBuilder? sb, out long target)
    {
        string s = Ops[code[0]];
        var c = CultureInfo.InvariantCulture;
        int at = 1;
        target = -1;
        // "d,#i" and "D,S": the source byte comes first
        bool srcFirst = s.Contains("d,#i", StringComparison.Ordinal) || s.Contains("D,S", StringComparison.Ordinal);
        int first = 0, second = 0;
        if (srcFirst) { first = Byte(code, at++); second = Byte(code, at++); }
        for (int k = 0; k < s.Length; k++)
        {
            char ch = s[k];
            if (ch == '!' && k + 1 < s.Length && s[k + 1] == 'a')
            {
                int w = Byte(code, at++) | Byte(code, at++) << 8;
                sb?.Append(string.Create(c, $"!${w:X4}"));
                target = w;
                k++;
                continue;
            }
            if (ch == 'm' && k + 2 < s.Length && s[k + 1] == '.' && s[k + 2] == 'b')
            {
                int w = Byte(code, at++) | Byte(code, at++) << 8;
                sb?.Append(string.Create(c, $"${w & 0x1FFF:X4}.{w >> 13}"));
                k += 2;
                continue;
            }
            if (IsToken(s, k))
            {
                switch (ch)
                {
                    case 'd': sb?.Append(string.Create(c, $"${(srcFirst ? second : Byte(code, at++)):X2}")); continue;
                    case 'i': sb?.Append(string.Create(c, $"${(srcFirst ? first : Byte(code, at++)):X2}")); continue;
                    case 'D': sb?.Append(string.Create(c, $"${second:X2}")); continue;
                    case 'S': sb?.Append(string.Create(c, $"${first:X2}")); continue;
                    case 'u':
                    {
                        int v = Byte(code, at++);
                        target = 0xFF00 | v;
                        sb?.Append(string.Create(c, $"${v:X2}"));
                        continue;
                    }
                    case 'r':
                    {
                        int rel = (sbyte)Byte(code, at++);
                        target = (pc + at + rel) & 0xFFFF; // the branch byte is the last
                        sb?.Append(string.Create(c, $"${target:X4}"));
                        continue;
                    }
                }
            }
            sb?.Append(ch);
        }
        return at;
    }

    static int Byte(ReadOnlySpan<byte> code, int at) => at < code.Length ? code[at] : 0;

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        string s = Ops[code[0]];
        var sb = new System.Text.StringBuilder(24);
        int len = Walk(code, pc, sb, out long target);
        string name = s.Split(' ')[0];
        var flow = name switch
        {
            "CALL" or "PCALL" or "TCALL" or "BRK" => DisasmFlow.Call,
            "RET" or "RETI" => DisasmFlow.Return,
            "JMP" or "BRA" => DisasmFlow.Jump,
            "BPL" or "BMI" or "BVC" or "BVS" or "BCC" or "BCS" or "BNE" or "BEQ" or "BBS" or "BBC" or "CBNE" or "DBNZ" => DisasmFlow.Jump | DisasmFlow.Conditional,
            _ => DisasmFlow.None,
        };
        if (flow == DisasmFlow.None || name is "TCALL" or "BRK" || s.Contains('[', StringComparison.Ordinal)) target = -1;
        return new DisasmLine(len, sb.ToString(), flow, target);
    }
}
