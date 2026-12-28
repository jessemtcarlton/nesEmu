using System.Text;
using System.Text.RegularExpressions;

namespace NesCore.Help;

/// <summary>
/// BeamRacer's own Markdown reader for the help pages: the part of CommonMark and GitHub's tables that the documentation uses.
/// Blocks: ATX headings, paragraphs, fenced and indented code, bullet and numbered lists (nested, with lazy continuation
/// lines), pipe tables, pictures on a line of their own, rules and HTML comments (dropped). Inline: code spans, bold and
/// italics (the CommonMark delimiter rules for * and _), links, autolinks and bare web addresses, backslash escapes and a few
/// entities. Anything else (block quotes, setext headings, HTML, reference links, strikethrough, pictures inside text) is
/// shown as plain text and reported in <see cref="HelpPage.Problems"/>, which helptest turns into failures.
/// </summary>
public static partial class HelpMarkdown
{
    /// <summary>A source line after tab expansion, with its 1-based number in the file.</summary>
    readonly record struct Src(string Text, int No);

    /// <summary>One file being read: its problems and the anchors given so far.</summary>
    sealed class Reader(string path)
    {
        public readonly string Path = path;
        public readonly List<HelpProblem> Problems = [];
        public readonly Dictionary<string, int> Slugs = new(StringComparer.Ordinal);
        public readonly HashSet<string> Anchors = new(StringComparer.Ordinal);
        public string? Title;

        public void Problem(int line, string message) => Problems.Add(new HelpProblem(Path, line, message));
    }

    /// <summary>Reads a Markdown page. <paramref name="path"/> is the page's path under docs/site (for messages and links).</summary>
    public static HelpPage Parse(string path, string text)
    {
        var r = new Reader(path);
        var blocks = Blocks(r, Lines(text));
        return new HelpPage
        {
            Path = path,
            Title = r.Title ?? System.IO.Path.GetFileNameWithoutExtension(path),
            Blocks = blocks,
            Anchors = r.Anchors,
            Problems = r.Problems,
        };
    }

    /// <summary>A script or other text file as a page: its name as the title and the whole text as one code block.</summary>
    public static HelpPage PlainFile(string path, string text, string language) => new()
    {
        Path = path,
        Title = System.IO.Path.GetFileName(path),
        Blocks =
        [
            new HelpBlock.Heading { Level = 1, Text = [new HelpRun { Text = System.IO.Path.GetFileName(path) }], Anchor = "", Line = 1 },
            new HelpBlock.CodeBlock { Language = language, Text = text.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n'), Line = 1 },
        ],
    };

    static List<Src> Lines(string text)
    {
        var raw = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var lines = new List<Src>(raw.Length);
        for (int i = 0; i < raw.Length; i++) lines.Add(new Src(ExpandTabs(raw[i]).TrimEnd(), i + 1));
        if (lines.Count > 0 && lines[^1].Text.Length == 0) lines.RemoveAt(lines.Count - 1);
        return lines;
    }

    static string ExpandTabs(string s)
    {
        if (!s.Contains('\t', StringComparison.Ordinal)) return s;
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            if (c == '\t') sb.Append(' ', 4 - sb.Length % 4);
            else sb.Append(c);
        }
        return sb.ToString();
    }

    static int Indent(string s)
    {
        int n = 0;
        while (n < s.Length && s[n] == ' ') n++;
        return n;
    }

    static bool Blank(string s) => s.Length == 0 || Indent(s) == s.Length;

    [GeneratedRegex(@"^(#{1,6})(?:[ ]+(.*?))?(?:[ ]+#+)?[ ]*$")]
    private static partial Regex HeadingRx();
    [GeneratedRegex(@"^([-*_])(?:[ ]*\1){2,}[ ]*$")]
    private static partial Regex RuleRx();
    [GeneratedRegex(@"^(`{3,}|~{3,})(.*)$")]
    private static partial Regex FenceRx();
    [GeneratedRegex(@"^(?:([-*+])|([0-9]{1,9})([.)]))(?:([ ]+)(.*))?$")]
    private static partial Regex ItemRx();
    [GeneratedRegex(@"^\|?[ ]*:?-+:?[ ]*(?:\|[ ]*:?-+:?[ ]*)*\|?$")]
    private static partial Regex TableSepRx();
    [GeneratedRegex(@"^(?:=+|-+)[ ]*$")]
    private static partial Regex SetextRx();
    [GeneratedRegex(@"^\[[^\]]+\]:[ ]")]
    private static partial Regex RefDefRx();

