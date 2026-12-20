using System.Globalization;


/// <summary>
/// A small two-pass SH-2 assembler for BeamRacer's built-in 32X boot programs (src/MdCore/Mars/Boot/*.s) and the SH-2 test
/// programs, so the bytes in the repository can be rebuilt from their source with this test tool alone. Encodings are those of
/// Hitachi's SH-1/SH-2 programming manual (big-endian, 16-bit instructions). Syntax: Hitachi mnemonics with lower-case
/// registers (<c>mov.l @(4,r1),r2</c>, <c>mov.l label,r3</c> for a PC-relative literal, <c>mova label,r0</c>,
/// <c>and.b #1,@(r0,gbr)</c>, <c>bt/s label</c>); <c>label:</c>, <c>@local:</c> (scoped to the previous plain label),
/// <c>NAME = expr</c>, <c>.org</c> (forward, gap filled), <c>.align n</c>, <c>.byte</c> / <c>.word</c> / <c>.long</c>,
/// <c>.ascii "text"</c>, <c>.res n[,fill]</c>, <c>.include "file"</c>, <c>.assert expr, "message"</c>; comments start with
/// <c>;</c>. Expressions: <c>$hex 0xhex %bin 'c' decimal</c>, symbols, <c>+ - * / % &amp; | ^ &lt;&lt; &gt;&gt;</c>, unary
/// <c>- ~</c>, parentheses; <c>*</c> alone is the current address.
/// </summary>
sealed class AsmSh2
{
    sealed class AsmException(string msg) : Exception(msg);

