using BeamRacer.Sdk;

namespace AtariCore;

/// <summary>The Atari consoles, built into BeamRacer from source and registered through the platform registry at start-up
/// (docs/PLUGINS.md, "From source instead of a DLL").</summary>
public sealed class AtariPlugin : IPlugin
{
    public PluginInfo Info { get; } = new("Atari consoles", "1.0.0", "BeamRacer contributors")
    {
        Description = "Atari 2600, 5200, 7800, Lynx and Jaguar (built in).",
        License = "MIT",
    };

    public IReadOnlyList<IPlatform> Initialize(IPluginHost host)
    {
        // the .a78 header is hashed out only when the file has one (rcheevos' and netplay's rule)
        NesCore.Systems.Platforms.SetContentHeaderRule(Atari7800Platform.Id, static d => Cart7800.HasHeader(d) ? Cart7800.HeaderSize : 0);
        NesCore.Systems.Platforms.SetContentHeaderRule(LynxPlatform.Id, static d => LynxCart.HasHeader(d) ? LynxCart.HeaderSize : 0);
        return [new Atari2600Platform(), new Atari5200Platform(), new Atari7800Platform(), new LynxPlatform(), new JaguarPlatform()];
    }
}
