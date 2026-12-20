using System.Diagnostics.CodeAnalysis;

namespace BeamRacer.Sdk;

/// <summary>
/// Marks an assembly as a BeamRacer plugin and names its entry type, a public class with a public parameterless constructor
/// that implements <see cref="IPlugin"/>: <c>[assembly: BeamRacerPlugin(typeof(MyPlugin))]</c>. The app looks for this
/// attribute in the assembly's metadata before it loads anything; a DLL without it is not a plugin and is left alone.
/// The name, author and version shown in the app's trust prompt come from the assembly's standard attributes
/// (<c>&lt;Product&gt;</c>, <c>&lt;Company&gt;</c>, <c>&lt;Version&gt;</c> in the project file), read without running the plugin.
/// </summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class BeamRacerPluginAttribute : Attribute
{
    public BeamRacerPluginAttribute([DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type pluginType)
    {
        PluginType = pluginType;
    }

    /// <summary>The <see cref="IPlugin"/> implementation the app creates.</summary>
    [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
    public Type PluginType { get; }
}
