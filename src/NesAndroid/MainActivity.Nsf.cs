using Android.Content;
using Android.Content.PM;
using Android.Views;
using NesCore.Nsf;

namespace NesAndroid;

// NSF / NSFe music: the player screen (NsfPlayerScreen) replaces the game picture and touch controls while an NSF is
// loaded; playback continues in the background through NsfPlaybackService (foreground service + media notification);
// "Export WAV" renders the current track offline into a file picked with the system document picker.
public partial class MainActivity
{
    const int RequestNsfExport = 72, RequestNotifyPermission = 73;
    const string PrefNsfRepeat = "nsf_repeat";
    NsfPlayerScreen _nsfScreen = null!;
    MusicPlayerScreen _musicScreen = null!;
    bool _nsfBackground, _askedNotify;
    (byte[] data, int song, int apuMute, int chipMute, string label, double from, double to)? _pendingExport;

    void InitNsf(GameLayout root)
    {
        _host.NsfRepeatMode = (NsfRepeat)Math.Clamp(Store.GetInt(PrefNsfRepeat, 0), 0, 2);
        _nsfScreen = new NsfPlayerScreen(this, _host) { Visibility = ViewStates.Gone };
        _nsfScreen.ExportRequested = () => StartNsfExport();
        _nsfScreen.ExportClipRequested = (a, b) => StartNsfExport(a, b);
        _nsfScreen.RepeatChanged = r => Store.Edit()!.PutInt(PrefNsfRepeat, (int)r)!.Apply();
        root.PlayerView = _nsfScreen;
        root.AddView(_nsfScreen, root.IndexOfChild(_controls) + 1);
        _musicScreen = new MusicPlayerScreen(this, _host) { Visibility = ViewStates.Gone };
        _musicScreen.AddToPlaylistRequested = AddTrackToPlaylist; // the list's file part (MainActivity.Playlists.cs)
        _musicScreen.SaveListRequested = SaveMusicList;
        _musicScreen.OpenListRequested = OpenRomPicker;
        root.AddView(_musicScreen, root.IndexOfChild(_controls) + 1);
    }

    /// <summary>After a load: player screen for an NSF, game picture + touch controls otherwise.</summary>
    void UpdateNsfView()
    {
        var p = _host.Nsf;
        if (p != null)
        {
            _musicScreen.Visibility = ViewStates.Gone;
            _nsfScreen.Bind(p);
            _nsfScreen.Visibility = ViewStates.Visible;
            ((GameLayout)_nsfScreen.Parent!).PlayerView = _nsfScreen;
            _controls.Visibility = ViewStates.Gone;
            if (!_nsfScreen.IsInTouchMode) _nsfScreen.FocusDefault(); // D-pad / remote: start on play / pause
            AskNotificationPermission();
        }
        else if (_host.MusicActive)
        {
            _nsfScreen.Visibility = ViewStates.Gone;
            _musicScreen.Bind();
            _musicScreen.Visibility = ViewStates.Visible;
            ((GameLayout)_musicScreen.Parent!).PlayerView = _musicScreen; // laid out over the picture like the NSF screen
            _controls.Visibility = ViewStates.Gone;
            if (!_musicScreen.IsInTouchMode) _musicScreen.FocusDefault();
        }
        else if (_nsfScreen.Visibility == ViewStates.Visible || _musicScreen.Visibility == ViewStates.Visible)
        {
            _nsfScreen.Visibility = ViewStates.Gone;
            _musicScreen.Visibility = ViewStates.Gone;
            _controls.Visibility = ViewStates.Visible;
        }
    }

    /// <summary>Android 13+: the media notification of background playback needs the notification permission (asked once per run).</summary>
    void AskNotificationPermission()
    {
        if (_askedNotify || !OperatingSystem.IsAndroidVersionAtLeast(33)) return;
        _askedNotify = true;
        if (CheckSelfPermission(Android.Manifest.Permission.PostNotifications) != Permission.Granted)
            RequestPermissions(new[] { Android.Manifest.Permission.PostNotifications }, RequestNotifyPermission);
    }

    /// <summary>OnPause: with music playing, keep the emulation running and hand over to the playback service. Returns true if it did.</summary>
    bool NsfEnterBackground()
    {
        if (!_host.NsfPlaying || IsFinishing) return false;
        try
        {
            NsfPlaybackService.Host = _host;
            var i = new Intent(this, typeof(NsfPlaybackService));
            if (OperatingSystem.IsAndroidVersionAtLeast(26)) StartForegroundService(i); else StartService(i);
            _nsfBackground = true;
            return true;
        }
        catch (Exception) { return false; } // e.g. foreground service start not allowed: pause as usual
    }

    void NsfLeaveBackground()
    {
        if (!_nsfBackground) return;
        _nsfBackground = false;
        try { StopService(new Intent(this, typeof(NsfPlaybackService))); } catch { }
    }

    /// <summary>Exports the current track, or with <paramref name="fromMs"/> / <paramref name="toMs"/> just that clip (A-B).</summary>
    void StartNsfExport(double fromMs = -1, double toMs = -1)
    {
        var p = _host.Nsf;
        if (p == null) return;
        int song = p.Song;
        string label = p.File.TrackLabel(song);
        int apu, chips;
        lock (_host.EmuLock) { apu = _host.Nes.Apu.MuteMask & 0x1F; chips = p.Mapper.ChipMuteMask; }
        _pendingExport = (p.File.Raw, song, apu, chips, label, fromMs, toMs);
        string range = toMs > fromMs && fromMs >= 0 ? $" ({NsfPlayer.FormatTime(fromMs).Replace(':', '.')}-{NsfPlayer.FormatTime(toMs).Replace(':', '.')})" : "";
        string name = $"{(p.File.Title.Length > 0 ? p.File.Title : "nsf")} - {p.Index + 1:00} {label}{range}.wav";
        foreach (char c in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("audio/wav");
        intent.PutExtra(Intent.ExtraTitle, name);
        try { StartActivityForResult(intent, RequestNsfExport); }
        catch (Exception ex) { Toast.MakeText(this, "Cannot open file picker: " + ex.Message, ToastLength.Long)!.Show(); }
    }

    bool HandleNsfResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode != RequestNsfExport) return false;
        if (resultCode != Result.Ok || data?.Data == null || _pendingExport is not { } job) { _pendingExport = null; return true; }
        _pendingExport = null;
        var uri = data.Data;
        Toast.MakeText(this, "Exporting \"" + job.label + "\"…", ToastLength.Short)!.Show();
        var resolver = ContentResolver!;
        var t = new Thread(() =>
        {
            string msg;
            try
            {
                const int rate = 44100;
                var samples = NsfPlayer.Render(job.data, job.song, rate, muteMask: job.apuMute, chipMute: job.chipMute, fromMs: job.from, toMs: job.to);
                using (var s = resolver.OpenOutputStream(uri) ?? throw new IOException("Cannot write the file"))
                    NsfPlayer.WriteWav(s, samples, rate);
                msg = "Exported " + NsfPlayer.FormatTime(samples.Length * 1000.0 / rate) + " of \"" + job.label + "\"";
            }
            catch (Exception ex) { msg = "Export failed: " + ex.Message; }
            RunOnUiThread(() => { if (!_destroyed) Toast.MakeText(this, msg, ToastLength.Long)!.Show(); });
        }) { IsBackground = true, Name = "WAV export" };
        try { t.Priority = System.Threading.ThreadPriority.BelowNormal; } catch { }
        t.Start();
        return true;
    }
}
