using BeamRacer.Sdk;

[assembly: BeamRacerPlugin(typeof(Glimmer.GlimmerPlugin))]

namespace Glimmer;

/// <summary>The plugin's entry point: the app finds it through the assembly attribute above, creates it and asks for its
/// platforms once at start-up.</summary>
public sealed class GlimmerPlugin : IPlugin
{
    public PluginInfo Info { get; } = new("Glimmer sample platform", "1.0.0", "BeamRacer contributors")
    {
        Description = "A tiny fantasy handheld that runs .glim scripts: the worked example of docs/PLUGINS.md.",
        License = "MIT",
    };

    public IReadOnlyList<IPlatform> Initialize(IPluginHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        host.Log($"Glimmer starting in {host.HostName} (SDK {host.SdkVersion})");
        return [new GlimmerPlatform()];
    }
}
