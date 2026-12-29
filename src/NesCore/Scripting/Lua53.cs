using System.Text;

namespace NesCore.Scripting;

/// <summary>
/// Lua 5.3 / 5.4 operators for the Lua 5.2 engine (MoonSharp): the bit operators <c>&amp; | ~ &lt;&lt; &gt;&gt;</c>, unary
/// <c>~</c> and floor division <c>//</c> are rewritten into calls of helper functions (<see cref="Helpers"/>) before the script
/// is compiled, so scripts written for Mesen 2 (which runs Lua 5.4) run unchanged. The rewrite parses the whole chunk with the
/// Lua 5.3 grammar and keeps every other character as written, line breaks included, so error messages keep their line numbers.
/// A chunk without those operators is returned as it is. Malformed code is returned unchanged too: the engine then reports the
/// syntax error itself.
/// </summary>
public static class Lua53
{
    /// <summary>The helpers the rewritten code calls, as (global name, operator) pairs; LuaHost defines them.</summary>
    public static readonly (string Name, string Op)[] Helpers =
    [
        ("__lua53_band", "&"), ("__lua53_bor", "|"), ("__lua53_bxor", "~"), ("__lua53_shl", "<<"), ("__lua53_shr", ">>"),
        ("__lua53_idiv", "//"), ("__lua53_bnot", "unary ~"),
    ];

    enum K : byte { Eof, Name, Keyword, Number, String, Op }

    readonly record struct Tok(K Kind, string Text, string Lead);

    sealed class Ex(string lead, string body)
    {
        public readonly string Lead = lead, Body = body;
        public override string ToString() => Lead + Body;
    }

    static readonly HashSet<string> Keywords = new(StringComparer.Ordinal)
    {
        "and", "break", "do", "else", "elseif", "end", "false", "for", "function", "goto", "if", "in", "local", "nil", "not", "or",
        "repeat", "return", "then", "true", "until", "while",
    };

    /// <summary>Rewrites <paramref name="code"/> for the Lua 5.2 engine (see the class summary).</summary>
    public static string Translate(string code)
    {
        if (string.IsNullOrEmpty(code)) return code;
        List<Tok> toks;
        try { toks = Lex(code); }
        catch (FormatException) { return code; }
        bool any = false;
        foreach (var t in toks)
            if (t.Kind == K.Op && t.Text is "&" or "|" or "~" or "<<" or ">>" or "//") { any = true; break; }
        if (!any) return code;
        try { return new Parser(toks).Chunk(); }
        catch (FormatException) { return code; }
    }

    // ------------------------------------------------------------------ lexer