    /// <summary>A list marker at the start of <paramref name="t"/> (indentation already removed): the marker's kind
    /// ('-', '*', '+', '.' or ')'), its number, its width with the spaces after it, and whether the item is empty.</summary>
    static bool Item(string t, out char kind, out int number, out int width, out bool empty)
    {
        kind = '\0'; number = 0; width = 0; empty = false;
        var m = ItemRx().Match(t);
        if (!m.Success) return false;
        int marker;
        if (m.Groups[1].Success) { kind = m.Groups[1].Value[0]; marker = 1; }
        else
        {
            kind = m.Groups[3].Value[0];
            number = int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
            marker = m.Groups[2].Length + 1;
        }
        empty = !m.Groups[5].Success || m.Groups[5].Length == 0;
        int spaces = m.Groups[4].Success ? m.Groups[4].Length : 0;
        // five spaces or more after the marker: the content is one space in (and starts as indented code)
        width = marker + (empty || spaces > 4 ? 1 : spaces);
        return true;
    }

    /// <summary>Whether a line (indentation up to 3 removed) starts a block that ends a paragraph before it.</summary>
    static bool Interrupts(string line)
    {
        if (Indent(line) > 3) return false;
        string t = line.TrimStart();
        if (t.StartsWith('>') || t.StartsWith("<!--", StringComparison.Ordinal) || FenceRx().IsMatch(t) || HeadingRx().IsMatch(t) || RuleRx().IsMatch(t)) return true;
        // a list interrupts a paragraph unless it is empty or a numbered list not starting at 1 (CommonMark)
        return Item(t, out char kind, out int number, out _, out bool empty) && !empty && (kind is '-' or '*' or '+' || number == 1);
    }

    static bool IsTableStart(List<Src> lines, int i) =>
        i + 1 < lines.Count && lines[i].Text.Contains('|', StringComparison.Ordinal) && Indent(lines[i].Text) <= 3
        && TableSepRx().IsMatch(lines[i + 1].Text.Trim()) && lines[i + 1].Text.Contains('-', StringComparison.Ordinal)
        && (lines[i].Text.Contains('|', StringComparison.Ordinal) || lines[i + 1].Text.Contains('|', StringComparison.Ordinal))
        && Cells(lines[i].Text).Count == Cells(lines[i + 1].Text).Count;

