using System.Globalization;
using System.Text;

namespace NesCore;

/// <summary>Evaluation environment for a debugger expression.</summary>
public sealed class ExprEnv
{
    public Nes Nes = null!;
    /// <summary>Value of the bus access (watchpoints) or 0.</summary>
    public int Value;
    /// <summary>Address of the bus access (watchpoints) or the breakpoint PC.</summary>
    public int Address;
    /// <summary>True for a write access.</summary>
    public bool IsWrite;
}

public sealed class ExprException : Exception
{
    public ExprException(string msg) : base(msg) { }
}

/// <summary>
/// Compiled debugger expression (conditions for breakpoints / watchpoints and logpoint placeholders).
/// Grammar (C-like precedence, all values are 64-bit integers, booleans are 0/1):
///   || &amp;&amp; | ^ &amp; (== !=) (&lt; &gt; &lt;= &gt;=) (&lt;&lt; &gt;&gt;) (+ -) (* / %) unary(! ~ -)
/// Literals: $FF / 0xFF hex, decimal, %1010 binary. Identifiers (case-insensitive): registers A X Y SP PC P, flags
/// C Z I D B V N, scanline dot frame cycle, value address (bus access) iswrite, anything else is looked up as a label.
/// Memory: [addr] = byte peek, w[addr] = little-endian word peek.
/// </summary>
public abstract class DebugExpr
{
    public abstract long Eval(ExprEnv e);
    public bool EvalBool(ExprEnv e) => Eval(e) != 0;

    /// <summary>Parses an expression. <paramref name="resolve"/> maps a label name to an address (or null).</summary>
    public static DebugExpr Parse(string text, Func<string, int?>? resolve = null)
    {
        var p = new Parser(text, resolve);
        var e = p.ParseOr();
        p.SkipWs();
        if (!p.AtEnd) throw new ExprException($"Unexpected '{p.Cur}' at position {p.Pos}");
        return e;
    }

    public static bool TryParse(string text, out DebugExpr? expr, out string error, Func<string, int?>? resolve = null)
    {
        try { expr = Parse(text, resolve); error = ""; return true; }
        catch (ExprException ex) { expr = null; error = ex.Message; return false; }
    }

    // ------------------------------------------------------------------ nodes

    sealed class Const(long v) : DebugExpr { public override long Eval(ExprEnv e) => v; }
    sealed class Fn(Func<ExprEnv, long> f) : DebugExpr { public override long Eval(ExprEnv e) => f(e); }
    sealed class Un(char op, DebugExpr a) : DebugExpr
    {
        public override long Eval(ExprEnv e) { long x = a.Eval(e); return op switch { '!' => x == 0 ? 1 : 0, '~' => ~x, _ => -x }; }
    }
    sealed class Bin(string op, DebugExpr a, DebugExpr b) : DebugExpr
    {
        public override long Eval(ExprEnv e)
        {
            if (op == "&&") return a.Eval(e) != 0 && b.Eval(e) != 0 ? 1 : 0;
            if (op == "||") return a.Eval(e) != 0 || b.Eval(e) != 0 ? 1 : 0;
            long x = a.Eval(e), y = b.Eval(e);
            switch (op)
            {
                case "==": return x == y ? 1 : 0;
                case "!=": return x != y ? 1 : 0;
                case "<": return x < y ? 1 : 0;
                case ">": return x > y ? 1 : 0;
                case "<=": return x <= y ? 1 : 0;
                case ">=": return x >= y ? 1 : 0;
                case "+": return x + y;
                case "-": return x - y;
                case "*": return x * y;
                case "/": return y == 0 ? 0 : x / y;
                case "%": return y == 0 ? 0 : x % y;
                case "&": return x & y;
                case "|": return x | y;
                case "^": return x ^ y;
                case "<<": return y is < 0 or > 63 ? 0 : x << (int)y;
                case ">>": return y is < 0 or > 63 ? 0 : x >> (int)y;
            }
            return 0;
        }
    }

    // ------------------------------------------------------------------ parser

    sealed class Parser
    {
        readonly string _s; readonly Func<string, int?>? _resolve;
        public int Pos;
        public Parser(string s, Func<string, int?>? resolve) { _s = s; _resolve = resolve; }
        public bool AtEnd => Pos >= _s.Length;
        public char Cur => Pos < _s.Length ? _s[Pos] : '\0';
        public void SkipWs() { while (Pos < _s.Length && char.IsWhiteSpace(_s[Pos])) Pos++; }

        bool Eat(string tok)
        {
            SkipWs();
            if (string.CompareOrdinal(_s, Pos, tok, 0, tok.Length) != 0) return false;
            Pos += tok.Length; return true;
        }

