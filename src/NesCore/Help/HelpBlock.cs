namespace NesCore.Help;

/// <summary>
/// One block of a help page, the platform-neutral model the apps draw with their own controls: a heading, a paragraph, a
/// code block, a list, a table, a picture or a rule. Inline text is a list of <see cref="HelpRun"/>s.
/// </summary>
public abstract class HelpBlock
{
    /// <summary>The block's first line in the Markdown file (1-based), for messages.</summary>
    public int Line { get; init; }

    /// <summary>A heading (level 1-6) with the anchor that links reach it by (GitHub's rule, <see cref="HelpAnchors.Slug"/>).</summary>
    public sealed class Heading : HelpBlock
    {
        public int Level { get; init; }
        public IReadOnlyList<HelpRun> Text { get; init; } = [];
        public string Anchor { get; init; } = "";
    }

    /// <summary>A paragraph of inline text.</summary>
    public sealed class Paragraph : HelpBlock
    {
        public IReadOnlyList<HelpRun> Text { get; init; } = [];
    }

    /// <summary>A fenced or indented code block, shown as written in a fixed-width font (lines joined by '\n').</summary>
    public sealed class CodeBlock : HelpBlock
    {
        /// <summary>The fence's info string ("lua"), or "".</summary>
        public string Language { get; init; } = "";
        public string Text { get; init; } = "";
    }

    /// <summary>A bulleted or numbered list; each item is a list of blocks (paragraphs, nested lists, code).</summary>
    public sealed class ItemList : HelpBlock
    {
        public bool Ordered { get; init; }
        /// <summary>The first item's number (numbered lists).</summary>
        public int Start { get; init; } = 1;
        public IReadOnlyList<IReadOnlyList<HelpBlock>> Items { get; init; } = [];
    }

    /// <summary>A table: the header cells, each column's alignment, and the rows (every row has as many cells as the header).</summary>
    public sealed class Table : HelpBlock
    {
        public IReadOnlyList<IReadOnlyList<HelpRun>> Header { get; init; } = [];
        public IReadOnlyList<HelpAlign> Align { get; init; } = [];
        public IReadOnlyList<IReadOnlyList<IReadOnlyList<HelpRun>>> Rows { get; init; } = [];
    }

    /// <summary>A picture on a line of its own: the path as written in the page and its text alternative.</summary>
    public sealed class Picture : HelpBlock
    {
        public string Source { get; init; } = "";
        public string Alt { get; init; } = "";
    }

    /// <summary>A horizontal rule.</summary>
    public sealed class Rule : HelpBlock;
}
