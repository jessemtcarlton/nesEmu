using System.Globalization;
using System.Text;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Motorola 68000 (Mega Drive, Sega CD, 32X's host, Neo Geo, Jaguar's 68000), from the operation code map and the instruction
/// formats of Motorola's M68000 Family Programmer's Reference Manual. Code is read as big-endian words. Mnemonics carry the size
/// (.B .W .L); addresses print as $hex, registers as D0-D7/A0-A7 (A7 as SP). No mode bits.
/// </summary>
public sealed class Disasm68000 : IDisassembler
{
    public static readonly Disasm68000 Instance = new();

    public string Name => "68000";
    public int MaxLength => 10;

    static readonly string[] Cc = ["T", "F", "HI", "LS", "CC", "CS", "NE", "EQ", "VC", "VS", "PL", "MI", "GE", "LT", "GT", "LE"];
    static readonly string[] Sz = [".B", ".W", ".L"];

    ref struct Reader(ReadOnlySpan<byte> code, long pc)
    {
        readonly ReadOnlySpan<byte> _code = code;
        public int At = 2;
        public readonly long Pc = pc;
        public int Word() { int w = (At < _code.Length ? _code[At] : 0) << 8 | (At + 1 < _code.Length ? _code[At + 1] : 0); At += 2; return w; }
        public int Long() { int h = Word(); return h << 16 | Word(); }
    }

    static string Reg(int r) => r < 8 ? "D" + r : r == 15 ? "SP" : "A" + (r - 8);

    // An effective address: mode, register; size 0 byte, 1 word, 2 long (for immediates).
    static string Ea(ref Reader rd, int mode, int reg, int size, CultureInfo c)
    {
        switch (mode)
        {
            case 0: return "D" + reg;
            case 1: return Reg(8 + reg);
            case 2: return $"({Reg(8 + reg)})";
            case 3: return $"({Reg(8 + reg)})+";
            case 4: return $"-({Reg(8 + reg)})";
            case 5: return string.Create(c, $"{(short)rd.Word()}({Reg(8 + reg)})");
            case 6: return Indexed(ref rd, Reg(8 + reg), c, -1);
            default:
                switch (reg)
                {
                    case 0: return string.Create(c, $"${(short)rd.Word() & 0xFFFFFF:X}.W");
                    case 1: return string.Create(c, $"${rd.Long() & 0xFFFFFFFF:X}");
                    case 2:
                    {
                        long basePc = rd.Pc + rd.At;
                        int d = (short)rd.Word();
                        return string.Create(c, $"${(basePc + d) & 0xFFFFFF:X}(PC)");
                    }
                    case 3: return Indexed(ref rd, "PC", c, rd.Pc + rd.At);
                    case 4:
                        return size switch
                        {
                            0 => string.Create(c, $"#${rd.Word() & 0xFF:X2}"),
                            1 => string.Create(c, $"#${rd.Word():X4}"),
                            _ => string.Create(c, $"#${(uint)rd.Long():X8}"),
                        };
                    default: return "?";
                }
        }
    }

    static string Indexed(ref Reader rd, string baseReg, CultureInfo c, long pcBase)
    {
        int ext = rd.Word();
        int d = (sbyte)ext;
        string idx = Reg(ext >> 12 & 15) + ((ext & 0x800) != 0 ? ".L" : ".W");
        if (pcBase >= 0) return string.Create(c, $"${(pcBase + d) & 0xFFFFFF:X}(PC,{idx})");
        return string.Create(c, $"{d}({baseReg},{idx})");
    }

