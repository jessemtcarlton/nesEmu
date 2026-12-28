using System.Text;
using BeamRacer.Sdk;
using NesCore.Achievements;
using NesCore.Systems;

namespace NesEmu;

// Plugin platforms in the window (docs/PLUGINS.md): Emulation > Platforms (each plugin platform's settings window, made from its
// schema, and the running one's commands), Help > Plugins, and their extensions in the Open dialogs. The built-in consoles keep
// their own menus (MainForm.Consoles.cs).
public sealed partial class MainForm
{
    /// <summary>Emulation &gt; Platforms; hidden when no plugin platform is loaded, and while a game of another system runs (the
    /// running platform's own settings and commands only).</summary>
    ToolStripMenuItem BuildPlatformsMenu()
    {
        Host.PlatformSettings = _settings.PlatformSettings;
        var menu = new ToolStripMenuItem("&Platforms") { Visible = Platforms.Plugins.Count > 0 };
        void Rebuild()
        {
            menu.DropDownItems.Clear();
            foreach (var p in Platforms.Plugins)
            {
                if (Host.IsLoaded && Host.RunningSystem != p.System) continue; // another platform's settings: not while a game runs
                var platform = p;
                menu.DropDownItems.Add(new ToolStripMenuItem(platform.Name + " &settings…", null, (_, _) => ShowPlatformSettings(platform))
                {
                    ToolTipText = platform.Plugin is { } info ? $"From the plugin {info.Name} {info.Version}" : null,
                });
            }
            if (Host.PluginCore is { IsLoaded: true } running && running.Platform.Commands.Count > 0)
            {
                menu.DropDownItems.Add(new ToolStripSeparator());
                foreach (var c in running.Platform.Commands)
                {
                    var command = c;
                    var it = PlatformCommandItem(command, running.Platform.Text(command.Label, System.Globalization.CultureInfo.CurrentUICulture.Name),
                        HardcoreRulesOn, () => RunPlatformCommand(command));
                    if (ParseShortcut(command.Shortcut) is { } keys) it.ShortcutKeyDisplayString = new KeysConverter().ConvertToInvariantString(keys); // run by HandlePlatformShortcut
                    menu.DropDownItems.Add(it);
                }
            }
        }
        Rebuild();
        menu.DropDownOpening += (_, _) => Rebuild();
        return menu;
    }

    /// <summary>A plugin command's shortcut ("Ctrl+Shift+F5"), when it parses and is not one of the app's own keys.</summary>
    static Keys? ParseShortcut(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        try
        {
            if (new KeysConverter().ConvertFromInvariantString(text) is Keys k && (k & Keys.Modifiers) != 0 && ToolStripManager.IsValidShortcut(k)) return k;
        }
        catch (Exception e) when (e is ArgumentException or FormatException or NotSupportedException) { }
        return null; // a plain key would steal a game binding: plugin shortcuts need Ctrl, Alt or Shift
    }

    /// <summary>Keyboard shortcuts of the running plugin platform's commands, checked by the window's key handling (the Platforms
    /// menu holds the items only while it is built for that platform).</summary>
    bool HandlePlatformShortcut(Keys keyData)
    {
        if (Host.PluginCore is not { IsLoaded: true } running) return false;
        foreach (var c in running.Platform.Commands)
            if (ParseShortcut(c.Shortcut) == keyData) { RunPlatformCommand(c); return true; }
        return false;
    }

    /// <summary>A platform command's menu item. A command that changes the emulation is greyed out, with the hardcore suffix, while
    /// hardcore mode is on (the host refuses it too: EmulatorHost.RunPluginCommand).</summary>
    internal static ToolStripMenuItem PlatformCommandItem(PlatformCommand command, string text, bool hardcoreOn, Action run)
    {
        bool refused = command.ChangesEmulation && hardcoreOn;
        return new ToolStripMenuItem(refused ? text + HardcoreRules.MenuSuffix : text, null, (_, _) => run())
        {
            Enabled = !refused,
            ToolTipText = command.Help.Length > 0 ? command.Help : null,
        };
    }

    void RunPlatformCommand(PlatformCommand command)
    {
        string? refused;
        try { refused = Host.RunPluginCommand(command); }
        catch (PluginFaultException e) { refused = e.Message; }
        _statusLabel.Text = refused ?? command.Label;
    }

    void ShowPlatformSettings(PlatformEntry platform)
    {
        string? game = Host.PluginCore is { IsLoaded: true } pc && pc.Platform == platform && Host.RomPath != null ? Host.RomName : null;
        using var f = new PlatformSettingsForm(platform, _settings.PlatformSettings, game);
        if (f.ShowDialog(this) != DialogResult.OK || f.Changed.Count == 0) return;
        _settings.Save();
        if (Host.PluginCore is not { IsLoaded: true } running || running.Platform != platform) return;
        if (f.Changed.Any(d => d.Apply == SettingApply.Immediately)) Host.ApplyPluginSettings(platform);
        if (f.Changed.Any(d => d.Apply == SettingApply.NextLoad)
            && MessageBox.Show(this, "Some of the changed settings apply when the game starts. Restart the game now?", platform.Name,
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes
            && Host.ApplyConsoleSettings())
            UpdateSystemUi();
    }

    /// <summary>Help &gt; Plugins.</summary>
    internal void ShowPlugins()
    {
        using var f = new PluginsForm(_settings);
        f.ShowDialog(this);
    }

    /// <summary>An Open dialog filter with the plugin platforms' extensions added to the "Games" entry, and an entry per platform
    /// after the built-in ones.</summary>
    internal static string WithPluginExtensions(string filter)
    {
        var plugins = Platforms.Plugins;
        if (plugins.Count == 0) return filter;
        var parts = filter.Split('|');
        string extra = string.Join(";", plugins.SelectMany(p => p.Extensions).Distinct().Select(e => "*" + e));
        if (parts.Length >= 2 && parts[0].StartsWith("Games (", StringComparison.Ordinal))
        {
            parts[1] = parts[1] + ";" + extra;
            parts[0] = "Games (" + parts[1] + ")";
        }
        var sb = new StringBuilder(string.Join("|", parts.Take(parts.Length - 2)));
        foreach (var p in plugins)
        {
            string pat = string.Join(";", p.Extensions.Select(e => "*" + e));
            sb.Append('|').Append(p.Name).Append(" (").Append(pat).Append(")|").Append(pat);
        }
        sb.Append('|').Append(parts[^2]).Append('|').Append(parts[^1]); // "All files" stays last
        return sb.ToString();
    }
}
