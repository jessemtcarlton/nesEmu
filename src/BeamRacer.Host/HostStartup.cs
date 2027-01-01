using System.Reflection;

namespace NesEmu;

/// <summary>
/// What a desktop app does with the settings before its window exists, the same in the Windows and the cross-platform app:
/// the FDS BIOS folder and each system's firmware choice (Auto / Built-in / Original), then the platform plugins
/// (docs/PLUGINS.md, Trust).
/// </summary>
public static class HostStartup
{
    /// <summary>Sets every system's firmware choice from <paramref name="settings"/>.</summary>
    public static void ApplyFirmwareChoices(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        EmulatorHost.InitFds();
        NesCore.FdsBios.Choice = (NesCore.FdsBiosChoice)Math.Clamp(settings.FdsBios, 0, 3);
        GbaCore.GbaBiosFile.Mode = (GbaCore.GbaBiosMode)Math.Clamp(settings.GbaBios, 0, 3);
        SnesCore.SnesAddOnBios.Mode = (SnesCore.SnesAddOnBiosMode)Math.Clamp(settings.SnesAddOnBios, 0, 3);
        SnesCore.SnesSuperFx.DefaultTiming = (SnesCore.SuperFxTiming)Math.Clamp(settings.SnesSuperFxTiming, 0, 1);
        PmCore.PmBios.Mode = (PmCore.PmBiosMode)Math.Clamp(settings.PmBios, 0, 3);
        MdCore.MarsBiosFile.Mode = (MdCore.MarsBiosMode)Math.Clamp(settings.MarsBios, 0, 3);
        MdCore.McdBiosFile.Mode = (MdCore.McdBiosMode)Math.Clamp(settings.McdBios, 0, 3);
        Ps1Core.Ps1BiosFile.Chosen = settings.Ps1Bios.Length > 0 ? settings.Ps1Bios : null;
        Ps1Core.Ps1BiosFile.UseBuiltIn = settings.Ps1BuiltInBios;
        SaturnCore.SaturnBiosFile.Chosen = settings.SaturnBios.Length > 0 ? settings.SaturnBios : null;
        SystemMenusModel.ApplyInterpolation(settings);
    }

    /// <summary>
    /// Registers the platforms built into <paramref name="app"/> (no trust question: they are the app), then loads the plugins
    /// beside the exe and in its plugins folder. A DLL the user has not decided on goes to <paramref name="ask"/> (true = load and
    /// remember, false = skip and remember, null = decide next time); test runs pass <paramref name="testRun"/> and are never
    /// asked, <paramref name="approveAll"/> allows every plugin found. The settings are saved when the user was asked.
    /// </summary>
    public static void LoadPlugins(Settings settings, Assembly app, bool testRun, bool approveAll, Func<PluginRecord, bool?> ask)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(ask);
        // the platforms built into the app first, so their ids keep the first plugin values
        foreach (var line in PluginLoader.RegisterBuiltIn(app, Settings.DataFolder))
            System.Diagnostics.Trace.WriteLine("plugin " + line);
        bool asked = false;
        PluginLoader.LoadAll(AppContext.BaseDirectory, settings.Plugins, rec =>
        {
            if (approveAll) return true;
            if (testRun) return null; // never a dialog in a test run
            asked = true;
            return ask(rec);
        }, Settings.DataFolder);
        if (asked) settings.Save();
    }
}
