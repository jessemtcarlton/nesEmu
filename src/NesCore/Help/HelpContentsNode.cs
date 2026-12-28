namespace NesCore.Help;

/// <summary>An entry of the help's contents: a part (the user manual, the tool tutorials, the Lua manual), a page in the order
/// its part's index lists it, or a section of a page.</summary>
public sealed class HelpContentsNode
{
    public string Title { get; init; } = "";
    /// <summary>The page it opens.</summary>
    public string Page { get; init; } = "";
    /// <summary>The heading it opens at, or "" for the top of the page.</summary>
    public string Anchor { get; init; } = "";
    public IReadOnlyList<HelpContentsNode> Children { get; init; } = [];

    /// <summary>Page and anchor in one string (<see cref="HelpTarget.PageAndAnchor"/>).</summary>
    public string Target => Anchor.Length > 0 ? Page + "#" + Anchor : Page;

    public override string ToString() => Title;
}
