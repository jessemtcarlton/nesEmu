using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NesCore.Display;

/// <summary>
/// The little of the C preprocessor the filter shaders use, for shader languages without one (Skia's SkSL): object-like
/// <c>#define NAME text</c> (replaced as whole words), function-like <c>#define NAME(a, b) text</c> (one line; the arguments are
/// replaced as whole words, then the result is expanded again), <c>#if NAME == n</c> / <c>#elif</c> / <c>#else</c> /
/// <c>#endif</c>, <c>#ifdef</c> / <c>#ifndef</c>; <c>#line</c> and <c>#version</c> lines are dropped. Lines inside a false
/// branch are left out.
/// </summary>
public static partial class ShaderPreprocessor
{
    [GeneratedRegex(@"^#\s*(\w+)\s*(.*)$")]
    private static partial Regex Directive();

    [GeneratedRegex(@"^(\w+)\s*(==|!=)\s*(-?\d+)$")]
    private static partial Regex Compare();

    [GeneratedRegex(@"\b[A-Za-z_]\w*\b")]
    private static partial Regex Word();

    /// <summary>Expands <paramref name="source"/> with <paramref name="defines"/> already defined (name to value).</summary>
    public static string Expand(string source, IReadOnlyDictionary<string, string> defines)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(defines);
        var macros = new Dictionary<string, string>(defines, StringComparer.Ordinal);
        var functions = new Dictionary<string, (string[] Params, string Body)>(StringComparer.Ordinal);
        var sb = new StringBuilder(source.Length);
        // each open #if: whether its current branch is taken, whether any branch was, whether the enclosing one is live
        var stack = new Stack<(bool Taken, bool Any, bool Outer)>();
        bool live = true;
        foreach (var raw in source.Split('\n'))
        {
            string line = raw.TrimEnd('\r');
            string t = line.TrimStart();
            var m = t.StartsWith('#') ? Directive().Match(t) : null;
            if (m is { Success: true })
            {
                string kw = m.Groups[1].Value, rest = StripComment(m.Groups[2].Value).Trim();
                switch (kw)
                {
                    case "if": case "ifdef": case "ifndef":
                    {
                        bool c = live && (kw == "if" ? Eval(rest, macros) : macros.ContainsKey(rest) == (kw == "ifdef"));
                        stack.Push((c, c, live));
                        live = c;
                        continue;
                    }
                    case "elif":
                    {
                        var (_, any, outer) = Pop(stack);
                        bool c = outer && !any && Eval(rest, macros);
                        stack.Push((c, any || c, outer));
                        live = c;
                        continue;
                    }
                    case "else":
                    {
                        var (_, any, outer) = Pop(stack);
                        bool c = outer && !any;
                        stack.Push((c, true, outer));
                        live = c;
                        continue;
                    }
                    case "endif":
                        live = Pop(stack).Outer;
                        continue;
                    case "define":
                        if (live)
                        {
                            int paren = rest.IndexOf('('), sp = rest.IndexOfAny([' ', '\t']);
                            if (paren > 0 && (sp < 0 || paren < sp))
                            {
                                int close = rest.IndexOf(')', paren);
                                if (close < 0) throw new FormatException("bad macro: " + rest);
                                var ps = rest[(paren + 1)..close].Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                                functions[rest[..paren]] = (ps, rest[(close + 1)..].Trim());
                            }
                            else
                            {
                                string name = sp < 0 ? rest : rest[..sp];
                                macros[name] = sp < 0 ? "" : rest[(sp + 1)..].Trim();
                            }
                        }
                        continue;
                    case "line": case "version":
                        continue;
                    default:
                        throw new FormatException("unsupported directive #" + kw);
                }
            }
            if (!live) continue;
            sb.Append(Substitute(line, macros, functions, 0)).Append('\n');
        }
        if (stack.Count != 0) throw new FormatException("#if without #endif");
        return sb.ToString();
    }

    /// <summary>Replaces the macros in one line: object-like as whole words, function-like with their arguments.</summary>
    static string Substitute(string line, Dictionary<string, string> macros, Dictionary<string, (string[] Params, string Body)> functions, int depth)
    {
        if (depth > 16) throw new FormatException("macro expansion too deep: " + line);
        var sb = new StringBuilder(line.Length);
        int i = 0;
        foreach (Match w in Word().Matches(line))
        {
            if (w.Index < i) continue; // inside an argument list already copied
            sb.Append(line, i, w.Index - i);
            i = w.Index + w.Length;
            if (functions.TryGetValue(w.Value, out var f))
            {
                int j = i;
                while (j < line.Length && line[j] is ' ' or '\t') j++;
                if (j < line.Length && line[j] == '(')
                {
                    var args = new List<string>();
                    int level = 0, start = j + 1, k = j;
                    for (; k < line.Length; k++)
                    {
                        char ch = line[k];
                        if (ch == '(') level++;
                        else if (ch == ')' && --level == 0) { args.Add(line[start..k].Trim()); break; }
                        else if (ch == ',' && level == 1) { args.Add(line[start..k].Trim()); start = k + 1; }
                    }
                    if (k >= line.Length) throw new FormatException("unclosed macro call: " + line);
                    if (args.Count == 1 && args[0].Length == 0 && f.Params.Length == 0) args.Clear();
                    if (args.Count != f.Params.Length) throw new FormatException($"{w.Value} takes {f.Params.Length} arguments: " + line);
                    var map = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (int a = 0; a < args.Count; a++) map[f.Params[a]] = "(" + Substitute(args[a], macros, functions, depth + 1) + ")";
                    string body = Word().Replace(f.Body, m => map.TryGetValue(m.Value, out var v) ? v : m.Value);
                    sb.Append(Substitute(body, macros, functions, depth + 1));
                    i = k + 1;
                    continue;
                }
            }
            sb.Append(macros.TryGetValue(w.Value, out var val) ? Substitute(val, macros, functions, depth + 1) : w.Value);
        }
        sb.Append(line, i, line.Length - i);
        return sb.ToString();
    }

    static (bool Taken, bool Any, bool Outer) Pop(Stack<(bool, bool, bool)> s) =>
        s.Count > 0 ? s.Pop() : throw new FormatException("#elif, #else or #endif without #if");

    static string StripComment(string s) { int i = s.IndexOf("//", StringComparison.Ordinal); return i < 0 ? s : s[..i]; }

    static bool Eval(string cond, Dictionary<string, string> macros)
    {
        var m = Compare().Match(cond);
        if (!m.Success) throw new FormatException("unsupported #if condition: " + cond);
        string v = macros.TryGetValue(m.Groups[1].Value, out var s) ? s : "0";
        bool eq = int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int a) && a == int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        return m.Groups[2].Value == "==" ? eq : !eq;
    }
}
