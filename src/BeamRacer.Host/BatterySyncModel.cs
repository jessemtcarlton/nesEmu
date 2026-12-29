using NesCore.Sync;

namespace NesEmu;

/// <summary>
/// File > Battery save, the same in the Windows app and the cross-platform app: export and import the running game's battery
/// save, the saves folder, and the save sync folder (battery saves and save states mirrored both ways with a folder the user
/// picks, newest wins: NesCore.Sync.SaveSync; the Android app can use the same folder). Each action returns its status line.
/// </summary>
public static class BatterySyncModel
{
    public const string MenuText = "&Battery Save";
    public const string ExportText = "&Export…", ImportText = "&Import…", FolderText = "&Open saves folder";
    public const string SyncNowText = "Sync &now", SyncOffText = "Stop s&yncing";
    public const string NoBattery = "This game has no battery save";
    public const string NoBatteryReason = " - this game has no battery save";
    public const string ExportTitle = "Export battery save", ImportTitle = "Import battery save";
    public static readonly (string Name, string[] Patterns) ImportType = ("Battery save (.sav, .srm)", ["*.sav", "*.srm"]);
    public const string SyncFolderTitle = "Folder to mirror battery saves and save states with (for example a Google Drive, OneDrive or Syncthing folder)";
    public const string OwnFolder = "That is BeamRacer's own save folder; choose a different (synced) folder.";
    public const string NoSyncFolder = "No sync folder (Settings > Saves and states > Sync folder)";
    public const string SyncOff = "Save sync off";

    /// <summary>File &gt; Battery Save &gt; Sync folder…, with the folder when one is set.</summary>
    public static string SyncFolderText(Settings settings) =>
        settings?.SyncFolder is { Length: > 0 } f ? "&Sync folder: " + f + "…" : "&Sync folder…";

    /// <summary>The export's file type and name for the running game.</summary>
    public static ((string Name, string[] Patterns) Type, string Name) ExportFile(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        return (("Battery save (" + host.BatteryExtension + ")", ["*" + host.BatteryExtension]), host.RomName + host.BatteryExtension);
    }

    /// <summary>Writes the running game's battery save to <paramref name="path"/>; the status line, or an error to show.</summary>
    public static (string Text, bool Error) Export(EmulatorHost host, string path)
    {
        ArgumentNullException.ThrowIfNull(host);
        var data = host.GetBatteryBytes();
        if (data == null) return (NoBattery, false);
        try { File.WriteAllBytes(path, data); return ("Exported battery save to " + path, false); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return ("Export failed:\n\n" + e.Message, true); }
    }