    readonly Dictionary<string, long> _symbols = new(StringComparer.Ordinal);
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
            _pc = origin; _scope = ""; HighWater = origin;
            _errors.Clear();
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
            if (s[i] == '"' || (s[i] == '\'' && i + 2 < s.Length && s[i + 2] == '\'')) { if (s[i] == '\'') { i += 2; continue; } q = !q; }
            else if (s[i] == ';' && !q) return s[..i];
        }
        return s;
    }

    void Line(string raw, string dir)
    {
        string s = StripComment(raw).Trim();
        if (s.Length == 0) return;
        // labels
        int colon = s.IndexOf(':', StringComparison.Ordinal);
        if (colon > 0 && IsIdent(s[..colon]))
        {
            Define(s[..colon], _pc);
            s = s[(colon + 1)..].Trim();
            if (s.Length == 0) return;
        }
        int eq = s.IndexOf('=', StringComparison.Ordinal);
        if (eq > 0 && IsIdent(s[..eq].Trim()) && !s.StartsWith('.'))
        {
            Define(s[..eq].Trim(), Eval(s[(eq + 1)..]));
            return;
        }
        string mn, rest;
        int sp = s.IndexOfAny([' ', '\t']);
        if (sp < 0) { mn = s.ToLowerInvariant(); rest = ""; }
        else { mn = s[..sp].ToLowerInvariant(); rest = s[sp..].Trim(); }
        if (mn.StartsWith('.')) { Directive(mn, rest, dir); return; }
        Instruction(mn, SplitOperands(rest));
    }

    static bool IsIdent(string s) => s.Length > 0 && (char.IsLetter(s[0]) || s[0] is '_' or '@') && s.Skip(1).All(c => char.IsLetterOrDigit(c) || c == '_');

    string Scoped(string name) => name.StartsWith('@') ? _scope + name : name;

    void Define(string name, long v)
    {
        if (!name.StartsWith('@')) _scope = name;
        string n = Scoped(name);
        if (_pass == 1 && _symbols.ContainsKey(n)) throw new AsmException($"{n} defined twice");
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
                    while (_pc % n != 0) Emit8(0x09 * (_pc % 2 == 1 ? 1 : 0)); // pad (a NOP's bytes 00 09 on even boundaries)
                    return;
                }
            case ".byte": foreach (var e in SplitOperands(rest)) Emit8(Eval(e)); return;
            case ".word": foreach (var e in SplitOperands(rest)) Emit16(Eval(e)); return;
            case ".long": foreach (var e in SplitOperands(rest)) Emit32(Eval(e)); return;
            case ".ascii":
                {
                    string t = rest.Trim();
                    if (t.Length < 2 || t[0] != '"' || t[^1] != '"') throw new AsmException(".ascii needs a quoted string");
                    foreach (char c in t[1..^1]) Emit8(c);
                    return;
                }
            case ".fill":
                {
                    // .fill count, value[, size]: count items of size bytes (default 4: longs)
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

    void Emit16(long v) { Emit8(v >> 8); Emit8(v); }
    void Emit32(long v) { Emit16(v >> 16); Emit16(v); }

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

    static int Reg(string s)
    {
        s = s.Trim().ToLowerInvariant();
        if (s == "sp") return 15;
        if (s.Length >= 2 && s[0] == 'r' && int.TryParse(s[1..], NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n is >= 0 and <= 15) return n;
        return -1;
    }

    static bool IsReg(string s) => Reg(s) >= 0;

    int R(string s)
    {
        int r = Reg(s);
        if (r < 0) throw new AsmException("register expected: " + s);
        return r;
    }

    /// <summary>The kinds of memory operand: @Rn, @Rn+, @-Rn, @(disp,Rn), @(R0,Rn), @(disp,GBR), @(R0,GBR), @(disp,PC).</summary>
    enum Mem { None, Ind, PostInc, PreDec, Disp, R0Index, GbrDisp, R0Gbr, PcDisp }

    (Mem Kind, int Reg, string Disp) ParseMem(string s)
    {
        s = s.Trim();
        if (!s.StartsWith('@')) return (Mem.None, -1, "");
        string b = s[1..].Trim();
        if (b.StartsWith('-')) return (Mem.PreDec, R(b[1..]), "");
        if (b.EndsWith('+')) return (Mem.PostInc, R(b[..^1]), "");
        if (b.StartsWith('(') && b.EndsWith(')'))
        {
            var p = SplitOperands(b[1..^1]);
            if (p.Count != 2) throw new AsmException("bad operand " + s);
            string x = p[0].ToLowerInvariant(), y = p[1].ToLowerInvariant();
            if (x == "r0" && y == "gbr") return (Mem.R0Gbr, -1, "");
            if (y == "gbr") return (Mem.GbrDisp, -1, p[0]);
            if (y == "pc") return (Mem.PcDisp, -1, p[0]);
            if (x == "r0" && IsReg(y)) return (Mem.R0Index, R(y), "");
            return (Mem.Disp, R(y), p[0]);
        }
        return (Mem.Ind, R(b), "");
    }

    long Imm(string s)
    {
        s = s.Trim();
        if (!s.StartsWith('#')) throw new AsmException("#immediate expected: " + s);
        return Eval(s[1..]);
    }

    int Size(string mn) => mn.EndsWith(".b", StringComparison.Ordinal) ? 1 : mn.EndsWith(".w", StringComparison.Ordinal) ? 2 : 4;

    static string SysReg(string s) => s.Trim().ToLowerInvariant();

    // ---------------------------------------------------------------- instructions

    static readonly Dictionary<string, int> Zero = new()
    {
        ["nop"] = 0x0009, ["rts"] = 0x000B, ["rte"] = 0x002B, ["sleep"] = 0x001B, ["clrt"] = 0x0008, ["sett"] = 0x0018,
        ["clrmac"] = 0x0028, ["div0u"] = 0x0019,
    };

    static readonly Dictionary<string, int> OneN = new()
    {
        ["movt"] = 0x0029, ["dt"] = 0x4010, ["shll"] = 0x4000, ["shal"] = 0x4020, ["shlr"] = 0x4001, ["shar"] = 0x4021,
        ["rotl"] = 0x4004, ["rotr"] = 0x4005, ["rotcl"] = 0x4024, ["rotcr"] = 0x4025, ["shll2"] = 0x4008, ["shlr2"] = 0x4009,
        ["shll8"] = 0x4018, ["shlr8"] = 0x4019, ["shll16"] = 0x4028, ["shlr16"] = 0x4029, ["cmp/pz"] = 0x4011, ["cmp/pl"] = 0x4015,
        ["braf"] = 0x0023, ["bsrf"] = 0x0003,
    };

    static readonly Dictionary<string, int> TwoNm = new()
    {
        ["add"] = 0x300C, ["addc"] = 0x300E, ["addv"] = 0x300F, ["sub"] = 0x3008, ["subc"] = 0x300A, ["subv"] = 0x300B,
        ["and"] = 0x2009, ["or"] = 0x200B, ["xor"] = 0x200A, ["tst"] = 0x2008, ["cmp/eq"] = 0x3000, ["cmp/hs"] = 0x3002,
        ["cmp/ge"] = 0x3003, ["cmp/hi"] = 0x3006, ["cmp/gt"] = 0x3007, ["cmp/str"] = 0x200C, ["div1"] = 0x3004,
        ["div0s"] = 0x2007, ["dmuls.l"] = 0x300D, ["dmulu.l"] = 0x3005, ["mul.l"] = 0x0007, ["muls.w"] = 0x200F, ["muls"] = 0x200F,
        ["mulu.w"] = 0x200E, ["mulu"] = 0x200E, ["neg"] = 0x600B, ["negc"] = 0x600A, ["not"] = 0x6007, ["swap.b"] = 0x6008,
        ["swap.w"] = 0x6009, ["xtrct"] = 0x200D, ["exts.b"] = 0x600E, ["exts.w"] = 0x600F, ["extu.b"] = 0x600C,
        ["extu.w"] = 0x600D,
    };

    void Op(int code) => Emit16(code);

    void Instruction(string mn, List<string> o)
    {
        if (_pc % 2 != 0) throw new AsmException("instruction at an odd address");
        if (Zero.TryGetValue(mn, out int z)) { Op(z); return; }
        if (OneN.TryGetValue(mn, out int one)) { Op(one | R(o[0]) << 8); return; }
        if (TwoNm.TryGetValue(mn, out int two) && o.Count == 2 && IsReg(o[0]) && IsReg(o[1])) { Op(two | R(o[1]) << 8 | R(o[0]) << 4); return; }
        switch (mn)
        {
            case "jmp": Op(0x402B | ParseMem(o[0]).Reg << 8); return;
            case "jsr": Op(0x400B | ParseMem(o[0]).Reg << 8); return;
            case "tas.b": Op(0x401B | ParseMem(o[0]).Reg << 8); return;
            case "mac.l": Op(0x000F | ParseMem(o[1]).Reg << 8 | ParseMem(o[0]).Reg << 4); return;
            case "mac.w": case "mac": Op(0x400F | ParseMem(o[1]).Reg << 8 | ParseMem(o[0]).Reg << 4); return;
            case "trapa": Op(0xC300 | (int)(Imm(o[0]) & 0xFF)); return;
            case "bra": Op(0xA000 | Branch(o[0], 12)); return;
            case "bsr": Op(0xB000 | Branch(o[0], 12)); return;
            case "bt": Op(0x8900 | Branch(o[0], 8)); return;
            case "bf": Op(0x8B00 | Branch(o[0], 8)); return;
            case "bt/s": case "bt.s": Op(0x8D00 | Branch(o[0], 8)); return;
            case "bf/s": case "bf.s": Op(0x8F00 | Branch(o[0], 8)); return;
            case "mova": Op(0xC700 | PcRel(o[0], 4)); return;
            case "add": Op(0x7000 | R(o[1]) << 8 | (int)(Imm(o[0]) & 0xFF)); CheckS8(Imm(o[0])); return;
            case "cmp/eq": CheckR0(o[1]); Op(0x8800 | (int)(Imm(o[0]) & 0xFF)); CheckS8(Imm(o[0])); return;
            case "and": case "or": case "xor": case "tst":
                {
                    int bas = mn switch { "and" => 0xC900, "or" => 0xCB00, "xor" => 0xCA00, _ => 0xC800 };
                    CheckR0(o[1]);
                    Op(bas | U8(Imm(o[0])));
                    return;
                }
            case "and.b": case "or.b": case "xor.b": case "tst.b":
                {
                    int bas = mn switch { "and.b" => 0xCD00, "or.b" => 0xCF00, "xor.b" => 0xCE00, _ => 0xCC00 };
                    if (ParseMem(o[1]).Kind != Mem.R0Gbr) throw new AsmException(mn + " needs @(r0,gbr)");
                    Op(bas | U8(Imm(o[0])));
                    return;
                }
            case "ldc": case "ldc.l": case "lds": case "lds.l": LdStSys(mn, o, true); return;
            case "stc": case "stc.l": case "sts": case "sts.l": LdStSys(mn, o, false); return;
            case "mov": case "mov.b": case "mov.w": case "mov.l": Mov(mn, o); return;
        }
        throw new AsmException($"unknown instruction {mn} {string.Join(",", o)}");
    }

    static void CheckS8(long v) { if (v is < -128 or > 255) throw new AsmException($"immediate {v} out of range"); }
    static int U8(long v) { if (v is < -128 or > 255) throw new AsmException($"immediate {v} out of range"); return (int)(v & 0xFF); }
    void CheckR0(string s) { if (R(s) != 0) throw new AsmException("operand must be r0"); }

    int Branch(string target, int bits)
    {
        long t = Eval(target);
        long d = t - (_pc + 4);
        if (_pass == 2 && ((d & 1) != 0 || d / 2 < -(1L << (bits - 1)) || d / 2 >= 1L << (bits - 1))) throw new AsmException($"branch to {t:X} out of range");
        return (int)(d / 2) & ((1 << bits) - 1);
    }

    /// <summary>A PC-relative operand (a label or @(disp,pc)) of <paramref name="scale"/>-byte units: the 8-bit displacement.</summary>
    int PcRel(string s, int scale)
    {
        var m = ParseMem(s);
        if (m.Kind == Mem.PcDisp) return U8(Eval(m.Disp) / scale);
        long t = Eval(s);
        long bas = scale == 4 ? (_pc + 4) & ~3L : _pc + 4;
        long d = t - bas;
        if (_pass == 2 && (d % scale != 0 || d < 0 || d / scale > 255)) throw new AsmException($"literal {s} at {t:X} out of reach ({d})");
        return (int)(d / scale) & 0xFF;
    }

    void LdStSys(string mn, List<string> o, bool load)
    {
        bool mem = mn.EndsWith(".l", StringComparison.Ordinal);
        bool control = mn.StartsWith("ldc", StringComparison.Ordinal) || mn.StartsWith("stc", StringComparison.Ordinal);
        string sys = SysReg(load ? o[1] : o[0]);
        int idx = control
            ? sys switch { "sr" => 0, "gbr" => 1, "vbr" => 2, _ => throw new AsmException("SR, GBR or VBR expected") }
            : sys switch { "mach" => 0, "macl" => 1, "pr" => 2, _ => throw new AsmException("MACH, MACL or PR expected") };
        if (load)
        {
            int m = mem ? ParseMem(o[0]).Reg : R(o[0]);
            int low = control ? (mem ? 0x07 : 0x0E) : (mem ? 0x06 : 0x0A);
            Op(0x4000 | m << 8 | idx << 4 | low);
        }
        else
        {
            int n = mem ? ParseMem(o[1]).Reg : R(o[1]);
            if (mem) Op(0x4000 | n << 8 | idx << 4 | (control ? 0x03 : 0x02));
            else Op(0x0000 | n << 8 | idx << 4 | (control ? 0x02 : 0x0A));
        }
    }

    void Mov(string mn, List<string> o)
    {
        if (o.Count != 2) throw new AsmException("two operands expected");
        int sz = Size(mn), s2 = sz == 1 ? 0 : sz == 2 ? 1 : 2;
        string a = o[0], b = o[1];
        if (mn == "mov")
        {
            if (a.StartsWith('#')) { long v = Imm(a); CheckS8(v); Op(0xE000 | R(b) << 8 | (int)(v & 0xFF)); return; }
            Op(0x6003 | R(b) << 8 | R(a) << 4);
            return;
        }
        var ma = ParseMem(a);
        var mb = ParseMem(b);
        if (IsReg(a) && mb.Kind != Mem.None)
        {
            int m = R(a);
            switch (mb.Kind)
            {
                case Mem.Ind: Op(0x2000 | mb.Reg << 8 | m << 4 | s2); return;
                case Mem.PreDec: Op(0x2004 | mb.Reg << 8 | m << 4 | s2); return;
                case Mem.R0Index: Op(0x0004 | mb.Reg << 8 | m << 4 | s2); return;
                case Mem.GbrDisp: CheckR0(a); Op(0xC000 | s2 << 8 | Disp(mb.Disp, sz, 255)); return;
                case Mem.Disp:
                    if (sz == 4) { Op(0x1000 | mb.Reg << 8 | m << 4 | Disp(mb.Disp, 4, 15)); return; }
                    CheckR0(a);
                    Op((sz == 1 ? 0x8000 : 0x8100) | mb.Reg << 4 | Disp(mb.Disp, sz, 15));
                    return;
            }
        }
        if (ma.Kind != Mem.None && IsReg(b))
        {
            int n = R(b);
            switch (ma.Kind)
            {
                case Mem.Ind: Op(0x6000 | n << 8 | ma.Reg << 4 | s2); return;
                case Mem.PostInc: Op(0x6004 | n << 8 | ma.Reg << 4 | s2); return;
                case Mem.R0Index: Op(0x000C | n << 8 | ma.Reg << 4 | s2); return;
                case Mem.GbrDisp: CheckR0(b); Op(0xC400 | s2 << 8 | Disp(ma.Disp, sz, 255)); return;
                case Mem.PcDisp:
                    if (sz == 1) throw new AsmException("mov.b has no PC-relative form");
                    Op((sz == 2 ? 0x9000 : 0xD000) | n << 8 | PcRel(a, sz));
                    return;
                case Mem.Disp:
                    if (sz == 4) { Op(0x5000 | n << 8 | ma.Reg << 4 | Disp(ma.Disp, 4, 15)); return; }
                    CheckR0(b);
                    Op((sz == 1 ? 0x8400 : 0x8500) | ma.Reg << 4 | Disp(ma.Disp, sz, 15));
                    return;
            }
        }
        if (ma.Kind == Mem.None && !IsReg(a) && IsReg(b))
        {
            // a label: a PC-relative literal
            if (sz == 1) throw new AsmException("mov.b has no PC-relative form");
            Op((sz == 2 ? 0x9000 : 0xD000) | R(b) << 8 | PcRel(a, sz));
            return;
        }
        throw new AsmException($"unsupported operands {a},{b}");
    }

    int Disp(string expr, int scale, int max)
    {
        long d = Eval(expr);
        if (d % scale != 0 || d < 0 || d / scale > max) throw new AsmException($"displacement {d} out of range");
        return (int)(d / scale);
    }

    // ---------------------------------------------------------------- expressions

    long Eval(string s)
    {
        var p = new ExprParser(this, s);
        long v = p.Parse();
        return v;
    }

    sealed class ExprParser(AsmSh2 asm, string s)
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
            string n = asm.Scoped(name);
            if (asm._symbols.TryGetValue(n, out long sv)) return sv;
            if (asm._pass == 1) return asm._pc; // forward reference: settled in pass 2
            throw new AsmException("undefined symbol " + name);
        }

        long Num(int radix)
        {
            int st = _i;
            while (_i < s.Length && Uri.IsHexDigit(s[_i])) _i++;
            if (_i == st) throw new AsmException("number expected: " + s);
            return Convert.ToInt64(s[st.._i], radix);
        }
    }
}
