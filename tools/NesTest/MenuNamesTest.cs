using System.Text.RegularExpressions;
using NesEmu;

/// <summary>
/// "menunames [--root &lt;repo&gt;]": one name per thing (docs/STYLE.md; the menu audit's step 1, docs/site/ux-audit.md). No
/// string in the three apps' sources (src/NesEmu, src/BeamRacer.Avalonia, src/NesAndroid, src/BeamRacer.Host) and no page of
/// the user manual (docs/site/manual) still shows a name NesEmu.MenuNames lists as old, and each chosen name is used by an
/// app. Access keys are dropped first ("&amp;" in the Windows app and the models, "_" in the cross-platform app); an old name
/// marked exact must be a whole string (or a whole bold term on a page), the others must not appear anywhere in one.
/// The menu cleanup (docs/site/ux-audit.md, "Cleanup done"): no app string makes a "(moved to Settings > …)" entry again, and no
/// bold menu path on a page of the manual, the tools or the Lua manual names a path <see cref="MenuNames.Removed"/> lists as gone
/// from every desktop app.
/// </summary>
static partial class MenuNamesTest
{
    static readonly string[] Apps = ["src/NesEmu", "src/BeamRacer.Avalonia", "src/NesAndroid", "src/BeamRacer.Host"];

    // shared names the apps take from the core (SlowdownMark.MenuText, Enhancements.OverclockMenuText): read for the chosen names only
    static readonly string[] Shared = ["src/NesCore/Display/SlowdownMark.cs", "src/NesCore/Systems/Enhancements.cs"];

    /// <summary>Where a line's comment starts (a "//" outside a string), or the line's length.</summary>
    static int CodeEnd(string line)
    {
        bool inString = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (inString) { if (c == '\\') i++; else if (c == '"') inString = false; }
            else if (c == '"') inString = true;
            else if (c == '/' && i + 1 < line.Length && line[i + 1] == '/') return i;
        }
        return line.Length;
    }

    [GeneratedRegex("\"((?:[^\"\\\\\\r\\n]|\\\\.)*)\"")]
    private static partial Regex Literal();

    [GeneratedRegex(@"\*\*([^*\r\n]+)\*\*")]
    private static partial Regex Bold();

    public static int Run(string[] args)
    {
        string root = args.SkipWhile(a => a != "--root").Skip(1).FirstOrDefault() ?? Root();
        var found = new List<string>();
        var used = new HashSet<string>();
        int files = 0, strings = 0;
        foreach (var app in Apps)
        {
            char key = app.EndsWith("Avalonia", StringComparison.Ordinal) ? '_' : '&';
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, app), "*.cs", SearchOption.AllDirectories))
            {
                if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                    || Path.GetFileName(file) == "MenuNames.cs") continue;
                files++;
                int line = 0;
                foreach (var text in File.ReadLines(file))
                {
                    line++;
                    int code = CodeEnd(text);
                    foreach (Match m in Literal().Matches(text))
                    {
                        if (m.Index >= code) break; // a comment's quotes are not shown to anyone
                        strings++;
                        string s = m.Groups[1].Value.Replace("\\\"", "\"", StringComparison.Ordinal); // the names hold no other escapes
                        if (MenuNames.OldNameIn(s, key) is { } r) found.Add($"{Path.GetRelativePath(root, file)}:{line}: \"{s}\" (now \"{r.Name}\")");
                        if (s.Contains(MenuNames.MovedMark.Trim(), StringComparison.Ordinal)) found.Add($"{Path.GetRelativePath(root, file)}:{line}: \"{s}\" (the moved entries went in the menu cleanup)");
                        string plain = MenuNames.Plain(s, key);
                        foreach (var n in MenuNames.Old) if (plain.Contains(n.Name, StringComparison.Ordinal)) used.Add(n.Name);
                    }
                }
            }
        }
        foreach (var file in Shared)
            foreach (Match m in Literal().Matches(File.ReadAllText(Path.Combine(root, file))))
            {
                string plain = MenuNames.Plain(m.Groups[1].Value);
                foreach (var n in MenuNames.Old) if (plain.Contains(n.Name, StringComparison.Ordinal)) used.Add(n.Name);
            }
        int pages = 0;
        foreach (var page in Directory.EnumerateFiles(Path.Combine(root, "docs", "site", "manual"), "*.md", SearchOption.AllDirectories))
        {
            pages++;
            int line = 0;
            foreach (var text in File.ReadLines(page))
            {
                line++;
                foreach (var r in MenuNames.Old.Where(r => !r.Exact))
                    if (text.Contains(r.Old, StringComparison.Ordinal)) found.Add($"{Path.GetRelativePath(root, page)}:{line}: \"{r.Old}\" (now \"{r.Name}\")");
                foreach (Match b in Bold().Matches(text))
                    foreach (var part in b.Groups[1].Value.Split(" > "))
                        if (MenuNames.Old.FirstOrDefault(r => r.Exact && part.Trim() == r.Old) is { } r)
                            found.Add($"{Path.GetRelativePath(root, page)}:{line}: \"{r.Old}\" (now \"{r.Name}\")");
            }
        }
        // the cleanup's removed paths: a bold menu path on a page of the manual, the tools or the Lua manual that starts with one
        var gone = MenuNames.Removed.Where(g => g.Everywhere).ToList();
        int docPages = 0;
        foreach (var dir in new[] { "manual", "tools", "lua" })
            foreach (var page in Directory.EnumerateFiles(Path.Combine(root, "docs", "site", dir), "*.md", SearchOption.AllDirectories))
            {
                docPages++;
                int line = 0;
                foreach (var text in File.ReadLines(page))
                {
                    line++;
                    foreach (Match b in Bold().Matches(text))
                    {
                        string path = b.Groups[1].Value.Replace("…", "", StringComparison.Ordinal).Trim();
                        if (gone.FirstOrDefault(g => Names(path, g.Path)) is { } g)
                            found.Add($"{Path.GetRelativePath(root, page)}:{line}: \"{path}\" left the menus (now Settings > {g.Page})");
                    }
                }
            }
        foreach (var f in found) Console.WriteLine("FAIL  old name: " + f);
        var unused = MenuNames.Old.Select(r => r.Name).Distinct().Where(n => !n.Contains('<', StringComparison.Ordinal) && !used.Contains(n)).ToList();
        foreach (var n in unused) Console.WriteLine($"FAIL  chosen name not used by any app: \"{n}\"");
        int fail = found.Count + unused.Count;
        Console.WriteLine($"menunames: {MenuNames.Old.Length} old names checked in {strings} strings of {files} source files and {pages} manual pages, "
            + $"{gone.Count} removed menu paths in {docPages} manual, tools and Lua pages, {fail} failure(s)");
        return fail == 0 ? 0 : 1;
    }

    /// <summary>A bold path on a page names a removed path: the same parts, each starting as the removed one's (case ignored), and no
    /// fewer of them.</summary>
    static bool Names(string bold, string removed)
    {
        var have = bold.Split(" > ");
        var want = removed.Split(" > ");
        if (have.Length < want.Length) return false;
        for (int i = 0; i < want.Length; i++)
        {
            string w = want[i].Trim();
            if (i < want.Length - 1 ? !string.Equals(have[i].Trim(), w, StringComparison.OrdinalIgnoreCase)
                                    : !have[i].Trim().StartsWith(w, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    static string Root()
    {
        for (var d = new DirectoryInfo(Environment.CurrentDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "NesEmu.slnx"))) return d.FullName;
        throw new DirectoryNotFoundException("run from inside the repository");
    }
}
