using System.Text;
using System.Text.RegularExpressions;
using NesCore.Help;
using NesEmu;

/// <summary>
/// helptest [--root &lt;repo&gt;] [--verbose]: the in-app help (NesCore.Help, embedded by src/Help.props in BeamRacer.Host and
/// NesAndroid). Fails on: a page the help is missing or holds out of date (compared with docs/site), any Markdown the reader
/// does not support, a broken link between pages, an anchor no heading has, a missing picture, a link to a documentation page
/// or repository file that does not exist, a context-help target (NesCore.Help.HelpTopics) with no such page or heading, a
/// topic no app uses, search not finding known terms, and the reader's own cases (synthetic pages). It also proves the checks
/// themselves on a help built broken on purpose: each fault must be reported.
/// </summary>
static class HelpTest
{
    static int _fail, _pass;

    static void Check(bool ok, string what)
    {
        if (ok) { _pass++; return; }
        _fail++;
        Console.WriteLine("FAIL  help: " + what);
    }

    public static int Run(string[] args)
    {
        string root = FindRoot(Directory.GetCurrentDirectory());
        bool verbose = args.Contains("--verbose");
        for (int i = 1; i < args.Length - 1; i++)
            if (args[i] == "--root") root = Path.GetFullPath(args[++i]);
        var lib = HelpContent.Library;
        Embedded(lib, root);
        var found = Audit(lib, root, topics: true);
        foreach (var f in found) Check(false, f);
        int links = lib.Pages.Sum(p => HelpLibrary.Links(p.Blocks).Count());
        int pictures = lib.Pages.Sum(p => AllBlocks(p.Blocks).OfType<HelpBlock.Picture>().Count());
        Contents(lib, verbose);
        TopicsUsed(root);
        SettingsPages(lib);
        Search(lib, verbose);
        Reader();
        Mutations();
        if (verbose)
            foreach (var p in lib.Pages) Console.WriteLine($"  {p.Path,-34} {p.Blocks.Count,4} blocks  {p.Anchors.Count,3} anchors  \"{p.Title}\"");
        Console.WriteLine($"helptest: {lib.Pages.Count} pages, {links} links, {pictures} pictures, {HelpTopics.All.Count} context topics: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }

    static string FindRoot(string dir)
    {
        for (var d = new DirectoryInfo(dir); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "NesEmu.slnx"))) return d.FullName;
        return dir;
    }

    /// <summary>Every page, script and picture of docs/site's manual, tools and lua folders (and the manual's pictures) is in
    /// the build, byte for byte: a build made before a documentation change would show old help.</summary>
    static void Embedded(HelpLibrary lib, string root)
    {
        string site = Path.Combine(root, "docs", "site");
        if (!Directory.Exists(site)) { Check(false, "docs/site not found under " + root + " (use --root)"); return; }
        var want = new List<string>();
        foreach (var part in HelpLibrary.Parts)
            want.AddRange(Directory.GetFiles(Path.Combine(site, part), "*.*", SearchOption.AllDirectories)
                .Where(f => f.EndsWith(".md", StringComparison.Ordinal) || f.EndsWith(".lua", StringComparison.Ordinal)));
        want.AddRange(Directory.GetFiles(Path.Combine(site, "img"), "*.png", SearchOption.AllDirectories));
        foreach (var file in want)
        {
            string rel = Path.GetRelativePath(site, file).Replace('\\', '/');
            bool has = lib.Files.Contains(rel);
            Check(has, $"{rel} is not embedded (src/Help.props)");
            if (!has) continue;
            byte[] disk = File.ReadAllBytes(file);
            byte[]? built = rel.EndsWith(".png", StringComparison.Ordinal) ? lib.Picture(rel) : null;
            if (built != null) Check(built.AsSpan().SequenceEqual(disk), $"{rel}: the embedded picture differs from docs/site (rebuild)");
            else if (lib.Page(rel) is { } page && rel.EndsWith(".md", StringComparison.Ordinal))
            {
                var fresh = HelpMarkdown.Parse(rel, Encoding.UTF8.GetString(disk));
                Check(Describe(fresh) == Describe(page), $"{rel}: the embedded page differs from docs/site (rebuild BeamRacer.Host)");
            }
        }
        foreach (var f in lib.Files)
            Check(!f.StartsWith("compat/", StringComparison.Ordinal) && f is not ("index.md" or "known-issues.md" or "improvements.md"), $"{f}: a generated statistics page is embedded");
    }

