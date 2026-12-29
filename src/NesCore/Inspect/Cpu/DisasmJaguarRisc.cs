using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Jaguar's RISC processor, the GPU in Tom and the DSP in Jerry, from Atari's Jaguar Technical Reference Manual ("Instruction
/// Set"): one 16-bit big-endian word an instruction, the opcode in bits 15-10, reg1 (the source, or a 5-bit quick value) in 9-5 and
/// reg2 (the destination, or JUMP's and JR's condition) in 4-0; MOVEI takes two more words, the immediate's low word first. Operands
/// in Atari's order, source first ("ADD R1,R2" is R2 = R2 + R1). The DSP's own opcodes replace the GPU's at 32 (SUBQMOD for SAT8),
/// 33 (SAT16S for SAT16), 42 (SAT32S for LOADP), 48 (MIRROR for STOREP), 62 and 63 (ADDQMOD for PACK / UNPACK). A taken JUMP or JR
/// runs the instruction after it first (the delay slot). The set has no call or return instruction (a program keeps its return
/// address in a register by its own convention), so step over and step out find none. Undefined opcodes do not exist. No mode bits.
/// </summary>
public sealed class DisasmJaguarRisc : IDisassembler
{
    /// <summary>The GPU's set (Tom).</summary>
    public static readonly DisasmJaguarRisc Gpu = new(false);
    /// <summary>The DSP's set (Jerry).</summary>
    public static readonly DisasmJaguarRisc Dsp = new(true);

    readonly bool _dsp;

    DisasmJaguarRisc(bool dsp) => _dsp = dsp;

    public string Name => _dsp ? "Jaguar DSP" : "Jaguar GPU";
    public int MaxLength => 6;

    static readonly string[] Names =
    [
        "ADD", "ADDC", "ADDQ", "ADDQT", "SUB", "SUBC", "SUBQ", "SUBQT", "NEG", "AND", "OR", "XOR", "NOT", "BTST", "BSET", "BCLR",
        "MULT", "IMULT", "IMULTN", "RESMAC", "IMACN", "DIV", "ABS", "SH", "SHLQ", "SHRQ", "SHA", "SHARQ", "ROR", "RORQ", "CMP", "CMPQ",
        "SAT8", "SAT16", "MOVE", "MOVEQ", "MOVETA", "MOVEFA", "MOVEI", "LOADB", "LOADW", "LOAD", "LOADP", "LOAD", "LOAD", "STOREB", "STOREW", "STORE",
        "STOREP", "STORE", "STORE", "MOVE", "JUMP", "JR", "MMULT", "MTOI", "NORMI", "NOP", "LOAD", "LOAD", "STORE", "STORE", "SAT24", "PACK",
    ];

    /// <summary>JUMP's and JR's condition codes (the manual's "Condition Codes"): bit 0 Z clear, bit 1 Z set, bit 2 the flag clear,
    /// bit 3 the flag set, bit 4 the flag is N instead of C.</summary>
    static string Condition(int cc) => cc switch
    {
        0 => "T", 1 => "NE", 2 => "EQ", 4 => "CC", 5 => "HI", 6 => "EQ,CC", 8 => "CS", 9 => "NE,CS", 10 => "EQ,CS",
        0x14 => "PL", 0x15 => "NE,PL", 0x16 => "EQ,PL", 0x18 => "MI", 0x19 => "NE,MI", 0x1A => "EQ,MI", 0x1F => "F",
        _ => string.Create(CultureInfo.InvariantCulture, $"%{cc:X2}"),
    };

    static int Word(ReadOnlySpan<byte> code, int i) => (i < code.Length ? code[i] << 8 : 0) | (i + 1 < code.Length ? code[i + 1] : 0);

    /// <inheritdoc/>
    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        int op = Word(code, 0), opc = op >> 10, s = op >> 5 & 31, d = op & 31;
        int quick = s == 0 ? 32 : s;
        string name = _dsp ? opc switch { 32 => "SUBQMOD", 33 => "SAT16S", 42 => "SAT32S", 48 => "MIRROR", 62 => "NOP", 63 => "ADDQMOD", _ => Names[opc] } : Names[opc];
        string text;
        var flow = DisasmFlow.None;
        long target = -1;
        bool dspOnly = _dsp && opc is 32 or 42 or 48 or 62 or 63;
        if (opc is 2 or 3 or 6 or 7 or 25 or 27 || _dsp && opc is 32 or 63) text = string.Create(c, $"{name} #{quick},R{d}");
        else if (opc == 24) text = string.Create(c, $"SHLQ #{32 - s},R{d}"); // the field holds 32 - n
        else if (opc is 13 or 14 or 15 or 29 or 35) text = string.Create(c, $"{name} #{s},R{d}");
        else if (opc == 31) text = string.Create(c, $"CMPQ #{s << 27 >> 27},R{d}");
        else if (_dsp && opc == 62) text = "NOP"; // no DSP instruction has this opcode; the processor does nothing with it
        else if (opc is 8 or 12 or 19 or 22 or 33 || opc is 32 or 62 || dspOnly && opc is 42 or 48) text = string.Create(c, $"{name} R{d}");
        else if (opc == 63) text = string.Create(c, $"{(s == 0 ? "PACK" : "UNPACK")} R{d}"); // the GPU's: reg1 picks pack (0) or unpack
        else if (opc == 38)
        {
            uint v = (uint)(Word(code, 4) << 16 | Word(code, 2));
            return new DisasmLine(6, string.Create(c, $"MOVEI #${v:X8},R{d}"), DisasmFlow.None, -1);
        }
        else if (opc is 39 or 40 or 41 or 42) text = string.Create(c, $"{name} (R{s}),R{d}");
        else if (opc is 43 or 44) text = string.Create(c, $"LOAD (R{(opc == 43 ? 14 : 15)}+${quick * 4:X}),R{d}");
        else if (opc is 58 or 59) text = string.Create(c, $"LOAD (R{(opc == 58 ? 14 : 15)}+R{s}),R{d}");
        else if (opc is 45 or 46 or 47 or 48) text = string.Create(c, $"{name} R{d},(R{s})");
        else if (opc is 49 or 50) text = string.Create(c, $"STORE R{d},(R{(opc == 49 ? 14 : 15)}+${quick * 4:X})");
        else if (opc is 60 or 61) text = string.Create(c, $"STORE R{d},(R{(opc == 60 ? 14 : 15)}+R{s})");
        else if (opc == 51) text = string.Create(c, $"MOVE PC,R{d}");
        else if (opc == 52)
        {
            text = string.Create(c, $"JUMP {Condition(d)},(R{s})");
            flow = d == 0 ? DisasmFlow.Jump : DisasmFlow.Jump | DisasmFlow.Conditional;
        }
        else if (opc == 53)
        {
            // the displacement counts words from the instruction after JR
            target = (pc + 2 + (s << 27 >> 26)) & 0xFFFFFE;
            text = string.Create(c, $"JR {Condition(d)},${target:X6}");
            flow = d == 0 ? DisasmFlow.Jump : DisasmFlow.Jump | DisasmFlow.Conditional;
        }
        else if (opc == 57) text = "NOP";
        else text = string.Create(c, $"{name} R{s},R{d}");
        return new DisasmLine(2, text, flow, target);
    }
}
