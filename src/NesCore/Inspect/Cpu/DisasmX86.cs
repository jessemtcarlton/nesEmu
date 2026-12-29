using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// The Intel 80386 integer instruction set with the i486 additions (BSWAP, CMPXCHG, XADD, INVD, WBINVD, INVLPG) and the 387
/// escape codes, from the 80386 Programmer's Reference Manual (Appendix A opcode map, chapter 17 instruction set and its
/// ModR/M and SIB tables), the i486 Programmer's Reference Manual and the x87 opcode tables of Intel's Software Developer's
/// Manual; also CPUID, RDTSC and UD2. Bit 0 of <see cref="Decode"/>'s mode is the code segment's D bit: 1 for
/// a 32-bit segment (operands and addresses 32-bit by default), 0 for a 16-bit one (real mode, virtual 8086 and 16-bit
/// protected code); the 66h and 67h prefixes flip the operand and the address size.
/// <para>
/// Intel's syntax in capitals, destination first ("MOV EAX,[EBX+ECX*4+$08]", "ADD WORD PTR ES:[BX+SI+$04],$0012"), hex
/// written "$12". Immediates have the width of their operand ($12, $1234, $12345678); a sign-extended byte (83h, 6Ah, 6Bh) is
/// shown extended to the operand's width, as the processor uses it. Displacements next to a register are signed, with the
/// digits of their encoding ("[EBP-$08]", "[BX+$1234]"); one alone is an address ("[$1234]", "[$00001000]"). BYTE, WORD,
/// DWORD, QWORD and TBYTE PTR are written only where the instruction has more than one size and no register operand
/// gives it (so "SETE [EBX]", "LGDT [$1234]", "CALL [EAX]" have none). A segment override is written on the
/// memory operand ("ES:[DI]"); on an instruction without one (the string instructions, XLATB) it is written before the
/// mnemonic ("CS: LODSB"). LOCK and REP, REPE and REPNE (REPE for CMPS and SCAS) are written first.
/// </para>
/// <para>
/// <c>pc</c> is the instruction's linear address. A relative branch's target is masked to the operand size, as EIP
/// is: with 16-bit operands it stays in the 64 KB block of <c>pc</c>, taking the segment base to be
/// <c>pc</c> with its low 16 bits cleared (true for any segment based on a 64 KB boundary, such as real-mode
/// segments 0000h, 1000h, F000h; elsewhere a target past the segment's 64 KB wraps at the wrong place). Branch targets are
/// written as eight-digit linear addresses. Far and indirect jumps and calls, and INT, INT3 and INTO (calls to their
/// handlers), have no known target (-1). An undefined code, a 386 reserved group entry or x87 slot, or an instruction longer
/// than 15 bytes decodes as "db" of its first byte only, so a prefix before it shows as "db $66" and the listing goes on from
/// the next byte; defined instructions count their prefixes in their length.
/// </para>
/// </summary>
public sealed class DisasmX86 : IDisassembler
{
    /// <summary>The disassembler (it keeps no state).</summary>
    public static readonly DisasmX86 Instance = new();

    /// <inheritdoc/>
    public string Name => "i386";

    /// <inheritdoc/>
    public int MaxLength => 15;

    static readonly string[] R8 = ["AL", "CL", "DL", "BL", "AH", "CH", "DH", "BH"];
    static readonly string[] R16 = ["AX", "CX", "DX", "BX", "SP", "BP", "SI", "DI"];
    static readonly string[] R32 = ["EAX", "ECX", "EDX", "EBX", "ESP", "EBP", "ESI", "EDI"];
    static readonly string[] Sreg = ["ES", "CS", "SS", "DS", "FS", "GS"];
    static readonly string[] Digit = ["0", "1", "2", "3", "4", "5", "6", "7"];

    /// <summary>The 16-bit addressing forms of ModR/M's r/m field (r/m 6 with mod 0 is a 16-bit address instead).</summary>
    static readonly string[] Mem16 = ["BX+SI", "BX+DI", "BP+SI", "BP+DI", "SI", "DI", "BP", "BX"];

