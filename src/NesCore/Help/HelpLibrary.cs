using System.Reflection;
using System.Text;

namespace NesCore.Help;

/// <summary>
/// The in-app help: the user manual, the tool tutorials and the Lua manual of docs/site, embedded in the apps at build time
/// from the same Markdown files as the documentation site (src/Help.props), so the help never drifts from the documentation.
/// Holds the parsed pages, the contents in the order each part's index.md lists its pages, the pictures, link resolution and
/// search (HelpLibrary.Search.cs). Platform-neutral: each app draws <see cref="HelpPage"/>s with its own controls.
/// </summary>
public sealed partial class HelpLibrary
{
    /// <summary>The start of every help resource's name in an app's assembly ("BeamRacer.Help/manual/hotkeys.md").</summary>
    public const string ResourcePrefix = "BeamRacer.Help/";

    /// <summary>The repository on GitHub: documentation pages the app does not carry, and the repository's other files, open
    /// there (in the browser, when the user follows the link).</summary>
    public const string OnlineBase = "https://github.com/jessemtcarlton/nesEmu/blob/main/";

    /// <summary>The parts of the help, in order: the folder under docs/site whose index.md lists its pages.</summary>
    public static readonly string[] Parts = ["manual", "tools", "lua"];

    /// <summary>The help's home page.</summary>
    public const string Home = "manual/index.md";

    readonly Dictionary<string, HelpPage> _pages = new(StringComparer.Ordinal);
    readonly Dictionary<string, Func<Stream?>> _files = new(StringComparer.Ordinal);
    readonly Dictionary<string, byte[]> _pictures = new(StringComparer.Ordinal);
    readonly List<string> _order = [];

    /// <summary>Every page, in contents order (then any page the contents miss).</summary>
    public IReadOnlyList<HelpPage> Pages { get; }
    /// <summary>The contents: one node a part, its pages below it, each page's sections below that.</summary>
    public IReadOnlyList<HelpContentsNode> Contents { get; }
    /// <summary>Every file the help holds (pages, scripts, pictures), by path under docs/site.</summary>
    public IReadOnlyCollection<string> Files => _files.Keys;

