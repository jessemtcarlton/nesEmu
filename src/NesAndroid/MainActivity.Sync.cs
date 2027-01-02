using Android.Content;
using System.Globalization;

namespace NesAndroid;

// Save sync folder (battery saves + save states mirrored with a Storage Access Framework folder, newest wins, the same names /
// formats as the Windows app: NesCore/Sync/SaveSync.cs, SaveSyncSaf.cs) and the optional box-art download for the library.
// Menu: "Sync & box art" section (BuildSyncRows). Automatic runs: before a game loads (that game only, bounded wait), after a
// save state, when the app goes to the background; "Sync now" on demand.
public partial class MainActivity
{
    const int RequestSyncTree = 95;
    public const string PrefBoxArt = "box_art";
    volatile bool _syncBusy;
    string _syncStatus = "";

    /// <summary>Settings > Saves and states: the sync folder; Library and folders: box art.</summary>
    void BindSyncRows()
    {
        Bind("sync-folder", () =>
        {
            Caption(() => AndroidSync.TreeName(this) is { } n
                ? "Sync folder: " + n + (_syncStatus.Length > 0 ? "\n" + _syncStatus : "")
                : "Pick a folder (e.g. one synced by Syncthing, Google Drive or OneDrive) to mirror battery saves and save states with; the Windows app can share it.");
            Row(PanelButton("Choose sync folder…", Leave(PickSyncFolder)));
        });
        Bind("sync-now", () =>
        {
            string label = RL; // RL is the row being built: read it now, not when the panel refreshes
            var now = PanelButton(label, SyncNow, () => AndroidSync.Tree(this) != null && !_syncBusy);
            OnRefresh(() => now.Text = _syncBusy ? "Syncing…" : label);
            Row(now);
        });
        Bind("sync-stop", () => Row(PanelButton(RL, () => { AndroidSync.SetTree(this, null, null); _syncStatus = ""; }, () => AndroidSync.Tree(this) != null)));
        Bind("library-boxart", () => Toggle(RL + " in the library (downloads covers)", () => Store.GetBoolean(PrefBoxArt, false), on => SetBoxArt(this, on, RefreshPanel), help: RT),
            [PrefBoxArt]);
        // a card per game with its versions under it, and the regions it prefers (LibraryActivity.Groups.cs)
        Bind("library-groups", () => Toggle(RL, () => Store.GetBoolean(LibraryActivity.PrefGrouped, true), on => Store.Edit()!.PutBoolean(LibraryActivity.PrefGrouped, on)!.Apply(), help: RT),
            [LibraryActivity.PrefGrouped]);
        Bind("library-regions", () => Choice(RL, Array.ConvertAll(NesCore.Library.GameGroups.RegionChoices, NesCore.Library.GameGroups.RegionChoiceName),
            () => Array.IndexOf(NesCore.Library.GameGroups.RegionChoices, Store.GetString(LibraryActivity.PrefRegionOrder, "") ?? ""),
            i => Store.Edit()!.PutString(LibraryActivity.PrefRegionOrder, NesCore.Library.GameGroups.RegionChoices[i])!.Apply(), help: RT), [LibraryActivity.PrefRegionOrder]);
    }

    /// <summary>Box art on/off; turning it on asks first (it is the only feature that contacts a server on its own).</summary>
    public static void SetBoxArt(Activity a, bool on, Action? after = null)
    {
        var p = a.GetSharedPreferences(Prefs, FileCreationMode.Private)!;
        if (!on) { p.Edit()!.PutBoolean(PrefBoxArt, false)!.Apply(); after?.Invoke(); return; }
        new AlertDialog.Builder(a)!
            .SetTitle("Box art")!
            .SetMessage("Show cover pictures from the libretro-thumbnails collection (on GitHub) in the library?\n\n" +
                        "Only game names are sent (to find their pictures). Pictures are cached on this device.")!
            .SetPositiveButton("Turn on", (_, _) => { p.Edit()!.PutBoolean(PrefBoxArt, true)!.Apply(); after?.Invoke(); })!
            .SetNegativeButton("Cancel", (_, _) => after?.Invoke())!
            .Show();
    }

