using System.Globalization;
using System.Text.RegularExpressions;

/// <summary>
/// A small two-pass SM83 (Game Boy CPU) assembler for the built-in Game Boy boot programs (src/GbCore/Boot/*.s), so the bytes in
/// the repository can be rebuilt from their source with nothing but this test tool. Encodings are those of the gb-opcodes table
/// (gbdev.io/gb-opcodes) and Pan Docs' instruction set. Syntax: RGBDS-style mnemonics and operands (<c>ld a, [hl+]</c>,
/// <c>ldh [$40], a</c>, <c>jr nz, label</c>, <c>ld hl, sp+4</c>) with the directives of <see cref="Asm6502"/>:
/// <c>label:</c>, <c>@local:</c> (scoped to the previous plain label), <c>NAME = expr</c>, <c>.org</c> (forward only, gap filled),
/// <c>.byte</c> / <c>.word</c> / <c>.res n[,fill]</c>, <c>.include "file"</c>, <c>.assert expr, "message"</c>; expressions take
/// <c>$hex %bin 'c' decimal</c>, <c>+ - * / % &amp; | ^ &lt;&lt; &gt;&gt; == !=</c>, unary <c>&lt; &gt; - ~</c> and parentheses; <c>*</c>
/// alone is the current address.
/// </summary>
sealed partial class AsmSm83
{
    sealed class AsmException(string msg) : Exception(msg);

    readonly Dictionary<string, int> _symbols = new(StringComparer.Ordinal);
    readonly List<string> _errors = new();
    int _pc, _origin, _pass;
    byte[] _out = [];
    string _scope = "";
    string _where = "";

    /// <summary>Constants set before assembling: a <c>NAME = expr</c> line for one of these keeps this value (used to tune the
    /// boot programs' delays without editing the sources).</summary>
    public Dictionary<string, int> Presets { get; } = new(StringComparer.Ordinal);

    /// <summary>Symbols after assembling (labels and constants).</summary>
    public IReadOnlyDictionary<string, int> Symbols => _symbols;

    /// <summary>Highest address written, plus one.</summary>
    public int HighWater { get; private set; }

    /// <summary>Assembles <paramref name="file"/> into an image covering <paramref name="origin"/>..+<paramref name="size"/>-1.</summary>
    public byte[] Assemble(string file, int origin, int size, byte fill = 0x00)
    {
        _origin = origin;
        for (_pass = 1; _pass <= 2; _pass++)
        {
            _out = new byte[size];
            Array.Fill(_out, fill);
            _pc = origin; _scope = ""; HighWater = origin;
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
            if (s[i] == '\'' && !q && i + 2 < s.Length && s[i + 2] == '\'') { i += 2; continue; }
            if (s[i] == '"') q = !q;
            else if (s[i] == ';' && !q) return s[..i];
        }
        return s;
    }

    void Line(string raw, string dir)
    {
        string s = StripComment(raw).Trim();
        while (true)
        {
            var m = LabelRx().Match(s);
            if (!m.Success) break;
            Define(m.Groups[1].Value, _pc, true);
            s = s[m.Length..].Trim();
        }
        if (s.Length == 0) return;
        var c = ConstRx().Match(s);
        if (c.Success)
        {
            string name = c.Groups[1].Value;
            Define(name, Presets.TryGetValue(name, out int pre) ? pre : Eval(c.Groups[2].Value, true), false);
            return;
        }
        int sp = s.IndexOfAny([' ', '\t']);
        string op = (sp < 0 ? s : s[..sp]).ToLowerInvariant(), arg = sp < 0 ? "" : s[sp..].Trim();
        if (op[0] == '.') { Directive(op, arg, dir); return; }
        Instruction(op, arg.Length == 0 ? [] : SplitArgs(arg));
    }

    void Define(string name, int value, bool label)
    {
        if (name.StartsWith('@')) name = _scope + name;
        else if (label) _scope = name;
        if (_pass == 1 && _symbols.ContainsKey(name)) throw new AsmException($"'{name}' defined twice");
        _symbols[name] = value;
    }

