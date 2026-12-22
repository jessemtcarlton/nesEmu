using Android.Views;
using NesCore.Firmware;
using NesCore.Systems;

namespace NesAndroid;

// The library's BIOS / firmware, as in the desktop app (LibraryForm.Firmware.cs): the folders are looked through for known firmware
// (NesCore.Firmware) after the game scan; what is found is kept for the BIOS settings' "Library" choice (EmulatorHost.FirmwarePath),
// left out of the games, and listed in a "BIOS / firmware" section above the shelf while it is filtered to a system with firmware
// found (hidden otherwise), and as a line on the Systems view's tiles.
public partial class LibraryActivity
{
    TextView _firmwareView = null!;

    View CreateFirmwareView()
    {
        float d = Resources!.DisplayMetrics!.Density;
        _firmwareView = UiUtil.Label(this, 12);
        _firmwareView.SetPadding((int)(12 * d), (int)(6 * d), (int)(12 * d), (int)(6 * d));
        _firmwareView.SetBackgroundColor(UiUtil.Panel);
        _firmwareView.Visibility = ViewStates.Gone;
        return _firmwareView;
    }

    /// <summary>Looks through every library folder for firmware on a background thread; the result replaces the app's index.</summary>
    void StartFirmwareScan(List<string> folders, CancellationToken ct)
    {
        if (folders.Count == 0) return;
        string path = System.IO.Path.Combine(FilesDir!.AbsolutePath, "firmware.json"); // EmulatorHost.FirmwarePath
        var resolver = ContentResolver!;
        FirmwareIndex.OpenLocation ??= s => resolver.OpenInputStream(Android.Net.Uri.Parse(s)!);
        Task.Run(() =>
        {
            var idx = new FirmwareIndex();
            foreach (var f in folders)
                try { LibraryStore.ScanFirmware(this, f, idx, ct); }
                catch (Exception e) when (e is IOException or Java.Lang.Exception) { } // permission revoked, folder gone
            if (ct.IsCancellationRequested) return;
            try { idx.Save(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            RunOnUiThread(() =>
            {
                if (_destroyed || ct.IsCancellationRequested) return;
                FirmwareIndex.Current = idx;
                Rebuild();
            });
        }, ct);
    }

    /// <summary>The section for the system the shelf is filtered to; hidden without one, or when none of its firmware was found.</summary>
    void UpdateFirmwareView()
    {
        var lines = _system is { } s && _systemsView.Visibility != ViewStates.Visible ? FirmwareReport.Lines(s, FirmwareIndex.Current) : [];
        if (lines.Count == 0) { _firmwareView.Visibility = ViewStates.Gone; return; }
        _firmwareView.Text = "BIOS / firmware in the library\n" + string.Join("\n", lines.Select(l => l.Text));
        _firmwareView.Visibility = ViewStates.Visible;
    }

    static bool IsFirmware(LibEntry e) => FirmwareIndex.Current.IsFirmwareFile(e.Uri);

    static string FirmwareTileLine(ConsoleSystem s) => FirmwareReport.Summary(s, FirmwareIndex.Current) ?? "";
}
