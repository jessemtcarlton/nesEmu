namespace BeamRacer.Sdk;

/// <summary>What the app offers a plugin at <see cref="IPlugin.Initialize"/>. Keep the reference if you need it later; every
/// member may be used from any thread.</summary>
public interface IPluginHost
{
    /// <summary>"BeamRacer (Windows)", for logs and messages.</summary>
    string HostName { get; }

    /// <summary>The SDK version of the running app (at least the one the plugin was built against).</summary>
    Version SdkVersion { get; }

    /// <summary>A folder that belongs to this plugin, created on first use, kept across updates of the app and the plugin: the
    /// only place a plugin may write files of its own (caches, logs). Game files, saves and states are written by the app.</summary>
    string DataFolder { get; }

    /// <summary>The user interface language as a culture name ("en", "fr-CA"); see <see cref="IPlatform.Translate"/>.</summary>
    string Language { get; }

    /// <summary>Writes a line to the app's log (debug output on Windows), prefixed with the plugin's name.</summary>
    void Log(string message);
}