    /// <summary>A page's structure and text, for comparing two parses.</summary>
    static string Describe(HelpPage p)
    {
        var sb = new StringBuilder();
        foreach (var b in AllBlocks(p.Blocks)) sb.Append(b.GetType().Name).Append(b.Line).Append('|');
        foreach (var t in HelpLibrary.Texts(p.Blocks)) sb.Append(HelpRun.Plain(t)).Append('|');
        return sb.ToString();
    }

    static IEnumerable<HelpBlock> AllBlocks(IEnumerable<HelpBlock> blocks)
    {
        foreach (var b in blocks)
        {
            yield return b;
            if (b is HelpBlock.ItemList l)
                foreach (var item in l.Items)
                    foreach (var inner in AllBlocks(item)) yield return inner;
        }
    }

    /// <summary>
    /// What is wrong with a help: unsupported Markdown, broken links and anchors, missing pictures, links to repository files
    /// that do not exist (when <paramref name="root"/> is given), contents entries and context topics that go nowhere. The
    /// same audit runs on the real help and on the broken-on-purpose one (<see cref="Mutations"/>).
    /// </summary>
    static List<string> Audit(HelpLibrary lib, string? root, bool topics = false)
    {
        var found = new List<string>();
        var otherAnchors = new Dictionary<string, IReadOnlySet<string>?>(StringComparer.Ordinal);
        foreach (var page in lib.Pages)
        {
            foreach (var p in page.Problems) found.Add("unsupported Markdown: " + p);
            foreach (var b in AllBlocks(page.Blocks))
            {
                if (b is HelpBlock.Picture pic)
                {
                    var t = lib.Resolve(page.Path, pic.Source);
                    var data = t.Kind == HelpTargetKind.Page ? lib.Picture(t.Path) : null;
                    if (data == null) found.Add($"{page.Path}:{b.Line}: missing picture {pic.Source}");
                    else if (!IsPicture(data)) found.Add($"{page.Path}:{b.Line}: {pic.Source} is not a PNG or JPEG");
                    if (pic.Alt.Trim().Length == 0) found.Add($"{page.Path}:{b.Line}: picture {pic.Source} has no text alternative");
                }
            }
            foreach (var runs in HelpLibrary.Texts(page.Blocks))
                foreach (var r in runs)
                {
                    if (r.Link == null) continue;
                    var t = lib.Resolve(page.Path, r.Link);
                    string where = $"{page.Path}: link \"{r.Text}\" ({r.Link})";
                    switch (t.Kind)
                    {
                        case HelpTargetKind.Missing:
                            found.Add(where + ": no such page in the help");
                            break;
                        case HelpTargetKind.Page when !t.AnchorFound:
                            found.Add(where + $": {t.Path} has no heading #{t.Anchor}");
                            break;
                        case HelpTargetKind.External when root != null && t.Path.Length > 0:
                            string file = Path.Combine(root, t.Path.Replace('/', Path.DirectorySeparatorChar));
                            if (!File.Exists(file) && !Directory.Exists(file)) { found.Add(where + $": {t.Path} does not exist in the repository"); break; }
                            if (t.Anchor.Length > 0 && file.EndsWith(".md", StringComparison.Ordinal))
                            {
                                if (!otherAnchors.TryGetValue(t.Path, out var anchors))
                                    otherAnchors[t.Path] = anchors = HelpMarkdown.Parse(t.Path, File.ReadAllText(file)).Anchors;
                                if (anchors != null && !anchors.Contains(t.Anchor)) found.Add(where + $": {t.Path} has no heading #{t.Anchor}");
                            }
                            break;
                    }
                }
        }
        foreach (var node in Flatten(lib.Contents))
        {
            var t = lib.Topic(node.Target);
            if (t.Kind != HelpTargetKind.Page) found.Add($"contents entry \"{node.Title}\" goes nowhere ({node.Target})");
        }
        if (topics)
            foreach (var (name, target) in HelpTopics.All)
                if (lib.Topic(target).Kind != HelpTargetKind.Page) found.Add($"context help {name} = {target}: no such page or heading");
        // each page of the Settings window has its own topic: its heading on the window's manual page
        if (topics)
            foreach (var page in NesEmu.SettingsModel.Pages)
                if (lib.Topic(HelpTopics.SettingsPage(page.Title)).Kind != HelpTargetKind.Page) found.Add($"Settings page {page.Title}: no heading {HelpTopics.SettingsPage(page.Title)}");
        return found;
    }

