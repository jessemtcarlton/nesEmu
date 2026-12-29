using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The NEC V810 with the Virtual Boy's additions (the NVC), from the Virtual Boy Sacred Tech Scroll's CPU chapters: halfwords
/// little-endian, the opcode in the first halfword's top six bits, 16-bit formats I, II and III (Bcond) below opcode 28h and
/// 32-bit formats IV to VII from 28h on. Operands in NEC's order, source first ("ADD r1,r2" is r2 = r2 + r1; "LD.W $4[r3],r10").
/// Bcond, JR and JAL are relative to the instruction's own address; JAL is a call (the return address goes to r31), JMP [r31] and
/// RETI are returns, TRAP is a call to its handler. Undefined opcodes decode to a two-byte "dw". No mode bits.
/// </summary>
public sealed class DisasmV810 : IDisassembler
{
    public static readonly DisasmV810 Instance = new();

    public string Name => "V810";
    public int MaxLength => 4;

    static readonly string[] Format1 =
    [
        "MOV", "ADD", "SUB", "CMP", "SHL", "SHR", "JMP", "SAR", "MUL", "DIV", "MULU", "DIVU", "OR", "AND", "XOR", "NOT",
    ];

    static readonly string[] Format2 =
    [
        "MOV", "ADD", "SETF", "CMP", "SHL", "SHR", "CLI", "SAR", "TRAP", "RETI", "HALT", null!, "LDSR", "STSR", "SEI", null!,
    ];

    /// <summary>The condition names of Bcond and SETF (Condition Numbers).</summary>
    static readonly string[] Conditions = ["V", "C", "Z", "NH", "N", "R", "LT", "LE", "NV", "NC", "NZ", "H", "P", "NOP", "GE", "GT"];

    static readonly string[] BitStrings =
    [
        "SCH0BSU", "SCH0BSD", "SCH1BSU", "SCH1BSD", null!, null!, null!, null!,
        "ORBSU", "ANDBSU", "XORBSU", "MOVBSU", "ORNBSU", "ANDNBSU", "XORNBSU", "NOTBSU",
    ];

    static readonly string?[] Extended =
    [
        "CMPF.S", null, "CVT.WS", "CVT.SW", "ADDF.S", "SUBF.S", "MULF.S", "DIVF.S", "XB", "XH", "REV", "TRNC.SW", "MPYHW",
    ];

    /// <summary>The system register's name for LDSR / STSR (System Registers).</summary>
    static string SystemRegister(int n) => n switch
    {
        0 => "EIPC", 1 => "EIPSW", 2 => "FEPC", 3 => "FEPSW", 4 => "ECR", 5 => "PSW", 6 => "PIR", 7 => "TKCW", 24 => "CHCW",
        25 => "ADTRE", _ => string.Create(CultureInfo.InvariantCulture, $"sr{n}"),
    };

