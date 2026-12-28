using System.Text;

namespace NesCore.Help;

// Search across every page: each section (the text under a heading, down to the next heading) is matched on its own, so a
// result opens at the right heading.
public sealed partial class HelpLibrary
{
    /// <summary>A section's text for search: its words as shown, and the same in lower case.</summary>
    sealed record Section(HelpPage Page, string Anchor, string Heading, string Text, string Lower, string HeadingLower);

    readonly List<Section> _sections;

    List<Section> BuildSections()
    {
        var list = new List<Section>();
        foreach (var page in Pages)
        {
            string anchor = "", heading = "";
            var text = new StringBuilder();
            void Close()
            {
                string t = text.ToString().Trim();
                if (t.Length > 0 || heading.Length > 0) list.Add(new Section(page, anchor, heading, t, t.ToLowerInvariant(), heading.ToLowerInvariant()));
                text.Clear();
            }
            foreach (var b in page.Blocks)
            {
                if (b is HelpBlock.Heading h)
                {
                    Close();
                    anchor = h.Anchor;
                    heading = HelpRun.Plain(h.Text);
                    continue;
                }
                AppendText(b, text);
            }
            Close();
        }
        return list;
    }

    static void AppendText(HelpBlock b, StringBuilder sb)
    {
        switch (b)
        {
            case HelpBlock.Paragraph p: sb.Append(HelpRun.Plain(p.Text)).Append(' '); break;
            case HelpBlock.CodeBlock c: sb.Append(c.Text.Replace('\n', ' ')).Append(' '); break;
            case HelpBlock.Picture pic: sb.Append(pic.Alt).Append(' '); break;
            case HelpBlock.Heading h: sb.Append(HelpRun.Plain(h.Text)).Append(' '); break;
            case HelpBlock.ItemList l:
                foreach (var item in l.Items)
                    foreach (var ib in item) AppendText(ib, sb);
                break;
            case HelpBlock.Table t:
                foreach (var c in t.Header) sb.Append(HelpRun.Plain(c)).Append(' ');
                foreach (var row in t.Rows)
                {
                    foreach (var c in row) sb.Append(HelpRun.Plain(c)).Append(' ');
                    sb.Append(' ');
                }
                break;
        }
    }