    static bool IsPicture(byte[] d) =>
        d.Length > 8 && (d[0] == 0x89 && d[1] == (byte)'P' && d[2] == (byte)'N' && d[3] == (byte)'G' || d[0] == 0xFF && d[1] == 0xD8);

    static IEnumerable<HelpContentsNode> Flatten(IEnumerable<HelpContentsNode> nodes)
    {
        foreach (var n in nodes)
        {
            yield return n;
            foreach (var c in Flatten(n.Children)) yield return c;
        }
    }

    /// <summary>The contents: the three parts in order, each page of a part's folder under it, the index's own order kept.</summary>
    static void Contents(HelpLibrary lib, bool verbose)
    {
        Check(lib.Contents.Select(c => c.Page).SequenceEqual(HelpLibrary.Parts.Select(p => p + "/index.md")), "contents: the manual, the tool tutorials and the Lua manual, in that order");
        foreach (var part in lib.Contents)
        {
            string folder = part.Page[..part.Page.IndexOf('/', StringComparison.Ordinal)];
            var pages = lib.Pages.Where(p => p.Path.StartsWith(folder + "/", StringComparison.Ordinal) && p.Path.EndsWith(".md", StringComparison.Ordinal) && p.Path != part.Page).Select(p => p.Path).ToHashSet();
            Check(part.Children.Select(c => c.Page).ToHashSet().SetEquals(pages), $"contents: {part.Title} lists every page of {folder}/");
            if (verbose) Console.WriteLine($"  {part.Title}: " + string.Join(", ", part.Children.Select(c => Path.GetFileNameWithoutExtension(c.Page))));
        }
        var manual = lib.Contents.FirstOrDefault(c => c.Page == "manual/index.md");
        int install = manual?.Children.ToList().FindIndex(c => c.Page == "manual/installing.md") ?? -1;
        int trouble = manual?.Children.ToList().FindIndex(c => c.Page == "manual/troubleshooting.md") ?? -1;
        Check(install == 0 && trouble > install, "contents: the manual's pages in its index's order (installing first, troubleshooting after it)");
    }

