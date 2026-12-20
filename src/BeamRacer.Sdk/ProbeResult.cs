namespace BeamRacer.Sdk;

/// <summary>The answer of <see cref="IPlatform.Probe"/>.</summary>
public enum ProbeResult
{
    /// <summary>Not a game of this platform.</summary>
    No,
    /// <summary>Only the name says so (one of the platform's extensions, the content proves nothing either way).</summary>
    ByName,
    /// <summary>The content says so (a header, a magic number that other files cannot have): wins over a name.</summary>
    ByContent,
}