    static readonly string[] Scale = ["", "*2", "*4", "*8"];
    static readonly string[] Alu = ["ADD", "OR", "ADC", "SBB", "AND", "SUB", "XOR", "CMP"];

    /// <summary>Group 2; /6 is reserved in the 386 manual.</summary>
    static readonly string[] Shifts = ["ROL", "ROR", "RCL", "RCR", "SHL", "SHR", "", "SAR"];

    /// <summary>The condition codes of Jcc and SETcc, in the order of the low four opcode bits.</summary>
    static readonly string[] Cc = ["O", "NO", "B", "AE", "E", "NE", "BE", "A", "S", "NS", "P", "NP", "L", "GE", "LE", "G"];

    static readonly string[] Group3 = ["TEST", "", "NOT", "NEG", "MUL", "IMUL", "DIV", "IDIV"];
    static readonly string[] Group6 = ["SLDT", "STR", "LLDT", "LTR", "VERR", "VERW", "", ""];
    static readonly string[] Group7 = ["SGDT", "SIDT", "LGDT", "LIDT", "SMSW", "", "LMSW", "INVLPG"];
    static readonly string[] Group8 = ["BT", "BTS", "BTR", "BTC"];

    /// <summary>The x87 memory forms, indexed by (escape code - D8h) * 8 + reg; "" is reserved.</summary>
    static readonly string[] FpuMemName =
    [
        "FADD", "FMUL", "FCOM", "FCOMP", "FSUB", "FSUBR", "FDIV", "FDIVR",
        "FLD", "", "FST", "FSTP", "FLDENV", "FLDCW", "FNSTENV", "FNSTCW",
        "FIADD", "FIMUL", "FICOM", "FICOMP", "FISUB", "FISUBR", "FIDIV", "FIDIVR",
        "FILD", "", "FIST", "FISTP", "", "FLD", "", "FSTP",
        "FADD", "FMUL", "FCOM", "FCOMP", "FSUB", "FSUBR", "FDIV", "FDIVR",
        "FLD", "", "FST", "FSTP", "FRSTOR", "", "FNSAVE", "FNSTSW",
        "FIADD", "FIMUL", "FICOM", "FICOMP", "FISUB", "FISUBR", "FIDIV", "FIDIVR",
        "FILD", "", "FIST", "FISTP", "FBLD", "FILD", "FBSTP", "FISTP",
    ];

    /// <summary>The memory operand's size for <see cref="FpuMemName"/> (0: environment, state or control word, no size written).</summary>
    static readonly int[] FpuMemSize =
    [
        4, 4, 4, 4, 4, 4, 4, 4,
        4, 0, 4, 4, 0, 0, 0, 0,
        4, 4, 4, 4, 4, 4, 4, 4,
        4, 0, 4, 4, 0, 10, 0, 10,
        8, 8, 8, 8, 8, 8, 8, 8,
        8, 0, 8, 8, 0, 0, 0, 0,
        2, 2, 2, 2, 2, 2, 2, 2,
        2, 0, 2, 2, 10, 8, 10, 8,
    ];

    /// <summary>D8h register forms ("FADD ST,ST(i)"; /2 and /3 compare with ST(i) only).</summary>
    static readonly string[] FpuD8 = ["FADD", "FMUL", "FCOM", "FCOMP", "FSUB", "FSUBR", "FDIV", "FDIVR"];

    /// <summary>D9h E0h-FFh, the operand-less register forms (/4 to /7 by r/m); "" is reserved.</summary>
    static readonly string[] FpuD9 =
    [
        "FCHS", "FABS", "", "", "FTST", "FXAM", "", "",
        "FLD1", "FLDL2T", "FLDL2E", "FLDPI", "FLDLG2", "FLDLN2", "FLDZ", "",
        "F2XM1", "FYL2X", "FPTAN", "FPATAN", "FXTRACT", "FPREM1", "FDECSTP", "FINCSTP",
        "FPREM", "FYL2XP1", "FSQRT", "FSINCOS", "FRNDINT", "FSCALE", "FSIN", "FCOS",
    ];

    /// <summary>DBh E0h-E4h (FNENI, FNDISI and FNSETPM are the 8087's and 287's, no-ops on the 387).</summary>
    static readonly string[] FpuDb = ["FNENI", "FNDISI", "FNCLEX", "FNINIT", "FNSETPM", "", "", ""];