    /// <summary>The query's words, in lower case (quotes and other punctuation around words dropped).</summary>
    public static IReadOnlyList<string> Words(string query) =>
        query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('"', '\'', ',', ';', '(', ')', '?', '!')).Where(w => w.Length > 0).Distinct().ToList();

    /// <summary>
    /// The sections that hold every word of <paramref name="query"/> (anywhere in the page title, the heading or the text, as
    /// part of a word too: "rewind" finds "rewinding"), best first: the whole query as written, then words in the heading and
    /// the title, then how often they occur. At most <paramref name="max"/> results.
    /// </summary>
    public IReadOnlyList<HelpSearchHit> Search(string query, int max = 50)
    {
        var words = Words(query);
        if (words.Count == 0) return [];
        string phrase = string.Join(" ", words);
        var hits = new List<(Section S, int Score, int Order)>();
        for (int i = 0; i < _sections.Count; i++)
        {
            var s = _sections[i];
            string title = s.Page.Title.ToLowerInvariant();
            int score = 0;
            bool all = true;
            foreach (var w in words)
            {
                int inText = Count(s.Lower, w);
                bool inHeading = s.HeadingLower.Contains(w, StringComparison.Ordinal), inTitle = title.Contains(w, StringComparison.Ordinal);
                if (inText == 0 && !inHeading && !inTitle) { all = false; break; }
                score += Math.Min(inText, 10) + (inHeading ? 20 : 0) + (inTitle ? 8 : 0);
            }
            if (!all) continue;
            if (words.Count > 1 && (s.Lower.Contains(phrase, StringComparison.Ordinal) || s.HeadingLower.Contains(phrase, StringComparison.Ordinal))) score += 30;
            if (s.HeadingLower == phrase) score += 40;
            hits.Add((s, score, i));
        }
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.Order).Take(max)
            .Select(h => Hit(h.S, words, phrase, h.Score)).ToList();
    }

    /// <summary>The path of the page <see cref="ResultsPage"/> makes (not a file: its links are relative to docs/site).</summary>
    public const string ResultsPath = "search";

    /// <summary>
    /// Search results as a page the apps draw like any other: a heading with the query, the number found, then for each result
    /// a link "Page > Section" and its snippet with the query's words in bold. The links are paths under docs/site.
    /// </summary>
    public HelpPage ResultsPage(string query, IReadOnlyList<HelpSearchHit> hits)
    {
        var blocks = new List<HelpBlock>
        {
            new HelpBlock.Heading { Level = 1, Text = [new HelpRun { Text = "Search: " + query.Trim() }], Line = 1 },
            new HelpBlock.Paragraph
            {
                Text = [new HelpRun { Text = hits.Count == 0 ? "Nothing in the help has all of these words. Try fewer words, or other words for the same thing."
                    : hits.Count == 1 ? "1 section has all of these words." : $"{hits.Count} sections have all of these words, the best first." }],
            },
        };
        foreach (var h in hits)
        {
            string where = h.Section.Length > 0 && h.Section != h.PageTitle ? h.PageTitle + " > " + h.Section : h.PageTitle;
            blocks.Add(new HelpBlock.Heading { Level = 4, Text = [new HelpRun { Text = where, Link = h.Target }], Line = 1 });
            var runs = new List<HelpRun>();
            int at = 0;
            foreach (var (start, length) in h.Marks)
            {
                if (start < at) continue;
                if (start > at) runs.Add(new HelpRun { Text = h.Snippet[at..start] });
                runs.Add(new HelpRun { Text = h.Snippet.Substring(start, length), Style = HelpStyle.Bold });
                at = start + length;
            }
            if (at < h.Snippet.Length) runs.Add(new HelpRun { Text = h.Snippet[at..] });
            blocks.Add(new HelpBlock.Paragraph { Text = runs, Line = 1 });
        }
        return new HelpPage { Path = ResultsPath, Title = "Search: " + query.Trim(), Blocks = blocks };
    }

    static int Count(string text, string word)
    {
        int n = 0;
        for (int i = text.IndexOf(word, StringComparison.Ordinal); i >= 0; i = text.IndexOf(word, i + word.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    /// <summary>A result: about 200 characters around the first match (the phrase if it is there, else the first word found),
    /// cut at spaces, and where each word is in it.</summary>
    static HelpSearchHit Hit(Section s, IReadOnlyList<string> words, string phrase, int score)
    {
        int at = s.Lower.IndexOf(phrase, StringComparison.Ordinal);
        if (at < 0) at = words.Select(w => s.Lower.IndexOf(w, StringComparison.Ordinal)).Where(x => x >= 0).DefaultIfEmpty(0).Min();
        int start = Math.Max(0, at - 60), end = Math.Min(s.Text.Length, at + 160);
        if (start > 0) { int sp = s.Text.IndexOf(' ', start); if (sp >= 0 && sp < at) start = sp + 1; }
        if (end < s.Text.Length) { int sp = s.Text.LastIndexOf(' ', end); if (sp > at) end = sp; }
        string snippet = (start > 0 ? "\u2026" : "") + s.Text[start..end] + (end < s.Text.Length ? "\u2026" : "");
        string lower = snippet.ToLowerInvariant();
        var marks = new List<(int, int)>();
        foreach (var w in words)
            for (int i = lower.IndexOf(w, StringComparison.Ordinal); i >= 0; i = lower.IndexOf(w, i + w.Length, StringComparison.Ordinal)) marks.Add((i, w.Length));
        marks.Sort();
        return new HelpSearchHit
        {
            Page = s.Page.Path, Anchor = s.Anchor, PageTitle = s.Page.Title, Section = s.Heading, Snippet = snippet, Marks = marks, Score = score,
        };
    }
}
