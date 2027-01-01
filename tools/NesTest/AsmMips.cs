using System.Globalization;

/// <summary>
/// A small two-pass MIPS I (R3000A) assembler for BeamRacer's built-in PlayStation BIOS (src/Ps1Core/Ps1Boot/*.s), so the bytes
/// in the repository can be rebuilt from their source with this test tool alone. Encodings are those of the MIPS I instruction
/// set as psx-spx "CPU Specifications" lists them (little-endian words). Branch and load delay slots are written by hand: the
/// assembler inserts nothing. Syntax: <c>lw t0, 8(sp)</c>, registers by number (<c>$8</c>, <c>r8</c>) or name (<c>t0</c>,
/// <c>$t0</c>); <c>label:</c>, <c>@local:</c> (scoped to the previous plain label), <c>NAME = expr</c>, <c>.org</c> (forward,
/// gap filled), <c>.align n</c>, <c>.byte</c> / <c>.half</c> / <c>.word</c>, <c>.ascii "text"</c> / <c>.asciz "text"</c>,
/// <c>.fill n, value[, size]</c>, <c>.res n[,fill]</c>, <c>.include "file"</c>, <c>.assert expr, "message"</c>; comments start
/// with <c>;</c>. Expressions as in the SH-2 assembler (<c>$hex 0xhex %bin 'c' decimal</c>, symbols, operators, <c>*</c> the
/// current address) plus <c>hi(x)</c> and <c>lo(x)</c> (the halves for <c>lui</c> + a sign-extending add or load offset; <c>lo</c> is sign-extended). Pseudo-instructions:
/// <c>nop move li la b beqz bnez neg negu not subiu</c> (<c>li</c> and <c>la</c> are always two words); <c>hle n</c> is the
/// reserved SPECIAL function 01h with a code that BeamRacer's built-in BIOS answers in C# (Ps1Core Psx.Hle.cs).
/// </summary>
sealed class AsmMips
{
    sealed class AsmException(string msg) : Exception(msg);

    readonly Dictionary<string, long> _symbols = new(StringComparer.Ordinal);
    readonly Dictionary<string, long> _predefined = new(StringComparer.Ordinal);
    readonly List<string> _errors = [];
    long _pc, _origin;
    int _pass;
    byte[] _out = [];
    string _scope = "";
    string _where = "";

    /// <summary>Symbols after assembling.</summary>
    public IReadOnlyDictionary<string, long> Symbols => _symbols;

    /// <summary>Highest address written, plus one.</summary>
    public long HighWater { get; private set; }

    /// <summary>Defines a symbol before assembling (another unit's addresses).</summary>
    public void Predefine(string name, long value) => _predefined[name] = value;

    /// <summary>Assembles a file into an image covering <paramref name="origin"/>..+<paramref name="size"/>-1.</summary>
    public byte[] Assemble(string file, long origin, int size, byte fill = 0x00)
    {
        var text = File.ReadAllText(file);
        return AssembleText(text, Path.GetDirectoryName(Path.GetFullPath(file)) ?? ".", Path.GetFileName(file), origin, size, fill);
    }

    /// <summary>Assembles source text (tests).</summary>
    public byte[] AssembleText(string text, string dir, string name, long origin, int size, byte fill = 0x00)
    {
        _origin = origin;
        for (_pass = 1; _pass <= 2; _pass++)
        {
            _out = new byte[size];
            Array.Fill(_out, fill);
            _pc = origin; _scope = ""; HighWater = origin; _prevBranch = false; _loaded = -1; _prevWord = 0;
            _errors.Clear();
            if (_pass == 1) { _symbols.Clear(); foreach (var (k, v) in _predefined) _symbols[k] = v; }
            Source(text, dir, name);
        }
        if (_errors.Count > 0) throw new InvalidDataException(string.Join("\n", _errors));
        return _out;
    }

