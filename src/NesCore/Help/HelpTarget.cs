namespace NesCore.Help;

/// <summary>Where a link on a help page goes (<see cref="HelpLibrary.Resolve"/>).</summary>
public readonly record struct HelpTarget(HelpTargetKind Kind, string Path, string Anchor, string Url)
{
    /// <summary>For a page: whether the anchor (if any) is a heading of that page.</summary>
    public bool AnchorFound { get; init; } = true;

    /// <summary>A page and anchor in one string, "manual/hotkeys.md#desktop-hotkeys" (the form context help uses).</summary>
    public string PageAndAnchor => Anchor.Length > 0 ? Path + "#" + Anchor : Path;
}