        // Eats `tok` only if it is not the start of a longer operator in `notFollowedBy`.
        bool EatOp(string tok, string notFollowedBy = "")
        {
            SkipWs();
            if (string.CompareOrdinal(_s, Pos, tok, 0, tok.Length) != 0) return false;
            int n = Pos + tok.Length;
            if (n < _s.Length && notFollowedBy.IndexOf(_s[n]) >= 0) return false;
            Pos = n; return true;
        }

        public DebugExpr ParseOr()
        {
            var a = ParseAnd();
            while (Eat("||")) a = new Bin("||", a, ParseAnd());
            return a;
        }
        DebugExpr ParseAnd()
        {
            var a = ParseBitOr();
            while (Eat("&&")) a = new Bin("&&", a, ParseBitOr());
            return a;
        }
        DebugExpr ParseBitOr()
        {
            var a = ParseXor();
            while (EatOp("|", "|")) a = new Bin("|", a, ParseXor());
            return a;
        }
        DebugExpr ParseXor()
        {
            var a = ParseBitAnd();
            while (EatOp("^")) a = new Bin("^", a, ParseBitAnd());
            return a;
        }
        DebugExpr ParseBitAnd()
        {
            var a = ParseEq();
            while (EatOp("&", "&")) a = new Bin("&", a, ParseEq());
            return a;
        }
        DebugExpr ParseEq()
        {
            var a = ParseRel();
            while (true)
            {
                if (Eat("==")) a = new Bin("==", a, ParseRel());
                else if (Eat("!=")) a = new Bin("!=", a, ParseRel());
                else return a;
            }
        }
        DebugExpr ParseRel()
        {
            var a = ParseShift();
            while (true)
            {
                if (Eat("<=")) a = new Bin("<=", a, ParseShift());
                else if (Eat(">=")) a = new Bin(">=", a, ParseShift());
                else if (EatOp("<", "<")) a = new Bin("<", a, ParseShift());
                else if (EatOp(">", ">")) a = new Bin(">", a, ParseShift());
                else return a;
            }
        }
        DebugExpr ParseShift()
        {
            var a = ParseAdd();
            while (true)
            {
                if (Eat("<<")) a = new Bin("<<", a, ParseAdd());
                else if (Eat(">>")) a = new Bin(">>", a, ParseAdd());
                else return a;
            }
        }
        DebugExpr ParseAdd()
        {
            var a = ParseMul();
            while (true)
            {
                if (EatOp("+")) a = new Bin("+", a, ParseMul());
                else if (EatOp("-")) a = new Bin("-", a, ParseMul());
                else return a;
            }
        }
        DebugExpr ParseMul()
        {
            var a = ParseUnary();
            while (true)
            {
                if (EatOp("*")) a = new Bin("*", a, ParseUnary());
                else if (EatOp("/")) a = new Bin("/", a, ParseUnary());
                else if (EatOp("%")) a = new Bin("%", a, ParseUnary());
                else return a;
            }
        }
        DebugExpr ParseUnary()
        {
            SkipWs();
            if (EatOp("!", "=")) return new Un('!', ParseUnary());
            if (EatOp("~")) return new Un('~', ParseUnary());
            if (EatOp("-")) return new Un('-', ParseUnary());
            if (EatOp("+")) return ParseUnary();
            return ParsePrimary();
        }

        static bool IsIdent(char c) => char.IsLetterOrDigit(c) || c == '_' || c == '.' || c == '@';

        DebugExpr ParsePrimary()
        {
            SkipWs();
            if (AtEnd) throw new ExprException("Unexpected end of expression");
            char c = Cur;
            if (c == '(')
            {
                Pos++;
                var e = ParseOr();
                if (!Eat(")")) throw new ExprException("Missing ')'");
                return e;
            }
            if (c == '[') return ParseMem(false);
            if (c == '$' || c == '%' || char.IsDigit(c)) return ParseNumber();
            if (char.IsLetter(c) || c == '_' || c == '@' || c == '.')
            {
                int st = Pos;
                while (Pos < _s.Length && IsIdent(_s[Pos])) Pos++;
                string id = _s.Substring(st, Pos - st);
                if ((id == "w" || id == "W") && Cur == '[') return ParseMem(true);
                return Ident(id);
            }
            throw new ExprException($"Unexpected '{c}' at position {Pos}");
        }

        DebugExpr ParseMem(bool word)
        {
            Pos++; // '['
            var a = ParseOr();
            if (!Eat("]")) throw new ExprException("Missing ']'");
            if (word) return new Fn(e => { int ad = (int)a.Eval(e) & 0xFFFF; return e.Nes.Peek((ushort)ad) | e.Nes.Peek((ushort)(ad + 1)) << 8; });
            return new Fn(e => e.Nes.Peek((ushort)(a.Eval(e) & 0xFFFF)));
        }

