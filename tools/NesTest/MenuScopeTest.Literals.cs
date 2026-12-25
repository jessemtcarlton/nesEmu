using System.Text;
using System.Text.RegularExpressions;
using NesAndroid;
using NesCore.Systems;

/// <summary>
/// The menu's literals (part of androidinputtest, with MenuScopeTest.Run): in MainActivity*.cs, a string that names a system, in a
/// menu builder (a method that opens a Section), must sit where the menu shows it only for its systems: inside an
/// <c>if (Shows(MenuScope.X))</c> block or statement whose X is one of the named systems, or after a <c>Section(MenuScope.X)</c>
/// that is for them. A shared section's line that names another system fails here, on the source, before a device run. Found by
/// a small scanner (strings, comments and character literals skipped; a block is followed by its header), not a C# parser: a
/// caption built in another method is checked where its text is.
/// </summary>
static partial class MenuScopeTest
{
    /// <summary>A block of the source: an if (Shows(MenuScope.X)), a method (its name), or any other block; Start and End are
    /// the positions of its braces (or of the statement's end).</summary>
    sealed class Block
    {
        public string Kind = "";
        public string Name = "";
        public int Start, End;
    }

    /// <summary>A string literal, where it starts, and the blocks around it.</summary>
    readonly record struct Literal(string Text, int Pos, List<Block> Blocks);

    static readonly Regex ShowsHeader = new(@"if\s*\(\s*Shows\(\s*MenuScope\.(\w+)\s*\)\s*\)$", RegexOptions.Compiled);
    static readonly Regex ShowsStatement = new(@"^if\s*\(\s*Shows\(\s*MenuScope\.(\w+)\s*\)\s*\)\s*[^{\s]", RegexOptions.Compiled);
    /// <summary>The run-time guards (<c>if (_host.X)</c>) that only one system's game can satisfy: the host property, the systems.
    /// Each is a fact about the emulator (an FDS disk is a Famicom Disk System game), listed here so the check can see it.</summary>
    static readonly Dictionary<string, ConsoleSystem[]> HostGuards = new() { ["IsFds"] = [ConsoleSystem.Nes], ["NesActive"] = [ConsoleSystem.Nes] };
    static readonly Regex HostHeader = new(@"if\s*\(\s*_host\.(\w+)\s*\)$", RegexOptions.Compiled);
    static readonly Regex TernaryBefore = new(@"Shows\(\s*MenuScope\.(\w+)\s*\)\s*\?\s*$", RegexOptions.Compiled);
    static readonly Regex MethodHeader = new(@"^(?!(if|for|foreach|while|switch|using|lock|catch|else|do|return|new)\b)[\w<>\[\],.?\s]*\b(\w+)\s*\([^;{}]*\)$", RegexOptions.Compiled);
    static readonly Regex SectionCall = new(@"\bSection\(\s*MenuScope\.(\w+)\s*\)", RegexOptions.Compiled);