    void PickSyncFolder()
    {
        var intent = new Intent(Intent.ActionOpenDocumentTree);
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission | ActivityFlags.GrantPrefixUriPermission);
        try { StartActivityForResult(intent, RequestSyncTree); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open folder picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleSyncResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestSyncTree) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        var uri = data.Data;
        try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission); }
        catch (Exception ex) { Toast.MakeText(this, "Could not keep access to the folder: " + ex.Message, ToastLength.Long)!.Show(); return true; }
        string name = uri.LastPathSegment ?? "folder";
        int c = name.LastIndexOfAny(new[] { ':', '/' });
        if (c >= 0 && c < name.Length - 1) name = name[(c + 1)..];
        AndroidSync.SetTree(this, uri, name);
        SyncNow();
        return true;
    }

    /// <summary>Before a game loads: brings in its newest battery save / states. Waits at most ~2.5 s (a slow network provider
    /// must not freeze the UI); a slower run finishes in the background and counts from the next load.</summary>
    void SyncBeforeLoad(string saveBase)
    {
        if (AndroidSync.Tree(this) == null) return;
        var t = Task.Run(() => AndroidSync.Run(this, _host.SaveDir, saveBase));
        try
        {
            if (t.Wait(2500) && t.Result is { } rep && (rep.Pulled.Count > 0 || rep.Errors.Count > 0))
                Toast.MakeText(this, "Save sync: " + rep.Summary, ToastLength.Short)!.Show();
        }
        catch { }
    }

    /// <summary>Background run (after saving a state, when the app is paused, after a load). Errors / conflicts are reported.</summary>
    void SyncInBackground(string? game)
    {
        if (AndroidSync.Tree(this) == null || _syncBusy) return;
        Task.Run(() =>
        {
            var rep = AndroidSync.Run(this, _host.SaveDir, game);
            if (rep == null) return;
            _syncStatus = "Last sync " + DateTime.Now.ToString("t", CultureInfo.CurrentCulture) + ": " + rep.Summary;
            if ((rep.Conflicts.Count > 0 || rep.Errors.Count > 0) && !_destroyed)
                RunOnUiThread(() => Toast.MakeText(this, "Save sync: " + rep.Summary, ToastLength.Long)!.Show());
            string? running = _host.IsLoaded && _host.HasBattery ? _host.SaveBase : null;
            if (running != null && rep.Pulled.Contains(running + _host.BatteryExtension, StringComparer.OrdinalIgnoreCase))
                RunOnUiThread(() => { if (!_destroyed && running == _host.SaveBase) AskUseDownloadedBattery(); });
        });
    }

    void SyncNow()
    {
        if (AndroidSync.Tree(this) == null || _syncBusy) return;
        _syncBusy = true;
        _host.SaveBatteryLocked(); // the .sav on disk = the running game's battery RAM
        string? running = _host.IsLoaded && _host.HasBattery ? _host.SaveBase : null;
        Task.Run(() =>
        {
            var rep = AndroidSync.Run(this, _host.SaveDir, null);
            RunOnUiThread(() =>
            {
                _syncBusy = false;
                if (_destroyed || rep == null) return;
                _syncStatus = "Last sync " + DateTime.Now.ToString("t", CultureInfo.CurrentCulture) + ": " + rep.Summary;
                Toast.MakeText(this, "Save sync: " + rep.Summary, ToastLength.Long)!.Show();
                RefreshPanel();
                if (running != null && running == _host.SaveBase && rep.Pulled.Contains(running + _host.BatteryExtension, StringComparer.OrdinalIgnoreCase))
                    AskUseDownloadedBattery();
            });
        });
    }

    /// <summary>A newer battery save of the running game came in: use it now (reset) or keep playing (it is then replaced).</summary>
    void AskUseDownloadedBattery()
    {
        new AlertDialog.Builder(this)!
            .SetTitle("Newer save downloaded")!
            .SetMessage("A newer battery save of this game came from the sync folder.\n\nUse it now (resets the game), or keep playing: your current progress then replaces it at the next sync.")!
            .SetPositiveButton("Use it (reset)", (_, _) => { if (_host.ReloadBatteryFromDisk()) Toast.MakeText(this, "Using the downloaded save", ToastLength.Short)!.Show(); })!
            .SetNegativeButton("Keep playing", (_, _) => _host.GetBatteryBytes())! // rewrites the file from RAM: newer than the download
            .Show();
    }
}