    /// <summary>Reads a battery save to import: the bytes, or why not (a wrong size for an NES game, an unreadable file).</summary>
    public static (byte[]? Data, string? Refusal) ReadImport(EmulatorHost host, string path)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (!host.HasBattery) return (null, NoBattery);
        try
        {
            var data = File.ReadAllBytes(path);
            if (host.NesActive && data.Length != host.BatterySize) // the other consoles check their own sizes (a clock block, a GBA save kind)
                return (null, $"This file is {data.Length} bytes but the current game's battery RAM is {host.BatterySize} bytes.");
            return (data, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { return (null, "Import failed:\n\n" + e.Message); }
    }

    /// <summary>The question before an import overwrites the save.</summary>
    public static string ImportQuestion(EmulatorHost host) => "Overwrite the current save of \"" + host?.RomName + "\" and reset the game?";

    /// <summary>Puts the imported save in the running game (which resets); the status line, or an error.</summary>
    public static (string Text, bool Error) Import(EmulatorHost host, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(host);
        try { host.ImportBattery(data); return ("Imported battery save", false); }
        catch (Exception e) when (e is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { return ("Import failed:\n\n" + e.Message, true); }
    }

    /// <summary>The saves folder, made if missing; null when it cannot be.</summary>
    public static string? EnsureSaveFolder()
    {
        try { Directory.CreateDirectory(Settings.SaveDir); return Settings.SaveDir; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>The sync folder if it is set and there (a missing drive or unmounted folder: no sync, never an error).</summary>
    public static string? SyncFolder(Settings settings) => settings?.SyncFolder is { Length: > 0 } f && Directory.Exists(f) ? f : null;

    /// <summary>Sets the sync folder (refusing BeamRacer's own save folder): null when set, else why not.</summary>
    public static string? SetSyncFolder(Settings settings, string folder)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(folder);
        if (string.Equals(Path.GetFullPath(folder).TrimEnd('\\', '/'), Path.GetFullPath(Settings.SaveDir).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            return OwnFolder;
        settings.SyncFolder = folder;
        settings.Save();
        return null;
    }

    /// <summary>Stops syncing; the status line.</summary>
    public static string StopSync(Settings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.SyncFolder = null;
        settings.Save();
        return SyncOff;
    }

    /// <summary>Runs a sync (all games, or one game identity). Null when sync is off. Never throws: a failure is in the report.</summary>
    public static SyncReport? Run(Settings settings, string? game)
    {
        var folder = SyncFolder(settings);
        if (folder == null) return null;
        try
        {
            lock (SaveSync.Gate)
            {
                var m = SyncManifest.Load(Settings.SyncManifestPath, Path.GetFullPath(folder));
                var rep = SaveSync.Run(new DirectorySyncStore(Settings.SaveDir), new DirectorySyncStore(folder), m, game,
                                       SaveSync.KeepIn(Path.Combine(Settings.SaveDir, "sync-conflicts")));
                m.Save(Settings.SyncManifestPath);
                return rep;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
        {
            var r = new SyncReport();
            r.Errors.Add(e.Message);
            return r;
        }
    }

    /// <summary>Before a game loads: its newest battery save and states from the sync folder; a status line when something changed.</summary>
    public static string? BeforeLoad(Settings settings, string game) =>
        Run(settings, game) is { } rep && (rep.Changed || rep.Errors.Count > 0) ? "Save sync: " + rep.Summary : null;

    /// <summary>After a state was saved or a game closed: a sync in the background; a status line (on the caller's thread through
    /// <paramref name="post"/>) only for conflicts and errors.</summary>
    public static void InBackground(Settings settings, string? game, Action<string> post)
    {
        if (SyncFolder(settings) == null) return;
        Task.Run(() =>
        {
            var rep = Run(settings, game);
            if (rep != null && (rep.Conflicts.Count > 0 || rep.Errors.Count > 0)) post("Save sync: " + rep.Summary);
        });
    }

    /// <summary>At exit: the running game's battery RAM to disk, then a full sync.</summary>
    public static void OnExit(EmulatorHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (SyncFolder(settings) == null) return;
        host.GetBatteryBytes();
        Run(settings, null);
    }

    /// <summary>File &gt; Battery Save &gt; Sync now: the status line, and whether a newer battery save of the running game came in
    /// (it only takes effect when the game restarts with it: <see cref="DownloadedQuestion"/>).</summary>
    public static (string Text, bool NewerSave) SyncNow(EmulatorHost host, Settings settings)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (SyncFolder(settings) == null) return (NoSyncFolder, false);
        host.GetBatteryBytes(); // the file on disk = the running game's battery RAM
        var rep = Run(settings, null)!;
        bool newer = host.IsLoaded && host.HasBattery && rep.Pulled.Contains(host.RomName + host.BatteryExtension, StringComparer.OrdinalIgnoreCase);
        return ("Save sync: " + rep.Summary, newer);
    }

    /// <summary>The question when Sync now brought a newer battery save of the running game.</summary>
    public static string DownloadedQuestion(EmulatorHost host) =>
        "A newer battery save of \"" + host?.RomName + "\" was downloaded from the sync folder.\n\n" +
        "Yes: use it now (resets the game).\nNo: keep playing; your current progress will replace it at the next sync.";

    /// <summary>The answer to <see cref="DownloadedQuestion"/>: the downloaded save in the game, or the game's RAM written back over it.</summary>
    public static string UseDownloaded(EmulatorHost host, bool use)
    {
        ArgumentNullException.ThrowIfNull(host);
        try
        {
            if (use && host.BatteryFile is { } f) { host.ImportBattery(File.ReadAllBytes(f)); return "Using the downloaded battery save"; }
            host.GetBatteryBytes(); // rewrite the running game's RAM: newer than the download, pushed next time
            return "";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException) { return "Battery save: " + e.Message; }
    }
}
