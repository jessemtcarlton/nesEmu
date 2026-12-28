using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// A small two-pass 6502 assembler for the built-in FDS BIOS (src/NesCore/Fds/Bios/*.s), so the binary in the repository can be
/// rebuilt from its source with nothing but this test tool. Syntax is a ca65-like subset:
/// <c>label:</c>, <c>@local:</c> (scoped to the previous plain label), <c>NAME = expr</c>, <c>.org</c> (forward only, gap filled),
/// <c>.byte</c> / <c>.word</c> / <c>.res n[,fill]</c>, <c>.include "file"</c>, <c>.assert expr, "message"</c>; <c>a:</c> forces
/// absolute addressing; expressions take <c>$hex %bin 'c' decimal</c>, <c>+ - * / &amp; | ^ &lt;&lt; &gt;&gt;</c>, unary
/// <c>&lt; &gt; - ~</c> and parentheses; <c>*</c> alone is the current address.
/// <para>With <c>huc6280: true</c> it assembles for the PC Engine's HuC6280 (the built-in System Card, src/PceCore/SystemCard): the
/// 65C02 additions (<c>(zp)</c>, <c>stz</c>, <c>bra</c>, <c>phx</c>, <c>trb</c> / <c>tsb</c>, <c>jmp (abs,x)</c>, <c>inc a</c>...), the
/// Rockwell <c>rmbN</c> / <c>smbN zp</c> and <c>bbrN</c> / <c>bbsN zp, label</c>, and the HuC6280's own <c>tam</c> / <c>tma #n</c>,
/// <c>st0</c> / <c>st1</c> / <c>st2 #n</c>, <c>tst #n, addr[, x]</c>, <c>tii</c> / <c>tdd</c> / <c>tin</c> / <c>tia</c> / <c>tai src, dst, len</c>,
/// <c>bsr</c>, <c>sax</c> / <c>say</c> / <c>sxy</c>, <c>cla</c> / <c>clx</c> / <c>cly</c>, <c>csl</c> / <c>csh</c>, <c>set</c>. Zero page is
/// logical 2000h-20FFh: an operand there (or below 100h) takes the zero-page form.</para>
/// </summary>
sealed partial class Asm6502(bool huc6280 = false)
{
    sealed class AsmException(string msg) : Exception(msg);

    readonly Dictionary<string, int> _symbols = new(StringComparer.Ordinal);
    readonly List<string> _errors = new();
    int _pc, _origin, _pass;
    byte[] _out = [];
    string _scope = "";
    string _where = "";
    readonly Dictionary<string, bool> _zpDecision = new();

    /// <summary>Symbols after assembling (labels and constants).</summary>
    public IReadOnlyDictionary<string, int> Symbols => _symbols;

    /// <summary>Assembles <paramref name="file"/> into an image covering <paramref name="origin"/>..+<paramref name="size"/>-1.</summary>
    public byte[] Assemble(string file, int origin, int size, byte fill = 0xFF)
    {
        _origin = origin;
        for (_pass = 1; _pass <= 2; _pass++)
        {
            _out = new byte[size];
            Array.Fill(_out, fill);
            _pc = origin; _scope = "";
            _errors.Clear();
            Source(file);
        }
        if (_errors.Count > 0) throw new InvalidDataException(string.Join("\n", _errors));
        return _out;
    }

