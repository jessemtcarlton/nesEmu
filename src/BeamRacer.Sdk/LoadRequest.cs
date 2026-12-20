namespace BeamRacer.Sdk;

/// <summary>A game to load, as the app prepared it (<see cref="IPlatformCore.Load"/>).</summary>
public sealed class LoadRequest
{
    /// <summary>The game image: taken out of its zip, with an IPS / UPS / BPS patch applied when the user has one. Owned by the
    /// core from now on (keep it, no copy needed).</summary>
    public required byte[] Image { get; init; }

    /// <summary>The game's file name without folders (for a zip, the entry's name): region and version tags ("(Europe)") may be
    /// read from it. Never open it: the app gives the bytes.</summary>
    public required string FileName { get; init; }

    /// <summary>The BIOS image the user's setting chose (the first of <see cref="PlatformInfo.Bios"/>), or null for the core's
    /// built-in replacement (or when the platform has no BIOS).</summary>
    public byte[]? Bios { get; init; }

    /// <summary>The platform's settings for this game (the user's values, with the game's own overrides).</summary>
    public required ISettingsView Settings { get; init; }

    /// <summary>The app's sound output rate: a core that can produce any rate may use it (no resampling then).</summary>
    public int HostSampleRate { get; init; } = 48000;
}