    /// <summary>DCh register forms ("FADD ST(i),ST"); the subtract and divide pairs swap against D8h.</summary>
    static readonly string[] FpuDc = ["FADD", "FMUL", "", "", "FSUBR", "FSUB", "FDIVR", "FDIV"];

    static readonly string[] FpuDd = ["FFREE", "", "FST", "FSTP", "FUCOM", "FUCOMP", "", ""];
    static readonly string[] FpuDe = ["FADDP", "FMULP", "", "", "FSUBRP", "FSUBP", "FDIVRP", "FDIVP"];

    static string H2(long v) => "$" + v.ToString("X2", CultureInfo.InvariantCulture);
    static string H4(long v) => "$" + v.ToString("X4", CultureInfo.InvariantCulture);
    static string H8(long v) => "$" + v.ToString("X8", CultureInfo.InvariantCulture);

    /// <summary>A displacement after a register: "+$10", "-$08", with the digits of its encoding.</summary>
    static string Signed(long v, int digits)
    {
        string mag = Math.Abs(v).ToString(digits == 2 ? "X2" : digits == 4 ? "X4" : "X8", CultureInfo.InvariantCulture);
        return (v < 0 ? "-$" : "+$") + mag;
    }

    static string Reg(int size, int n) => size switch { 1 => R8[n], 2 => R16[n], _ => R32[n] };

    static string Ptr(int size) => size switch
    {
        1 => "BYTE PTR ",
        2 => "WORD PTR ",
        4 => "DWORD PTR ",
        8 => "QWORD PTR ",
        10 => "TBYTE PTR ",
        _ => "",
    };

    /// <inheritdoc/>
    public DisasmLine Decode(ReadOnlySpan<byte> code, long pc, int mode)
    {
        var d = new Decoder(code, pc, (mode & 1) != 0);
        return d.Run();
    }

