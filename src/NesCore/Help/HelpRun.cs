namespace NesCore.Help;

/// <summary>
/// A piece of inline text with one look: plain, bold, italic, code or a mix, and the link it belongs to (null when it is not
/// part of a link). A paragraph is a list of runs; the apps lay them out and wrap them themselves.
/// </summary>
public sealed class HelpRun
{
    /// <summary>The run's text, as shown (escapes and entities already resolved).</summary>
    public string Text { get; init; } = "";
    public HelpStyle Style { get; init; }
    /// <summary>The link target as written in the page ("hotkeys.md#desktop", "https://..."), or null. Resolve it with
    /// <see cref="HelpLibrary.Resolve"/>.</summary>
    public string? Link { get; init; }
    /// <summary>The picture this run stands for (its text is the picture's text alternative), or null. Pictures are blocks of
    /// their own (<see cref="HelpBlock.Picture"/>); one inside a paragraph is reported as a problem and shown as its text.</summary>
    public string? PictureSource { get; init; }

    public bool Bold => (Style & HelpStyle.Bold) != 0;
    public bool Italic => (Style & HelpStyle.Italic) != 0;
    public bool Code => (Style & HelpStyle.Code) != 0;

    /// <summary>The runs' text joined, without styles (search, anchors, text alternatives).</summary>
    public static string Plain(IEnumerable<HelpRun> runs) => string.Concat(runs.Select(r => r.Text));

    public override string ToString() => Text;
}
