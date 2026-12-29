using NesCore;
using System.Globalization;

namespace NesEmu;

// Save sync folder (Settings > Saves and states; File > Battery save > Sync now): battery saves and save states mirrored both ways with a folder the user picks (e.g. in
// Google Drive / OneDrive / Syncthing), newest wins, see NesCore/Sync/SaveSync.cs. Same file names and formats as the Android app,
// which can use the same folder. Also the state slot menu's thumbnails + times (NesCore.StateThumbnail).
public sealed partial class MainForm
{
    ToolStripMenuItem? _syncNow;

    /// <summary>File &gt; Battery save &gt; Sync now (choosing the folder and stopping are on the Settings window's Saves and states page).</summary>
    void AddSyncMenu(ToolStripMenuItem battery)
    {
        battery.DropDownItems.Add(new ToolStripSeparator());
        _syncNow = new ToolStripMenuItem(BatterySyncModel.SyncNowText, null, (_, _) => SyncNow());
        battery.DropDownItems.Add(_syncNow);
        battery.DropDownOpening += (_, _) =>
        {
            _syncNow.Enabled = BatterySyncModel.SyncFolder(_settings) != null;
            _syncNow.Text = BatterySyncModel.SyncNowText + (_syncNow.Enabled ? "" : " - no sync folder");
        };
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
