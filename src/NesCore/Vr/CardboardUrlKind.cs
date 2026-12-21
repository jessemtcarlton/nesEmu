namespace NesCore.Vr;

/// <summary>What a scanned QR code says, before any network fetch.</summary>
public enum CardboardUrlKind
{
    /// <summary>Not a URL of a viewer profile.</summary>
    NotCardboard,
    /// <summary>The URL carries the profile (<see cref="CardboardParams.FromUrl"/> decodes it).</summary>
    Params,
    /// <summary>The original viewer's URL: <see cref="CardboardParams.CardboardV1"/>.</summary>
    CardboardV1,
    /// <summary>Another URL (a short link): following its redirects may lead to a profile URL; only on the user's say-so.</summary>
    NeedsFetch,
}
