using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using NesCore.Branding;

/// <summary>
/// docsite --html: a static copy of the documentation site. Every Markdown page under docs/site, and every Markdown page in the
/// repository they link to, becomes an HTML page at the same path (README.md -> README.html, docs/site/index.md ->
/// docs/site/index.html); images they show are copied; out/style.css is the one stylesheet (colours from
/// NesCore.Branding.Theme, system fonts, no scripts, nothing fetched from elsewhere); out/index.html points to the site index.
/// The converter handles the Markdown these pages use: headings, paragraphs, lists (nested by indentation), tables, fenced
/// code, block quotes, rules, links, images, code spans, bold and italics.
/// </summary>
static partial class DocSite
{
    static int Html(string root, string outDir)
    {
        Directory.CreateDirectory(outDir);
        File.WriteAllText(Path.Combine(outDir, "style.css"), Css());
        File.WriteAllText(Path.Combine(outDir, "index.html"),
            "<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><title>BeamRacer documentation</title>" +
            "<meta http-equiv=\"refresh\" content=\"0; url=docs/site/index.html\"><link rel=\"stylesheet\" href=\"style.css\"></head>" +
            "<body><main><p><a href=\"docs/site/index.html\">BeamRacer documentation</a></p></main></body></html>\n");
        var queue = new Queue<string>(Directory.GetFiles(Path.Combine(root, "docs", "site"), "*.md", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}data{Path.DirectorySeparatorChar}", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int pages = 0, images = 0;
        while (queue.Count > 0)
        {
            string md = Path.GetFullPath(queue.Dequeue());
            if (!done.Add(md) || !File.Exists(md)) continue;
            string rel = Rel(root, md);
            if (rel.StartsWith("..", StringComparison.Ordinal)) continue; // outside the repository
            var conv = new MarkdownPage(root, md);
            string body = conv.Render(File.ReadAllLines(md));
            string target = Path.Combine(outDir, Path.ChangeExtension(rel, ".html"));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllText(target, Page(conv.Title ?? Path.GetFileNameWithoutExtension(md), body, rel));
            pages++;
            foreach (var link in conv.MarkdownLinks) queue.Enqueue(link);
            foreach (var img in conv.Images)
            {
                string r = Rel(root, img);
                if (r.StartsWith("..", StringComparison.Ordinal) || !File.Exists(img)) continue;
                string dest = Path.Combine(outDir, r);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(img, dest, true);
                images++;
            }
        }
        Console.WriteLine($"docsite --html: {pages} pages, {images} images in {outDir}");
        return 0;
    }

    /// <summary>One HTML page: the shared header with the site's sections, the converted body, the stylesheet linked relatively.</summary>
    static string Page(string title, string body, string rel)
    {
        int depth = rel.Count(c => c == '/');
        string up = string.Concat(Enumerable.Repeat("../", depth));
        string site = up + "docs/site/";
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n");
        sb.Append(CultureInfo.InvariantCulture, $"<title>{WebUtility.HtmlEncode(title)} - BeamRacer</title>\n<link rel=\"stylesheet\" href=\"{up}style.css\">\n</head>\n<body>\n");
        sb.Append("<a class=\"skip\" href=\"#content\">Skip to content</a>\n<header><nav aria-label=\"Site\">");
        sb.Append(CultureInfo.InvariantCulture, $"<a class=\"brand\" href=\"{site}index.html\">BeamRacer</a>");
        foreach (var (href, label) in new[] { ("index.html", "Platforms"), ("manual/index.html", "Manual"), ("tools/index.html", "Tools"), ("lua/index.html", "Lua"),
            ("how-we-build-cores.html", "Cores"), ("app.html", "App"), ("sdk.html", "SDK"), ("known-issues.html", "Known issues") })
            sb.Append(CultureInfo.InvariantCulture, $"<a href=\"{site}{href}\">{label}</a>");
        sb.Append("</nav></header>\n<main id=\"content\">\n").Append(body).Append("</main>\n");
        sb.Append(CultureInfo.InvariantCulture, $"<footer><p>Generated from <code>{WebUtility.HtmlEncode(rel)}</code> by <code>NesTest docsite --html</code>.</p></footer>\n</body>\n</html>\n");
        return sb.ToString();
    }

    static string Hex(uint argb) => "#" + (argb & 0xFFFFFF).ToString("x6", CultureInfo.InvariantCulture);

    /// <summary>The Night Drive palette (src/NesCore/Branding/Theme.cs). Text pairs are the ones Theme.ContrastPairs holds to WCAG AA.</summary>
    static string Css() => $$"""
        :root { color-scheme: dark; }
        * { box-sizing: border-box; }
        html { background: {{Hex(Theme.Void)}}; }
        body { margin: 0; color: {{Hex(Theme.Ink)}}; background: {{Hex(Theme.Void)}}; font: 16px/1.6 "Segoe UI", system-ui, -apple-system, Roboto, "Helvetica Neue", Arial, sans-serif; }
        header { background: {{Hex(Theme.Night)}}; border-bottom: 3px solid; border-image: linear-gradient(90deg, {{Hex(Theme.Magenta)}}, {{Hex(Theme.Orange)}}, {{Hex(Theme.Amber)}}, {{Hex(Theme.Hot)}}) 1; }
        nav { max-width: 72rem; margin: 0 auto; padding: .6rem 1rem; display: flex; flex-wrap: wrap; gap: .3rem 1.2rem; align-items: baseline; }
        nav a { color: {{Hex(Theme.Cyan)}}; text-decoration: none; }
        nav a:hover, nav a:focus { text-decoration: underline; }
        nav a.brand { color: {{Hex(Theme.Ink)}}; font-weight: 700; letter-spacing: .04em; margin-right: .6rem; }
        .skip { position: absolute; left: -999px; }
        .skip:focus { left: 1rem; top: .5rem; background: {{Hex(Theme.Raised)}}; color: {{Hex(Theme.Cyan)}}; padding: .3rem .6rem; }
        main { max-width: 72rem; margin: 0 auto; padding: 1rem 1rem 3rem; }
        footer { max-width: 72rem; margin: 0 auto; padding: 0 1rem 2rem; color: {{Hex(Theme.Dim)}}; font-size: .875rem; }
        h1, h2, h3, h4 { line-height: 1.25; margin: 1.8em 0 .5em; }
        h1 { font-size: 2rem; margin-top: .6em; }
        h2 { font-size: 1.45rem; padding-bottom: .25em; border-bottom: 1px solid {{Hex(Theme.Rim)}}; }
        h3 { font-size: 1.15rem; }
        a { color: {{Hex(Theme.Cyan)}}; }
        a:focus-visible, nav a:focus-visible { outline: 2px solid {{Hex(Theme.Cyan)}}; outline-offset: 2px; }
        p, ul, ol, table, pre, blockquote { margin: 0 0 1em; }
        li > ul, li > ol { margin: .2em 0 .2em; }
        code { font-family: "Cascadia Mono", Consolas, "SF Mono", Menlo, monospace; font-size: .9em; background: {{Hex(Theme.Raised)}}; color: {{Hex(Theme.Ink)}}; padding: .1em .3em; border-radius: 3px; }
        pre { background: {{Hex(Theme.Night)}}; border: 1px solid {{Hex(Theme.Rim)}}; padding: .8em 1em; overflow-x: auto; }
        pre code { background: none; padding: 0; }
        blockquote { border-left: 3px solid {{Hex(Theme.Edge)}}; padding: .2em 1em; color: {{Hex(Theme.Dim)}}; background: {{Hex(Theme.Night)}}; }
        .table { overflow-x: auto; margin: 0 0 1em; }
        table { border-collapse: collapse; background: {{Hex(Theme.Night)}}; font-size: .94rem; }
        th, td { border: 1px solid {{Hex(Theme.Rim)}}; padding: .35em .6em; text-align: left; vertical-align: top; }
        th { background: {{Hex(Theme.Raised)}}; }
        td.s-ok, td.s-done { color: {{Hex(Theme.Green)}}; }
        td.s-flagged, td.s-partial, td.s-in-progress { color: {{Hex(Theme.Amber)}}; }
        td.s-fails { color: {{Hex(Theme.Orange)}}; }
        td.s-unsupported, td.s-utility, td.s-not-supported, td.s-queued, td.s-not-yet-swept { color: {{Hex(Theme.Dim)}}; }
        hr { border: 0; border-top: 1px solid {{Hex(Theme.Rim)}}; margin: 2em 0; }
        img { max-width: 100%; height: auto; }
        strong { color: {{Hex(Theme.Hot)}}; }

        """;

    /// <summary>Converts one Markdown file; collects the Markdown pages and images it links to.</summary>
    sealed class MarkdownPage(string root, string file)
    {
        readonly string _dir = Path.GetDirectoryName(file)!;
        readonly Dictionary<string, int> _slugs = new(StringComparer.Ordinal);
        public string? Title { get; private set; }
        public List<string> MarkdownLinks { get; } = [];
        public List<string> Images { get; } = [];

        static readonly Regex HeadingRx = new(@"^(#{1,6})\s+(.*?)\s*#*\s*$");
        static readonly Regex ListRx = new(@"^(\s*)([-*+]|\d+[.)])\s+(.*)$");
        static readonly Regex RuleRx = new(@"^\s*([-*_])(\s*\1){2,}\s*$");
        static readonly Regex TableSepRx = new(@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)*\|?\s*$");
        static readonly Regex ImageRx = new(@"!\[([^\]]*)\]\(([^)\s]+)(?:\s+""[^""]*"")?\)");
        static readonly Regex LinkRx = new(@"\[([^\]]+)\]\(([^)\s]+)(?:\s+""[^""]*"")?\)");
        static readonly Regex AutoLinkRx = new(@"&lt;(https?://[^\s&]+)&gt;");
        static readonly Regex BoldRx = new(@"\*\*(.+?)\*\*");
        static readonly Regex ItalicRx = new(@"(?<![\w*])\*(?!\s)(.+?)(?<!\s)\*(?![\w*])");
        static readonly string[] StatusWords = ["ok", "done", "partial", "flagged", "fails", "unsupported", "utility", "not supported", "in progress", "queued", "not yet swept"];

        public string Render(string[] lines) => Blocks(lines.Select(l => l.TrimEnd()).ToList());

        string Blocks(List<string> lines)
        {
            var sb = new StringBuilder();
            int i = 0;
            while (i < lines.Count)
            {
                string line = lines[i];
                if (line.Trim().Length == 0) { i++; continue; }
                if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
                {
                    int indent = line.Length - line.TrimStart().Length;
                    var code = new List<string>();
                    for (i++; i < lines.Count && !lines[i].TrimStart().StartsWith("```", StringComparison.Ordinal); i++)
                        code.Add(lines[i].Length >= indent && lines[i][..indent].Trim().Length == 0 ? lines[i][indent..] : lines[i].TrimStart());
                    i++;
                    sb.Append("<pre><code>").Append(WebUtility.HtmlEncode(string.Join("\n", code))).Append("</code></pre>\n");
                    continue;
                }
                if (line.TrimStart().StartsWith("<!--", StringComparison.Ordinal))
                {
                    while (i < lines.Count && !lines[i].Contains("-->", StringComparison.Ordinal)) i++;
                    i++;
                    continue;
                }
                var h = HeadingRx.Match(line);
                if (h.Success)
                {
                    int level = h.Groups[1].Length;
                    string text = h.Groups[2].Value;
                    string slug = Slug(text);
                    if (_slugs.TryGetValue(slug, out int n)) { _slugs[slug] = n + 1; slug += "-" + n.ToString(CultureInfo.InvariantCulture); }
                    else _slugs[slug] = 1;
                    if (level == 1 && Title == null) Title = Regex.Replace(text, "[`*]", "");
                    sb.Append(CultureInfo.InvariantCulture, $"<h{level} id=\"{slug}\">{Inline(text)}</h{level}>\n");
                    i++;
                    continue;
                }
                if (RuleRx.IsMatch(line) && !ListRx.IsMatch(line + " x")) { sb.Append("<hr>\n"); i++; continue; }
                if (line.TrimStart().StartsWith('|') && i + 1 < lines.Count && TableSepRx.IsMatch(lines[i + 1]))
                {
                    var head = Cells(line);
                    i += 2;
                    sb.Append("<div class=\"table\"><table>\n<thead><tr>");
                    foreach (var c in head) sb.Append("<th>").Append(Inline(c)).Append("</th>");
                    sb.Append("</tr></thead>\n<tbody>\n");
                    for (; i < lines.Count && lines[i].TrimStart().StartsWith('|'); i++)
                    {
                        sb.Append("<tr>");
                        foreach (var c in Cells(lines[i]))
                        {
                            string cls = StatusWords.Contains(c.Trim()) ? $" class=\"s-{c.Trim().Replace(' ', '-')}\"" : "";
                            sb.Append(CultureInfo.InvariantCulture, $"<td{cls}>").Append(Inline(c)).Append("</td>");
                        }
                        sb.Append("</tr>\n");
                    }
                    sb.Append("</tbody></table></div>\n");
                    continue;
                }
                if (line.TrimStart().StartsWith('>'))
                {
                    var quote = new List<string>();
                    for (; i < lines.Count && lines[i].TrimStart().StartsWith('>'); i++)
                    {
                        string q = lines[i].TrimStart()[1..];
                        quote.Add(q.StartsWith(' ') ? q[1..] : q);
                    }
                    sb.Append("<blockquote>\n").Append(Blocks(quote)).Append("</blockquote>\n");
                    continue;
                }
                if (ListRx.IsMatch(line))
                {
                    var block = new List<string>();
                    int baseIndent = line.Length - line.TrimStart().Length;
                    for (; i < lines.Count; i++)
                    {
                        string l = lines[i];
                        if (l.Trim().Length == 0)
                        {
                            // a blank line ends the list unless the list (or an item's continuation) goes on after it
                            int next = i + 1;
                            if (next < lines.Count && (ListRx.IsMatch(lines[next]) && Indent(lines[next]) >= baseIndent || Indent(lines[next]) > baseIndent && lines[next].Trim().Length > 0))
                                continue;
                            break;
                        }
                        if (Indent(l) < baseIndent || (Indent(l) == baseIndent && !ListRx.IsMatch(l) && block.Count > 0 && IsBlockStart(l))) break;
                        block.Add(l);
                    }
                    sb.Append(RenderList(block, baseIndent));
                    continue;
                }
                var para = new List<string>();
                for (; i < lines.Count && lines[i].Trim().Length > 0 && (para.Count == 0 || !IsBlockStart(lines[i])); i++) para.Add(lines[i].Trim());
                string ptext = string.Join(" ", para);
                if (ptext.StartsWith('<') && !ptext.StartsWith("<http", StringComparison.Ordinal)) sb.Append(ptext).Append('\n'); // raw HTML block
                else sb.Append("<p>").Append(Inline(ptext)).Append("</p>\n");
            }
            return sb.ToString();
        }

        static int Indent(string l) => l.Length - l.TrimStart().Length;

        static bool IsBlockStart(string l)
        {
            string t = l.TrimStart();
            return t.StartsWith('#') || t.StartsWith("```", StringComparison.Ordinal) || t.StartsWith('|') || t.StartsWith('>') || ListRx.IsMatch(l) || RuleRx.IsMatch(l);
        }

        string RenderList(List<string> block, int baseIndent)
        {
            bool ordered = char.IsDigit(ListRx.Match(block[0]).Groups[2].Value[0]);
            var sb = new StringBuilder(ordered ? "<ol>\n" : "<ul>\n");
            var items = new List<List<string>>();
            foreach (var l in block)
            {
                var m = ListRx.Match(l);
                if (m.Success && Indent(l) <= baseIndent + 1) items.Add([m.Groups[3].Value]);
                else if (items.Count > 0)
                {
                    // continuation or nested content: strip the item's indentation (marker width, at most 4)
                    int strip = Math.Min(Indent(l), baseIndent + Math.Min(4, Math.Max(2, Indent(l) - baseIndent)));
                    items[^1].Add(l.Trim().Length == 0 ? "" : l[Math.Min(strip, Indent(l))..]);
                }
            }
            foreach (var item in items)
            {
                // the first line and plain continuation lines form the item's text; anything after them is rendered as blocks
                int k = 1;
                while (k < item.Count && item[k].Length > 0 && !IsBlockStart(item[k])) k++;
                string text = string.Join(" ", item.Take(k).Select(s => s.Trim()));
                sb.Append("<li>").Append(Inline(text));
                if (k < item.Count) sb.Append('\n').Append(Blocks(item.Skip(k).ToList()));
                sb.Append("</li>\n");
            }
            return sb.Append(ordered ? "</ol>\n" : "</ul>\n").ToString();
        }

        static List<string> Cells(string row)
        {
            string r = row.Trim();
            if (r.StartsWith('|')) r = r[1..];
            if (r.EndsWith('|') && !r.EndsWith("\\|", StringComparison.Ordinal)) r = r[..^1];
            var cells = new List<string>();
            var sb = new StringBuilder();
            bool code = false;
            for (int i = 0; i < r.Length; i++)
            {
                char c = r[i];
                if (c == '\\' && i + 1 < r.Length && r[i + 1] == '|') { sb.Append('|'); i++; }
                else if (c == '`') { code = !code; sb.Append(c); }
                else if (c == '|' && !code) { cells.Add(sb.ToString().Trim()); sb.Clear(); }
                else sb.Append(c);
            }
            cells.Add(sb.ToString().Trim());
            return cells;
        }

        /// <summary>Inline Markdown: code spans are kept literal (set aside as placeholders, so links and bold text may contain
        /// them); the rest is HTML-escaped, then images, links, bold, italics. The br tag the generated tables use passes through.</summary>
        string Inline(string text)
        {
            var codes = new List<string>();
            var sb = new StringBuilder();
            var parts = text.Split('`');
            for (int i = 0; i < parts.Length; i++)
            {
                if (i % 2 == 1 && i < parts.Length - 1)
                {
                    sb.Append('\u0001').Append(codes.Count.ToString(CultureInfo.InvariantCulture)).Append('\u0002');
                    codes.Add("<code>" + WebUtility.HtmlEncode(parts[i]) + "</code>");
                }
                else sb.Append(WebUtility.HtmlEncode(i % 2 == 1 ? "`" + parts[i] : parts[i]));
            }
            string s = sb.ToString().Replace("&lt;br&gt;", "<br>", StringComparison.Ordinal);
            s = ImageRx.Replace(s, m => $"<img src=\"{Href(Plain(m.Groups[2].Value, codes), true)}\" alt=\"{m.Groups[1].Value}\">");
            s = LinkRx.Replace(s, m => $"<a href=\"{Href(Plain(m.Groups[2].Value, codes), false)}\">{m.Groups[1].Value}</a>");
            s = AutoLinkRx.Replace(s, m => $"<a href=\"{m.Groups[1].Value}\">{m.Groups[1].Value}</a>");
            s = BoldRx.Replace(s, "<strong>$1</strong>");
            s = ItalicRx.Replace(s, "<em>$1</em>");
            return PlaceholderRx.Replace(s, m => codes[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)]);
        }

        static readonly Regex PlaceholderRx = new("\u0001([0-9]+)\u0002");

        /// <summary>A link target as written: placeholders back to their code text, HTML escapes undone.</summary>
        static string Plain(string s, List<string> codes) =>
            WebUtility.HtmlDecode(PlaceholderRx.Replace(s, m => Regex.Replace(codes[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)], "</?code>", "")));

        /// <summary>Link target in the HTML copy: .md pages become .html (and are converted too), images are copied, others stay.</summary>
        string Href(string url, bool image)
        {
            if (url.StartsWith('#') || url.Contains("://", StringComparison.Ordinal) || url.StartsWith("mailto:", StringComparison.Ordinal))
                return WebUtility.HtmlEncode(url);
            int hash = url.IndexOf('#', StringComparison.Ordinal);
            string path = hash >= 0 ? url[..hash] : url, anchor = hash >= 0 ? url[hash..] : "";
            string full = Path.GetFullPath(Path.Combine(_dir, Uri.UnescapeDataString(path).Replace('/', Path.DirectorySeparatorChar)));
            if (image) { Images.Add(full); return WebUtility.HtmlEncode(url); }
            if (path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && !Rel(root, full).StartsWith("..", StringComparison.Ordinal))
            {
                MarkdownLinks.Add(full);
                return WebUtility.HtmlEncode(path[..^3] + ".html" + anchor);
            }
            return WebUtility.HtmlEncode(url);
        }
    }
}