    void Source(string text, string dir, string name)
    {
        var lines = text.Replace("\r", "", StringComparison.Ordinal).Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            _where = $"{name}:{i + 1}";
            try { Line(lines[i], dir); }
            catch (AsmException e) { if (_pass == 2 || !e.Message.StartsWith("undefined", StringComparison.Ordinal)) _errors.Add($"{_where}: {e.Message}"); }
        }
    }

    static string StripComment(string s)
    {
        bool q = false;
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '"') q = !q;
            else if (!q && s[i] == '\'' && i + 2 < s.Length && s[i + 2] == '\'') i += 2;
            else if (s[i] == ';' && !q) return s[..i];
        }
        return s;
    }

    void Line(string raw, string dir)
    {
        string s = StripComment(raw).Trim();
        if (s.Length == 0) return;
        int colon = s.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && IsIdent(s[..colon]))
        {
            Define(s[..colon], _pc);
            s = s[(colon + 1)..].Trim();
            if (s.Length == 0) return;
        }
        int eq = s.IndexOf('=', StringComparison.Ordinal);
        if (eq > 0 && IsIdent(s[..eq].Trim()) && !s.StartsWith('.') && (eq + 1 >= s.Length || s[eq + 1] != '='))
        {
            Define(s[..eq].Trim(), Eval(s[(eq + 1)..]), true);
            return;
        }
        string mn, rest;
        int sp = s.IndexOfAny([' ', '\t']);
        if (sp < 0) { mn = s.ToLowerInvariant(); rest = ""; }
        else { mn = s[..sp].ToLowerInvariant(); rest = s[sp..].Trim(); }
        if (mn.StartsWith('.')) { _prevBranch = false; _loaded = -1; Directive(mn, rest, dir); return; }
        Instruction(mn, SplitOperands(rest));
    }

    static bool IsIdent(string s) => s.Length > 0 && (char.IsLetter(s[0]) || s[0] is '_' or '@') && s.Skip(1).All(c => char.IsLetterOrDigit(c) || c == '_');

    string Scoped(string name) => name.StartsWith('@') ? _scope + name : name;

    void Define(string name, long v, bool constant = false)
    {
        if (!name.StartsWith('@') && !constant) _scope = name;
        string n = Scoped(name);
        if (_pass == 1 && _symbols.ContainsKey(n) && !_predefined.ContainsKey(n)) throw new AsmException($"{n} defined twice");
        _symbols[n] = v;
    }

    void Directive(string mn, string rest, string dir)
    {
        switch (mn)
        {
            case ".org":
                {
                    long to = Eval(rest);
                    if (to < _pc) throw new AsmException($".org {to:X} is behind {_pc:X}");
                    _pc = to;
                    return;
                }
            case ".align":
                {
                    long n = Eval(rest);
                    while (_pc % n != 0) Emit8(0);
                    return;
                }
            case ".byte": foreach (var e in SplitOperands(rest)) Emit8(Eval(e)); return;
            case ".half": foreach (var e in SplitOperands(rest)) Emit16(Eval(e)); return;
            case ".word": foreach (var e in SplitOperands(rest)) Emit32(Eval(e)); return;
            case ".ascii":
            case ".asciz":
                {
                    string t = rest.Trim();
                    if (t.Length < 2 || t[0] != '"' || t[^1] != '"') throw new AsmException(mn + " needs a quoted string");
                    var body = t[1..^1];
                    for (int i = 0; i < body.Length; i++)
                    {
                        char c = body[i];
                        if (c == '\\' && i + 1 < body.Length)
                        {
                            char e = body[++i];
                            Emit8(e switch { 'n' => '\n', 'r' => '\r', 't' => '\t', '0' => 0, _ => e });
                        }
                        else Emit8(c);
                    }
                    if (mn == ".asciz") Emit8(0);
                    return;
                }
            case ".fill":
                {
                    var p = SplitOperands(rest);
                    long n = Eval(p[0]), v = Eval(p[1]), size = p.Count > 2 ? Eval(p[2]) : 4;
                    for (long i = 0; i < n; i++)
                    {
                        if (size == 1) Emit8(v);
                        else if (size == 2) Emit16(v);
                        else Emit32(v);
                    }
                    return;
                }
            case ".res":
                {
                    var p = SplitOperands(rest);
                    long n = Eval(p[0]), f = p.Count > 1 ? Eval(p[1]) : 0;
                    for (long i = 0; i < n; i++) Emit8(f);
                    return;
                }
            case ".include":
                {
                    string f = Path.Combine(dir, rest.Trim().Trim('"'));
                    string saved = _where;
                    Source(File.ReadAllText(f), Path.GetDirectoryName(f) ?? dir, Path.GetFileName(f));
                    _where = saved;
                    return;
                }
            case ".assert":
                {
                    if (_pass != 2) return;
                    var p = SplitOperands(rest);
                    if (Eval(p[0]) == 0) throw new AsmException("assert failed: " + (p.Count > 1 ? p[1].Trim('"') : p[0]));
                    return;
                }
            default: throw new AsmException("unknown directive " + mn);
        }
    }

    // ---------------------------------------------------------------- output

    void Emit8(long v)
    {
        long o = _pc - _origin;
        if (o < 0 || o >= _out.Length) throw new AsmException($"address {_pc:X} outside the image");
        _out[o] = (byte)v;
        _pc++;
        if (_pc > HighWater) HighWater = _pc;
    }

    void Emit16(long v) { Emit8(v); Emit8(v >> 8); }
    void Emit32(long v) { Emit16(v); Emit16(v >> 16); }

    // ---------------------------------------------------------------- operands

    static List<string> SplitOperands(string s)
    {
        var list = new List<string>();
        int depth = 0, start = 0;
        bool q = false;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"') q = !q;
            else if (q) continue;
            else if (c == '\'' && i + 2 < s.Length && s[i + 2] == '\'') i += 2;
            else if (c == '(') depth++;
            else if (c == ')') depth--;
            else if (c == ',' && depth == 0) { list.Add(s[start..i].Trim()); start = i + 1; }
        }
        if (s.Trim().Length > 0) list.Add(s[start..].Trim());
        return list;
    }

    static readonly string[] RegNames =
        ["zero", "at", "v0", "v1", "a0", "a1", "a2", "a3", "t0", "t1", "t2", "t3", "t4", "t5", "t6", "t7",
         "s0", "s1", "s2", "s3", "s4", "s5", "s6", "s7", "t8", "t9", "k0", "k1", "gp", "sp", "fp", "ra"];

    static int Reg(string s)
    {
        s = s.Trim().ToLowerInvariant();
        if (s.StartsWith('$')) s = s[1..];
        if (s == "s8") return 30;
        int i = Array.IndexOf(RegNames, s);
        if (i >= 0) return i;
        if (s.Length >= 1 && (s[0] == 'r' || char.IsDigit(s[0])))
        {
            string num = s[0] == 'r' ? s[1..] : s;
            if (int.TryParse(num, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 0 and <= 31) return n;
        }
        return -1;
    }

    int R(string s)
    {
        int r = Reg(s);
        if (r < 0) throw new AsmException("register expected: " + s);
        return r;
    }

    /// <summary>A memory operand <c>off(reg)</c> or <c>(reg)</c>.</summary>
    (int Base, long Off) Mem(string s)
    {
        s = s.Trim();
        int open = s.LastIndexOf('(');
        if (open < 0 || !s.EndsWith(')')) throw new AsmException("memory operand expected: " + s);
        int b = R(s[(open + 1)..^1]);
        long off = open == 0 ? 0 : Eval(s[..open]);
        return (b, off);
    }

    // ---------------------------------------------------------------- instructions

    void Word(long w) { if (_pc % 4 != 0) throw new AsmException("instruction at an unaligned address"); Emit32(w); }

    void RType(int rs, int rt, int rd, int sh, int fn) => Word((long)rs << 21 | (long)rt << 16 | (long)rd << 11 | (long)(sh & 31) << 6 | (long)fn);
    void IType(int op, int rs, int rt, long imm) => Word((long)op << 26 | (long)rs << 21 | (long)rt << 16 | (imm & 0xFFFF));

    void CheckS16(long v) { if (_pass == 1) return; if (v < -0x8000 || v > 0x7FFF) throw new AsmException($"immediate {v} out of range"); }
    void CheckU16(long v) { if (_pass == 1) return; if (v < 0 || v > 0xFFFF) throw new AsmException($"immediate {v} out of range"); }

    long Branch(string target)
    {
        long t = Eval(target);
        long d = t - (_pc + 4);
        if (d % 4 != 0) throw new AsmException("branch to an unaligned address");
        d /= 4;
        if (_pass == 2 && (d < -0x8000 || d > 0x7FFF)) throw new AsmException("branch out of range");
        return d & 0xFFFF;
    }

    static readonly Dictionary<string, int> RArith = new()
    {
        ["add"] = 0x20, ["addu"] = 0x21, ["sub"] = 0x22, ["subu"] = 0x23, ["and"] = 0x24, ["or"] = 0x25, ["xor"] = 0x26, ["nor"] = 0x27,
        ["slt"] = 0x2A, ["sltu"] = 0x2B,
    };
    static readonly Dictionary<string, int> IArith = new()
    {
        ["addi"] = 0x08, ["addiu"] = 0x09, ["slti"] = 0x0A, ["sltiu"] = 0x0B, ["andi"] = 0x0C, ["ori"] = 0x0D, ["xori"] = 0x0E,
    };
    static readonly Dictionary<string, int> Shifts = new() { ["sll"] = 0x00, ["srl"] = 0x02, ["sra"] = 0x03 };
    static readonly Dictionary<string, int> ShiftsV = new() { ["sllv"] = 0x04, ["srlv"] = 0x06, ["srav"] = 0x07 };
    static readonly Dictionary<string, int> Loads = new()
    {
        ["lb"] = 0x20, ["lh"] = 0x21, ["lwl"] = 0x22, ["lw"] = 0x23, ["lbu"] = 0x24, ["lhu"] = 0x25, ["lwr"] = 0x26,
        ["sb"] = 0x28, ["sh"] = 0x29, ["swl"] = 0x2A, ["sw"] = 0x2B, ["swr"] = 0x2E, ["lwc2"] = 0x32, ["swc2"] = 0x3A,
    };

    // the previous instruction was a branch or a jump: this one is in its delay slot
    bool _prevBranch;

    static readonly HashSet<string> BranchOps = new(StringComparer.Ordinal)
    {
        "j", "jal", "jr", "jalr", "beq", "bne", "b", "beqz", "bnez", "blez", "bgtz", "bltz", "bgez", "bltzal", "bgezal",
    };

    void Instruction(string mn, List<string> o)
    {
        bool slot = _prevBranch;
        _prevBranch = BranchOps.Contains(mn);
        if (slot && (mn == "li" || mn == "la")) throw new AsmException(mn + " is two instructions: not in a delay slot");
        if (slot && _prevBranch) throw new AsmException("a branch in a delay slot");
        long start = _pc;
        Encode(mn, o);
        if (_pass == 2)
            for (long a = start; a + 4 <= _pc; a += 4) LoadDelay((uint)(_out[a - _origin] | _out[a - _origin + 1] << 8 | _out[a - _origin + 2] << 16 | _out[a - _origin + 3] << 24));
    }

    // the register the previous word loaded (-1: none), and the word before it
    int _loaded;
    uint _prevWord;

    /// <summary>The R3000A's load delay: the word after a load (or a move from a coprocessor) does not see the loaded value, so reading that register there
    /// is an error (lwl / lwr into the same register are the exception, as are loads after an unconditional jump, whose next
    /// word does not run after them).</summary>
    void LoadDelay(uint w)
    {
        int op = (int)(w >> 26);
        if (_loaded > 0 && (Sources(w) & (1u << _loaded)) != 0 && !(op is 0x22 or 0x26))
            throw new AsmException($"r{_loaded} is read in the load delay slot of the load before it");
        uint p = _prevWord;
        bool afterJump = (p >> 26) is 2 or 3 || (p >> 26 == 0 && (p & 0x3F) is 8 or 9) || (p >> 16) == 0x1000;
        bool load = op is 0x20 or 0x21 or 0x22 or 0x23 or 0x24 or 0x25 or 0x26 || (op is 0x10 or 0x12 && ((w >> 21) & 31) is 0 or 2); // mfc / cfc too
        _loaded = load && !afterJump ? (int)((w >> 16) & 31) : -1;
        _prevWord = w;
    }

    /// <summary>The registers an instruction word reads, as a mask.</summary>
    static uint Sources(uint w)
    {
        int op = (int)(w >> 26), rs = (int)((w >> 21) & 31), rt = (int)((w >> 16) & 31);
        uint S = 1u << rs, T = 1u << rt;
        switch (op)
        {
            case 0:
                int fn = (int)(w & 0x3F);
                if (fn is 0 or 2 or 3) return T;                  // shifts by an amount
                if (fn is 0x10 or 0x12 or 0x0C or 0x0D or 0x01) return 0; // mfhi, mflo, syscall, break, hle
                if (fn is 8 or 9 or 0x11 or 0x13) return S;       // jr, jalr, mthi, mtlo
                return S | T;
            case 1: return S;
            case 2: case 3: return 0;
            case 4: case 5: return S | T;
            case 0x0F: return 0;
            case 0x10: case 0x12: return rs is 4 or 6 ? T : 0;   // mtc / ctc read rt
            case >= 0x28 and <= 0x2E: return S | T;              // stores
            default: return S;
        }
    }

    void Encode(string mn, List<string> o)
    {
        if (RArith.TryGetValue(mn, out int fn))
        {
            if (o.Count == 3 && Reg(o[2]) < 0)
            {
                // the immediate forms written with the register mnemonic: addu t0, t0, 4
                int iop = mn switch { "add" => 0x08, "addu" => 0x09, "slt" => 0x0A, "sltu" => 0x0B, "and" => 0x0C, "or" => 0x0D, "xor" => 0x0E, _ => -1 };
                if (iop < 0) throw new AsmException(mn + " needs three registers");
                Encode(mn switch { "add" => "addi", "addu" => "addiu", "slt" => "slti", "sltu" => "sltiu", "and" => "andi", "or" => "ori", _ => "xori" }, o);
                return;
            }
            Need(o, 3); RType(R(o[1]), R(o[2]), R(o[0]), 0, fn); return;
        }
        if (IArith.TryGetValue(mn, out int op))
        {
            Need(o, 3);
            long v = Eval(o[2]);
            if (op is 0x0C or 0x0D or 0x0E) CheckU16(v); else CheckS16(v);
            IType(op, R(o[1]), R(o[0]), v);
            return;
        }
        if (Shifts.TryGetValue(mn, out fn)) { Need(o, 3); RType(0, R(o[1]), R(o[0]), (int)Eval(o[2]), fn); return; }
        if (ShiftsV.TryGetValue(mn, out fn)) { Need(o, 3); RType(R(o[2]), R(o[1]), R(o[0]), 0, fn); return; }
        if (Loads.TryGetValue(mn, out op))
        {
            Need(o, 2);
            var (b, off) = Mem(o[1]);
            CheckS16(off);
            int rt = op is 0x32 or 0x3A ? (int)Eval(o[0]) : R(o[0]);
            IType(op, b, rt, off);
            return;
        }
        switch (mn)
        {
            case "nop": Word(0); return;
            case "move": Need(o, 2); RType(R(o[1]), 0, R(o[0]), 0, 0x21); return;
            case "neg": Need(o, 2); RType(0, R(o[1]), R(o[0]), 0, 0x22); return;
            case "negu": Need(o, 2); RType(0, R(o[1]), R(o[0]), 0, 0x23); return;
            case "not": Need(o, 2); RType(R(o[1]), 0, R(o[0]), 0, 0x27); return;
            case "subiu": { Need(o, 3); long v = -Eval(o[2]); CheckS16(v); IType(0x09, R(o[1]), R(o[0]), v); return; }
            case "li":
                {
                    Need(o, 2);
                    long v = Eval(o[1]) & 0xFFFFFFFF;
                    IType(0x0F, 0, R(o[0]), v >> 16);
                    IType(0x0D, R(o[0]), R(o[0]), v & 0xFFFF);
                    return;
                }
            case "la":
                {
                    Need(o, 2);
                    long v = Eval(o[1]) & 0xFFFFFFFF;
                    IType(0x0F, 0, R(o[0]), Hi(v));
                    IType(0x09, R(o[0]), R(o[0]), v & 0xFFFF);
                    return;
                }
            case "lui": { Need(o, 2); long v = Eval(o[1]); CheckU16(v); IType(0x0F, 0, R(o[0]), v); return; }
            case "mult": Need(o, 2); RType(R(o[0]), R(o[1]), 0, 0, 0x18); return;
            case "multu": Need(o, 2); RType(R(o[0]), R(o[1]), 0, 0, 0x19); return;
            case "div": Need(o, 2); RType(R(o[0]), R(o[1]), 0, 0, 0x1A); return;
            case "divu": Need(o, 2); RType(R(o[0]), R(o[1]), 0, 0, 0x1B); return;
            case "mfhi": Need(o, 1); RType(0, 0, R(o[0]), 0, 0x10); return;
            case "mthi": Need(o, 1); RType(R(o[0]), 0, 0, 0, 0x11); return;
            case "mflo": Need(o, 1); RType(0, 0, R(o[0]), 0, 0x12); return;
            case "mtlo": Need(o, 1); RType(R(o[0]), 0, 0, 0, 0x13); return;
            case "jr": Need(o, 1); RType(R(o[0]), 0, 0, 0, 0x08); return;
            case "jalr":
                if (o.Count == 1) RType(R(o[0]), 0, 31, 0, 0x09);
                else { Need(o, 2); RType(R(o[1]), 0, R(o[0]), 0, 0x09); }
                return;
            case "syscall": Word(0x0C | (o.Count > 0 ? (Eval(o[0]) & 0xFFFFF) << 6 : 0)); return;
            case "break": Word(0x0D | (o.Count > 0 ? (Eval(o[0]) & 0xFFFFF) << 6 : 0)); return;
            case "hle": Need(o, 1); Word(0x01 | (Eval(o[0]) & 0xFFFFF) << 6); return;
            case "j": case "jal":
                {
                    Need(o, 1);
                    long t = Eval(o[0]);
                    if (_pass == 2 && ((t ^ (_pc + 4)) & 0xF0000000) != 0) throw new AsmException($"{mn} to {t:X} leaves the 256 MB segment");
                    if ((t & 3) != 0) throw new AsmException(mn + " to an unaligned address");
                    Word((mn == "j" ? 2L : 3L) << 26 | ((t >> 2) & 0x3FFFFFF));
                    return;
                }
            case "beq": Need(o, 3); IType(4, R(o[0]), R(o[1]), Branch(o[2])); return;
            case "bne": Need(o, 3); IType(5, R(o[0]), R(o[1]), Branch(o[2])); return;
            case "b": Need(o, 1); IType(4, 0, 0, Branch(o[0])); return;
            case "beqz": Need(o, 2); IType(4, R(o[0]), 0, Branch(o[1])); return;
            case "bnez": Need(o, 2); IType(5, R(o[0]), 0, Branch(o[1])); return;
            case "blez": Need(o, 2); IType(6, R(o[0]), 0, Branch(o[1])); return;
            case "bgtz": Need(o, 2); IType(7, R(o[0]), 0, Branch(o[1])); return;
            case "bltz": Need(o, 2); IType(1, R(o[0]), 0, Branch(o[1])); return;
            case "bgez": Need(o, 2); IType(1, R(o[0]), 1, Branch(o[1])); return;
            case "bltzal": Need(o, 2); IType(1, R(o[0]), 16, Branch(o[1])); return;
            case "bgezal": Need(o, 2); IType(1, R(o[0]), 17, Branch(o[1])); return;
            case "mfc0": Need(o, 2); Word(0x10L << 26 | 0L << 21 | (long)R(o[0]) << 16 | (Eval(o[1]) & 31) << 11); return;
            case "mtc0": Need(o, 2); Word(0x10L << 26 | 4L << 21 | (long)R(o[0]) << 16 | (Eval(o[1]) & 31) << 11); return;
            case "rfe": Word(0x42000010); return;
            case "mfc2": Need(o, 2); Word(0x12L << 26 | 0L << 21 | (long)R(o[0]) << 16 | (Eval(o[1]) & 31) << 11); return;
            case "mtc2": Need(o, 2); Word(0x12L << 26 | 4L << 21 | (long)R(o[0]) << 16 | (Eval(o[1]) & 31) << 11); return;
            case "cfc2": Need(o, 2); Word(0x12L << 26 | 2L << 21 | (long)R(o[0]) << 16 | (Eval(o[1]) & 31) << 11); return;
            case "ctc2": Need(o, 2); Word(0x12L << 26 | 6L << 21 | (long)R(o[0]) << 16 | (Eval(o[1]) & 31) << 11); return;
        }
        throw new AsmException("unknown instruction " + mn);
    }

    static void Need(List<string> o, int n) { if (o.Count != n) throw new AsmException($"{n} operands expected"); }

    /// <summary>The upper half for <c>lui</c> when the lower half is added sign-extended.</summary>
    static long Hi(long v) => ((v + 0x8000) >> 16) & 0xFFFF;

    // ---------------------------------------------------------------- expressions

    long Eval(string s) => new ExprParser(this, s).Parse();

    sealed class ExprParser(AsmMips asm, string s)
    {
        int _i;

        public long Parse()
        {
            long v = Compare();
            Skip();
            if (_i < s.Length) throw new AsmException("bad expression: " + s);
            return v;
        }

        void Skip() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; }
        bool Take(string t) { Skip(); if (string.CompareOrdinal(s, _i, t, 0, t.Length) == 0) { _i += t.Length; return true; } return false; }

        long Compare()
        {
            long v = Or();
            if (Take("==")) return v == Or() ? 1 : 0;
            if (Take("!=")) return v != Or() ? 1 : 0;
            if (Take("<=")) return v <= Or() ? 1 : 0;
            if (Take(">=")) return v >= Or() ? 1 : 0;
            if (Take("<")) return v < Or() ? 1 : 0;
            if (Take(">")) return v > Or() ? 1 : 0;
            return v;
        }

        long Or() { long v = Xor(); while (true) { Skip(); if (_i < s.Length && s[_i] == '|') { _i++; v |= Xor(); } else return v; } }
        long Xor() { long v = And(); while (Take("^")) v ^= And(); return v; }
        long And() { long v = Shift(); while (true) { Skip(); if (_i < s.Length && s[_i] == '&') { _i++; v &= Shift(); } else return v; } }
        long Shift() { long v = Add(); while (true) { if (Take("<<")) v <<= (int)Add(); else if (Take(">>")) v >>= (int)Add(); else return v; } }
        long Add() { long v = Mul(); while (true) { if (Take("+")) v += Mul(); else if (Take("-")) v -= Mul(); else return v; } }
        long Mul()
        {
            long v = Unary();
            while (true)
            {
                if (Take("*")) v *= Unary();
                else if (Take("/")) { long d = Unary(); if (d == 0) throw new AsmException("division by zero"); v /= d; }
                else if (Take("%")) { long d = Unary(); if (d == 0) throw new AsmException("division by zero"); v %= d; }
                else return v;
            }
        }

        long Unary()
        {
            if (Take("-")) return -Unary();
            if (Take("~")) return ~Unary();
            if (Take("(")) { long v = Or(); if (!Take(")")) throw new AsmException("missing )"); return v; }
            Skip();
            if (_i >= s.Length) throw new AsmException("bad expression: " + s);
            char c = s[_i];
            if (c == '*') { _i++; return asm._pc; }
            if (c == '\'' && _i + 2 < s.Length && s[_i + 2] == '\'') { _i += 3; return s[_i - 2]; }
            if (c == '$') { _i++; return Num(16); }
            if (c == '%') { _i++; return Num(2); }
            if (c == '0' && _i + 1 < s.Length && (s[_i + 1] == 'x' || s[_i + 1] == 'X')) { _i += 2; return Num(16); }
            if (char.IsDigit(c)) return Num(10);
            int st = _i;
            while (_i < s.Length && (char.IsLetterOrDigit(s[_i]) || s[_i] is '_' or '@' or '.')) _i++;
            string name = s[st.._i];
            if (name.Length == 0) throw new AsmException("bad expression: " + s);
            if ((name == "hi" || name == "lo") && Take("("))
            {
                long v = Or();
                if (!Take(")")) throw new AsmException("missing )");
                return name == "hi" ? Hi(v & 0xFFFFFFFF) : (short)(v & 0xFFFF);
            }
            string n = asm.Scoped(name);
            if (asm._symbols.TryGetValue(n, out long sv)) return sv;
            if (asm._pass == 1) return asm._pc; // forward reference: settled in pass 2
            throw new AsmException("undefined symbol " + name);
        }

        long Num(int radix)
        {
            int st = _i;
            while (_i < s.Length && (radix == 16 ? Uri.IsHexDigit(s[_i]) : char.IsDigit(s[_i]))) _i++;
            if (_i == st) throw new AsmException("number expected: " + s);
            return Convert.ToInt64(s[st.._i], radix);
        }
    }
}
