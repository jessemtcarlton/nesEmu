using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace NesCore.Help;

// Inline text: code spans, emphasis, links, pictures, autolinks, escapes and entities, flattened into HelpRuns.
public static partial class HelpMarkdown
{
    abstract class Node;
    sealed class TextNode(string text) : Node { public readonly string Text = text; }
    sealed class CodeNode(string text) : Node { public readonly string Text = text; }
    sealed class DelimNode(char ch, int count, bool canOpen, bool canClose) : Node
    {
        public readonly char Ch = ch;
        public readonly int Original = count;
        public readonly bool CanOpen = canOpen, CanClose = canClose;
        public int Count = count;
    }
    sealed class EmphNode(bool strong, List<Node> children) : Node { public readonly bool Strong = strong; public readonly List<Node> Children = children; }
    sealed class LinkNode(string href, List<Node> children) : Node { public readonly string Href = href; public readonly List<Node> Children = children; }
    sealed class PictureNode(string source, string alt) : Node { public readonly string Source = source, Alt = alt; }

    /// <summary>HTML elements: a tag of one of these in the text is reported (the apps do not draw HTML). Anything else in angle
    /// brackets, such as the placeholders "&lt;game&gt;" and "&lt;path&gt;", is plain text.</summary>
    static readonly HashSet<string> HtmlTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "abbr", "audio", "b", "big", "blockquote", "br", "button", "center", "code", "dd", "del", "details", "div", "dl", "dt",
        "em", "font", "form", "h1", "h2", "h3", "h4", "h5", "h6", "hr", "i", "iframe", "img", "input", "ins", "kbd", "li", "mark",
        "ol", "p", "picture", "pre", "s", "samp", "script", "small", "source", "span", "strike", "strong", "style", "sub", "summary",
        "sup", "table", "tbody", "td", "th", "thead", "tr", "tt", "u", "ul", "var", "video",
    };

    static readonly Dictionary<string, string> Entities = new(StringComparer.Ordinal)
    {
        ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = "\u00A0", ["mdash"] = "\u2014",
        ["ndash"] = "\u2013", ["hellip"] = "\u2026", ["copy"] = "\u00A9", ["times"] = "\u00D7",
    };

    [GeneratedRegex(@"^<([A-Za-z][A-Za-z0-9+.\-]{1,31}:[^\s<>]*)>")]
    private static partial Regex AutoLinkRx();
    [GeneratedRegex(@"^<([A-Za-z0-9.!#$%&'*+/=?^_`{|}~\-]+@[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?(?:\.[A-Za-z0-9](?:[A-Za-z0-9\-]*[A-Za-z0-9])?)*)>")]
    private static partial Regex MailLinkRx();
    [GeneratedRegex(@"^</?([A-Za-z][A-Za-z0-9]*)(?=[\s/>])")]
    private static partial Regex TagRx();
    [GeneratedRegex(@"^&(?:#([0-9]{1,7})|#[xX]([0-9A-Fa-f]{1,6})|([A-Za-z][A-Za-z0-9]{1,31}));")]
    private static partial Regex EntityRx();

    static bool AsciiPunct(char c) => c is >= '!' and <= '/' or >= ':' and <= '@' or >= '[' and <= '`' or >= '{' and <= '~';
    static bool Punct(char c) => char.IsPunctuation(c) || char.IsSymbol(c);

    static List<HelpRun> Inline(Reader r, string text, int line)
    {
        var nodes = Tokens(r, text, line, false);
        Emphasis(nodes);
        var runs = new List<HelpRun>();
        Flatten(nodes, HelpStyle.None, null, runs);
        return runs;
    }

    static List<Node> Tokens(Reader r, string s, int line, bool inLink)
    {
        var nodes = new List<Node>();
        var text = new StringBuilder();
        void Flush()
        {
            if (text.Length > 0) nodes.Add(new TextNode(text.ToString()));
            text.Clear();
        }
        bool struck = false;
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length && AsciiPunct(s[i + 1])) { text.Append(s[i + 1]); i += 2; continue; }
            if (c == '`')
            {
                int n = Run(s, i, '`');
                int close = FindBackticks(s, i + n, n);
                if (close < 0) { text.Append('`', n); i += n; continue; }
                string code = s[(i + n)..close];
                if (code.Length >= 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0) code = code[1..^1];
                Flush();
                nodes.Add(new CodeNode(code));
                i = close + n;
                continue;
            }
            if ((c == '[' || c == '!' && i + 1 < s.Length && s[i + 1] == '[') && !(inLink && c == '['))
            {
                int open = c == '!' ? i + 1 : i;
                if (Link(s, open, out string label, out string href, out int end))
                {
                    Flush();
                    if (c == '!') nodes.Add(new PictureNode(href, Plain(r, label, line)));
                    else
                    {
                        var inner = Tokens(r, label, line, true);
                        Emphasis(inner);
                        nodes.Add(new LinkNode(href, inner));
                    }
                    i = end;
                    continue;
                }
                if (s.AsSpan(open).StartsWith("[") && ClosingBracket(s, open) is int cb and > 0 && cb + 1 < s.Length && s[cb + 1] == '[')
                    r.Problem(line, "a reference-style link [text][name]; write it inline as [text](url)");
                text.Append(c);
                i++;
                continue;
            }
            if (c == '<')
            {
                string rest = s[i..];
                if (!inLink && AutoLinkRx().Match(rest) is { Success: true } al)
                {
                    Flush();
                    nodes.Add(new LinkNode(al.Groups[1].Value, [new TextNode(al.Groups[1].Value)]));
                    i += al.Length;
                    continue;
                }
                if (!inLink && MailLinkRx().Match(rest) is { Success: true } ml)
                {
                    Flush();
                    nodes.Add(new LinkNode("mailto:" + ml.Groups[1].Value, [new TextNode(ml.Groups[1].Value)]));
                    i += ml.Length;
                    continue;
                }
                if (TagRx().Match(rest) is { Success: true } tag && HtmlTags.Contains(tag.Groups[1].Value))
                    r.Problem(line, $"an HTML tag <{tag.Groups[1].Value}>; the apps show it as text (write it in Markdown, or put it in `code`)");
                text.Append(c);
                i++;
                continue;
            }
            if (c == '&' && EntityRx().Match(s[i..]) is { Success: true } ent)
            {
                string? value = null;
                if (ent.Groups[1].Success && int.TryParse(ent.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int dec)) value = CodePoint(dec);
                else if (ent.Groups[2].Success && int.TryParse(ent.Groups[2].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int hex)) value = CodePoint(hex);
                else if (ent.Groups[3].Success) Entities.TryGetValue(ent.Groups[3].Value, out value);
                if (value != null) { text.Append(value); i += ent.Length; continue; }
                r.Problem(line, $"an HTML entity {ent.Value} the apps do not know; write the character itself");
                text.Append(c);
                i++;
                continue;
            }
            if (c is '*' or '_')
            {
                int n = Run(s, i, c);
                char before = i > 0 ? s[i - 1] : ' ', after = i + n < s.Length ? s[i + n] : ' ';
                bool left = !char.IsWhiteSpace(after) && (!Punct(after) || char.IsWhiteSpace(before) || Punct(before));
                bool right = !char.IsWhiteSpace(before) && (!Punct(before) || char.IsWhiteSpace(after) || Punct(after));
                bool canOpen = c == '*' ? left : left && (!right || Punct(before));
                bool canClose = c == '*' ? right : right && (!left || Punct(after));
                Flush();
                nodes.Add(new DelimNode(c, n, canOpen, canClose));
                i += n;
                continue;
            }
            if (c == '~' && i + 1 < s.Length && s[i + 1] == '~' && !struck && s.IndexOf("~~", i + 2, StringComparison.Ordinal) > 0)
            {
                struck = true;
                r.Problem(line, "strikethrough (~~text~~); the apps show the tildes");
            }
            if (c == 'h' && !inLink && (i == 0 || !char.IsLetterOrDigit(s[i - 1])) && BareUrl(s, i) is int urlEnd and > 0)
            {
                string url = s[i..urlEnd];
                Flush();
                nodes.Add(new LinkNode(url, [new TextNode(url)]));
                i = urlEnd;
                continue;
            }
            text.Append(c);
            i++;
        }
        Flush();
        return nodes;
    }

    static string CodePoint(int cp) => cp is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF) ? char.ConvertFromUtf32(cp) : "\uFFFD";

    static int Run(string s, int i, char c)
    {
        int n = 0;
        while (i + n < s.Length && s[i + n] == c) n++;
        return n;
    }

    /// <summary>The start of the next run of exactly <paramref name="n"/> backticks from <paramref name="from"/>, or -1.</summary>
    static int FindBackticks(string s, int from, int n)
    {
        for (int i = from; i < s.Length; i++)
        {
            if (s[i] != '`') continue;
            int m = Run(s, i, '`');
            if (m == n) return i;
            i += m - 1;
        }
        return -1;
    }

    /// <summary>The ']' that closes the '[' at <paramref name="open"/> (nested brackets, escapes and code spans skipped), or -1.</summary>
    static int ClosingBracket(string s, int open)
    {
        int depth = 0;
        for (int i = open; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\') { i++; continue; }
            if (c == '`')
            {
                int n = Run(s, i, '`');
                int close = FindBackticks(s, i + n, n);
                i = close < 0 ? i + n - 1 : close + n - 1;
                continue;
            }
            if (c == '[') depth++;
            else if (c == ']' && --depth == 0) return i;
        }
        return -1;
    }

    /// <summary>An inline link at '[' <paramref name="open"/>: [label](destination "title"); <paramref name="end"/> is just past it.</summary>
    static bool Link(string s, int open, out string label, out string href, out int end)
    {
        label = href = "";
        end = 0;
        int close = ClosingBracket(s, open);
        if (close < 0 || close + 1 >= s.Length || s[close + 1] != '(') return false;
        label = s[(open + 1)..close];
        int k = close + 2;
        while (k < s.Length && s[k] == ' ') k++;
        var dest = new StringBuilder();
        if (k < s.Length && s[k] == '<')
        {
            for (k++; k < s.Length && s[k] != '>'; k++)
            {
                if (s[k] == '<') return false;
                if (s[k] == '\\' && k + 1 < s.Length && AsciiPunct(s[k + 1])) k++;
                dest.Append(s[k]);
            }
            if (k >= s.Length) return false;
            k++;
        }
        else
        {
            int depth = 0;
            for (; k < s.Length && s[k] != ' '; k++)
            {
                char c = s[k];
                if (c == '\\' && k + 1 < s.Length && AsciiPunct(s[k + 1])) { dest.Append(s[++k]); continue; }
                if (c == '(') depth++;
                else if (c == ')' && depth-- == 0) break;
                dest.Append(c);
            }
        }
        while (k < s.Length && s[k] == ' ') k++;
        if (k < s.Length && s[k] is '"' or '\'' or '(')
        {
            char q = s[k] == '(' ? ')' : s[k];
            int t = s.IndexOf(q, k + 1);
            if (t < 0) return false;
            k = t + 1;
            while (k < s.Length && s[k] == ' ') k++;
        }
        if (k >= s.Length || s[k] != ')') return false;
        href = dest.ToString();
        end = k + 1;
        return true;
    }

    /// <summary>The end of a bare web address (GitHub links "https://..." written in the text), or -1: trailing punctuation and
    /// an unbalanced ')' are not part of it.</summary>
    static int BareUrl(string s, int i)
    {
        if (!s.AsSpan(i).StartsWith("https://", StringComparison.Ordinal) && !s.AsSpan(i).StartsWith("http://", StringComparison.Ordinal)) return -1;
        int end = i;
        while (end < s.Length && !char.IsWhiteSpace(s[end]) && s[end] != '<' && s[end] != '`') end++;
        while (end > i)
        {
            char last = s[end - 1];
            if ("?!.,:*_~'\"".Contains(last, StringComparison.Ordinal)) { end--; continue; }
            if (last == ')' && s[i..end].Count(ch => ch == '(') < s[i..end].Count(ch => ch == ')')) { end--; continue; }
            break;
        }
        return s.IndexOf("://", i, StringComparison.Ordinal) + 3 < end ? end : -1;
    }

    /// <summary>A picture's text alternative: its label's text without markup.</summary>
    static string Plain(Reader r, string label, int line)
    {
        var nodes = Tokens(r, label, line, true);
        Emphasis(nodes);
        var runs = new List<HelpRun>();
        Flatten(nodes, HelpStyle.None, null, runs);
        return HelpRun.Plain(runs);
    }

    /// <summary>CommonMark's emphasis pass: each closing * or _ run takes the nearest opener of the same character before it
    /// (with the rule of three), one or two characters at a time; what is left is plain text.</summary>
    static void Emphasis(List<Node> nodes)
    {
        for (int c = 0; c < nodes.Count; c++)
        {
            if (nodes[c] is not DelimNode closer || !closer.CanClose || closer.Count == 0) continue;
            int o = -1;
            for (int k = c - 1; k >= 0; k--)
            {
                if (nodes[k] is not DelimNode op || op.Ch != closer.Ch || !op.CanOpen || op.Count == 0) continue;
                if ((op.CanClose || closer.CanOpen) && (op.Original + closer.Original) % 3 == 0 && !(op.Original % 3 == 0 && closer.Original % 3 == 0)) continue;
                o = k;
                break;
            }
            if (o < 0) continue;
            var opener = (DelimNode)nodes[o];
            int use = opener.Count >= 2 && closer.Count >= 2 ? 2 : 1;
            var inner = nodes.GetRange(o + 1, c - o - 1);
            nodes.RemoveRange(o + 1, c - o - 1);
            nodes.Insert(o + 1, new EmphNode(use == 2, inner));
            opener.Count -= use;
            closer.Count -= use;
            int ci = o + 2;
            if (opener.Count == 0) { nodes.RemoveAt(o); ci--; }
            if (closer.Count == 0) nodes.RemoveAt(ci);
            c = ci - 1; // the loop comes back to what follows (or to the closer, if it has characters left)
        }
    }

    static void Flatten(List<Node> nodes, HelpStyle style, string? link, List<HelpRun> runs)
    {
        foreach (var n in nodes)
        {
            switch (n)
            {
                case TextNode t: Add(runs, t.Text, style, link); break;
                case CodeNode code: Add(runs, code.Text, style | HelpStyle.Code, link); break;
                case DelimNode d when d.Count > 0: Add(runs, new string(d.Ch, d.Count), style, link); break;
                case EmphNode e: Flatten(e.Children, style | (e.Strong ? HelpStyle.Bold : HelpStyle.Italic), link, runs); break;
                case LinkNode l: Flatten(l.Children, style, l.Href, runs); break;
                case PictureNode p: runs.Add(new HelpRun { Text = p.Alt, Style = style, Link = link, PictureSource = p.Source }); break;
            }
        }
    }

    static void Add(List<HelpRun> runs, string text, HelpStyle style, string? link)
    {
        if (text.Length == 0) return;
        if (runs.Count > 0 && runs[^1] is { PictureSource: null } last && last.Style == style && last.Link == link)
            runs[^1] = new HelpRun { Text = last.Text + text, Style = style, Link = link };
        else runs.Add(new HelpRun { Text = text, Style = style, Link = link });
    }
}
