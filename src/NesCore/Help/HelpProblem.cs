namespace NesCore.Help;

/// <summary>Something on a help page the apps cannot show as the author meant: the page, its line and what is wrong.</summary>
public sealed record HelpProblem(string Page, int Line, string Message)
{
    public override string ToString() => $"{Page}:{Line}: {Message}";
}