    static string Signed(int v) => v < 0 ? string.Create(CultureInfo.InvariantCulture, $"-${-v:X}") : string.Create(CultureInfo.InvariantCulture, $"${v:X}");

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        int hw = (code.Length > 0 ? code[0] : 0) | (code.Length > 1 ? code[1] : 0) << 8;
        int hw2 = (code.Length > 2 ? code[2] : 0) | (code.Length > 3 ? code[3] : 0) << 8;
        int op = hw >> 10, r1 = hw & 31, r2 = hw >> 5 & 31;
        string Undefined() => string.Create(c, $"dw ${hw:X4}");
        if (op < 0x10)
        {
            if (op == 6) return new DisasmLine(2, string.Create(c, $"JMP [r{r1}]"), r1 == 31 ? DisasmFlow.Return : DisasmFlow.Jump, -1);
            return new DisasmLine(2, string.Create(c, $"{Format1[op]} r{r1},r{r2}"), DisasmFlow.None, -1);
        }
        if (op < 0x20)
        {
            int imm = r1 << 27 >> 27;
            string text;
            var flow = DisasmFlow.None;
            switch (op)
            {
                case 0x10 or 0x11 or 0x13: text = string.Create(c, $"{Format2[op & 15]} {Signed(imm)},r{r2}"); break;
                case 0x12: text = string.Create(c, $"SETF {Conditions[r1 & 15]},r{r2}"); break;
                case 0x14 or 0x15 or 0x17: text = string.Create(c, $"{Format2[op & 15]} {r1},r{r2}"); break;
                case 0x16 or 0x1A or 0x1E: text = Format2[op & 15]; break;
                case 0x18: text = string.Create(c, $"TRAP {r1}"); flow = DisasmFlow.Call; break;
                case 0x19: text = "RETI"; flow = DisasmFlow.Return; break;
                case 0x1C: text = string.Create(c, $"LDSR r{r2},{SystemRegister(r1)}"); break;
                case 0x1D: text = string.Create(c, $"STSR {SystemRegister(r1)},r{r2}"); break;
                case 0x1F: text = r1 < 16 && BitStrings[r1] is { } bs ? bs : Undefined(); break;
                default: text = Undefined(); break;
            }
            return new DisasmLine(2, text, flow, -1);
        }
        if (op < 0x28)
        {
            // Bcond: the condition in bits 12-9, a 9-bit displacement from this instruction
            int cond = hw >> 9 & 15;
            long target = (pc + (hw << 23 >> 23)) & 0xFFFFFFFFL & ~1L;
            if (cond == 13) return new DisasmLine(2, "NOP", DisasmFlow.None, -1);
            var flow = cond == 5 ? DisasmFlow.Jump : DisasmFlow.Jump | DisasmFlow.Conditional;
            return new DisasmLine(2, string.Create(c, $"B{Conditions[cond]} ${target:X8}"), flow, target);
        }
        short s16 = (short)hw2;
        switch (op)
        {
            case 0x28: return Line(c, $"MOVEA {Signed(s16)},r{r1},r{r2}");
            case 0x29: return Line(c, $"ADDI {Signed(s16)},r{r1},r{r2}");
            case 0x2A or 0x2B:
            {
                int disp = (hw & 0x3FF) << 22 | hw2 << 6;
                long target = (pc + (disp >> 6)) & 0xFFFFFFFFL & ~1L;
                return new DisasmLine(4, string.Create(c, $"{(op == 0x2A ? "JR" : "JAL")} ${target:X8}"), op == 0x2A ? DisasmFlow.Jump : DisasmFlow.Call, target);
            }
            case 0x2C: return Line(c, $"ORI ${hw2:X4},r{r1},r{r2}");
            case 0x2D: return Line(c, $"ANDI ${hw2:X4},r{r1},r{r2}");
            case 0x2E: return Line(c, $"XORI ${hw2:X4},r{r1},r{r2}");
            case 0x2F: return Line(c, $"MOVHI ${hw2:X4},r{r1},r{r2}");
            case 0x30: return Line(c, $"LD.B {Signed(s16)}[r{r1}],r{r2}");
            case 0x31: return Line(c, $"LD.H {Signed(s16)}[r{r1}],r{r2}");
            case 0x33: return Line(c, $"LD.W {Signed(s16)}[r{r1}],r{r2}");
            case 0x34: return Line(c, $"ST.B r{r2},{Signed(s16)}[r{r1}]");
            case 0x35: return Line(c, $"ST.H r{r2},{Signed(s16)}[r{r1}]");
            case 0x37: return Line(c, $"ST.W r{r2},{Signed(s16)}[r{r1}]");
            case 0x38: return Line(c, $"IN.B {Signed(s16)}[r{r1}],r{r2}");
            case 0x39: return Line(c, $"IN.H {Signed(s16)}[r{r1}],r{r2}");
            case 0x3A: return Line(c, $"CAXI {Signed(s16)}[r{r1}],r{r2}");
            case 0x3B: return Line(c, $"IN.W {Signed(s16)}[r{r1}],r{r2}");
            case 0x3C: return Line(c, $"OUT.B r{r2},{Signed(s16)}[r{r1}]");
            case 0x3D: return Line(c, $"OUT.H r{r2},{Signed(s16)}[r{r1}]");
            case 0x3F: return Line(c, $"OUT.W r{r2},{Signed(s16)}[r{r1}]");
            case 0x3E:
            {
                int sub = hw2 >> 10;
                if (sub < Extended.Length && Extended[sub] is { } name) return Line(c, $"{name} r{r1},r{r2}");
                break;
            }
        }
        return new DisasmLine(2, Undefined(), DisasmFlow.None, -1);
    }

    static DisasmLine Line(CultureInfo c, FormattableString text) => new(4, text.ToString(c), DisasmFlow.None, -1);
}
