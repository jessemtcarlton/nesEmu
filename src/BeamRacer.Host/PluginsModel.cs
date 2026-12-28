using NesCore.Systems;

namespace NesEmu;

/// <summary>
/// Help > Plugins…, the same in the Windows app and the cross-platform app: the plugins found (name, version, author, platforms,
/// state), the built-in platforms, the chosen plugin's details, and switching one on or off from the next start.
/// </summary>
public static class PluginsModel
{
    public const string Title = "Plugins";
    public const string Intro = "A plugin runs with BeamRacer's own rights. Only add plugins from people you trust. Changes here apply at the next start.";
    public const string NoneName = "No plugins found";
    public const string NoneState = "Put a plugin's DLL in the plugins folder and start BeamRacer again";
    public const string BuiltInGroup = "Built into BeamRacer";
    public const string FolderButton = "Open plugins &folder";
    public const string FolderTip = "Show the folder plugins are loaded from.";
    public const string ToggleTip = "Load the chosen plugin from the next start, or stop loading it.";
    public const string SwitchOff = "Switch &off", SwitchOn = "Switch &on";

    /// <summary>The plugins folder beside the app.</summary>
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "plugins");

    /// <summary>The plugins group's heading, with where they come from.</summary>
    public static string PluginsGroup => "Plugins (from " + Folder + " and the app's folder)";

    /// <summary>The columns of a plugin's row: name, version, author, platforms, state.</summary>
    public static string[] Row(PluginRecord rec)
    {
        ArgumentNullException.ThrowIfNull(rec);
        return [rec.Name, rec.Version, rec.Author, string.Join(", ", rec.Platforms.Select(p => p.Name)), StateText(rec)];
    }

    /// <summary>The built-in platforms' rows (name, id, "Built in").</summary>
    public static IEnumerable<string[]> BuiltInRows() => Platforms.BuiltIn.Select(p => new[] { p.Name, "", "", p.Id, "Built in" });

    /// <summary>A plugin that failed to load or does not fit this BeamRacer (shown in red).</summary>
    public static bool Failed(PluginRecord rec) => rec?.State is PluginState.Failed or PluginState.Incompatible;

    public static string StateText(PluginRecord rec)
    {
        ArgumentNullException.ThrowIfNull(rec);
        return rec.State switch
        {
            PluginState.Loaded => rec.Reason.Length == 0 ? "Loaded" : "Loaded (" + rec.Reason + ")",
            PluginState.Disabled => "Switched off",
            PluginState.NotApproved => "Not loaded: " + rec.Reason,
            _ => rec.Reason,
        };
    }

    /// <summary>The plugin can be switched on or off.</summary>
    public static bool CanToggle(PluginRecord rec) => rec?.State is PluginState.Loaded or PluginState.Disabled or PluginState.NotApproved;

    /// <summary>The plugin loads (or will load) at the next start: the button then offers to switch it off.</summary>
    public static bool IsOn(PluginRecord rec, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(rec);
        ArgumentNullException.ThrowIfNull(settings);
        bool on = rec.State == PluginState.Loaded || (rec.State != PluginState.Disabled && settings.Plugins.Decision(rec.Path, rec.Sha256) == true);
        return on && !settings.Plugins.IsDisabled(rec.Path);
    }

    /// <summary>The chosen plugin's details (lines joined with <paramref name="newline"/>).</summary>
    public static string Details(PluginRecord rec, string newline = "\n")
    {
        ArgumentNullException.ThrowIfNull(rec);
        string desc = rec.Info?.Description is { Length: > 0 } d ? d + newline : "";
        string site = rec.Info?.Website is { Length: > 0 } w ? "Website: " + w + newline : "";
        string licence = rec.Info?.License is { Length: > 0 } l ? "Licence: " + l + newline : "";
        return desc + site + licence + $"State: {StateText(rec)}{newline}File: {rec.Path}{newline}SHA-256: {rec.Sha256}{newline}"
            + $"Built against SDK {rec.SdkVersion?.ToString(2) ?? "?"} (this BeamRacer: {BeamRacer.Sdk.SdkVersion.Text})";
    }

    /// <summary>The question before switching a plugin on.</summary>
    public static string TurnOnQuestion(PluginRecord rec) => $"Load {rec?.Name} {rec?.Version} at the next start?\n\nA plugin runs with BeamRacer's own rights.\nSHA-256: {rec?.Sha256}";

    /// <summary>Switches the plugin on or off from the next start; its new state line.</summary>
    public static string SetEnabled(PluginRecord rec, Settings settings, bool on)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Plugins.SetEnabled(rec, on);
        settings.Save();
        return on ? "Switched on: loads at the next start" : "Switched off from the next start";
    }

    /// <summary>The plugins folder, made if missing; null when it cannot be.</summary>
    public static string? EnsureFolder()
    {
        try { Directory.CreateDirectory(Folder); return Folder; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }
}