    /// <summary>Every context topic is used by an app (a topic nobody opens is a map entry that went stale).</summary>
    static void TopicsUsed(string root)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dir in new[] { "src/NesEmu", "src/NesAndroid", "src/BeamRacer.Avalonia" })
        {
            string full = Path.Combine(root, dir);
            if (!Directory.Exists(full)) continue;
            foreach (var f in Directory.GetFiles(full, "*.cs", SearchOption.AllDirectories))
                foreach (Match m in Regex.Matches(File.ReadAllText(f), @"HelpTopics\.([A-Za-z0-9]+)")) used.Add(m.Groups[1].Value);
        }
        foreach (var (name, _) in HelpTopics.All)
            Check(used.Contains(name), $"context help {name} is used by no app (src/NesEmu/ContextHelp.cs, src/NesAndroid)");
    }

    /// <summary>Search finds known terms on the pages that explain them, and nothing for words no page has.</summary>
    /// <summary>The Windows Settings window's plugin platform pages share one heading, as the model's pages have theirs
    /// (checked with the context topics).</summary>
    static void SettingsPages(HelpLibrary lib)
    {
        string target = HelpTopics.SettingsPage("Plugin platforms");
        Check(lib.Topic(target).Kind == HelpTargetKind.Page, $"the plugin platforms' Settings pages: {target} is a heading of the help");
        Check(NesEmu.SettingsModel.Pages.Select(p => HelpTopics.SettingsPage(p.Title)).Distinct().Count() == NesEmu.SettingsModel.Pages.Count,
            "each page of the Settings window has a heading of its own");
    }

    static void Search(HelpLibrary lib, bool verbose)
    {
        (string Query, string Page)[] known =
        [
            ("rewind", "manual/speed.md"), ("breakpoint", "tools/debugger.md"), ("Game Genie", "tools/cheat-codes.md"),
            ("emu.frameadvance", "lua/"), ("hardcore", "achievements.md"), ("rollback window", "netplay.md"), ("F1", "manual/hotkeys.md"),
            ("BeamRacer help", "manual/menus-desktop.md"), ("piano roll", "tools/tas-editor.md"), ("box art", "library.md"),
        ];
        foreach (var (q, page) in known)
        {
            var hits = lib.Search(q);
            bool ok = hits.Take(8).Any(h => h.Page.Contains(page, StringComparison.Ordinal));
            Check(ok, $"search \"{q}\" finds {page} among the first results (got {string.Join(", ", hits.Take(8).Select(h => h.Target))})");
            if (hits.Count > 0)
            {
                var h = hits[0];
                Check(h.Snippet.Length is > 0 and < 260 && h.Marks.Count > 0 && h.Marks.All(m => m.Start + m.Length <= h.Snippet.Length), $"search \"{q}\": a snippet with the words marked ({h.Snippet})");
                Check(lib.Topic(h.Target).Kind == HelpTargetKind.Page, $"search \"{q}\": its first result opens ({h.Target})");
            }
            if (verbose && hits.Count > 0) Console.WriteLine($"  search \"{q}\": {hits.Count} results, first {hits[0].Target}: {hits[0].Snippet}");
        }
        Check(lib.Search("zqxjvwkq").Count == 0, "search for a word no page has finds nothing");
        Check(lib.Search("   ").Count == 0, "an empty search finds nothing");
        var two = lib.Search("save state");
        Check(two.Count > 0 && two.All(h => (h.PageTitle + " " + h.Section + " " + h.Snippet).Contains("save", StringComparison.OrdinalIgnoreCase) || h.Snippet.Contains("state", StringComparison.OrdinalIgnoreCase)), "search with two words: every result holds them");
    }

    /// <summary>The blocks' kinds, nested lists in brackets (messages).</summary>
    static string Shape(IEnumerable<HelpBlock> blocks) => string.Join(" ", blocks.Select(b => b is HelpBlock.ItemList l
        ? (l.Ordered ? "ol" + l.Start : "ul") + "[" + string.Join(" | ", l.Items.Select(Shape)) + "]" : b.GetType().Name));

    static HelpPage P(string md) => HelpMarkdown.Parse("t.md", md);

    static string Runs(IReadOnlyList<HelpRun> runs) => string.Concat(runs.Select(r =>
        (r.Bold ? "B" : "") + (r.Italic ? "I" : "") + (r.Code ? "C" : "") + (r.Link != null ? "L(" + r.Link + ")" : "") + "[" + r.Text + "]"));

    static IReadOnlyList<HelpRun> First(HelpPage p) => p.Blocks.OfType<HelpBlock.Paragraph>().First().Text;

    /// <summary>The reader's cases: each construct the documentation uses, and each one it refuses.</summary>
    static void Reader()
    {
        void Is(string md, string want, string what)
        {
            var p = P(md);
            string got = p.Blocks.Count > 0 && p.Blocks[0] is HelpBlock.Paragraph ? Runs(First(p)) : "(no paragraph)";
            Check(got == want && p.Problems.Count == 0, $"reader: {what}: {md.Replace("\n", "\\n", StringComparison.Ordinal)} gave {got}{(p.Problems.Count > 0 ? " with " + p.Problems[0].Message : "")}");
        }
        Is("**bold** and *it*", "B[bold][ and ]I[it]", "bold and italic");
        Is("__b__ _i_", "B[b][ ]I[i]", "underscores");
        Is("snake_case_name and 2 * 3 * 4", "[snake_case_name and 2 * 3 * 4]", "underscores inside words, stars between spaces");
        Is("2*3*4", "[2]I[3][4]", "stars inside a word are emphasis (CommonMark)");
        Is("**bold *both* bold**", "B[bold ]BI[both]B[ bold]", "nested emphasis");
        Is("`a*b*c` and ``x ` y``", "C[a*b*c][ and ]C[x ` y]", "code spans");
        Is("a ` b", "[a ` b]", "a lone backtick");
        Is(@"\*not\* \\ \_x\_", @"[*not* \ _x_]", "escapes");
        Is("[link **b**](a.md#x) after", "L(a.md#x)[link ]BL(a.md#x)[b][ after]", "a link with bold text");
        Is("[wiki](https://en.wikipedia.org/wiki/A_(b)) end", "L(https://en.wikipedia.org/wiki/A_(b))[wiki][ end]", "a link with parentheses");
        Is("see https://example.com/x. Next", "[see ]L(https://example.com/x)[https://example.com/x][. Next]", "a bare web address");
        Is("<https://a.b/c>", "L(https://a.b/c)[https://a.b/c]", "an autolink");
        Is("\"<user>\" and a < b", "[\"<user>\" and a < b]", "placeholders in angle brackets");
        Is("a &amp; b &#65;", "[a & b A]", "entities");
        Is("[`code` link](x.md)", "CL(x.md)[code]L(x.md)[ link]", "code in a link");
        Is("[x] not a link", "[[x] not a link]", "brackets without a link");

        var h = P("# Title\n\n## Same\n\n## Same\n\n### `Code` and *it*: x/y\n");
        var anchors = h.Headings.Select(x => x.Anchor).ToList();
        Check(anchors.SequenceEqual(["title", "same", "same-1", "code-and-it-xy"]) && h.Title == "Title", "reader: heading anchors " + string.Join(",", anchors));

        var list = P("- one\n  continued\nlazy line\n- two\n  - nested\n    1. deep\n- three\n\n  second paragraph\n\n      code in item\n\n3. three\n4. four\n");
        var l0 = list.Blocks[0] as HelpBlock.ItemList;
        Check(l0 is { Ordered: false, Items.Count: 3 } && Runs(((HelpBlock.Paragraph)l0.Items[0][0]).Text) == "[one continued lazy line]", "reader: a list with continuation and lazy lines");
        var nested = l0?.Items[1].OfType<HelpBlock.ItemList>().FirstOrDefault();
        Check(nested?.Items[0].OfType<HelpBlock.ItemList>().FirstOrDefault() is { Ordered: true }, "reader: a numbered list nested two deep");
        Check(l0?.Items[2].Count == 3 && l0.Items[2][2] is HelpBlock.CodeBlock { Text: "code in item" }, "reader: an item with a second paragraph and indented code");
        Check(list.Blocks.Count == 2 && list.Blocks[1] is HelpBlock.ItemList { Ordered: true, Start: 3, Items.Count: 2 }, "reader: a numbered list starting at 3: " + Shape(list.Blocks));

        var fence = P("Text\n```lua\nlocal x = 1\n\n  indented\n```\n- item\n  ```\n  in item\n  ```\n");
        Check(fence.Blocks.Count == 3 && fence.Blocks[1] is HelpBlock.CodeBlock { Language: "lua", Text: "local x = 1\n\n  indented" }, "reader: a fenced code block after a paragraph");
        Check(fence.Blocks[2] is HelpBlock.ItemList fl && fl.Items[0][1] is HelpBlock.CodeBlock { Text: "in item" }, "reader: a fenced code block in a list item");

        var table = P("| a | b | c |\n|:--|:-:|--:|\n| `x \\| y` | **b** | [l](x.md) |\n| short |\n");
        Check(table.Blocks[0] is HelpBlock.Table { Rows.Count: 2 } t && t.Align.SequenceEqual([HelpAlign.Left, HelpAlign.Center, HelpAlign.Right])
            && Runs(t.Rows[0][0]) == "C[x | y]" && Runs(t.Rows[0][1]) == "B[b]" && t.Rows[1].Count == 3 && table.Problems.Count == 0, "reader: a table with alignment, an escaped pipe and a short row");

        var pic = P("![The window](../img/x.png)\n\nText ![inline](y.png) here\n");
        Check(pic.Blocks[0] is HelpBlock.Picture { Source: "../img/x.png", Alt: "The window" }, "reader: a picture on its own line");
        Check(pic.Problems.Count == 1 && pic.Problems[0].Message.Contains("inside a paragraph", StringComparison.Ordinal), "reader: a picture inside text is reported");

        var rule = P("a\n\n---\n\nb\n<!-- note\nfor authors -->\nc\n");
        Check(rule.Blocks.Count == 4 && rule.Blocks[1] is HelpBlock.Rule && rule.Problems.Count == 0, "reader: a rule and a comment: " + Shape(rule.Blocks));

        // refused: each is reported, and its text is still shown
        (string Md, string Problem)[] refused =
        [
            ("> quoted", "block quote"), ("Title\n=====", "setext"), ("a <br> b", "HTML tag <br>"), ("<div>x</div>", "HTML tag <div>"),
            ("[a][ref]\n\n[ref]: x.md", "reference"), ("~~gone~~", "strikethrough"), ("```\nnever closed", "closing"),
            ("| a | b |\n|---|---|\n| 1 | 2 | 3 |", "extra cells"), ("| a | b |\n|---|---|\n| 1 | 2 |\nloose text", "straight after a table"), ("a &bogus; b", "entity"),
        ];
        foreach (var (md, problem) in refused)
        {
            var p = P(md);
            Check(p.Problems.Any(x => x.Message.Contains(problem, StringComparison.Ordinal)), $"reader: refuses {problem}: {md.Replace("\n", "\\n", StringComparison.Ordinal)} ({string.Join("; ", p.Problems.Select(x => x.Message))})");
        }
    }

    /// <summary>The audit on a help broken on purpose: a broken link, a broken anchor, a missing picture, a construct the
    /// reader refuses, a link to a repository file that is not there; each must be reported, and the clean copy must pass.</summary>
    static void Mutations()
    {
        static byte[] U(string s) => Encoding.UTF8.GetBytes(s);
        var png = new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0 };
        Dictionary<string, byte[]> Help(string page) => new(StringComparer.Ordinal)
        {
            ["manual/index.md"] = U("# Manual\n\n- [Page](page.md)\n"),
            ["manual/page.md"] = U(page),
            ["tools/index.md"] = U("# Tools\n"),
            ["lua/index.md"] = U("# Lua\n"),
            ["img/manual/a.png"] = png,
        };
        const string Clean = "# Page\n\n## Section\n\n![A picture](../img/manual/a.png)\n\n[Home](index.md) [here](#section) [web](https://example.com)\n";
        Check(Audit(HelpLibrary.FromFiles(Help(Clean)), null).Count == 0, "mutation: the clean help passes: " + string.Join("; ", Audit(HelpLibrary.FromFiles(Help(Clean)), null)));
        (string From, string To, string Expect)[] faults =
        [
            ("[Home](index.md)", "[Home](nowhere.md)", "no such page"),
            ("(#section)", "(#no-section)", "has no heading #no-section"),
            ("a.png", "b.png", "missing picture"),
            ("## Section", "## Section\n\n> a quote", "block quote"),
            ("[web](https://example.com)", "[repo](../../NOTHING.md)", "does not exist in the repository"),
        ];
        foreach (var (from, to, expect) in faults)
        {
            var found = Audit(HelpLibrary.FromFiles(Help(Clean.Replace(from, to, StringComparison.Ordinal))), Path.GetTempPath());
            Check(found.Any(f => f.Contains(expect, StringComparison.Ordinal)), $"mutation: {to} is reported as \"{expect}\" (got: {string.Join("; ", found)})");
        }
        Check(HelpLibrary.FromFiles(Help(Clean)).Topic("manual/page.md#nope").Kind == HelpTargetKind.Missing
              && HelpLibrary.FromFiles(Help(Clean)).Topic("manual/page.md#section").Kind == HelpTargetKind.Page, "mutation: a context target with no such heading is missing");
    }
}
