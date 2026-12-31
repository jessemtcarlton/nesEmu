namespace BeamRacer.Sdk;

/// <summary>
/// The version of the plugin contract this assembly defines. It is also the assembly version of BeamRacer.Sdk (Major.Minor.0.0),
/// so the version a plugin was built against is recorded in the plugin's own reference to this assembly and the app can read it
/// without running any of the plugin's code.
/// <para>Rules: a minor version adds members and types (a plugin built against 1.0 runs on an app with 1.3); a major version
/// changes or removes something (a plugin built against 1.x is refused by an app with 2.0, and the other way round). A plugin
/// built against a newer minor version than the app has is refused too: it may call members the app does not have.</para>
/// </summary>
public static class SdkVersion
{
    /// <summary>Breaking changes.</summary>
    public const int Major = 1;
    /// <summary>Additions.</summary>
    public const int Minor = 1;

    /// <summary>"1.1" (1.1 added the devices and plugs of the input frame).</summary>
    public static string Text => $"{Major}.{Minor}";

    /// <summary>The app's SDK version as a <see cref="System.Version"/>.</summary>
    public static Version Current => new(Major, Minor);

    /// <summary>True when a plugin built against <paramref name="builtAgainst"/> may be loaded by this app.</summary>
    public static bool IsCompatible(Version builtAgainst)
    {
        ArgumentNullException.ThrowIfNull(builtAgainst);
        return builtAgainst.Major == Major && builtAgainst.Minor <= Minor;
    }

    /// <summary>Why a plugin built against <paramref name="builtAgainst"/> cannot be loaded, or null when it can.</summary>
    public static string? WhyIncompatible(Version builtAgainst)
    {
        ArgumentNullException.ThrowIfNull(builtAgainst);
        if (IsCompatible(builtAgainst)) return null;
        string theirs = $"{builtAgainst.Major}.{builtAgainst.Minor}";
        if (builtAgainst.Major > Major || (builtAgainst.Major == Major && builtAgainst.Minor > Minor))
            return $"it was built for plugin SDK {theirs}, newer than this BeamRacer's SDK {Text}: update BeamRacer";
        return $"it was built for plugin SDK {theirs}, which this BeamRacer (SDK {Text}) no longer supports: update the plugin";
    }
}
