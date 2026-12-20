using NesCore;
using NesCore.Sync;
using System.Globalization;

namespace NesEmu;

// Save sync folder (File > Battery Save): battery saves and save states mirrored both ways with a folder the user picks (e.g. in
// Google Drive / OneDrive / Syncthing), newest wins, see NesCore/Sync/SaveSync.cs. Same file names and formats as the Android app,
// which can use the same folder. Also the state slot menu's thumbnails + times (NesCore.StateThumbnail).
public sealed partial class MainForm
{
    ToolStripMenuItem? _syncNow, _syncOff;

    void AddSyncMenu(ToolStripMenuItem battery)
    {
        battery.DropDownItems.Add(new ToolStripSeparator());
        var choose = new ToolStripMenuItem("&Sync folder...", null, (_, _) => ChooseSyncFolder());
        _syncNow = new ToolStripMenuItem("Sync &now", null, (_, _) => SyncNow());
        _syncOff = new ToolStripMenuItem("Stop s&yncing", null, (_, _) => { _settings.SyncFolder = null; _settings.Save(); _statusLabel.Text = "Save sync off"; });
        battery.DropDownItems.AddRange(new ToolStripItem[] { choose, _syncNow, _syncOff });
        battery.DropDownOpening += (_, _) =>
        {
            bool on = SyncFolder != null;
            choose.Text = on ? "&Sync folder: " + _settings.SyncFolder + "..." : "&Sync folder...";
            _syncNow.Enabled = _syncOff.Enabled = on;
        };
    }

    /// <summary>The configured sync folder if it exists (a missing drive / unmounted folder = no sync, never an error).</summary>
    string? SyncFolder => _settings.SyncFolder is { Length: > 0 } f && Directory.Exists(f) ? f : null;

    void ChooseSyncFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = "Folder to mirror battery saves and save states with (for example a Google Drive, OneDrive or Syncthing folder). " +
                          "The Android app can use the same folder.",
            UseDescriptionForTitle = true,
            SelectedPath = _settings.SyncFolder ?? "",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (string.Equals(Path.GetFullPath(dlg.SelectedPath).TrimEnd('\\'), Path.GetFullPath(Settings.SaveDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, "That is BeamRacer's own save folder; choose a different (synced) folder.", "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _settings.SyncFolder = dlg.SelectedPath;
        _settings.Save();
        SyncNow();
    }

    /// <summary>Runs a sync (all games, or one game identity). Null when sync is off. Never throws.</summary>
    SyncReport? RunSync(string? game)
    {
        var folder = SyncFolder;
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
        catch (Exception ex) { var r = new SyncReport(); r.Errors.Add(ex.Message); return r; }
    }

    void SyncGameBeforeLoad(string game)
    {
        var rep = RunSync(game);
        if (rep != null && (rep.Changed || rep.Errors.Count > 0)) _statusLabel.Text = "Save sync: " + rep.Summary;
    }

    void SyncInBackground(string? game)
    {
        if (SyncFolder == null) return;
        Task.Run(() =>
        {
            var rep = RunSync(game);
            if (rep != null && (rep.Conflicts.Count > 0 || rep.Errors.Count > 0)) BeginInvokeSafe(() => _statusLabel.Text = "Save sync: " + rep.Summary);
        });
    }

    void SyncOnExit()
    {
        if (SyncFolder == null) return;
        Host.GetBatteryBytes(); // flush the running game's battery RAM first
        RunSync(null);
    }

    void SyncNow()
    {
        if (SyncFolder == null) { _statusLabel.Text = "No sync folder (File > Battery Save > Sync folder...)"; return; }
        Host.GetBatteryBytes(); // the file on disk = the running game's battery RAM
        var rep = RunSync(null)!;
        _statusLabel.Text = "Save sync: " + rep.Summary;
        // a newer battery save of the running game came in: it only takes effect when the game restarts with it
        if (Host.IsLoaded && Host.HasBattery && rep.Pulled.Contains(Host.RomName + Host.BatteryExtension, StringComparer.OrdinalIgnoreCase))
        {
            var r = MessageBox.Show(this, "A newer battery save of \"" + Host.RomName + "\" was downloaded from the sync folder.\n\n" +
                                          "Yes: use it now (resets the game).\nNo: keep playing; your current progress will replace it at the next sync.",
                                    "BeamRacer - save sync", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            try
            {
                if (r == DialogResult.Yes && Host.BatteryFile is { } f) { Host.ImportBattery(File.ReadAllBytes(f)); _statusLabel.Text = "Using the downloaded battery save"; }
                else Host.GetBatteryBytes(); // rewrite the running game's RAM: newer than the download, pushed next time
            }
            catch (Exception ex) { _statusLabel.Text = "Battery save: " + ex.Message; }
        }
    }

    // ------------------------------------------------------------------ state slot thumbnails
    readonly Dictionary<int, Image> _slotImages = new();

    /// <summary>State Slot menu: each slot shows its thumbnail and when it was saved.</summary>
    void RefreshSlotThumbnails()
    {
        int px = Math.Max(32, LogicalToDeviceUnits(64));
        for (int i = 0; i < 10; i++)
        {
            var it = _slotItems[i];
            var t = Host.IsLoaded ? Host.StateTime(i) : null;
            it.Text = $"Slot {i}" + (t == null ? (Host.IsLoaded ? "   (empty)" : "") : "   " + t.Value.ToString("g", CultureInfo.CurrentCulture));
            if (_slotImages.Remove(i, out var old)) { it.Image = null; old.Dispose(); }
            if (Host.StateThumbnailPath(i) is { } p)
                try
                {
                    using var fs = File.OpenRead(p);
                    using var src = Image.FromStream(fs);
                    var img = new Bitmap(src, px, px * StateThumbnail.Height / StateThumbnail.Width);
                    _slotImages[i] = img;
                    it.Image = img;
                    it.ImageScaling = ToolStripItemImageScaling.None;
                }
                catch { }
        }
    }
}
