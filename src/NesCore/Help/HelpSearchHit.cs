namespace NesCore.Help;

/// <summary>A search result: the page and section it is in, a snippet of the text around the first match and where the
/// query's words are in the snippet (start, length), for the apps to highlight.</summary>
public sealed class HelpSearchHit
{
    public string Page { get; init; } = "";
    public string Anchor { get; init; } = "";
    public string PageTitle { get; init; } = "";
    /// <summary>The section's heading ("" for the text before the page's first heading).</summary>
    public string Section { get; init; } = "";
    public string Snippet { get; init; } = "";
    public IReadOnlyList<(int Start, int Length)> Marks { get; init; } = [];
    public int Score { get; init; }

    /// <summary>Page and anchor in one string (<see cref="HelpTarget.PageAndAnchor"/>).</summary>
    public string Target => Anchor.Length > 0 ? Page + "#" + Anchor : Page;

    public override string ToString() => $"{PageTitle} > {Section}: {Snippet}";
}
