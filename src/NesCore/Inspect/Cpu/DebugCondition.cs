using System.Globalization;

namespace NesCore.Inspect.Cpu;

/// <summary>
/// A breakpoint condition: an expression over the processor's registers (by name, any case), numbers ($hex, 0xhex or decimal),
/// a byte of memory ([address], read with <see cref="DebugCpu.Peek"/>), parentheses and the operators of C: ! ~ - (unary),
/// * / %, + -, &lt;&lt; &gt;&gt;, &lt; &lt;= &gt; &gt;=, == !=, &amp;, ^, |, &amp;&amp;, ||. True when the value is not zero.
/// Evaluating it reads only (registers and <see cref="DebugCpu.Peek"/>).
/// </summary>
public sealed class DebugCondition
{
    abstract class Node { public abstract long Eval(DebugCpu cpu); }
    sealed class Num(long v) : Node { public override long Eval(DebugCpu cpu) => v; }
    sealed class Reg(string name, Func<string, long?>? symbols) : Node
    {
        int _index = -1;
        DebugCpu? _for;
        public override long Eval(DebugCpu cpu)
        {
            if (!ReferenceEquals(cpu, _for))
            {
                _for = cpu;
                _index = -1;
                var names = cpu.RegisterNames;
                for (int i = 0; i < names.Count; i++)
                    if (string.Equals(names[i], name, StringComparison.OrdinalIgnoreCase)) { _index = i; break; }
                if (_index < 0 && !string.Equals(name, "PC", StringComparison.OrdinalIgnoreCase) && symbols?.Invoke(name) == null)
                    throw new FormatException($"{cpu.Name} has no register or symbol {name}");
            }
            if (_index >= 0) return cpu.GetRegister(_index);
            return string.Equals(name, "PC", StringComparison.OrdinalIgnoreCase) ? cpu.Pc : symbols?.Invoke(name) ?? 0;
        }
    }
    sealed class Mem(Node address) : Node { public override long Eval(DebugCpu cpu) => cpu.Peek(address.Eval(cpu)); }
    sealed class Unary(char op, Node a) : Node
    {
        public override long Eval(DebugCpu cpu) => op switch { '!' => a.Eval(cpu) == 0 ? 1 : 0, '~' => ~a.Eval(cpu), _ => -a.Eval(cpu) };
    }
    sealed class Binary(string op, Node a, Node b) : Node
    {
        public override long Eval(DebugCpu cpu)
        {
            long x = a.Eval(cpu);
            if (op == "&&") return x != 0 && b.Eval(cpu) != 0 ? 1 : 0;
            if (op == "||") return x != 0 || b.Eval(cpu) != 0 ? 1 : 0;
            long y = b.Eval(cpu);
            return op switch
            {
                "*" => x * y, "/" => y == 0 ? 0 : x / y, "%" => y == 0 ? 0 : x % y, "+" => x + y, "-" => x - y,
                "<<" => x << (int)(y & 63), ">>" => x >> (int)(y & 63),
                "<" => x < y ? 1 : 0, "<=" => x <= y ? 1 : 0, ">" => x > y ? 1 : 0, ">=" => x >= y ? 1 : 0,
                "==" => x == y ? 1 : 0, "!=" => x != y ? 1 : 0, "&" => x & y, "^" => x ^ y, _ => x | y,
            };
        }
    }

    readonly Node _root;
    DebugCondition(Node root) => _root = root;

    /// <summary>True when the condition holds for <paramref name="cpu"/> now. A register the processor does not have is false.</summary>
    public bool Holds(DebugCpu cpu)
    {
        try { return _root.Eval(cpu) != 0; }
        catch (FormatException) { return false; }
    }

    /// <summary>The value of the expression (for tests and the watch list).</summary>
    public long Value(DebugCpu cpu) => _root.Eval(cpu);

    static readonly string[][] Levels =
    [
        ["||"], ["&&"], ["|"], ["^"], ["&"], ["==", "!="], ["<=", ">=", "<", ">"], ["<<", ">>"], ["+", "-"], ["*", "/", "%"],
    ];

    /// <summary>Reads <paramref name="text"/>; throws <see cref="FormatException"/> when it is not an expression.</summary>
    public static DebugCondition Parse(string text) => Parse(text, null);

    /// <summary>Reads <paramref name="text"/>, where a name that is not a register is looked up in <paramref name="symbols"/> (a
    /// label's address; null: unknown).</summary>
    public static DebugCondition Parse(string text, Func<string, long?>? symbols)
    {
        ArgumentNullException.ThrowIfNull(text);
        int pos = 0;
        var node = ParseLevel(text, ref pos, 0, symbols);
        Skip(text, ref pos);
        if (pos != text.Length) throw new FormatException($"unexpected '{text[pos]}' at {pos + 1}");
        return new DebugCondition(node);
    }

    static void Skip(string s, ref int p) { while (p < s.Length && char.IsWhiteSpace(s[p])) p++; }

    static Node ParseLevel(string s, ref int p, int level, Func<string, long?>? sym)
    {
        if (level == Levels.Length) return ParseUnary(s, ref p, sym);
        var left = ParseLevel(s, ref p, level + 1, sym);
        while (true)
        {
            Skip(s, ref p);
            string? op = null;
            foreach (var o in Levels[level])
                if (string.CompareOrdinal(s, p, o, 0, o.Length) == 0
                    && !(o is "&" or "|" && p + 1 < s.Length && s[p + 1] == o[0])
                    && !(o is "<" or ">" && p + 1 < s.Length && (s[p + 1] == o[0] || s[p + 1] == '=')))
                { op = o; break; }
            if (op == null) return left;
            p += op.Length;
            left = new Binary(op, left, ParseLevel(s, ref p, level + 1, sym));
        }
    }

    static Node ParseUnary(string s, ref int p, Func<string, long?>? sym)
    {
        Skip(s, ref p);
        if (p >= s.Length) throw new FormatException("the expression ends too soon");
        char c = s[p];
        if (c is '!' or '~' or '-') { p++; return new Unary(c, ParseUnary(s, ref p, sym)); }
        if (c == '(')
        {
            p++;
            var n = ParseLevel(s, ref p, 0, sym);
            Skip(s, ref p);
            if (p >= s.Length || s[p] != ')') throw new FormatException("a ')' is missing");
            p++;
            return n;
        }
        if (c == '[')
        {
            p++;
            var n = ParseLevel(s, ref p, 0, sym);
            Skip(s, ref p);
            if (p >= s.Length || s[p] != ']') throw new FormatException("a ']' is missing");
            p++;
            return new Mem(n);
        }
        if (c == '$' || char.IsDigit(c))
        {
            int start = p;
            bool hex = c == '$';
            if (hex) { p++; start = p; }
            else if (c == '0' && p + 1 < s.Length && (s[p + 1] is 'x' or 'X')) { hex = true; p += 2; start = p; }
            while (p < s.Length && Uri.IsHexDigit(s[p])) p++;
            string digits = s[start..p];
            if (digits.Length == 0) throw new FormatException("a number has no digits");
            if (!long.TryParse(digits, hex ? NumberStyles.HexNumber : NumberStyles.None, CultureInfo.InvariantCulture, out long v))
                throw new FormatException($"'{digits}' is not a {(hex ? "hex " : "")}number");
            return new Num(v);
        }
        if (char.IsLetter(c) || c == '_')
        {
            int start = p;
            while (p < s.Length && (char.IsLetterOrDigit(s[p]) || s[p] is '_' or '\'')) p++;
            return new Reg(s[start..p], sym);
        }
        throw new FormatException($"unexpected '{c}' at {p + 1}");
    }
}