    HelpLibrary(IEnumerable<(string Path, Func<Stream?> Open)> files)
    {
        foreach (var (path, open) in files) _files[Normalize(path)] = open;
        foreach (var path in _files.Keys.Order(StringComparer.Ordinal))
        {
            string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".md" or ".lua")) continue;
            string text = ReadText(path);
            _pages[path] = ext == ".md" ? HelpMarkdown.Parse(path, text) : HelpMarkdown.PlainFile(path, text, "lua");
        }
        Contents = BuildContents();
        foreach (var page in _pages.Keys.Order(StringComparer.Ordinal))
            if (!_order.Contains(page)) _order.Add(page);
        Pages = _order.Select(p => _pages[p]).ToList();
        _sections = BuildSections();
    }

    /// <summary>The help embedded in an app's assembly (the resources named <see cref="ResourcePrefix"/>...).</summary>
    public static HelpLibrary FromAssembly(Assembly assembly)
    {
        var files = assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(ResourcePrefix, StringComparison.Ordinal))
            .Select(n => (n[ResourcePrefix.Length..], (Func<Stream?>)(() => assembly.GetManifestResourceStream(n))));
        return new HelpLibrary(files);
    }

    /// <summary>A help made of the given files (path under docs/site, contents): tests build broken help with it.</summary>
    public static HelpLibrary FromFiles(IReadOnlyDictionary<string, byte[]> files) =>
        new(files.Select(f => (f.Key, (Func<Stream?>)(() => new MemoryStream(f.Value, false)))));

    static string Normalize(string path) => path.Replace('\\', '/');

    string ReadText(string path)
    {
        using var s = _files[path]();
        if (s == null) return "";
        using var r = new StreamReader(s, Encoding.UTF8);
        return r.ReadToEnd();
    }

    /// <summary>A page by its path under docs/site, or null.</summary>
    public HelpPage? Page(string path) => _pages.GetValueOrDefault(path);

    /// <summary>A picture's bytes (PNG or JPEG) by its path under docs/site, read once and kept; null when the help has none.</summary>
    public byte[]? Picture(string path)
    {
        lock (_pictures)
        {
            if (_pictures.TryGetValue(path, out var data)) return data;
            if (!_files.TryGetValue(path, out var open) || _pages.ContainsKey(path)) return null;
            using var s = open();
            if (s == null) return null;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return _pictures[path] = ms.ToArray();
        }
    }

    /// <summary>
    /// Where a link written on <paramref name="fromPage"/> goes: "#anchor" on the same page, a relative path to another page
    /// or picture of the help ("../tools/debugger.md#symbols-and-labels"), a web address, or a page of the documentation site
    /// or a file of the repository that the app does not carry (its address on GitHub). A relative path into the help's own
    /// folders that names no file is <see cref="HelpTargetKind.Missing"/>.
    /// </summary>
    public HelpTarget Resolve(string fromPage, string href)
    {
        if (href.Contains("://", StringComparison.Ordinal) || href.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            return new HelpTarget(HelpTargetKind.External, "", "", href);
        int hash = href.IndexOf('#', StringComparison.Ordinal);
        string path = hash >= 0 ? href[..hash] : href, anchor = hash >= 0 ? href[(hash + 1)..] : "";
        string? full = path.Length == 0 ? fromPage : Combine(fromPage, Uri.UnescapeDataString(path));
        if (full == null) return new HelpTarget(HelpTargetKind.Missing, path, anchor, "");
        if (_pages.TryGetValue(full, out var page))
            return new HelpTarget(HelpTargetKind.Page, full, anchor, "") { AnchorFound = anchor.Length == 0 || page.Anchors.Contains(anchor) };
        if (_files.ContainsKey(full)) return new HelpTarget(HelpTargetKind.Page, full, anchor, "");
        // a folder ("examples/") is listed on GitHub; a file in the help's folders that the help lacks is a broken link
        bool folder = path.EndsWith('/') && _files.Keys.Any(f => f.StartsWith(full + "/", StringComparison.Ordinal));
        if (IsHelpPath(full) && !folder) return new HelpTarget(HelpTargetKind.Missing, full, anchor, "");
        // a documentation page or repository file outside the help: on GitHub
        string repo = full.StartsWith("../", StringComparison.Ordinal) ? Collapse("docs/site/" + full) ?? full : "docs/site/" + full;
        string online = folder || path.EndsWith('/') ? OnlineBase.Replace("/blob/", "/tree/", StringComparison.Ordinal) : OnlineBase;
        return new HelpTarget(HelpTargetKind.External, repo, anchor, online + repo + (anchor.Length > 0 ? "#" + anchor : ""));
    }

    /// <summary>A context-help target ("manual/controls.md#players") as a target; Missing when the page or heading is not there.</summary>
    public HelpTarget Topic(string pageAndAnchor)
    {
        var t = Resolve(Home, "../" + pageAndAnchor);
        return t.Kind == HelpTargetKind.Page && t.AnchorFound && _pages.ContainsKey(t.Path) ? t : t with { Kind = HelpTargetKind.Missing };
    }

    /// <summary>Whether a path under docs/site is one of the folders the help carries (a link there must name a file it has).</summary>
    static bool IsHelpPath(string path) => Parts.Any(p => path.StartsWith(p + "/", StringComparison.Ordinal)) || path.StartsWith("img/", StringComparison.Ordinal);

    /// <summary>A relative path from a page's folder; ".." above docs/site stays as leading "../".</summary>
    static string? Combine(string fromPage, string relative)
    {
        int slash = fromPage.LastIndexOf('/');
        string dir = slash >= 0 ? fromPage[..(slash + 1)] : "";
        return Collapse(dir + relative);
    }

    static string? Collapse(string path)
    {
        var parts = new List<string>();
        foreach (var part in path.Split('/'))
        {
            if (part.Length == 0 || part == ".") continue;
            if (part == ".." && parts.Count > 0 && parts[^1] != "..") parts.RemoveAt(parts.Count - 1);
            else parts.Add(part);
        }
        return parts.Count == 0 ? null : string.Join("/", parts);
    }

    List<HelpContentsNode> BuildContents()
    {
        var parts = new List<HelpContentsNode>();
        foreach (var part in Parts)
        {
            string index = part + "/index.md";
            if (!_pages.TryGetValue(index, out var indexPage)) continue;
            _order.Add(index);
            var listed = new List<string>();
            foreach (var href in Links(indexPage.Blocks))
            {
                var t = Resolve(index, href);
                if (t.Kind == HelpTargetKind.Page && t.Path.StartsWith(part + "/", StringComparison.Ordinal) && t.Path != index
                    && t.Path.EndsWith(".md", StringComparison.Ordinal) && !listed.Contains(t.Path))
                    listed.Add(t.Path);
            }
            // a page its index forgot still belongs in the contents, after the listed ones
            listed.AddRange(_pages.Keys.Where(p => p.StartsWith(part + "/", StringComparison.Ordinal) && p.EndsWith(".md", StringComparison.Ordinal)
                && p != index && !listed.Contains(p)).Order(StringComparer.Ordinal));
            var children = new List<HelpContentsNode>();
            foreach (var p in listed)
            {
                _order.Add(p);
                var page = _pages[p];
                var sections = page.Headings.Where(h => h.Level == 2)
                    .Select(h => new HelpContentsNode { Title = HelpRun.Plain(h.Text), Page = p, Anchor = h.Anchor }).ToList();
                children.Add(new HelpContentsNode { Title = page.Title, Page = p, Children = sections });
            }
            parts.Add(new HelpContentsNode { Title = indexPage.Title, Page = index, Children = children });
        }
        return parts;
    }

    /// <summary>Every link target on a page, in reading order.</summary>
    public static IEnumerable<string> Links(IEnumerable<HelpBlock> blocks)
    {
        foreach (var runs in Texts(blocks))
            foreach (var r in runs)
            {
                if (r.Link != null) yield return r.Link;
                if (r.PictureSource != null) yield return r.PictureSource;
            }
    }

    /// <summary>Every inline text of the blocks (headings, paragraphs, list items, table cells), in reading order.</summary>
    public static IEnumerable<IReadOnlyList<HelpRun>> Texts(IEnumerable<HelpBlock> blocks)
    {
        foreach (var b in blocks)
        {
            switch (b)
            {
                case HelpBlock.Heading h: yield return h.Text; break;
                case HelpBlock.Paragraph p: yield return p.Text; break;
                case HelpBlock.ItemList l:
                    foreach (var item in l.Items)
                        foreach (var t in Texts(item)) yield return t;
                    break;
                case HelpBlock.Table t:
                    foreach (var c in t.Header) yield return c;
                    foreach (var row in t.Rows)
                        foreach (var c in row) yield return c;
                    break;
            }
        }
    }
}
