using BeamRacer.Sdk;

namespace NesCore.Systems;

/// <summary>
/// One platform in the registry (<see cref="Platforms"/>): a built-in system or a plugin's platform, with its runtime
/// <see cref="ConsoleSystem"/> value (fixed for built-ins, given out at registration for plugins), its stable <see cref="Id"/>
/// and what the shared services need from it.
/// </summary>
public sealed class PlatformEntry
{
    internal PlatformEntry(ConsoleSystem system, string id, string name, IReadOnlyList<string> extensions)
    {
        System = system; Id = id; Name = name; Extensions = extensions;
    }

    /// <summary>The value the running app uses for it (in files and on the wire a plugin platform is named by <see cref="Id"/>).</summary>
    public ConsoleSystem System { get; }
    /// <summary>The stable id ("nes", "example.glimmer").</summary>
    public string Id { get; }
    /// <summary>The name shown to users.</summary>
    public string Name { get; }
    /// <summary>The library's short tag.</summary>
    public string ShortName { get; internal init; } = "";
    /// <summary>File extensions that name its games (a plugin's: those no built-in system uses).</summary>
    public IReadOnlyList<string> Extensions { get; }
    /// <summary>No-Intro / Redump folder names that hold its games.</summary>
    public IReadOnlyList<string> LibraryFolders { get; internal init; } = [];
    /// <summary>A built-in system (no plugin).</summary>
    public bool IsBuiltIn => Platform == null;

    /// <summary>The plugin's platform, or null for a built-in system.</summary>
    public IPlatform? Platform { get; internal init; }
    /// <summary>The plugin's description (null for built-ins).</summary>
    public PlatformInfo? Info { get; internal init; }
    /// <summary>The plugin that provides it (null for built-ins).</summary>
    public PluginInfo? Plugin { get; internal init; }
    /// <summary>The DLL it came from (null for built-ins and plugins compiled into the app).</summary>
    public string? Source { get; internal init; }
    /// <summary>The input layout built from the plugin's <see cref="InputLayoutSpec"/> (null for built-ins: the core gives its own).</summary>
    public InputLayout? Layout { get; internal init; }
    /// <summary>The controller drawing built from the plugin's <see cref="ControllerDrawing"/>, or null.</summary>
    public InputDisplayShape? Drawing { get; internal init; }
    /// <summary>The plugin's settings, with the app's BIOS settings added for a platform that has a BIOS.</summary>
    public SettingsSchema Settings { get; internal init; } = SettingsSchema.Empty;
    /// <summary>The plugin's frame painter, or null.</summary>
    public IFramePainter? Frame { get; internal init; }
    /// <summary>The plugin's menu commands.</summary>
    public IReadOnlyList<PlatformCommand> Commands { get; internal init; } = [];
    /// <summary>The plugin layout's buttons by standard role: per port, the bit of each <see cref="StandardButton"/> (0 = none).</summary>
    internal uint[][] RoleBits { get; init; } = [];
    /// <summary>The layout uses the X or Y role: A and B are the diamond's (Super NES rows), else the NES's two buttons.</summary>
    public bool FourFaceButtons { get; internal init; }

    /// <summary>The plugin's translation of one of its strings into <paramref name="language"/>, or the string itself.</summary>
    public string Text(string text, string language)
    {
        if (Platform == null || string.IsNullOrEmpty(text) || string.IsNullOrEmpty(language) || language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
            return text;
        try { return Platform.Translate(text, language) ?? text; }
        catch (Exception e) when (e is not OutOfMemoryException) { return text; } // a broken translation is not worth a failure
    }

    /// <summary>The input frame bits of port <paramref name="port"/> from a standard-controller mask (bit n = <see cref="StandardButton"/>
    /// n + 1, the order of <see cref="Platforms.StandardBit"/>).</summary>
    public uint PortBitsFromStandard(int port, int standardMask)
    {
        if ((uint)port >= (uint)RoleBits.Length) return 0;
        var bits = RoleBits[port];
        uint m = 0;
        for (int r = 0; r < bits.Length; r++) if ((standardMask >> r & 1) != 0) m |= bits[r];
        return m;
    }

    public override string ToString() => $"{Name} ({Id})";
}
