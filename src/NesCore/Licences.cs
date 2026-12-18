namespace NesCore;

/// <summary>
/// The texts for an in-app "Licences" screen: BeamRacer's own MIT licence (the repository's LICENSE) followed by the
/// third-party notices (THIRD-PARTY-NOTICES.txt), both embedded from the repository root so they never drift.
/// </summary>
public static class Licences
{
    static string? _text;

    /// <summary>LICENSE, a separator, then THIRD-PARTY-NOTICES.txt; read once and kept.</summary>
    public static string Text => _text ??= Read("NesCore.LICENSE.txt") + "\n\n" + Read("NesCore.THIRD-PARTY-NOTICES.txt");

    static string Read(string name)
    {
        using var s = typeof(Licences).Assembly.GetManifestResourceStream(name);
        if (s is null) return $"({name} is missing from this build)";
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
