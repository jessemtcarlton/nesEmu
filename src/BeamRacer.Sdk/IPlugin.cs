namespace BeamRacer.Sdk;

/// <summary>
/// A plugin: one DLL, one or more platforms. The app creates it once at start-up (after the user has allowed the DLL), calls
/// <see cref="Initialize"/> once, and registers the platforms it returns. Nothing else of the plugin runs before that.
/// </summary>
public interface IPlugin
{
    /// <summary>Name, version and author as shown in Help &gt; Plugins.</summary>
    PluginInfo Info { get; }

    /// <summary>Called once, on the app's UI thread, before any game is opened. Returns the platforms this plugin provides (at
    /// least one). Throwing here (or returning none) marks the plugin as failed with the exception's message; the app carries on
    /// without it. Keep it quick: no network, no long file scans.</summary>
    IReadOnlyList<IPlatform> Initialize(IPluginHost host);
}
