namespace NesCore.Help;

/// <summary>The look of a <see cref="HelpRun"/>; the flags combine (bold italic, code in a bold phrase).</summary>
[Flags]
public enum HelpStyle
{
    None = 0,
    Bold = 1,
    Italic = 2,
    Code = 4,
}
