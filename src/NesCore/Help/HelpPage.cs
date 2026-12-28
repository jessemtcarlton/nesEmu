namespace NesCore.Help;

/// <summary>
/// One help page: a Markdown file of the documentation (manual, tool tutorials, Lua manual) parsed into blocks, or a script
/// file shown as one code block. <see cref="Path"/> is its path under docs/site ("manual/hotkeys.md"), which is also how
/// links name it.
/// </summary>
public sealed class HelpPage
{
    /// <summary>The page's path under docs/site, with '/' ("lua/examples/hud.lua").</summary>
    public string Path { get; init; } = "";
    /// <summary>The first level-1 heading, else the file name.</summary>
    public string Title { get; init; } = "";
    public IReadOnlyList<HelpBlock> Blocks { get; init; } = [];
    /// <summary>Every heading's anchor on the page.</summary>
    public IReadOnlySet<string> Anchors { get; init; } = new HashSet<string>();
    /// <summary>What the parser could not show as written: an unsupported construct, a malformed table, an unclosed fence.
    /// helptest fails on any; the apps show the page anyway.</summary>
    public IReadOnlyList<HelpProblem> Problems { get; init; } = [];

    /// <summary>The page's headings in order.</summary>
    public IEnumerable<HelpBlock.Heading> Headings => Blocks.OfType<HelpBlock.Heading>();

    public override string ToString() => Path;
}