    void Emit(int b)
    {
        int at = _pc - _origin;
        if (at < 0 || at >= _out.Length) throw new AsmException($"address ${_pc:X4} is outside the image");
        _out[at] = (byte)b; _pc++;
        if (_pc > HighWater) HighWater = _pc;
    }

    void Emit16(int v) { Emit(v & 0xFF); Emit((v >> 8) & 0xFF); }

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
                foreach (var part in SplitArgs(arg)) Emit16(Eval(part, false));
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

    int Word(int v)
    {
        if (_pass == 2 && (v < -32768 || v > 0xFFFF)) throw new AsmException($"value {v} does not fit a word");
        return v & 0xFFFF;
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
            else if (ch is '(' or '[') depth++;
            else if (ch is ')' or ']') depth--;
            else if (ch == ',' && depth == 0) { r.Add(s[start..i].Trim()); start = i + 1; }
        }
        r.Add(s[start..].Trim());
        return r;
    }

    // ---------------------------------------------------------------- operands

    static readonly string[] R8 = ["b", "c", "d", "e", "h", "l", "[hl]", "a"];
    static readonly string[] R16 = ["bc", "de", "hl", "sp"];
    static readonly string[] R16Stack = ["bc", "de", "hl", "af"];
    static readonly string[] Cond = ["nz", "z", "nc", "c"];
    static readonly string[] Alu = ["add", "adc", "sub", "sbc", "and", "xor", "or", "cp"];
    static readonly string[] Shift = ["rlc", "rrc", "rl", "rr", "sla", "sra", "swap", "srl"];

    static string Norm(string o) => Regex.Replace(o.ToLowerInvariant(), @"\s+", "");

    static int IndexOf(string[] set, string o) => Array.IndexOf(set, Norm(o));

    /// <summary>The expression inside <c>[...]</c>, or null when the operand is not a memory operand.</summary>
    static string? Inner(string o) => o.StartsWith('[') && o.EndsWith(']') ? o[1..^1].Trim() : null;

    /// <summary>A high-page operand: <c>[$FF00+c]</c> / <c>[c]</c> (returns -1), or <c>[n]</c> with n in $FF00-$FFFF or 0-$FF.</summary>
    int HighPage(string inner)
    {
        string n = Norm(inner);
        if (n is "c" or "$ff00+c" or "0xff00+c") return -1;
        int v = Eval(inner, false);
        if (v >= 0xFF00) v -= 0xFF00;
        if (_pass == 2 && (v < 0 || v > 0xFF)) throw new AsmException($"ldh address ${v:X} is not in $FF00-$FFFF");
        return v & 0xFF;
    }

    void Instruction(string op, List<string> a)
    {
        int n = a.Count;
        string a0 = n > 0 ? Norm(a[0]) : "", a1 = n > 1 ? Norm(a[1]) : "";
        switch (op)
        {
            case "nop": Emit(0x00); return;
            case "stop": Emit(0x10); Emit(0x00); return;
            case "halt": Emit(0x76); return;
            case "di": Emit(0xF3); return;
            case "ei": Emit(0xFB); return;
            case "rlca": Emit(0x07); return;
            case "rrca": Emit(0x0F); return;
            case "rla": Emit(0x17); return;
            case "rra": Emit(0x1F); return;
            case "daa": Emit(0x27); return;
            case "cpl": Emit(0x2F); return;
            case "scf": Emit(0x37); return;
            case "ccf": Emit(0x3F); return;
            case "reti": Emit(0xD9); return;
            case "ret":
                if (n == 0) { Emit(0xC9); return; }
                Emit(0xC0 + Need(Cond, a0, op) * 8); return;
            case "jr":
                {
                    int target = Eval(a[n - 1], false);
                    if (n == 2) Emit(0x20 + Need(Cond, a0, op) * 8); else Emit(0x18);
                    int d = target - (_pc + 1);
                    if (_pass == 2 && (d < -128 || d > 127)) throw new AsmException($"jr out of range ({d})");
                    Emit(d & 0xFF); return;
                }
            case "jp":
                if (n == 1 && (a0 is "hl" or "[hl]")) { Emit(0xE9); return; }
                if (n == 2) Emit(0xC2 + Need(Cond, a0, op) * 8); else Emit(0xC3);
                Emit16(Word(Eval(a[n - 1], false))); return;
            case "call":
                if (n == 2) Emit(0xC4 + Need(Cond, a0, op) * 8); else Emit(0xCD);
                Emit16(Word(Eval(a[n - 1], false))); return;
            case "rst":
                {
                    int v = Eval(a0, true);
                    if ((v & ~0x38) != 0) throw new AsmException("rst needs $00, $08 ... $38");
                    Emit(0xC7 + v); return;
                }
            case "push": Emit(0xC5 + Need(R16Stack, a0, op) * 16); return;
            case "pop": Emit(0xC1 + Need(R16Stack, a0, op) * 16); return;
            case "inc" or "dec":
                {
                    bool inc = op == "inc";
                    int r = IndexOf(R16, a0);
                    if (r >= 0) { Emit((inc ? 0x03 : 0x0B) + r * 16); return; }
                    Emit((inc ? 0x04 : 0x05) + Need(R8, a0, op) * 8); return;
                }
            case "ld": Ld(a, a0, a1); return;
            case "ldh":
                {
                    if (a0 == "a") { int p = HighPage(Inner(a[1]) ?? throw new AsmException("ldh a, [n]")); if (p < 0) Emit(0xF2); else { Emit(0xF0); Emit(p); } return; }
                    if (a1 == "a") { int p = HighPage(Inner(a[0]) ?? throw new AsmException("ldh [n], a")); if (p < 0) Emit(0xE2); else { Emit(0xE0); Emit(p); } return; }
                    throw new AsmException("ldh takes a and [n]");
                }
        }
        int alu = Array.IndexOf(Alu, op);
        if (alu >= 0)
        {
            if (op == "add" && a0 == "hl") { Emit(0x09 + Need(R16, a1, op) * 16); return; }
            if (op == "add" && a0 == "sp") { Emit(0xE8); Emit(Byte(Eval(a[1], false))); return; }
            string src = n == 2 ? a[1] : a[0];
            if (n == 2 && a0 != "a") throw new AsmException(op + " works on a");
            int r = IndexOf(R8, src);
            if (r >= 0) Emit(0x80 + alu * 8 + r);
            else { Emit(0xC6 + alu * 8); Emit(Byte(Eval(src, false))); }
            return;
        }
        int sh = Array.IndexOf(Shift, op);
        if (sh >= 0) { Emit(0xCB); Emit(sh * 8 + Need(R8, a0, op)); return; }
        int bitOp = op switch { "bit" => 0x40, "res" => 0x80, "set" => 0xC0, _ => -1 };
        if (bitOp >= 0)
        {
            int b = Eval(a[0], true);
            if (b is < 0 or > 7) throw new AsmException("bit number 0-7");
            Emit(0xCB); Emit(bitOp + b * 8 + Need(R8, a1, op)); return;
        }
        throw new AsmException("unknown instruction " + op);
    }

    void Ld(List<string> a, string a0, string a1)
    {
        if (a.Count != 2) throw new AsmException("ld takes two operands");
        int d8 = IndexOf(R8, a0), s8 = IndexOf(R8, a1);
        if (d8 >= 0 && s8 >= 0)
        {
            if (d8 == 6 && s8 == 6) throw new AsmException("ld [hl], [hl] is halt");
            Emit(0x40 + d8 * 8 + s8); return;
        }
        if (a0 == "a")
        {
            switch (a1)
            {
                case "[bc]": Emit(0x0A); return;
                case "[de]": Emit(0x1A); return;
                case "[hl+]" or "[hli]": Emit(0x2A); return;
                case "[hl-]" or "[hld]": Emit(0x3A); return;
                case "[c]" or "[$ff00+c]": Emit(0xF2); return;
            }
            if (Inner(a[1]) is { } m) { Emit(0xFA); Emit16(Word(Eval(m, false))); return; }
        }
        if (a1 == "a")
        {
            switch (a0)
            {
                case "[bc]": Emit(0x02); return;
                case "[de]": Emit(0x12); return;
                case "[hl+]" or "[hli]": Emit(0x22); return;
                case "[hl-]" or "[hld]": Emit(0x32); return;
                case "[c]" or "[$ff00+c]": Emit(0xE2); return;
            }
            if (Inner(a[0]) is { } m) { Emit(0xEA); Emit16(Word(Eval(m, false))); return; }
        }
        if (a1 == "sp" && Inner(a[0]) is { } spAt) { Emit(0x08); Emit16(Word(Eval(spAt, false))); return; }
        if (a0 == "sp" && a1 == "hl") { Emit(0xF9); return; }
        if (a0 == "hl" && a1.StartsWith("sp", StringComparison.Ordinal))
        {
            Emit(0xF8); Emit(Byte(a1.Length == 2 ? 0 : Eval(a[1].Trim()[2..], false))); return;
        }
        if (d8 >= 0) { Emit(0x06 + d8 * 8); Emit(Byte(Eval(a[1], false))); return; }
        int d16 = IndexOf(R16, a0);
        if (d16 >= 0) { Emit(0x01 + d16 * 16); Emit16(Word(Eval(a[1], false))); return; }
        throw new AsmException($"cannot encode ld {a[0]}, {a[1]}");
    }

    static int Need(string[] set, string o, string op)
    {
        int i = Array.IndexOf(set, o);
        return i >= 0 ? i : throw new AsmException($"{op}: unexpected operand '{o}'");
    }

    // ---------------------------------------------------------------- expressions

    /// <summary>Evaluates an expression; unknown symbols are an error in pass 2 (or always, when <paramref name="mustKnow"/>).</summary>
    int Eval(string s, bool mustKnow) => new Expr(this, s, mustKnow || _pass == 2).Parse();

    sealed class Expr(AsmSm83 asm, string s, bool strict)
    {
        int _i;
        public int Parse()
        {
            int v = Or();
            if (Take("==")) v = v == Or() ? 1 : 0;
            else if (Take("!=")) v = v != Or() ? 1 : 0;
            Skip();
            if (_i != s.Length) throw new AsmException($"cannot read '{s}'");
            return v;
        }
        void Skip() { while (_i < s.Length && char.IsWhiteSpace(s[_i])) _i++; }
        bool Take(string t) { Skip(); if (string.CompareOrdinal(s, _i, t, 0, t.Length) == 0) { _i += t.Length; return true; } return false; }
        int Or() { int v = Xor(); while (true) { if (Take("|")) v |= Xor(); else return v; } }
        int Xor() { int v = And(); while (true) { if (Take("^")) v ^= And(); else return v; } }
        int And() { int v = ShiftOp(); while (true) { if (Take("&")) v &= ShiftOp(); else return v; } }
        int ShiftOp() { int v = Sum(); while (true) { if (Take("<<")) v <<= Sum(); else if (Take(">>")) v >>= Sum(); else return v; } }
        int Sum() { int v = Prod(); while (true) { if (Take("+")) v += Prod(); else if (Take("-")) v -= Prod(); else return v; } }
        int Prod()
        {
            int v = Unary();
            while (true)
            {
                if (Take("*")) v *= Unary();
                else if (Take("/")) { int d = Unary(); v = d == 0 ? 0 : v / d; }
                else if (Take("%")) { int d = Unary(); v = d == 0 ? 0 : v % d; }
                else return v;
            }
        }
        int Unary()
        {
            Skip();
            if (Take("<")) return Unary() & 0xFF;
            if (Take(">")) return (Unary() >> 8) & 0xFF;
            if (Take("-")) return -Unary();
            if (Take("+")) return Unary();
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
                return 0;   // pass 1 forward reference (every SM83 operand size is fixed by the mnemonic)
            }
            throw new AsmException($"cannot read '{s}'");
        }
    }

    [GeneratedRegex(@"^(@?[A-Za-z_][A-Za-z0-9_]*):")]
    private static partial Regex LabelRx();
    [GeneratedRegex(@"^([A-Za-z_][A-Za-z0-9_]*)\s*=\s*(.+)$")]
    private static partial Regex ConstRx();
}