    static string RegList(int mask, bool reversed)
    {
        var sb = new StringBuilder();
        int bits = mask;
        if (reversed) { int r = 0; for (int i = 0; i < 16; i++) if ((mask >> i & 1) != 0) r |= 1 << (15 - i); bits = r; }
        int k = 0;
        while (k < 16)
        {
            if ((bits >> k & 1) == 0) { k++; continue; }
            int start = k;
            while (k + 1 < 16 && (bits >> (k + 1) & 1) != 0 && (k + 1) / 8 == start / 8) k++;
            if (sb.Length > 0) sb.Append('/');
            sb.Append(start < 8 ? "D" + start : "A" + (start - 8));
            if (k > start) sb.Append('-').Append(k < 8 ? "D" + k : "A" + (k - 8));
            k++;
        }
        return sb.ToString();
    }

    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        _ = mode;
        var c = CultureInfo.InvariantCulture;
        int op = (code.Length > 0 ? code[0] : 0) << 8 | (code.Length > 1 ? code[1] : 0);
        var rd = new Reader(code, pc);
        var flow = DisasmFlow.None;
        long target = -1;
        string text = Op(ref rd, op, c, ref flow, ref target);
        return new DisasmLine(rd.At, text, flow, target);
    }

    static string Op(ref Reader rd, int op, CultureInfo c, ref DisasmFlow flow, ref long target)
    {
        int eaMode = op >> 3 & 7, eaReg = op & 7, regHi = op >> 9 & 7;
        int size2 = op >> 6 & 3; // 0 b, 1 w, 2 l, 3 special
        string Dc() => string.Create(c, $"DC.W ${op:X4}");
        switch (op >> 12)
        {
            case 0x0:
            {
                if ((op & 0x0100) != 0)
                {
                    if (eaMode == 1)
                    {
                        string[] mv = ["MOVEP.W", "MOVEP.L", "MOVEP.W", "MOVEP.L"];
                        int d = (short)rd.Word();
                        int k = op >> 6 & 3;
                        return k < 2 ? string.Create(c, $"{mv[k]} {d}(A{eaReg}),D{regHi}") : string.Create(c, $"{mv[k]} D{regHi},{d}(A{eaReg})");
                    }
                    string[] bn = ["BTST", "BCHG", "BCLR", "BSET"];
                    return $"{bn[size2]} D{regHi},{Ea(ref rd, eaMode, eaReg, 0, c)}";
                }
                int kind = op >> 9 & 7;
                if (kind == 4)
                {
                    string[] bn = ["BTST", "BCHG", "BCLR", "BSET"];
                    int bit = rd.Word() & 0xFF;
                    return string.Create(c, $"{bn[size2]} #{bit},{Ea(ref rd, eaMode, eaReg, 0, c)}");
                }
                string[] imm = ["ORI", "ANDI", "SUBI", "ADDI", "", "EORI", "CMPI", "?"];
                if (size2 == 3 || kind == 7) return Dc();
                if ((kind is 0 or 1 or 5) && eaMode == 7 && eaReg == 4)
                {
                    string v = size2 == 0 ? string.Create(c, $"#${rd.Word() & 0xFF:X2}") : string.Create(c, $"#${rd.Word():X4}");
                    return $"{imm[kind]} {v},{(size2 == 0 ? "CCR" : "SR")}";
                }
                string src = Ea(ref rd, 7, 4, size2, c);
                return $"{imm[kind]}{Sz[size2]} {src},{Ea(ref rd, eaMode, eaReg, size2, c)}";
            }
            case 0x1: case 0x2: case 0x3:
            {
                int s = (op >> 12) switch { 1 => 0, 3 => 1, _ => 2 };
                string src = Ea(ref rd, eaMode, eaReg, s, c);
                int dm = op >> 6 & 7;
                string dst = Ea(ref rd, dm, regHi, s, c);
                return (dm == 1 ? "MOVEA" : "MOVE") + Sz[s] + " " + src + "," + dst;
            }
            case 0x4: return Misc(ref rd, op, c, ref flow, ref target);
            case 0x5:
            {
                if (size2 == 3)
                {
                    int cond = op >> 8 & 15;
                    if (eaMode == 1)
                    {
                        long basePc = rd.Pc + 2;
                        target = (basePc + (short)rd.Word()) & 0xFFFFFF;
                        flow = DisasmFlow.Jump | DisasmFlow.Conditional;
                        return string.Create(c, $"DB{(cond == 1 ? "RA" : Cc[cond])} D{eaReg},${target:X}");
                    }
                    return $"S{Cc[cond]} {Ea(ref rd, eaMode, eaReg, 0, c)}";
                }
                int q = regHi == 0 ? 8 : regHi;
                return string.Create(c, $"{((op & 0x100) != 0 ? "SUBQ" : "ADDQ")}{Sz[size2]} #{q},{Ea(ref rd, eaMode, eaReg, size2, c)}");
            }
            case 0x6:
            {
                int cond = op >> 8 & 15;
                long basePc = rd.Pc + 2;
                int disp = (sbyte)op;
                if (disp == 0) disp = (short)rd.Word();
                target = (basePc + disp) & 0xFFFFFF;
                string name = cond == 0 ? "BRA" : cond == 1 ? "BSR" : "B" + Cc[cond];
                flow = cond == 1 ? DisasmFlow.Call : cond == 0 ? DisasmFlow.Jump : DisasmFlow.Jump | DisasmFlow.Conditional;
                return string.Create(c, $"{name}{((sbyte)op == 0 ? ".W" : ".S")} ${target:X}");
            }
            case 0x7:
                return (op & 0x100) != 0 ? Dc() : string.Create(c, $"MOVEQ #{(sbyte)op},D{regHi}");
            case 0x8: case 0xC:
            {
                bool and = op >> 12 == 0xC;
                if (size2 == 3)
                    return $"{(and ? ((op & 0x100) != 0 ? "MULS" : "MULU") : ((op & 0x100) != 0 ? "DIVS" : "DIVU"))}.W {Ea(ref rd, eaMode, eaReg, 1, c)},D{regHi}";
                if ((op & 0x1F0) == 0x100)
                {
                    string n = and ? "ABCD" : "SBCD";
                    return (op & 8) != 0 ? $"{n} -(A{eaReg}),-(A{regHi})" : $"{n} D{eaReg},D{regHi}";
                }
                if (and && (op & 0x130) == 0x100)
                {
                    int m = op >> 3 & 0x1F;
                    return m switch
                    {
                        0x08 => $"EXG D{regHi},D{eaReg}",
                        0x09 => $"EXG {Reg(8 + regHi)},{Reg(8 + eaReg)}",
                        0x11 => $"EXG D{regHi},{Reg(8 + eaReg)}",
                        _ => Dc(),
                    };
                }
                string name2 = and ? "AND" : "OR";
                return (op & 0x100) != 0
                    ? $"{name2}{Sz[size2]} D{regHi},{Ea(ref rd, eaMode, eaReg, size2, c)}"
                    : $"{name2}{Sz[size2]} {Ea(ref rd, eaMode, eaReg, size2, c)},D{regHi}";
            }
            case 0x9: case 0xD:
            {
                string n = op >> 12 == 0xD ? "ADD" : "SUB";
                if (size2 == 3)
                {
                    int s = (op & 0x100) != 0 ? 2 : 1;
                    return $"{n}A{Sz[s]} {Ea(ref rd, eaMode, eaReg, s, c)},{Reg(8 + regHi)}";
                }
                if ((op & 0x130) == 0x100)
                    return (op & 8) != 0 ? $"{n}X{Sz[size2]} -(A{eaReg}),-(A{regHi})" : $"{n}X{Sz[size2]} D{eaReg},D{regHi}";
                return (op & 0x100) != 0
                    ? $"{n}{Sz[size2]} D{regHi},{Ea(ref rd, eaMode, eaReg, size2, c)}"
                    : $"{n}{Sz[size2]} {Ea(ref rd, eaMode, eaReg, size2, c)},D{regHi}";
            }
            case 0xB:
            {
                if (size2 == 3)
                {
                    int s = (op & 0x100) != 0 ? 2 : 1;
                    return $"CMPA{Sz[s]} {Ea(ref rd, eaMode, eaReg, s, c)},{Reg(8 + regHi)}";
                }
                if ((op & 0x100) == 0) return $"CMP{Sz[size2]} {Ea(ref rd, eaMode, eaReg, size2, c)},D{regHi}";
                if (eaMode == 1) return $"CMPM{Sz[size2]} (A{eaReg})+,(A{regHi})+";
                return $"EOR{Sz[size2]} D{regHi},{Ea(ref rd, eaMode, eaReg, size2, c)}";
            }
            case 0xE:
            {
                string[] sh = ["AS", "LS", "ROX", "RO"];
                if (size2 == 3)
                {
                    int t = op >> 9 & 3;
                    if ((op & 0x800) != 0) return Dc();
                    return $"{sh[t]}{((op & 0x100) != 0 ? "L" : "R")}.W {Ea(ref rd, eaMode, eaReg, 1, c)}";
                }
                int type = op >> 3 & 3;
                string dir = (op & 0x100) != 0 ? "L" : "R";
                string count = (op & 0x20) != 0 ? "D" + regHi : "#" + (regHi == 0 ? 8 : regHi);
                return $"{sh[type]}{dir}{Sz[size2]} {count},D{eaReg}";
            }
            case 0xA: return string.Create(c, $"LINEA ${op:X4}");
            default: return string.Create(c, $"LINEF ${op:X4}");
        }
    }

    static string Misc(ref Reader rd, int op, CultureInfo c, ref DisasmFlow flow, ref long target)
    {
        int eaMode = op >> 3 & 7, eaReg = op & 7, regHi = op >> 9 & 7, size2 = op >> 6 & 3;
        string Dc() => string.Create(c, $"DC.W ${op:X4}");
        switch (op)
        {
            case 0x4AFC: return "ILLEGAL";
            case 0x4E70: return "RESET";
            case 0x4E71: return "NOP";
            case 0x4E72: return string.Create(c, $"STOP #${rd.Word():X4}");
            case 0x4E73: flow = DisasmFlow.Return; return "RTE";
            case 0x4E75: flow = DisasmFlow.Return; return "RTS";
            case 0x4E76: return "TRAPV";
            case 0x4E77: flow = DisasmFlow.Return; return "RTR";
        }
        if ((op & 0xFFF0) == 0x4E40) { flow = DisasmFlow.Call; return string.Create(c, $"TRAP #{op & 15}"); }
        if ((op & 0xFFF8) == 0x4E50) return string.Create(c, $"LINK A{eaReg},#{(short)rd.Word()}");
        if ((op & 0xFFF8) == 0x4E58) return $"UNLK A{eaReg}";
        if ((op & 0xFFF8) == 0x4E60) return $"MOVE A{eaReg},USP";
        if ((op & 0xFFF8) == 0x4E68) return $"MOVE USP,A{eaReg}";
        if ((op & 0xFFC0) == 0x4E80 || (op & 0xFFC0) == 0x4EC0)
        {
            bool jsr = (op & 0xFFC0) == 0x4E80;
            int at = rd.At;
            string ea = Ea(ref rd, eaMode, eaReg, 2, c);
            flow = jsr ? DisasmFlow.Call : DisasmFlow.Jump;
            if (eaMode == 7 && eaReg <= 2)
            {
                var r2 = rd; r2.At = at;
                target = eaReg switch { 0 => (short)r2.Word() & 0xFFFFFF, 1 => r2.Long() & 0xFFFFFF, _ => (rd.Pc + at + (short)r2.Word()) & 0xFFFFFF };
            }
            return (jsr ? "JSR " : "JMP ") + ea;
        }
        if ((op & 0xF1C0) == 0x41C0) return $"LEA {Ea(ref rd, eaMode, eaReg, 2, c)},{Reg(8 + regHi)}";
        if ((op & 0xF1C0) == 0x4180) return $"CHK.W {Ea(ref rd, eaMode, eaReg, 1, c)},D{regHi}";
        if ((op & 0xFFF8) == 0x4840) return $"SWAP D{eaReg}";
        if ((op & 0xFFC0) == 0x4840) return $"PEA {Ea(ref rd, eaMode, eaReg, 2, c)}";
        if ((op & 0xFFB8) == 0x4880) return $"EXT{((op & 0x40) != 0 ? ".L" : ".W")} D{eaReg}";
        if ((op & 0xFB80) == 0x4880)
        {
            string s = (op & 0x40) != 0 ? ".L" : ".W";
            int mask = rd.Word();
            string ea = Ea(ref rd, eaMode, eaReg, 1, c);
            return (op & 0x400) != 0 ? $"MOVEM{s} {ea},{RegList(mask, false)}" : $"MOVEM{s} {RegList(mask, eaMode == 4)},{ea}";
        }
        if ((op & 0xFFC0) == 0x4800) return $"NBCD {Ea(ref rd, eaMode, eaReg, 0, c)}";
        if ((op & 0xFFC0) == 0x40C0) return $"MOVE SR,{Ea(ref rd, eaMode, eaReg, 1, c)}";
        if ((op & 0xFFC0) == 0x44C0) return $"MOVE {Ea(ref rd, eaMode, eaReg, 1, c)},CCR";
        if ((op & 0xFFC0) == 0x46C0) return $"MOVE {Ea(ref rd, eaMode, eaReg, 1, c)},SR";
        if ((op & 0xFFC0) == 0x4AC0) return $"TAS {Ea(ref rd, eaMode, eaReg, 0, c)}";
        if (size2 != 3)
        {
            string? n = (op >> 8 & 15) switch { 0 => "NEGX", 2 => "CLR", 4 => "NEG", 6 => "NOT", 0xA => "TST", _ => null };
            if (n != null) return $"{n}{Sz[size2]} {Ea(ref rd, eaMode, eaReg, size2, c)}";
        }
        return Dc();
    }
}