    static List<Tok> Lex(string s)
    {
        var list = new List<Tok>();
        int i = 0, n = s.Length;
        // a shebang line stays as trivia
        int leadStart = 0;
        if (s.StartsWith('#')) { while (i < n && s[i] != '\n') i++; }
        while (true)
        {
            // trivia: blanks and comments
            while (i < n)
            {
                char c = s[i];
                if (char.IsWhiteSpace(c)) { i++; continue; }
                if (c == '-' && i + 1 < n && s[i + 1] == '-')
                {
                    i += 2;
                    int lvl = LongLevel(s, i);
                    if (lvl >= 0) i = CloseLong(s, i + lvl + 2, lvl);
                    else while (i < n && s[i] != '\n') i++;
                    continue;
                }
                break;
            }
            string lead = s[leadStart..i];
            if (i >= n) { list.Add(new Tok(K.Eof, "", lead)); return list; }
            int st = i;
            char ch = s[i];
            K kind;
            if (char.IsAsciiLetter(ch) || ch == '_' || ch > 127)
            {
                while (i < n && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_' || s[i] > 127)) i++;
                kind = Keywords.Contains(s[st..i]) ? K.Keyword : K.Name;
            }
            else if (char.IsAsciiDigit(ch) || (ch == '.' && i + 1 < n && char.IsAsciiDigit(s[i + 1])))
            {
                kind = K.Number;
                if (ch == '0' && i + 1 < n && (s[i + 1] is 'x' or 'X'))
                {
                    i += 2;
                    while (i < n && (char.IsAsciiHexDigit(s[i]) || s[i] == '.' || ((s[i] is 'p' or 'P') && Exp(s, ref i)))) i++;
                }
                else
                {
                    while (i < n && (char.IsAsciiDigit(s[i]) || s[i] == '.' || ((s[i] is 'e' or 'E') && Exp(s, ref i)))) i++;
                }
            }
            else if (ch is '"' or '\'')
            {
                kind = K.String;
                i++;
                while (true)
                {
                    if (i >= n || s[i] == '\n') throw new FormatException("unfinished string");
                    if (s[i] == '\\') { i += 2; continue; }
                    if (s[i] == ch) { i++; break; }
                    i++;
                }
            }
            else if (ch == '[' && LongLevel(s, i) is var lv && lv >= 0)
            {
                kind = K.String;
                i = CloseLong(s, i + lv + 2, lv);
            }
            else
            {
                kind = K.Op;
                string three = i + 3 <= n ? s.Substring(i, 3) : "";
                string two = i + 2 <= n ? s.Substring(i, 2) : "";
                if (three == "...") i += 3;
                else if (two is "==" or "~=" or "<=" or ">=" or "//" or "<<" or ">>" or "::" or "..") i += 2;
                else if ("+-*/%^#&~|<>=(){}[];:,.".Contains(ch)) i++;
                else throw new FormatException("unexpected character");
            }
            list.Add(new Tok(kind, s[st..i], lead));
            leadStart = i;
        }
    }

    /// <summary>At an exponent letter: steps over its sign so the number loop goes on; always true.</summary>
    static bool Exp(string s, ref int i)
    {
        if (i + 1 < s.Length && s[i + 1] is '+' or '-') i++;
        return true;
    }

    static int LongLevel(string s, int i)
    {
        if (i >= s.Length || s[i] != '[') return -1;
        int j = i + 1, lvl = 0;
        while (j < s.Length && s[j] == '=') { lvl++; j++; }
        return j < s.Length && s[j] == '[' ? lvl : -1;
    }

    static int CloseLong(string s, int i, int lvl)
    {
        while (true)
        {
            int k = s.IndexOf(']', i);
            if (k < 0) throw new FormatException("unfinished long string or comment");
            int j = k + 1, m = 0;
            while (j < s.Length && s[j] == '=') { m++; j++; }
            if (m == lvl && j < s.Length && s[j] == ']') return j + 1;
            i = k + 1;
        }
    }

    // ------------------------------------------------------------------ parser (output = the source with the operators rewritten)

    sealed class Parser(List<Tok> toks)
    {
        int _p;

        Tok Cur => toks[_p];
        Tok Peek(int k = 1) => toks[Math.Min(_p + k, toks.Count - 1)];
        bool Is(string text) => Cur.Kind is K.Op or K.Keyword && Cur.Text == text;

        string Take() { var t = toks[_p]; if (t.Kind != K.Eof) _p++; return t.Lead + t.Text; }

        string Expect(string text)
        {
            if (!Is(text)) throw new FormatException($"'{text}' expected");
            return Take();
        }

        string Name()
        {
            if (Cur.Kind != K.Name) throw new FormatException("name expected");
            return Take();
        }

        public string Chunk()
        {
            var sb = new StringBuilder();
            sb.Append(Block());
            if (Cur.Kind != K.Eof) throw new FormatException("'<eof>' expected");
            sb.Append(Cur.Lead);
            return sb.ToString();
        }

        bool BlockEnds => Cur.Kind == K.Eof || (Cur.Kind == K.Keyword && Cur.Text is "end" or "else" or "elseif" or "until");

        string Block()
        {
            var sb = new StringBuilder();
            while (!BlockEnds)
            {
                if (Is("return"))
                {
                    sb.Append(Take());
                    if (!BlockEnds && !Is(";")) sb.Append(ExpList());
                    if (Is(";")) sb.Append(Take());
                    break;
                }
                sb.Append(Statement());
            }
            return sb.ToString();
        }

        string Statement()
        {
            var sb = new StringBuilder();
            var t = Cur;
            if (t.Kind == K.Op && t.Text == ";") return Take();
            if (t.Kind == K.Op && t.Text == "::") { sb.Append(Take()).Append(Name()).Append(Expect("::")); return sb.ToString(); }
            if (t.Kind == K.Keyword)
            {
                switch (t.Text)
                {
                    case "break": return Take();
                    case "goto": sb.Append(Take()).Append(Name()); return sb.ToString();
                    case "do": sb.Append(Take()).Append(Block()).Append(Expect("end")); return sb.ToString();
                    case "while": sb.Append(Take()).Append(Expr()).Append(Expect("do")).Append(Block()).Append(Expect("end")); return sb.ToString();
                    case "repeat": sb.Append(Take()).Append(Block()).Append(Expect("until")).Append(Expr()); return sb.ToString();
                    case "if":
                        sb.Append(Take()).Append(Expr()).Append(Expect("then")).Append(Block());
                        while (Is("elseif")) sb.Append(Take()).Append(Expr()).Append(Expect("then")).Append(Block());
                        if (Is("else")) sb.Append(Take()).Append(Block());
                        sb.Append(Expect("end"));
                        return sb.ToString();
                    case "for":
                        sb.Append(Take()).Append(Name());
                        if (Is("="))
                        {
                            sb.Append(Take()).Append(Expr()).Append(Expect(",")).Append(Expr());
                            if (Is(",")) sb.Append(Take()).Append(Expr());
                        }
                        else
                        {
                            while (Is(",")) sb.Append(Take()).Append(Name());
                            sb.Append(Expect("in")).Append(ExpList());
                        }
                        sb.Append(Expect("do")).Append(Block()).Append(Expect("end"));
                        return sb.ToString();
                    case "function":
                        sb.Append(Take()).Append(Name());
                        while (Is(".")) sb.Append(Take()).Append(Name());
                        if (Is(":")) sb.Append(Take()).Append(Name());
                        sb.Append(FuncBody());
                        return sb.ToString();
                    case "local":
                        sb.Append(Take());
                        if (Is("function")) { sb.Append(Take()).Append(Name()).Append(FuncBody()); return sb.ToString(); }
                        sb.Append(Name()).Append(Attrib());
                        while (Is(",")) sb.Append(Take()).Append(Name()).Append(Attrib());
                        if (Is("=")) sb.Append(Take()).Append(ExpList());
                        return sb.ToString();
                }
                if (t.Text is not ("nil" or "true" or "false" or "function" or "not")) throw new FormatException("unexpected " + t.Text);
            }
            // an assignment or a call
            sb.Append(SuffixedExp());
            if (Is(",") || Is("="))
            {
                while (Is(",")) sb.Append(Take()).Append(SuffixedExp());
                sb.Append(Expect("=")).Append(ExpList());
            }
            return sb.ToString();
        }

        /// <summary>Lua 5.4's &lt;const&gt; / &lt;close&gt; after a local's name (kept as written; the engine reports it).</summary>
        string Attrib()
        {
            if (!Is("<")) return "";
            return Take() + Name() + Expect(">");
        }

        string FuncBody()
        {
            var sb = new StringBuilder();
            sb.Append(Expect("("));
            while (!Is(")"))
            {
                if (Is("...")) sb.Append(Take());
                else sb.Append(Name());
                if (Is(",")) sb.Append(Take()); else break;
            }
            sb.Append(Expect(")")).Append(Block()).Append(Expect("end"));
            return sb.ToString();
        }

        string ExpList()
        {
            var sb = new StringBuilder(Expr().ToString());
            while (Is(",")) sb.Append(Take()).Append(Expr());
            return sb.ToString();
        }

        string PrimaryExp()
        {
            if (Cur.Kind == K.Name) return Take();
            if (Is("(")) return Take() + Expr() + Expect(")");
            throw new FormatException("unexpected symbol");
        }

        string SuffixedExp()
        {
            var sb = new StringBuilder(PrimaryExp());
            while (true)
            {
                if (Is(".")) sb.Append(Take()).Append(Name());
                else if (Is("[")) sb.Append(Take()).Append(Expr()).Append(Expect("]"));
                else if (Is(":")) sb.Append(Take()).Append(Name()).Append(CallArgs());
                else if (Is("(") || Is("{") || Cur.Kind == K.String) sb.Append(CallArgs());
                else return sb.ToString();
            }
        }

        string CallArgs()
        {
            if (Cur.Kind == K.String) return Take();
            if (Is("{")) return Table();
            var sb = new StringBuilder(Expect("("));
            if (!Is(")")) sb.Append(ExpList());
            sb.Append(Expect(")"));
            return sb.ToString();
        }

        string Table()
        {
            var sb = new StringBuilder(Expect("{"));
            while (!Is("}"))
            {
                if (Is("["))
                {
                    sb.Append(Take()).Append(Expr()).Append(Expect("]")).Append(Expect("=")).Append(Expr());
                }
                else if (Cur.Kind == K.Name && Peek().Kind == K.Op && Peek().Text == "=")
                {
                    sb.Append(Take()).Append(Take()).Append(Expr());
                }
                else sb.Append(Expr());
                if (Is(",") || Is(";")) sb.Append(Take()); else break;
            }
            sb.Append(Expect("}"));
            return sb.ToString();
        }

        Ex SimpleExp()
        {
            var t = Cur;
            if (t.Kind is K.Number or K.String) { _p++; return new Ex(t.Lead, t.Text); }
            if (t.Kind == K.Keyword && t.Text is "nil" or "true" or "false") { _p++; return new Ex(t.Lead, t.Text); }
            if (t.Kind == K.Op && t.Text == "...") { _p++; return new Ex(t.Lead, t.Text); }
            if (t.Kind == K.Op && t.Text == "{") { string lead = t.Lead; string body = Table(); return new Ex(lead, body[lead.Length..]); }
            if (t.Kind == K.Keyword && t.Text == "function") { _p++; return new Ex(t.Lead, t.Text + FuncBody()); }
            string l2 = t.Lead, s = SuffixedExp();
            return new Ex(l2, s[l2.Length..]);
        }

        // binary operator priorities (left, right) as in Lua 5.3's parser; unary operators bind at 12
        static (int L, int R) Priority(string op) => op switch
        {
            "or" => (1, 1), "and" => (2, 2),
            "<" or ">" or "<=" or ">=" or "~=" or "==" => (3, 3),
            "|" => (4, 4), "~" => (5, 5), "&" => (6, 6), "<<" or ">>" => (7, 7),
            ".." => (9, 8), "+" or "-" => (10, 10),
            "*" or "/" or "//" or "%" => (11, 11),
            "^" => (14, 13),
            _ => (-1, -1),
        };
        const int UnaryPriority = 12;

        Ex Expr(int limit = 0)
        {
            Ex left;
            var t = Cur;
            if ((t.Kind == K.Keyword && t.Text == "not") || (t.Kind == K.Op && t.Text is "-" or "#" or "~"))
            {
                _p++;
                var operand = Expr(UnaryPriority);
                left = t.Text == "~"
                    ? new Ex(t.Lead, "__lua53_bnot(" + operand + ")")
                    : new Ex(t.Lead, t.Text + operand);
            }
            else left = SimpleExp();
            while (true)
            {
                var op = Cur;
                if (op.Kind is not (K.Op or K.Keyword)) break;
                var (l, r) = Priority(op.Text);
                if (l < 0 || l <= limit) break;
                _p++;
                var right = Expr(r);
                string? helper = op.Text switch
                {
                    "&" => "__lua53_band", "|" => "__lua53_bor", "~" => "__lua53_bxor", "<<" => "__lua53_shl", ">>" => "__lua53_shr",
                    "//" => "__lua53_idiv", _ => null,
                };
                left = helper == null
                    ? new Ex(left.Lead, left.Body + op.Lead + op.Text + right)
                    : new Ex(left.Lead, helper + "(" + left.Body + "," + op.Lead + right + ")");
            }
            return left;
        }
    }
}
