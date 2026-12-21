namespace NesEmu;

/// <summary>
/// Loads the platform plugins at start-up, before the main window exists (docs/PLUGINS.md, Trust). A plugin is code with the app's
/// own rights, so a DLL the user has not decided on (a new file, or one whose bytes changed) is shown with its name, version,
/// author, file and SHA-256, and loads only when they say so; the decision is kept in settings.json. Test runs never ask:
/// <c>--approve-plugins</c> allows every plugin found, otherwise none that was not allowed before loads.
/// </summary>
static class PluginStartup
{
    /// <summary>Loads the plugins beside the exe and in its plugins\ folder.</summary>
    public static void Load(Settings settings, bool testRun, bool approveAll)
    {
        // the platforms built into the app first (no trust question: they are the app), so their ids keep the first plugin values
        foreach (var line in PluginLoader.RegisterBuiltIn(typeof(PluginStartup).Assembly, Settings.DataFolder))
            System.Diagnostics.Trace.WriteLine("plugin " + line);
        bool asked = false;
        PluginLoader.LoadAll(AppContext.BaseDirectory, settings.Plugins, rec =>
        {
            if (approveAll) return true;
            if (testRun) return null; // never a dialog in a test run
            asked = true;
            return Ask(rec);
        }, Settings.DataFolder);
        if (asked) settings.Save();
    }

    /// <summary>The trust question for one plugin: Yes loads it (and remembers), No skips it (and remembers), Cancel asks again
    /// next time.</summary>
    static bool? Ask(PluginRecord rec)
    {
        string text = "BeamRacer found a platform plugin it has not loaded before:\n\n"
            + $"{rec.Name} {rec.Version}\n"
            + (rec.Author.Length > 0 ? $"by {rec.Author}\n" : "")
            + $"\nFile: {rec.Path}\nSHA-256: {rec.Sha256}\n\n"
            + "A plugin runs with the same rights as BeamRacer itself: it can read and change your files. Load it only if you "
            + "trust where it came from.\n\n"
            + "Yes: load it now and at every start (until the file changes).\nNo: do not load it (Help > Plugins can switch it on later).\n"
            + "Cancel: decide next time.";
        var r = MessageBox.Show(text, "BeamRacer: load a plugin?", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        return r switch { DialogResult.Yes => true, DialogResult.No => false, _ => null };
    }
}