    static List<HelpBlock> Blocks(Reader r, List<Src> lines)
    {
        var blocks = new List<HelpBlock>();
        int i = 0;
        while (i < lines.Count)
        {
            var line = lines[i];
            if (Blank(line.Text)) { i++; continue; }
            int ind = Indent(line.Text);
            string t = line.Text[ind..];
            if (ind >= 4)
            {
                // indented code: until a line indented less (blank lines inside belong to it)
                var code = new List<string>();
                for (; i < lines.Count && (Blank(lines[i].Text) || Indent(lines[i].Text) >= 4); i++) code.Add(Blank(lines[i].Text) ? "" : lines[i].Text[4..]);
                while (code.Count > 0 && code[^1].Length == 0) code.RemoveAt(code.Count - 1);
                blocks.Add(new HelpBlock.CodeBlock { Text = string.Join("\n", code), Line = line.No });
                continue;
            }
            var fence = FenceRx().Match(t);
            if (fence.Success && !(fence.Groups[1].Value[0] == '`' && fence.Groups[2].Value.Contains('`', StringComparison.Ordinal)))
            {
                string mark = fence.Groups[1].Value;
                var code = new List<string>();
                bool closed = false;
                for (i++; i < lines.Count; i++)
                {
                    string l = lines[i].Text;
                    string lt = l.TrimStart();
                    if (Indent(l) <= 3 && lt.Length >= mark.Length && lt.TrimEnd().All(c => c == mark[0]) && lt.StartsWith(mark, StringComparison.Ordinal))
                    {
                        closed = true;
                        i++;
                        break;
                    }
                    int strip = Math.Min(ind, Indent(l));
                    code.Add(l[strip..]);
                }
                if (!closed) r.Problem(line.No, "a code block whose closing " + mark + " is missing");
                blocks.Add(new HelpBlock.CodeBlock { Language = fence.Groups[2].Value.Trim(), Text = string.Join("\n", code), Line = line.No });
                continue;
            }
            if (t.StartsWith("<!--", StringComparison.Ordinal))
            {
                // a comment for the documentation's authors: not shown
                while (i < lines.Count && !lines[i].Text.Contains("-->", StringComparison.Ordinal)) i++;
                i++;
                continue;
            }
            var h = HeadingRx().Match(t);
            if (h.Success)
            {
                blocks.Add(Heading(r, h.Groups[1].Length, h.Groups[2].Value, line.No));
                i++;
                continue;
            }
            if (RuleRx().IsMatch(t))
            {
                blocks.Add(new HelpBlock.Rule { Line = line.No });
                i++;
                continue;
            }
            if (t.StartsWith('>'))
            {
                r.Problem(line.No, "a block quote (> at the start of a line); the apps show it as plain text. If it is a wrapped line, move the > off the start of the line");
                var quote = new List<Src>();
                for (; i < lines.Count && !Blank(lines[i].Text) && lines[i].Text.TrimStart().StartsWith('>'); i++)
                {
                    string q = lines[i].Text.TrimStart()[1..];
                    quote.Add(lines[i] with { Text = q.StartsWith(' ') ? q[1..] : q });
                }
                blocks.AddRange(Blocks(r, quote));
                continue;
            }
            if (IsTableStart(lines, i))
            {
                blocks.Add(Table(r, lines, ref i));
                continue;
            }
            if (Item(t, out _, out _, out _, out _))
            {
                blocks.Add(List(r, lines, ref i));
                continue;
            }
            if (RefDefRx().IsMatch(t))
                r.Problem(line.No, "a reference link definition ([name]: url); write the link inline as [text](url)");
            blocks.Add(Paragraph(r, lines, ref i));
        }
        return blocks;
    }

    static HelpBlock.Heading Heading(Reader r, int level, string text, int no)
    {
        var runs = Inline(r, text, no);
        string plain = HelpRun.Plain(runs);
        string anchor = HelpAnchors.Unique(HelpAnchors.Slug(plain), r.Slugs);
        r.Anchors.Add(anchor);
        if (level == 1 && r.Title == null) r.Title = plain;
        return new HelpBlock.Heading { Level = level, Text = runs, Anchor = anchor, Line = no };
    }

    static HelpBlock Paragraph(Reader r, List<Src> lines, ref int i)
    {
        int first = lines[i].No;
        var text = new List<string>();
        for (; i < lines.Count; i++)
        {
            string l = lines[i].Text;
            if (Blank(l)) break;
            if (text.Count > 0)
            {
                if (Indent(l) <= 3 && SetextRx().IsMatch(l.Trim()))
                {
                    r.Problem(lines[i].No, "a heading underlined with = or - (setext); write it with # instead");
                    i++;
                    break;
                }
                if (Interrupts(l) || IsTableStart(lines, i)) break;
            }
            text.Add(l.Trim());
        }
        string joined = string.Join(" ", text);
        var runs = Inline(r, joined, first);
        // a picture alone in its paragraph is a picture block
        if (runs.Count == 1 && runs[0].PictureSource is { } src) return new HelpBlock.Picture { Source = src, Alt = runs[0].Text, Line = first };
        if (runs.Any(p => p.PictureSource != null)) r.Problem(first, "a picture inside a paragraph; put ![text](file) on a line of its own");
        return new HelpBlock.Paragraph { Text = runs, Line = first };
    }

