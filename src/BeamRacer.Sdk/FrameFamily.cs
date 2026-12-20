namespace BeamRacer.Sdk;

/// <summary>Which frame the app draws around a platform's picture.</summary>
public enum FrameFamily
{
    /// <summary>The user's TV frame setting (a television set around a home console).</summary>
    Television,
    /// <summary>The user's handheld frame setting; its Auto choice is the platform's own <see cref="IPlatform.Frame"/> (none
    /// without one).</summary>
    Handheld,
    /// <summary>Never a frame.</summary>
    None,
}