    void Source(string file)
    {
        var lines = File.ReadAllLines(file);
        for (int i = 0; i < lines.Length; i++)
        {
            _where = $"{Path.GetFileName(file)}:{i + 1}";
            try { Line(lines[i], Path.GetDirectoryName(file)!); }
            catch (AsmException e) { _errors.Add($"{_where}: {e.Message}"); }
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
        // labels (possibly several) at the start of the line
        while (true)
        {
            var m = LabelRx().Match(s);
            if (!m.Success) break;
            Define(m.Groups[1].Value, _pc, true);
            s = s[m.Length..].Trim();
        }
        if (s.Length == 0) return;
        var c = ConstRx().Match(s);
        if (c.Success) { Define(c.Groups[1].Value, Eval(c.Groups[2].Value, true), false); return; }
        int sp = s.IndexOfAny([' ', '\t']);
        string op = (sp < 0 ? s : s[..sp]).ToLowerInvariant(), arg = sp < 0 ? "" : s[sp..].Trim();
        if (op[0] == '.') { Directive(op, arg, dir); return; }
        Instruction(op, arg);
    }

    void Define(string name, int value, bool label)
    {
        if (name.StartsWith('@')) name = _scope + name;
        else if (label) _scope = name;
        if (_pass == 1 && _symbols.ContainsKey(name)) throw new AsmException($"'{name}' defined twice");
        _symbols[name] = value;
    }

    /// <summary>Highest address written below $FFFA (the vectors), plus one: where the free space starts.</summary>
    public int HighWater { get; private set; }

    void Emit(int b)
    {
        int at = _pc - _origin;
        if (_pc < 0xFFFA && _pc + 1 > HighWater) HighWater = _pc + 1;
        if (at < 0 || at >= _out.Length) throw new AsmException($"address ${_pc:X4} is outside the image");
        _out[at] = (byte)b; _pc++;
    }

    void Directive(string op, string arg, string dir)
    {
        switch (op)
        {
            case ".org":
                {
                    int to = Eval(arg, true);
                    if (to < _pc) throw new AsmException($".org ${to:X4} is below the current address ${_pc:X4} (code overlaps)");
                    _pc = to;
                    break;
                }
            case ".byte":
                foreach (var part in SplitArgs(arg))
                {
                    if (part.StartsWith('"')) foreach (char ch in part[1..^1]) Emit(ch);
                    else Emit(Byte(Eval(part, false)));
                }
                break;
            case ".word":
                foreach (var part in SplitArgs(arg)) { int v = Eval(part, false); Emit(v & 0xFF); Emit((v >> 8) & 0xFF); }
                break;
            case ".res":
                {
                    var p = SplitArgs(arg);
                    int n = Eval(p[0], true), f = p.Count > 1 ? Eval(p[1], true) : 0;
                    for (int i = 0; i < n; i++) Emit(f);
                    break;
                }
            case ".include":
                {
                    string saved = _where;
                    Source(Path.Combine(dir, arg.Trim('"')));
                    _where = saved;
                    break;
                }
            case ".assert":
                {
                    var p = SplitArgs(arg);
                    if (_pass == 2 && Eval(p[0], true) == 0) throw new AsmException("assert failed: " + (p.Count > 1 ? p[1].Trim('"') : p[0]));
                    break;
                }
            default: throw new AsmException("unknown directive " + op);
        }
    }

    int Byte(int v)
    {
        if (_pass == 2 && (v < -128 || v > 255)) throw new AsmException($"value {v} does not fit a byte");
        return v & 0xFF;
    }

    static List<string> SplitArgs(string s)
    {
        var r = new List<string>(); int depth = 0, start = 0; bool q = false;
        for (int i = 0; i < s.Length; i++)
        {
            char ch = s[i];
            if (ch == '"') q = !q;
            else if (q) continue;
            else if (ch == '\'' && i + 2 < s.Length && s[i + 2] == '\'') i += 2;
            else if (ch == '(') depth++;
            else if (ch == ')') depth--;
            else if (ch == ',' && depth == 0) { r.Add(s[start..i].Trim()); start = i + 1; }
        }
        r.Add(s[start..].Trim());
        return r;
    }

    // ---------------------------------------------------------------- instructions

    enum Mode { Imp, Acc, Imm, Zp, ZpX, ZpY, Abs, AbsX, AbsY, Ind, IndX, IndY, Rel }

    static readonly Dictionary<string, Dictionary<Mode, byte>> Ops = BuildOps();
    static readonly Dictionary<string, Dictionary<Mode, byte>> HuOps = BuildHuOps();

    Dictionary<string, Dictionary<Mode, byte>> OpTable => huc6280 ? HuOps : Ops;

    /// <summary>The HuC6280's table: the 6502's plus the 65C02's, the Rockwell bit instructions and its own.</summary>
    static Dictionary<string, Dictionary<Mode, byte>> BuildHuOps()
    {
        var t = BuildOps();
        void A(string n, Mode m, byte o) { if (!t.TryGetValue(n, out var d)) t[n] = d = new(); d[m] = o; }
        foreach (var (n, b) in new[] { ("ora", 0x00), ("and", 0x20), ("eor", 0x40), ("adc", 0x60), ("sta", 0x80), ("lda", 0xA0), ("cmp", 0xC0), ("sbc", 0xE0) })
            A(n, Mode.Ind, (byte)(b + 0x12));
        A("bit", Mode.Imm, 0x89); A("bit", Mode.ZpX, 0x34); A("bit", Mode.AbsX, 0x3C);
        A("stz", Mode.Zp, 0x64); A("stz", Mode.ZpX, 0x74); A("stz", Mode.Abs, 0x9C); A("stz", Mode.AbsX, 0x9E);
        A("trb", Mode.Zp, 0x14); A("trb", Mode.Abs, 0x1C); A("tsb", Mode.Zp, 0x04); A("tsb", Mode.Abs, 0x0C);
        A("inc", Mode.Acc, 0x1A); A("dec", Mode.Acc, 0x3A);
        A("bra", Mode.Rel, 0x80); A("bsr", Mode.Rel, 0x44);
        foreach (var (n, o) in new[] { ("phx", 0xDA), ("plx", 0xFA), ("phy", 0x5A), ("ply", 0x7A), ("cla", 0x62), ("clx", 0x82), ("cly", 0xC2),
            ("sax", 0x22), ("say", 0x42), ("sxy", 0x02), ("csl", 0x54), ("csh", 0xD4), ("set", 0xF4) })
            A(n, Mode.Imp, (byte)o);
        // zero-page-only immediate forms
        A("tam", Mode.Imm, 0x53); A("tma", Mode.Imm, 0x43); A("st0", Mode.Imm, 0x03); A("st1", Mode.Imm, 0x13); A("st2", Mode.Imm, 0x23);
        return t;
    }

    /// <summary>The HuC6280's instructions with operand forms of their own; true when <paramref name="op"/> was one.</summary>
    bool HuSpecial(string op, string arg)
    {
        if (op.Length == 4 && op[3] is >= '0' and <= '7' && op[..3] is "rmb" or "smb" or "bbr" or "bbs")
        {
            int bit = op[3] - '0';
            var p = SplitArgs(arg);
            int zp = Zp(Eval(p[0], false));
            switch (op[..3])
            {
                case "rmb": Emit(bit << 4 | 0x07); Emit(zp); return true;
                case "smb": Emit(bit << 4 | 0x87); Emit(zp); return true;
            }
            if (p.Count != 2) throw new AsmException(op + " takes a zero-page address and a label");
            int target = Eval(p[1], false), d = target - (_pc + 3);
            if (_pass == 2 && (d < -128 || d > 127)) throw new AsmException($"branch out of range ({d})");
            Emit((op[2] == 'r' ? 0x0F : 0x8F) | bit << 4); Emit(zp); Emit(d & 0xFF);
            return true;
        }
        if (op is "tii" or "tdd" or "tin" or "tia" or "tai")
        {
            var p = SplitArgs(arg);
            if (p.Count != 3) throw new AsmException(op + " takes a source, a destination and a length");
            Emit(op switch { "tii" => 0x73, "tdd" => 0xC3, "tin" => 0xD3, "tia" => 0xE3, _ => 0xF3 });
            foreach (var e in p) { int v = Eval(e, false); Emit(v & 0xFF); Emit((v >> 8) & 0xFF); }
            return true;
        }
        if (op == "tst")
        {
            var p = SplitArgs(arg);
            if (p.Count is < 2 or > 3 || !p[0].StartsWith('#')) throw new AsmException("tst takes #value, address[, x]");
            int imm = Byte(Eval(p[0][1..], false));
            bool x = p.Count == 3 && p[2] is "x" or "X";
            string key = _where + "#tst";
            if (_pass == 1) _zpDecision[key] = TryEval(p[1]) is { } k && IsZp(k);
            int a = Eval(p[1], false);
            bool z = _zpDecision[key];
            Emit(z ? (x ? 0xA3 : 0x83) : (x ? 0xB3 : 0x93)); Emit(imm);
            Emit(z ? a & 0xFF : a & 0xFF);
            if (!z) Emit((a >> 8) & 0xFF);
            return true;
        }
        if (op == "jmp" && Regex.IsMatch(arg, @"^\((.*),\s*[xX]\)$"))
        {
            int v = Eval(Regex.Match(arg, @"^\((.*),\s*[xX]\)$").Groups[1].Value, false);
            Emit(0x7C); Emit(v & 0xFF); Emit((v >> 8) & 0xFF);
            return true;
        }
        return false;
    }

    /// <summary>A zero-page operand: below 100h, or (HuC6280) in the zero page at logical 2000h-20FFh.</summary>
    // the HuC6280's zero page is logical 2000h-20FFh: there an address below 100h is the I/O page's (the VDC at 0000h), never the zero page
    bool IsZp(int v) => huc6280 ? (v & 0xFF00) == 0x2000 : v is >= 0 and < 0x100;

    int Zp(int v)
    {
        if (_pass == 2 && !IsZp(v)) throw new AsmException($"${v:X4} is not in the zero page");
        return v & 0xFF;
    }

    static Dictionary<string, Dictionary<Mode, byte>> BuildOps()
    {
        var t = new Dictionary<string, Dictionary<Mode, byte>>();
        void A(string n, Mode m, byte o) { if (!t.TryGetValue(n, out var d)) t[n] = d = new(); d[m] = o; }
        // the eight ALU groups: imm, zp, zp x, abs, abs x, abs y, (zp x), (zp) y
        foreach (var (n, b) in new[] { ("ora", 0x00), ("and", 0x20), ("eor", 0x40), ("adc", 0x60), ("sta", 0x80), ("lda", 0xA0), ("cmp", 0xC0), ("sbc", 0xE0) })
        {
            if (n != "sta") A(n, Mode.Imm, (byte)(b + 0x09));
            A(n, Mode.Zp, (byte)(b + 0x05)); A(n, Mode.ZpX, (byte)(b + 0x15)); A(n, Mode.Abs, (byte)(b + 0x0D));
            A(n, Mode.AbsX, (byte)(b + 0x1D)); A(n, Mode.AbsY, (byte)(b + 0x19)); A(n, Mode.IndX, (byte)(b + 0x01)); A(n, Mode.IndY, (byte)(b + 0x11));
        }
        foreach (var (n, b) in new[] { ("asl", 0x00), ("rol", 0x20), ("lsr", 0x40), ("ror", 0x60) })
        {
            A(n, Mode.Acc, (byte)(b + 0x0A)); A(n, Mode.Zp, (byte)(b + 0x06)); A(n, Mode.ZpX, (byte)(b + 0x16));
            A(n, Mode.Abs, (byte)(b + 0x0E)); A(n, Mode.AbsX, (byte)(b + 0x1E));
        }
        foreach (var (n, b) in new[] { ("dec", 0xC0), ("inc", 0xE0) })
        { A(n, Mode.Zp, (byte)(b + 0x06)); A(n, Mode.ZpX, (byte)(b + 0x16)); A(n, Mode.Abs, (byte)(b + 0x0E)); A(n, Mode.AbsX, (byte)(b + 0x1E)); }
        A("ldx", Mode.Imm, 0xA2); A("ldx", Mode.Zp, 0xA6); A("ldx", Mode.ZpY, 0xB6); A("ldx", Mode.Abs, 0xAE); A("ldx", Mode.AbsY, 0xBE);
        A("ldy", Mode.Imm, 0xA0); A("ldy", Mode.Zp, 0xA4); A("ldy", Mode.ZpX, 0xB4); A("ldy", Mode.Abs, 0xAC); A("ldy", Mode.AbsX, 0xBC);
        A("stx", Mode.Zp, 0x86); A("stx", Mode.ZpY, 0x96); A("stx", Mode.Abs, 0x8E);
        A("sty", Mode.Zp, 0x84); A("sty", Mode.ZpX, 0x94); A("sty", Mode.Abs, 0x8C);
        A("cpx", Mode.Imm, 0xE0); A("cpx", Mode.Zp, 0xE4); A("cpx", Mode.Abs, 0xEC);
        A("cpy", Mode.Imm, 0xC0); A("cpy", Mode.Zp, 0xC4); A("cpy", Mode.Abs, 0xCC);
        A("bit", Mode.Zp, 0x24); A("bit", Mode.Abs, 0x2C);
        A("jmp", Mode.Abs, 0x4C); A("jmp", Mode.Ind, 0x6C); A("jsr", Mode.Abs, 0x20);
        foreach (var (n, o) in new[] { ("bpl", 0x10), ("bmi", 0x30), ("bvc", 0x50), ("bvs", 0x70), ("bcc", 0x90), ("bcs", 0xB0), ("bne", 0xD0), ("beq", 0xF0) })
            A(n, Mode.Rel, (byte)o);
        foreach (var (n, o) in new[] { ("brk", 0x00), ("php", 0x08), ("clc", 0x18), ("plp", 0x28), ("sec", 0x38), ("rti", 0x40), ("pha", 0x48),
            ("cli", 0x58), ("rts", 0x60), ("pla", 0x68), ("sei", 0x78), ("dey", 0x88), ("txa", 0x8A), ("tya", 0x98), ("txs", 0x9A),
            ("tay", 0xA8), ("tax", 0xAA), ("clv", 0xB8), ("tsx", 0xBA), ("iny", 0xC8), ("dex", 0xCA), ("cld", 0xD8), ("inx", 0xE8),
            ("nop", 0xEA), ("sed", 0xF8) })
            A(n, Mode.Imp, (byte)o);
        return t;
    }

    void Instruction(string op, string arg)
    {
        if (huc6280 && HuSpecial(op, arg)) return;
        if (!OpTable.TryGetValue(op, out var modes)) throw new AsmException("unknown instruction " + op);
        string key = _where;
        if (arg.Length == 0 || arg.Equals("a", StringComparison.OrdinalIgnoreCase))
        {
            if (modes.TryGetValue(Mode.Imp, out var o1)) { Emit(o1); return; }
            if (modes.TryGetValue(Mode.Acc, out var o2)) { Emit(o2); return; }
            throw new AsmException(op + " needs an operand");
        }
        if (modes.TryGetValue(Mode.Rel, out var rel))
        {
            int target = Eval(arg, false), d = target - (_pc + 2);
            if (_pass == 2 && (d < -128 || d > 127)) throw new AsmException($"branch out of range ({d})");
            Emit(rel); Emit(d & 0xFF); return;
        }
        if (arg.StartsWith('#'))
        {
            if (!modes.TryGetValue(Mode.Imm, out var oi)) throw new AsmException(op + " has no immediate mode");
            Emit(oi); Emit(Byte(Eval(arg[1..], false))); return;
        }
        var mx = Regex.Match(arg, @"^\((.*),\s*[xX]\)$");
        if (mx.Success) { Emit(Need(modes, Mode.IndX, op)); Emit(Zp(Eval(mx.Groups[1].Value, false))); return; }
        var my = Regex.Match(arg, @"^\((.*)\),\s*[yY]$");
        if (my.Success) { Emit(Need(modes, Mode.IndY, op)); Emit(Zp(Eval(my.Groups[1].Value, false))); return; }
        if (huc6280 && op != "jmp" && arg.StartsWith('(') && arg.EndsWith(')') && modes.TryGetValue(Mode.Ind, out var ind))
        {
            Emit(ind); Emit(Zp(Eval(arg[1..^1], false))); return;
        }
        if (op == "jmp" && arg.StartsWith('(') && arg.EndsWith(')'))
        {
            int v = Eval(arg[1..^1], false);
            if (_pass == 2 && !huc6280 && (v & 0xFF) == 0xFF) throw new AsmException("JMP ($xxFF) wraps within the page");
            Emit(0x6C); Emit(v & 0xFF); Emit((v >> 8) & 0xFF); return;
        }
        Mode zp = Mode.Zp, ab = Mode.Abs;
        string e = arg;
        var ix = Regex.Match(arg, @"^(.*),\s*([xXyY])$");
        if (ix.Success)
        {
            e = ix.Groups[1].Value.Trim();
            bool x = ix.Groups[2].Value is "x" or "X";
            zp = x ? Mode.ZpX : Mode.ZpY; ab = x ? Mode.AbsX : Mode.AbsY;
        }
        bool forceAbs = e.StartsWith("a:", StringComparison.Ordinal);
        if (forceAbs) e = e[2..];
        if (_pass == 1)
        {
            int? known = TryEval(e);
            _zpDecision[key] = !forceAbs && known is { } kv && IsZp(kv) && modes.ContainsKey(zp);
        }
        int val = Eval(e, false);
        if (_zpDecision[key] && modes.TryGetValue(zp, out var oz)) { Emit(oz); Emit(val & 0xFF); }
        else { Emit(Need(modes, ab, op)); Emit(val & 0xFF); Emit((val >> 8) & 0xFF); }
    }

    static byte Need(Dictionary<Mode, byte> modes, Mode m, string op) =>
        modes.TryGetValue(m, out var o) ? o : throw new AsmException($"{op} has no {m} mode");

    // ---------------------------------------------------------------- expressions

    int? TryEval(string s)
    {
        try { return new Expr(this, s, true).Parse(); } catch (AsmException) { return null; }
    }

    /// <summary>Evaluates an expression; unknown symbols are an error in pass 2 (or always, when <paramref name="mustKnow"/>).</summary>
    int Eval(string s, bool mustKnow) => new Expr(this, s, mustKnow || _pass == 2).Parse();

    sealed class Expr(Asm6502 asm, string s, bool strict)
    {
        int _i;
        public int Parse()
        {
            int v = Or();
            Skip();
            if (_i != s.Length) throw new AsmException($"cannot read '{s}'");
            return v;
        }
        void Skip() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; }
        bool Take(string t) { Skip(); if (string.CompareOrdinal(s, _i, t, 0, t.Length) == 0) { _i += t.Length; return true; } return false; }
        int Or() { int v = Xor(); while (true) { if (Take("|")) v |= Xor(); else return v; } }
        int Xor() { int v = And(); while (true) { if (Take("^")) v ^= And(); else return v; } }
        int And() { int v = Shift(); while (true) { if (Take("&")) v &= Shift(); else return v; } }
        int Shift() { int v = Sum(); while (true) { if (Take("<<")) v <<= Sum(); else if (Take(">>")) v >>= Sum(); else return v; } }
        int Sum() { int v = Prod(); while (true) { if (Take("+")) v += Prod(); else if (Take("-")) v -= Prod(); else return v; } }
        int Prod()
        {
            int v = Unary();
            while (true)
            {
                if (Take("*")) v *= Unary();
                else if (Take("/")) { int d = Unary(); v = d == 0 ? 0 : v / d; }
                else return v;
            }
        }
        int Unary()
        {
            Skip();
            if (Take("<")) return Unary() & 0xFF;
            if (Take(">")) return (Unary() >> 8) & 0xFF;
            if (Take("-")) return -Unary();
            if (Take("~")) return ~Unary();
            if (Take("(")) { int v = Or(); if (!Take(")")) throw new AsmException("missing )"); return v; }
            return Atom();
        }
        int Atom()
        {
            Skip();
            if (_i >= s.Length) throw new AsmException($"cannot read '{s}'");
            char c = s[_i];
            if (c == '*') { _i++; return asm._pc; }
            if (c == '$') { int st = ++_i; while (_i < s.Length && Uri.IsHexDigit(s[_i])) _i++; return int.Parse(s[st.._i], NumberStyles.HexNumber, CultureInfo.InvariantCulture); }
            if (c == '%') { int st = ++_i; while (_i < s.Length && s[_i] is '0' or '1') _i++; return Convert.ToInt32(s[st.._i], 2); }
            if (c == '\'' && _i + 2 < s.Length && s[_i + 2] == '\'') { _i += 3; return s[_i - 2]; }
            if (char.IsDigit(c)) { int st = _i; while (_i < s.Length && char.IsDigit(s[_i])) _i++; return int.Parse(s[st.._i], CultureInfo.InvariantCulture); }
            if (char.IsLetter(c) || c == '_' || c == '@')
            {
                int st = _i++;
                while (_i < s.Length && (char.IsLetterOrDigit(s[_i]) || s[_i] == '_')) _i++;
                string name = s[st.._i];
                if (name.StartsWith('@')) name = asm._scope + name;
                if (asm._symbols.TryGetValue(name, out int v)) return v;
                if (strict) throw new AsmException($"unknown symbol '{name}'");
                return 0x1234;   // pass 1 forward reference: any non-zero-page value
            }
            throw new AsmException($"cannot read '{s}'");
        }
    }

    [GeneratedRegex(@"^(@?[A-Za-z_][A-Za-z0-9_]*):")]
    private static partial Regex LabelRx();
    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.+)$")]
    private static partial Regex ConstRx();
}