    static HelpBlock.ItemList List(Reader r, List<Src> lines, ref int i)
    {
        int first = lines[i].No;
        Item(lines[i].Text.TrimStart(), out char kind, out int start, out _, out _);
        bool ordered = kind is '.' or ')';
        var items = new List<IReadOnlyList<HelpBlock>>();
        while (i < lines.Count)
        {
            string line = lines[i].Text;
            int ind = Indent(line);
            if (ind > 3 || !Item(line[ind..], out char k, out _, out int width, out _) || k != kind) break;
            int w = ind + width;
            var body = new List<Src> { lines[i] with { Text = line.Length > w ? line[w..] : "" } };
            bool lastBlank = false, inFence = FenceRx().IsMatch(body[0].Text.TrimStart());
            for (i++; i < lines.Count; i++)
            {
                string l = lines[i].Text;
                if (Blank(l)) { body.Add(lines[i] with { Text = "" }); lastBlank = true; continue; }
                if (Indent(l) >= w)
                {
                    string inner = l[w..];
                    if (FenceRx().IsMatch(inner.TrimStart()) && Indent(inner) <= 3) inFence = !inFence;
                    body.Add(lines[i] with { Text = inner });
                    lastBlank = false;
                    continue;
                }
                // indented less than the item's text: a lazy continuation of its paragraph, or the end of the item
                // (any list marker ends the item here: a sibling, even a numbered one not at 1, which could not interrupt a paragraph)
                if (lastBlank || inFence || Interrupts(l) || l.TrimStart().StartsWith('|') || IsTableStart(lines, i)
                    || (Indent(l) <= 3 && Item(l.TrimStart(), out _, out _, out _, out bool emptyItem) && !emptyItem)) break;
                body.Add(lines[i] with { Text = l.TrimStart() });
            }
            items.Add(Blocks(r, body));
            // blank lines between items keep the list going; anything else after them ends it
            int next = i;
            while (next < lines.Count && Blank(lines[next].Text)) next++;
            if (next < lines.Count && Indent(lines[next].Text) <= 3 && Item(lines[next].Text.TrimStart(), out char nk, out _, out _, out _) && nk == kind) i = next;
            else break;
        }
        return new HelpBlock.ItemList { Ordered = ordered, Start = ordered ? start : 1, Items = items, Line = first };
    }

    static HelpBlock.Table Table(Reader r, List<Src> lines, ref int i)
    {
        int first = lines[i].No;
        var head = Cells(lines[i].Text);
        var align = Cells(lines[i + 1].Text).Select(c =>
        {
            string s = c.Trim();
            return s.StartsWith(':') && s.EndsWith(':') ? HelpAlign.Center : s.EndsWith(':') ? HelpAlign.Right : HelpAlign.Left;
        }).ToList();
        var header = head.Select(c => (IReadOnlyList<HelpRun>)Inline(r, c, first)).ToList();
        var rows = new List<IReadOnlyList<IReadOnlyList<HelpRun>>>();
        for (i += 2; i < lines.Count && !Blank(lines[i].Text); i++)
        {
            string l = lines[i].Text;
            if (!l.Contains('|', StringComparison.Ordinal) || Interrupts(l))
            {
                r.Problem(lines[i].No, "a line straight after a table without a | (GitHub makes it a table row); leave a blank line after the table");
                break;
            }
            var cells = Cells(l);
            if (cells.Count > head.Count)
                r.Problem(lines[i].No, $"a table row with {cells.Count} cells under a header of {head.Count}; the extra cells are not shown (a | inside `code` needs \\|)");
            var row = new List<IReadOnlyList<HelpRun>>(head.Count);
            for (int c = 0; c < head.Count; c++) row.Add(c < cells.Count ? Inline(r, cells[c], lines[i].No) : []);
            rows.Add(row);
        }
        return new HelpBlock.Table { Header = header, Align = align, Rows = rows, Line = first };
    }

    /// <summary>A table row's cells: split at every | that is not escaped (inside code spans too, as GitHub does), with "\|"
    /// turned into a plain |.</summary>
    static List<string> Cells(string row)
    {
        string s = row.Trim();
        if (s.StartsWith('|')) s = s[1..];
        if (s.EndsWith('|') && !s.EndsWith("\\|", StringComparison.Ordinal)) s = s[..^1];
        var cells = new List<string>();
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length && s[i + 1] == '|') { sb.Append('|'); i++; }
            else if (s[i] == '|') { cells.Add(sb.ToString().Trim()); sb.Clear(); }
            else sb.Append(s[i]);
        }
        cells.Add(sb.ToString().Trim());
        return cells;
    }
}