    /// <summary>Every string literal of a C# source with the blocks it is in (outermost first).</summary>
    static List<Literal> Literals(string src)
    {
        var found = new List<Literal>();
        var open = new List<Block>();
        var statements = new List<Block>(); // "if (Shows(MenuScope.X)) Row(...);": a statement without braces
        var header = new StringBuilder(); // the text since the last ';', '{' or '}'
        int headerStart = 0;
        int i = 0, n = src.Length;
        while (i < n)
        {
            char c = src[i];
            if (c == '/' && i + 1 < n && src[i + 1] == '/') { while (i < n && src[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < n && src[i + 1] == '*')
            {
                int e = src.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = e < 0 ? n : e + 2;
                continue;
            }
            if (c == '\'') // a character literal ('"', '\'', '\n')
            {
                int j = i + 1;
                if (j < n && src[j] == '\\') j++;
                j++;
                while (j < n && j < i + 12 && src[j] != '\'') j++;
                i = j + 1;
                header.Append(' ');
                continue;
            }
            if (c == '"')
            {
                bool verbatim = i > 0 && (src[i - 1] == '@' || (i > 1 && src[i - 1] == '$' && src[i - 2] == '@'));
                var text = new StringBuilder();
                int start = i++;
                while (i < n)
                {
                    if (!verbatim && src[i] == '\\' && i + 1 < n) { text.Append(src[i + 1]); i += 2; continue; }
                    if (src[i] == '"')
                    {
                        if (verbatim && i + 1 < n && src[i + 1] == '"') { text.Append('"'); i += 2; continue; }
                        break;
                    }
                    text.Append(src[i++]);
                }
                i++; // the closing quote
                found.Add(new Literal(text.ToString(), start, new List<Block>(open)));
                header.Append('"');
                continue;
            }
            if (c == ';')
            {
                if (ShowsStatement.Match(header.ToString().TrimStart()) is { Success: true } st)
                    statements.Add(new Block { Kind = "Shows", Name = st.Groups[1].Value, Start = headerStart, End = i });
                header.Clear();
                headerStart = i + 1;
            }
            else if (c == '{')
            {
                string h = header.ToString().Trim();
                var b = new Block { Start = i };
                if (ShowsHeader.Match(h) is { Success: true } sh) { b.Kind = "Shows"; b.Name = sh.Groups[1].Value; }
                else if (HostHeader.Match(h) is { Success: true } hh) { b.Kind = "Host"; b.Name = hh.Groups[1].Value; }
                else if (MethodHeader.Match(h) is { Success: true } mh) { b.Kind = "Method"; b.Name = mh.Groups[2].Value; }
                open.Add(b);
                header.Clear();
                headerStart = i + 1;
            }
            else if (c == '}')
            {
                if (open.Count > 0) { var b = open[^1]; open.RemoveAt(open.Count - 1); b.End = i; }
                header.Clear();
                headerStart = i + 1;
            }
            else header.Append(c);
            i++;
        }
        foreach (var b in open) b.End = n;
        // the blocks each literal is in: the open braces it was read in, then the statements that cover it
        foreach (var lit in found)
            foreach (var st in statements)
                if (st.Start <= lit.Pos && lit.Pos < st.End) lit.Blocks.Add(st);
        return found;
    }

    /// <summary>Android has no accelerator marker, so a desktop-style "&amp;x" in a label literal would show the ampersand on screen.
    /// Checks every MainActivity*.cs string literal (not a comment) for an '&amp;' followed by a letter; "Save &amp; run" and "&amp;&amp;" are
    /// real text and are not counted.</summary>
    static void CheckNoBareAmpersand(string dir, Action<string, bool> check)
    {
        var accelerator = new Regex("\"(?:[^\"\\\n]|\\.)*(?<!&)&(?=[A-Za-z])(?:[^\"\\\n]|\\.)*\"", RegexOptions.Compiled);
        foreach (var file in Directory.GetFiles(dir, "MainActivity*.cs").OrderBy(f => f, StringComparer.Ordinal))
        {
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (lines[i].TrimStart().StartsWith("//", StringComparison.Ordinal)) continue;
                foreach (Match m in accelerator.Matches(lines[i]))
                    check($"{Path.GetFileName(file)}:{i + 1} label literal {m.Value} has a desktop accelerator '&' (Android shows it)", false);
            }
        }
        check("the Android labels have no desktop accelerator '&'", true);
    }

    /// <summary>Checks every MainActivity*.cs literal that names a system inside a menu builder (see the class summary).</summary>
    static void CheckLiterals(string dir, Action<string, bool> check)
    {
        var items = typeof(MenuScope).GetFields().Where(f => f.FieldType == typeof(MenuScope.Item))
            .ToDictionary(f => f.Name, f => (MenuScope.Item)f.GetValue(null)!);
        foreach (var file in Directory.GetFiles(dir, "MainActivity*.cs").OrderBy(f => f, StringComparer.Ordinal))
        {
            string src = File.ReadAllText(file);
            string where = Path.GetFileName(file);
            foreach (var lit in Literals(src))
            {
                var named = Named(lit.Text);
                if (named.Count == 0) continue;
                var method = lit.Blocks.LastOrDefault(b => b.Kind == "Method");
                if (method == null || !src.AsSpan(method.Start, method.End - method.Start).Contains("Section(", StringComparison.Ordinal)) continue;
                var systems = named.SelectMany(x => x.Systems).ToHashSet();
                bool ok = lit.Blocks.Any(b => b.Kind == "Shows" && items.TryGetValue(b.Name, out var it) && it.Systems is { } s && s.Any(systems.Contains))
                    || lit.Blocks.Any(b => b.Kind == "Host" && HostGuards.TryGetValue(b.Name, out var hs) && hs.Any(systems.Contains));
                if (!ok) // a ternary: Shows(MenuScope.X) ? "text naming it" : "other text"
                {
                    var before = src.Substring(Math.Max(0, lit.Pos - 200), Math.Min(200, lit.Pos));
                    if (TernaryBefore.Match(before) is { Success: true } t && items.TryGetValue(t.Groups[1].Value, out var tern))
                        ok = tern.Systems is { } s3 && s3.Any(systems.Contains);
                }
                if (!ok) // else: the last section opened before the literal in its menu builder is for its systems
                {
                    var before = SectionCall.Matches(src, method.Start).Where(m => m.Index < lit.Pos && m.Index < method.End).LastOrDefault();
                    ok = before != null && items.TryGetValue(before.Groups[1].Value, out var sec) && sec.Systems is { } s2 && s2.Any(systems.Contains);
                }
                string names = string.Join(", ", named.Select(x => x.Word));
                check($"{where}: \"{Short(lit.Text)}\" names {names} in a menu builder, not under a block for {names}", ok);
            }
        }
    }

    static string Short(string s) => s.Length <= 60 ? s : s[..57] + "...";
}