    /// <summary>One instruction's decoding: the bytes read so far, the prefixes and the ModR/M fields.</summary>
    ref struct Decoder
    {
        readonly ReadOnlySpan<byte> _code;
        readonly long _pc;
        readonly bool _code32;
        int _pos;
        bool _op32, _addr32, _lock, _compare, _segUsed;
        int _rep, _seg;
        int _mod, _reg, _rm;
        string _mem;
        DisasmFlow _flow;
        long _target;

        public Decoder(ReadOnlySpan<byte> code, long pc, bool code32)
        {
            _code = code;
            _pc = pc;
            _code32 = code32;
            _seg = -1;
            _mem = "";
            _target = -1;
        }

        // bytes past the end of the span read as zero, so a truncated instruction still gets its encoded length
        readonly int Peek(int i) => i < _code.Length ? _code[i] : 0;
        int U8() => Peek(_pos++);

        int U16()
        {
            int lo = U8();
            return lo | U8() << 8;
        }

        long U32()
        {
            long lo = U16();
            return lo | (long)U16() << 16;
        }

        readonly int OpSize => _op32 ? 4 : 2;

        public DisasmLine Run()
        {
            bool p66 = false, p67 = false;
            for (;;)
            {
                int b = Peek(_pos);
                if (b is 0x26 or 0x2E or 0x36 or 0x3E) _seg = b >> 3 & 3;
                else if (b is 0x64 or 0x65) _seg = b - 0x60;
                else if (b == 0x66) p66 = true;
                else if (b == 0x67) p67 = true;
                else if (b == 0xF0) _lock = true;
                else if (b is 0xF2 or 0xF3) _rep = b;
                else break;
                if (++_pos >= 14) return Undefined();
            }
            _op32 = _code32 != p66;
            _addr32 = _code32 != p67;
            int op = U8();
            string text = op == 0x0F ? TwoByte() : OneByte(op);
            if (text.Length == 0 || _pos > 15) return Undefined();
            string pre = "";
            if (_lock) pre = "LOCK ";
            if (_rep != 0) pre += _rep == 0xF2 ? "REPNE " : _compare ? "REPE " : "REP ";
            if (_seg >= 0 && !_segUsed) pre += Sreg[_seg] + ": ";
            return new DisasmLine(_pos, pre + text, _flow, _target);
        }

        readonly DisasmLine Undefined() => new(1, "db " + H2(Peek(0)), DisasmFlow.None, -1);

        /// <summary>Reads ModR/M and, for a memory operand, its SIB and displacement (they come before any immediate).</summary>
        void ModRm()
        {
            int m = U8();
            _mod = m >> 6;
            _reg = m >> 3 & 7;
            _rm = m & 7;
            if (_mod != 3) _mem = _addr32 ? Address32() : Address16();
        }

        string Address16()
        {
            if (_mod == 0 && _rm == 6) return "[" + H4(U16()) + "]";
            string regs = Mem16[_rm];
            if (_mod == 1) return "[" + regs + Signed((sbyte)U8(), 2) + "]";
            if (_mod == 2) return "[" + regs + Signed((short)U16(), 4) + "]";
            return "[" + regs + "]";
        }

        string Address32()
        {
            string regs;
            bool absolute = false;
            if (_rm == 4)
            {
                int sib = U8(), index = sib >> 3 & 7, bas = sib & 7;
                string idx = index == 4 ? "" : R32[index] + Scale[sib >> 6];
                if (bas == 5 && _mod == 0)
                {
                    regs = idx;
                    absolute = true;
                }
                else regs = idx.Length == 0 ? R32[bas] : R32[bas] + "+" + idx;
            }
            else if (_rm == 5 && _mod == 0)
            {
                regs = "";
                absolute = true;
            }
            else regs = R32[_rm];
            if (absolute)
            {
                long a = U32();
                return regs.Length == 0 ? "[" + H8(a) + "]" : "[" + regs + Signed(unchecked((int)a), 8) + "]";
            }
            if (_mod == 1) return "[" + regs + Signed((sbyte)U8(), 2) + "]";
            if (_mod == 2) return "[" + regs + Signed(unchecked((int)U32()), 8) + "]";
            return "[" + regs + "]";
        }

        /// <summary>The memory operand with its segment override.</summary>
        string Mem()
        {
            if (_seg < 0) return _mem;
            _segUsed = true;
            return Sreg[_seg] + ":" + _mem;
        }

        /// <summary>The r/m operand: a register of <paramref name="size"/>, or memory (with its size when <paramref name="hint"/>).</summary>
        string E(int size, bool hint = false) => _mod == 3 ? Reg(size, _rm) : (hint ? Ptr(size) : "") + Mem();

        readonly string G(int size) => Reg(size, _reg);

        string Imm(int size) => size switch { 1 => H2(U8()), 2 => H4(U16()), _ => H8(U32()) };

        /// <summary>A sign-extended byte immediate, shown at the operand's width.</summary>
        string ImmSx(int size)
        {
            int v = (sbyte)U8();
            return size == 2 ? H4(v & 0xFFFF) : H8(v & 0xFFFFFFFFL);
        }

        /// <summary>A memory offset (A0h-A3h): an address of the address size, with its segment.</summary>
        string Moffs()
        {
            _mem = "[" + (_addr32 ? H8(U32()) : H4(U16())) + "]";
            return Mem();
        }

        /// <summary>A relative branch: the displacement (the instruction's last bytes) from the next instruction, masked as EIP is.</summary>
        string Branch(string name, int relSize, DisasmFlow flow)
        {
            long rel = relSize == 1 ? (sbyte)U8() : relSize == 2 ? (short)U16() : unchecked((int)U32());
            long next = _pc + _pos + rel;
            _target = _op32 ? next & 0xFFFFFFFFL : _pc - (_pc & 0xFFFF) + (next & 0xFFFF);
            _flow = flow;
            return name + " " + H8(_target);
        }

        /// <summary>A direct far pointer (9Ah, EAh): the offset of the operand size, then the selector.</summary>
        string FarPointer(string name, DisasmFlow flow)
        {
            string offset = Imm(OpSize);
            string selector = H4(U16());
            _flow = flow;
            return name + " FAR " + selector + ":" + offset;
        }

        /// <summary>A string instruction with its size suffix; CMPS and SCAS take REPE rather than REP.</summary>
        string Str(string name, bool isByte, bool compare = false)
        {
            _compare = compare;
            return name + (isByte ? "B" : _op32 ? "D" : "W");
        }

        /// <summary>Group 2 (C0h C1h D0h-D3h): the count is an immediate byte (0), 1 (1) or CL (2).</summary>
        string Shift(int size, int count)
        {
            ModRm();
            if (_reg == 6) return "";
            string dst = E(size, true);
            return Shifts[_reg] + " " + dst + "," + (count == 0 ? Imm(1) : count == 1 ? "1" : "CL");
        }

        string Grp3(int size)
        {
            ModRm();
            if (_reg == 1) return "";
            string dst = E(size, true);
            return _reg == 0 ? "TEST " + dst + "," + Imm(size) : Group3[_reg] + " " + dst;
        }

        /// <summary>The "op r/m,reg" and "op reg,r/m" forms (<paramref name="toReg"/>).</summary>
        string Rm(string name, int size, bool toReg = false)
        {
            ModRm();
            return toReg ? name + " " + G(size) + "," + E(size) : name + " " + E(size) + "," + G(size);
        }

        /// <summary>A memory-only operand (LEA, BOUND, LES): the register form is undefined.</summary>
        string MemOnly(string name)
        {
            ModRm();
            return _mod == 3 ? "" : name + " " + G(OpSize) + "," + Mem();
        }

        string Ret(string text)
        {
            _flow = DisasmFlow.Return;
            return text;
        }

        string Call(string text)
        {
            _flow = DisasmFlow.Call;
            return text;
        }

        string OneByte(int op)
        {
            if (op < 0x40 && (op & 7) < 6)
            {
                string name = Alu[op >> 3];
                return (op & 7) switch
                {
                    0 => Rm(name, 1),
                    1 => Rm(name, OpSize),
                    2 => Rm(name, 1, true),
                    3 => Rm(name, OpSize, true),
                    4 => name + " AL," + Imm(1),
                    _ => name + " " + Reg(OpSize, 0) + "," + Imm(OpSize),
                };
            }
            const DisasmFlow cond = DisasmFlow.Jump | DisasmFlow.Conditional;
            switch (op)
            {
                case 0x06 or 0x0E or 0x16 or 0x1E: return "PUSH " + Sreg[op >> 3];
                case 0x07 or 0x17 or 0x1F: return "POP " + Sreg[op >> 3];
                case 0x27: return "DAA";
                case 0x2F: return "DAS";
                case 0x37: return "AAA";
                case 0x3F: return "AAS";
                case < 0x48: return "INC " + Reg(OpSize, op & 7);
                case < 0x50: return "DEC " + Reg(OpSize, op & 7);
                case < 0x58: return "PUSH " + Reg(OpSize, op & 7);
                case < 0x60: return "POP " + Reg(OpSize, op & 7);
                case 0x60: return _op32 ? "PUSHAD" : "PUSHA";
                case 0x61: return _op32 ? "POPAD" : "POPA";
                case 0x62: return MemOnly("BOUND");
                case 0x63: return Rm("ARPL", 2);
                case 0x68: return "PUSH " + Imm(OpSize);
                case 0x69:
                    ModRm();
                    return "IMUL " + G(OpSize) + "," + E(OpSize) + "," + Imm(OpSize);
                case 0x6A: return "PUSH " + ImmSx(OpSize);
                case 0x6B:
                    ModRm();
                    return "IMUL " + G(OpSize) + "," + E(OpSize) + "," + ImmSx(OpSize);
                case 0x6C: return Str("INS", true);
                case 0x6D: return Str("INS", false);
                case 0x6E: return Str("OUTS", true);
                case 0x6F: return Str("OUTS", false);
                case < 0x80: return Branch("J" + Cc[op & 15], 1, cond);
                case 0x80 or 0x82:
                    ModRm();
                    return Alu[_reg] + " " + E(1, true) + "," + Imm(1);
                case 0x81:
                    ModRm();
                    return Alu[_reg] + " " + E(OpSize, true) + "," + Imm(OpSize);
                case 0x83:
                    ModRm();
                    return Alu[_reg] + " " + E(OpSize, true) + "," + ImmSx(OpSize);
                case 0x84: return Rm("TEST", 1);
                case 0x85: return Rm("TEST", OpSize);
                case 0x86: return Rm("XCHG", 1);
                case 0x87: return Rm("XCHG", OpSize);
                case 0x88: return Rm("MOV", 1);
                case 0x89: return Rm("MOV", OpSize);
                case 0x8A: return Rm("MOV", 1, true);
                case 0x8B: return Rm("MOV", OpSize, true);
                case 0x8C:
                    ModRm();
                    return _reg > 5 ? "" : "MOV " + E(OpSize) + "," + Sreg[_reg];
                case 0x8D: return MemOnly("LEA");
                case 0x8E:
                    // loading CS with MOV is undefined from the 286 on
                    ModRm();
                    return _reg > 5 || _reg == 1 ? "" : "MOV " + Sreg[_reg] + "," + E(2);
                case 0x8F:
                    ModRm();
                    return _reg != 0 ? "" : "POP " + E(OpSize, true);
                case 0x90: return "NOP";
                case < 0x98: return "XCHG " + Reg(OpSize, 0) + "," + Reg(OpSize, op & 7);
                case 0x98: return _op32 ? "CWDE" : "CBW";
                case 0x99: return _op32 ? "CDQ" : "CWD";
                case 0x9A: return FarPointer("CALL", DisasmFlow.Call);
                case 0x9B: return "WAIT";
                case 0x9C: return _op32 ? "PUSHFD" : "PUSHF";
                case 0x9D: return _op32 ? "POPFD" : "POPF";
                case 0x9E: return "SAHF";
                case 0x9F: return "LAHF";
                case 0xA0: return "MOV AL," + Moffs();
                case 0xA1: return "MOV " + Reg(OpSize, 0) + "," + Moffs();
                case 0xA2: return "MOV " + Moffs() + ",AL";
                case 0xA3: return "MOV " + Moffs() + "," + Reg(OpSize, 0);
                case 0xA4: return Str("MOVS", true);
                case 0xA5: return Str("MOVS", false);
                case 0xA6: return Str("CMPS", true, true);
                case 0xA7: return Str("CMPS", false, true);
                case 0xA8: return "TEST AL," + Imm(1);
                case 0xA9: return "TEST " + Reg(OpSize, 0) + "," + Imm(OpSize);
                case 0xAA: return Str("STOS", true);
                case 0xAB: return Str("STOS", false);
                case 0xAC: return Str("LODS", true);
                case 0xAD: return Str("LODS", false);
                case 0xAE: return Str("SCAS", true, true);
                case 0xAF: return Str("SCAS", false, true);
                case < 0xB8: return "MOV " + R8[op & 7] + "," + Imm(1);
                case < 0xC0: return "MOV " + Reg(OpSize, op & 7) + "," + Imm(OpSize);
                case 0xC0: return Shift(1, 0);
                case 0xC1: return Shift(OpSize, 0);
                case 0xC2: return Ret("RET " + Imm(2));
                case 0xC3: return Ret("RET");
                case 0xC4: return MemOnly("LES");
                case 0xC5: return MemOnly("LDS");
                case 0xC6:
                    ModRm();
                    return _reg != 0 ? "" : "MOV " + E(1, true) + "," + Imm(1);
                case 0xC7:
                    ModRm();
                    return _reg != 0 ? "" : "MOV " + E(OpSize, true) + "," + Imm(OpSize);
                case 0xC8:
                {
                    string size = Imm(2);
                    return "ENTER " + size + "," + Imm(1);
                }
                case 0xC9: return "LEAVE";
                case 0xCA: return Ret("RETF " + Imm(2));
                case 0xCB: return Ret("RETF");
                case 0xCC: return Call("INT3");
                case 0xCD: return Call("INT " + Imm(1));
                case 0xCE: return Call("INTO");
                case 0xCF: return Ret(_op32 ? "IRETD" : "IRET");
                case 0xD0: return Shift(1, 1);
                case 0xD1: return Shift(OpSize, 1);
                case 0xD2: return Shift(1, 2);
                case 0xD3: return Shift(OpSize, 2);
                case 0xD4 or 0xD5:
                {
                    // the base is an operand byte; 0Ah is the documented one and is left unwritten
                    int n = U8();
                    string name = op == 0xD4 ? "AAM" : "AAD";
                    return n == 10 ? name : name + " " + H2(n);
                }
                case 0xD7: return "XLATB";
                case >= 0xD8 and <= 0xDF: return Fpu(op & 7);
                case 0xE0: return Branch("LOOPNE", 1, cond);
                case 0xE1: return Branch("LOOPE", 1, cond);
                case 0xE2: return Branch("LOOP", 1, cond);
                case 0xE3: return Branch(_addr32 ? "JECXZ" : "JCXZ", 1, cond);
                case 0xE4: return "IN AL," + Imm(1);
                case 0xE5: return "IN " + Reg(OpSize, 0) + "," + Imm(1);
                case 0xE6: return "OUT " + Imm(1) + ",AL";
                case 0xE7: return "OUT " + Imm(1) + "," + Reg(OpSize, 0);
                case 0xE8: return Branch("CALL", OpSize, DisasmFlow.Call);
                case 0xE9: return Branch("JMP", OpSize, DisasmFlow.Jump);
                case 0xEA: return FarPointer("JMP", DisasmFlow.Jump);
                case 0xEB: return Branch("JMP", 1, DisasmFlow.Jump);
                case 0xEC: return "IN AL,DX";
                case 0xED: return "IN " + Reg(OpSize, 0) + ",DX";
                case 0xEE: return "OUT DX,AL";
                case 0xEF: return "OUT DX," + Reg(OpSize, 0);
                case 0xF4: return "HLT";
                case 0xF5: return "CMC";
                case 0xF6: return Grp3(1);
                case 0xF7: return Grp3(OpSize);
                case 0xF8: return "CLC";
                case 0xF9: return "STC";
                case 0xFA: return "CLI";
                case 0xFB: return "STI";
                case 0xFC: return "CLD";
                case 0xFD: return "STD";
                case 0xFE:
                    ModRm();
                    return _reg > 1 ? "" : (_reg == 0 ? "INC " : "DEC ") + E(1, true);
                case 0xFF: return Grp5();
                default: return ""; // D6h, F1h (reserved in the 386 manual)
            }
        }

        string Grp5()
        {
            ModRm();
            switch (_reg)
            {
                case 0: return "INC " + E(OpSize, true);
                case 1: return "DEC " + E(OpSize, true);
                case 2: return Call("CALL " + E(OpSize));
                case 3: return _mod == 3 ? "" : Call("CALL FAR " + Mem());
                case 4:
                    _flow = DisasmFlow.Jump;
                    return "JMP " + E(OpSize);
                case 5:
                    if (_mod == 3) return "";
                    _flow = DisasmFlow.Jump;
                    return "JMP FAR " + Mem();
                case 6: return "PUSH " + E(OpSize, true);
                default: return "";
            }
        }

        string TwoByte()
        {
            int op = U8();
            switch (op)
            {
                case 0x00:
                    ModRm();
                    return Group6[_reg].Length == 0 ? "" : Group6[_reg] + " " + E(2);
                case 0x01:
                    ModRm();
                    if (_reg is 4 or 6) return Group7[_reg] + " " + E(2);
                    return _reg == 5 || _mod == 3 ? "" : Group7[_reg] + " " + Mem();
                case 0x02:
                    ModRm();
                    return "LAR " + G(OpSize) + "," + E(OpSize);
                case 0x03:
                    ModRm();
                    return "LSL " + G(OpSize) + "," + E(OpSize);
                case 0x06: return "CLTS";
                case 0x08: return "INVD";
                case 0x09: return "WBINVD";
                case 0x0B: return "UD2";
                case 0x20 or 0x21 or 0x22 or 0x23 or 0x24 or 0x26:
                {
                    // the r/m field is always a general register here, whatever mod says
                    ModRm();
                    string special = (op & 7) switch { 0 or 2 => "CR", 1 or 3 => "DR", _ => "TR" } + Digit[_reg];
                    return (op & 2) == 0 ? "MOV " + R32[_rm] + "," + special : "MOV " + special + "," + R32[_rm];
                }
                case 0x31: return "RDTSC";
                case >= 0x80 and <= 0x8F: return Branch("J" + Cc[op & 15], OpSize, DisasmFlow.Jump | DisasmFlow.Conditional);
                case >= 0x90 and <= 0x9F:
                    ModRm();
                    return "SET" + Cc[op & 15] + " " + E(1);
                case 0xA0: return "PUSH FS";
                case 0xA1: return "POP FS";
                case 0xA2: return "CPUID";
                case 0xA3: return Rm("BT", OpSize);
                case 0xA4 or 0xA5 or 0xAC or 0xAD:
                {
                    ModRm();
                    string name = op < 0xA8 ? "SHLD " : "SHRD ";
                    string operands = E(OpSize) + "," + G(OpSize);
                    return name + operands + "," + ((op & 1) == 0 ? Imm(1) : "CL");
                }
                case 0xA8: return "PUSH GS";
                case 0xA9: return "POP GS";
                case 0xAB: return Rm("BTS", OpSize);
                case 0xAF: return Rm("IMUL", OpSize, true);
                case 0xB0: return Rm("CMPXCHG", 1);
                case 0xB1: return Rm("CMPXCHG", OpSize);
                case 0xB2: return MemOnly("LSS");
                case 0xB3: return Rm("BTR", OpSize);
                case 0xB4: return MemOnly("LFS");
                case 0xB5: return MemOnly("LGS");
                case 0xB6 or 0xB7 or 0xBE or 0xBF:
                    ModRm();
                    return (op < 0xB8 ? "MOVZX " : "MOVSX ") + G(OpSize) + "," + E((op & 1) == 0 ? 1 : 2, true);
                case 0xBA:
                {
                    ModRm();
                    if (_reg < 4) return "";
                    string dst = E(OpSize, true);
                    return Group8[_reg - 4] + " " + dst + "," + Imm(1);
                }
                case 0xBB: return Rm("BTC", OpSize);
                case 0xBC: return Rm("BSF", OpSize, true);
                case 0xBD: return Rm("BSR", OpSize, true);
                case 0xC0: return Rm("XADD", 1);
                case 0xC1: return Rm("XADD", OpSize);
                case >= 0xC8 and <= 0xCF: return "BSWAP " + R32[op & 7];
                default: return "";
            }
        }

        /// <summary>An x87 escape (<paramref name="esc"/> = opcode - D8h): ModR/M selects a memory or a stack-register form.</summary>
        string Fpu(int esc)
        {
            ModRm();
            if (_mod != 3)
            {
                int i = esc * 8 + _reg;
                return FpuMemName[i].Length == 0 ? "" : FpuMemName[i] + " " + Ptr(FpuMemSize[i]) + Mem();
            }
            string st = "ST(" + Digit[_rm] + ")";
            switch (esc)
            {
                case 0: return _reg is 2 or 3 ? FpuD8[_reg] + " " + st : FpuD8[_reg] + " ST," + st;
                case 1:
                    if (_reg == 0) return "FLD " + st;
                    if (_reg == 1) return "FXCH " + st;
                    if (_reg == 2) return _rm == 0 ? "FNOP" : "";
                    return _reg == 3 ? "" : FpuD9[(_reg - 4) * 8 + _rm];
                case 2: return _reg == 5 && _rm == 1 ? "FUCOMPP" : "";
                case 3: return _reg == 4 ? FpuDb[_rm] : "";
                case 4: return FpuDc[_reg].Length == 0 ? "" : FpuDc[_reg] + " " + st + ",ST";
                case 5: return FpuDd[_reg].Length == 0 ? "" : FpuDd[_reg] + " " + st;
                case 6:
                    if (_reg == 3) return _rm == 1 ? "FCOMPP" : "";
                    return FpuDe[_reg].Length == 0 ? "" : FpuDe[_reg] + " " + st + ",ST";
                default: return _reg == 4 && _rm == 0 ? "FNSTSW AX" : "";
            }
        }
    }
}
