namespace NesEmu;

/// <summary>
/// The user's decisions about plugin DLLs, kept in settings.json: which files (by full path) and which bytes (SHA-256) they
/// allowed or refused, and which they switched off. A file whose bytes changed counts as new and is asked about again.
/// </summary>
public sealed class PluginTrustSettings : PluginLoader.ITrustStore
{
    /// <summary>Path (lower case) → SHA-256 of the bytes the user allowed.</summary>
    public Dictionary<string, string> Allowed { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Path (lower case) → SHA-256 of the bytes the user refused.</summary>
    public Dictionary<string, string> Refused { get; set; } = new(StringComparer.Ordinal);
    /// <summary>Paths (lower case) switched off in Help &gt; Plugins.</summary>
    public List<string> Disabled { get; set; } = new();

    static string Key(string path) => Path.GetFullPath(path).ToLowerInvariant();

    public bool IsDisabled(string path) => Disabled.Contains(Key(path));

    public bool? Decision(string path, string sha256)
    {
        string k = Key(path);
        if (Allowed.TryGetValue(k, out var a) && a == sha256) return true;
        if (Refused.TryGetValue(k, out var r) && r == sha256) return false;
        return null;
    }

    public void Remember(string path, string sha256, bool allowed)
    {
        string k = Key(path);
        Allowed.Remove(k); Refused.Remove(k);
        (allowed ? Allowed : Refused)[k] = sha256;
    }

    /// <summary>Switches a plugin on or off (from the next start). Switching on also allows its current bytes.</summary>
    public void SetEnabled(PluginRecord rec, bool enabled)
    {
        ArgumentNullException.ThrowIfNull(rec);
        string k = Key(rec.Path);
        Disabled.Remove(k);
        if (!enabled) Disabled.Add(k);
        else Remember(rec.Path, rec.Sha256, true);
    }
}
