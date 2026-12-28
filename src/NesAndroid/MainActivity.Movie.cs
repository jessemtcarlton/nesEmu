using Android.Content;
using Android.Views;
using NesCore;
using Movie = NesCore.Movie;

namespace NesAndroid;

// Movie (input recording) menu, file pickers (Storage Access Framework) and the movie / netplay status overlay.
public partial class MainActivity
{
    const int RequestMovieRecord = 90, RequestMoviePlay = 91, RequestMovieExport = 92;
    bool _movieFromPower, _movieReadOnly = true;
    TextView _infoText = null!;
    string _infoKey = "";
    readonly Action _infoTick;

    void SetMovieReadOnly(bool on)
    {
        _movieReadOnly = on;
        lock (_host.EmuLock) _host.Movies.ReadOnly = on;
    }

    void InitMovieNetplay()
    {
        _host.Notice += msg => RunOnUiThread(() => Toast.MakeText(this, msg, ToastLength.Long)!.Show());
        _host.NetplayEnded += () => RunOnUiThread(() =>
        {
            SetInputConfig(_manualCfg, false);
            _host.RemoveSpriteLimit = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefNoSpriteLimit, false);
            _host.EmulateOamCorruption = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefOamCorruption, false);
        });
        _host.NetplayGameChanged += () => RunOnUiThread(AfterNetplayGameChanged); // MainActivity.NetplayGame.cs
        _infoText.PostDelayed(_infoTick, 250);
    }

    void UpdateInfo()
    {
        if (_destroyed) return;
        string t = "";
        var np = _host.Netplay;
        if (np != null)
            t = $"Netplay P{np.PlayerIndex + 1}/{np.PlayerCount} | {np.StatsText}" + (np.DesyncFrame >= 0 ? " | DESYNC" : "");
        else if (_host.Movies.Active)
        {
            var li = _host.Movies.LastInput;
            t = _host.Movies.Describe() + "\n" + MovieSession.Buttons(li.Pad1) + (_host.Nes.InputConfig.PlayerCount > 1 ? "  " + MovieSession.Buttons(li.Pad2) : "");
        }
        if (_host.IsLoaded && _host.FamilyKeyboardPlugged && _host.TapeStatus() is { Length: > 0 } tape) t = t.Length > 0 ? t + "\n" + tape : tape; // MainActivity.FamilyBasic.cs
        var full = InfoWithOsd(t, out var key); // + TAS on-screen display (MainActivity.Tas.cs)
        if (key != _infoKey) { _infoKey = key; _infoText.TextFormatted = full; }
        _infoText.Visibility = key.Length == 0 ? ViewStates.Invisible : ViewStates.Visible;
        UpdateTasBar(); // pause state may change from elsewhere (movie end, hotkey, netplay peer)
        UpdateVrButton(); // the 3-D button follows the game (MainActivity.Cardboard.cs)
        _infoText.PostDelayed(_infoTick, InfoIntervalMs);
    }

    // ------------------------------------------------------------ files
    void PickMovieSave(bool fromPower)
    {
        _movieFromPower = fromPower;
        var i = new Intent(Intent.ActionCreateDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("application/octet-stream");
        i.PutExtra(Intent.ExtraTitle, (_host.SaveBase ?? "movie") + ".nesmov");
        try { StartActivityForResult(i, RequestMovieRecord); } catch (Exception ex) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); }
    }

    void PickMovieOpen()
    {
        var i = new Intent(Intent.ActionOpenDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("*/*");
        i.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission | ActivityFlags.GrantPersistableUriPermission);
        try { StartActivityForResult(i, RequestMoviePlay); } catch (Exception ex) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); }
    }

    void PickFm2Save()
    {
        var i = new Intent(Intent.ActionCreateDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("text/plain");
        i.PutExtra(Intent.ExtraTitle, (_host.SaveBase ?? "movie") + ".fm2");
        try { StartActivityForResult(i, RequestMovieExport); } catch (Exception ex) { Toast.MakeText(this, ex.Message, ToastLength.Long)!.Show(); }
    }

    Action<byte[]> UriSink(Android.Net.Uri uri) => bytes =>
    {
        using var s = ContentResolver!.OpenOutputStream(uri, "wt")!;
        s.Write(bytes, 0, bytes.Length);
    };

    bool HandleMovieResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode is not (RequestMovieRecord or RequestMoviePlay or RequestMovieExport)) return false;
        if (resultCode != Result.Ok || data?.Data == null) return true;
        var uri = data.Data;
        try
        {
            if (requestCode == RequestMovieRecord)
            {
                _host.StartMovieRecording(_movieFromPower, UriSink(uri));
                Toast.MakeText(this, "Recording movie (Menu > Movie & netplay > Stop to save)", ToastLength.Long)!.Show();
            }
            else if (requestCode == RequestMovieExport)
            {
                var mv = _host.Movies.Movie ?? throw new InvalidOperationException("No movie");
                var bytes = System.Text.Encoding.UTF8.GetBytes(mv.ToFm2());
                UriSink(uri)(bytes);
                Toast.MakeText(this, "Exported .fm2", ToastLength.Short)!.Show();
            }
            else
            {
                try { ContentResolver!.TakePersistableUriPermission(uri, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission); } catch { }
                byte[] raw;
                using (var s = ContentResolver!.OpenInputStream(uri)!) { var ms = new MemoryStream(); s.CopyTo(ms); raw = ms.ToArray(); }
                bool nes = raw.Length > 4 && raw[0] == (byte)'N' && raw[1] == (byte)'M' && raw[2] == (byte)'O' && raw[3] == (byte)'V';
                var warnings = new List<string>();
                var movie = nes ? Movie.FromBytes(raw) : Movie.FromFm2(System.Text.Encoding.UTF8.GetString(raw), warnings);
                _host.StartMoviePlayback(movie, _movieReadOnly, nes ? UriSink(uri) : null);
                Toast.MakeText(this, $"Playing movie: {movie.Length} frames" + (warnings.Count > 0 ? " (" + string.Join("; ", warnings) + ")" : ""), ToastLength.Long)!.Show();
            }
        }
        catch (Exception ex) { Toast.MakeText(this, "Movie: " + ex.Message, ToastLength.Long)!.Show(); }
        return true;
    }
}
