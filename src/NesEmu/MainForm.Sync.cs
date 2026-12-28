using NesCore;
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
        var choose = new ToolStripMenuItem(BatterySyncModel.SyncFolderText(_settings), null, (_, _) => ChooseSyncFolder());
        _syncNow = new ToolStripMenuItem(BatterySyncModel.SyncNowText, null, (_, _) => SyncNow());
        _syncOff = new ToolStripMenuItem(BatterySyncModel.SyncOffText, null, (_, _) => _statusLabel.Text = BatterySyncModel.StopSync(_settings));
        battery.DropDownItems.AddRange(new ToolStripItem[] { choose, _syncNow, _syncOff });
        battery.DropDownOpening += (_, _) =>
        {
            choose.Text = BatterySyncModel.SyncFolderText(_settings);
            _syncNow.Enabled = _syncOff.Enabled = BatterySyncModel.SyncFolder(_settings) != null;
        };
    }

    void ChooseSyncFolder()
    {
        using var dlg = new FolderBrowserDialog
        {
            Description = BatterySyncModel.SyncFolderTitle + ". The Android app can use the same folder.",
            UseDescriptionForTitle = true,
            SelectedPath = _settings.SyncFolder ?? "",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (BatterySyncModel.SetSyncFolder(_settings, dlg.SelectedPath) is { } refusal)
        {
            MessageBox.Show(this, refusal, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        SyncNow();
    }

    void SyncGameBeforeLoad(string game)
    {
        if (BatterySyncModel.BeforeLoad(_settings, game) is { } text) _statusLabel.Text = text;
    }

    void SyncInBackground(string? game) => BatterySyncModel.InBackground(_settings, game, t => BeginInvokeSafe(() => _statusLabel.Text = t));

    void SyncOnExit() => BatterySyncModel.OnExit(Host, _settings);

    void SyncNow()
    {
        var (text, newer) = BatterySyncModel.SyncNow(Host, _settings);
        _statusLabel.Text = text;
        if (!newer) return;
        bool use = MessageBox.Show(this, BatterySyncModel.DownloadedQuestion(Host), "BeamRacer - save sync", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        string after = BatterySyncModel.UseDownloaded(Host, use);
        if (after.Length > 0) _statusLabel.Text = after;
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
