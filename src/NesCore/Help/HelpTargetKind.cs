namespace NesCore.Help;

/// <summary>The kind of a link's target.</summary>
public enum HelpTargetKind
{
    /// <summary>A help page shipped in the app (and maybe a heading on it).</summary>
    Page,
    /// <summary>A web address, opened in the browser when the user follows it. Pages of the documentation that the app does not
    /// carry (the core pages, the compatibility lists) and files of the repository are their address on GitHub.</summary>
    External,
    /// <summary>A page or picture of the help that does not exist: a broken link (helptest fails on it).</summary>
    Missing,
}