        DebugExpr ParseNumber()
        {
            int st = Pos;
            long v;
            if (Cur == '$') { Pos++; v = ReadRadix(16); }
            else if (Cur == '%') { Pos++; v = ReadRadix(2); }
            else if (Cur == '0' && Pos + 1 < _s.Length && (_s[Pos + 1] is 'x' or 'X')) { Pos += 2; v = ReadRadix(16); }
            else v = ReadRadix(10);
            if (Pos == st) throw new ExprException("Bad number");
            return new Const(v);
        }

        long ReadRadix(int radix)
        {
            int st = Pos; long v = 0;
            while (Pos < _s.Length)
            {
                int d = _s[Pos] switch { >= '0' and <= '9' => _s[Pos] - '0', >= 'a' and <= 'f' => _s[Pos] - 'a' + 10, >= 'A' and <= 'F' => _s[Pos] - 'A' + 10, _ => 99 };
                if (d >= radix) break;
                v = v * radix + d; Pos++;
            }
            if (Pos == st) throw new ExprException("Bad number at position " + st);
            return v;
        }

        DebugExpr Ident(string id)
        {
            switch (id.ToLowerInvariant())
            {
                case "a": return new Fn(e => e.Nes.Cpu.A);
                case "x": return new Fn(e => e.Nes.Cpu.X);
                case "y": return new Fn(e => e.Nes.Cpu.Y);
                case "sp": return new Fn(e => e.Nes.Cpu.SP);
                case "pc": return new Fn(e => e.Nes.Cpu.PC);
                case "p": return new Fn(e => e.Nes.Cpu.P);
                case "c": return new Fn(e => e.Nes.Cpu.P & 1);
                case "z": return new Fn(e => (e.Nes.Cpu.P >> 1) & 1);
                case "i": return new Fn(e => (e.Nes.Cpu.P >> 2) & 1);
                case "d": return new Fn(e => (e.Nes.Cpu.P >> 3) & 1);
                case "b": return new Fn(e => (e.Nes.Cpu.P >> 4) & 1);
                case "v": return new Fn(e => (e.Nes.Cpu.P >> 6) & 1);
                case "n": return new Fn(e => (e.Nes.Cpu.P >> 7) & 1);
                case "scanline": return new Fn(e => e.Nes.Ppu.Scanline);
                case "dot": return new Fn(e => e.Nes.Ppu.Dot);
                case "frame": return new Fn(e => e.Nes.Ppu.FrameCount);
                case "cycle": return new Fn(e => e.Nes.CycleCount);
                case "value": return new Fn(e => e.Value);
                case "address": case "addr": return new Fn(e => e.Address);
                case "iswrite": return new Fn(e => e.IsWrite ? 1 : 0);
                case "isread": return new Fn(e => e.IsWrite ? 0 : 1);
            }
            int? a = _resolve?.Invoke(id);
            if (a == null) throw new ExprException($"Unknown identifier '{id}'");
            return new Const(a.Value);
        }
    }

    // ------------------------------------------------------------------ format strings (logpoints)

    /// <summary>
    /// Compiles a log message with {expr} / {expr:X2} placeholders. Returns a function producing the text.
    /// </summary>
    public static Func<ExprEnv, string> CompileMessage(string msg, Func<string, int?>? resolve = null)
    {
        var parts = new List<object>(); // string literal or (DebugExpr, string fmt)
        var lit = new StringBuilder();
        for (int i = 0; i < msg.Length; i++)
        {
            if (msg[i] == '{')
            {
                int j = msg.IndexOf('}', i);
                if (j < 0) throw new ExprException("Missing '}' in message");
                string inner = msg.Substring(i + 1, j - i - 1), fmt = "";
                int colon = inner.LastIndexOf(':');
                if (colon > 0 && inner.Length - colon <= 4 && inner.Substring(colon + 1).Length > 0 && (inner[colon + 1] is 'x' or 'X' or 'd' or 'D'))
                { fmt = inner.Substring(colon + 1); inner = inner.Substring(0, colon); }
                if (lit.Length > 0) { parts.Add(lit.ToString()); lit.Clear(); }
                parts.Add((Parse(inner, resolve), fmt));
                i = j;
            }
            else lit.Append(msg[i]);
        }
        if (lit.Length > 0) parts.Add(lit.ToString());
        return env =>
        {
            var sb = new StringBuilder();
            foreach (var p in parts)
            {
                if (p is string s) sb.Append(s);
                else
                {
                    var (ex, fmt) = ((DebugExpr, string))p;
                    long v = ex.Eval(env);
                    sb.Append(fmt.Length == 0 ? v.ToString(CultureInfo.InvariantCulture) : v.ToString(fmt, CultureInfo.InvariantCulture));
                }
            }
            return sb.ToString();
        };
    }
}
