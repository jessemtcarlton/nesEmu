using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using NesCore;
using Movie = NesCore.Movie;

namespace NesAndroid;

// Movie (input recording) menu, file pickers (Storage Access Framework) and the movie / netplay status overlay.
public partial class MainActivity
{
    const int RequestMovieRecord = 90, RequestMoviePlay = 91, RequestMovieExport = 92;
    bool _movieFromPower, _movieReadOnly = true;
    TextView _infoText = null!;
    readonly Action _infoTick;

    /// <summary>Adds the "Movie" submenu (id 90, children 900+) and the "Netplay…" item (id 91).</summary>
    void BuildMovieNetplayMenu(IMenu m)
    {
        var mv = m.AddSubMenu(0, 90, 6, "Movie")!;
        bool loaded = _host.IsLoaded, active = _host.Movies.Active, net = _host.NetplayActive;
        mv.Add(0, 900, 0, "Record from power on…")!.SetEnabled(loaded && !net);
        mv.Add(0, 901, 1, "Record from now…")!.SetEnabled(loaded && !net);
        mv.Add(0, 902, 2, "Play (.nesmov / .fm2)…")!.SetEnabled(loaded && !net);
        mv.Add(0, 903, 3, active ? "Stop (" + _host.Movies.Describe() + ")" : "Stop")!.SetEnabled(active);
        mv.Add(0, 904, 4, "Read-only")!.SetCheckable(true)!.SetChecked(_movieReadOnly);
        mv.Add(0, 905, 5, "Export last movie as .fm2…")!.SetEnabled(_host.Movies.Movie != null && !active);
        m.Add(0, 91, 6, _host.NetplayActive ? "Netplay… (connected)" : "Netplay…");
    }

    bool HandleMovieNetplayMenu(int id)
    {
        switch (id)
        {
            case 91: StartActivity(new Intent(this, typeof(NetplayActivity))); return true;
            case 900: case 901: PickMovieSave(id == 900); return true;
            case 902: PickMovieOpen(); return true;
            case 903: _host.StopMovie(); return true;
            case 904:
                _movieReadOnly = !_movieReadOnly;
                lock (_host.EmuLock) _host.Movies.ReadOnly = _movieReadOnly;
                return true;
            case 905: PickFm2Save(); return true;
        }
        return id is 90 or (>= 900 and <= 999);
    }

    void InitMovieNetplay()
    {
        _host.Notice += msg => RunOnUiThread(() => Toast.MakeText(this, msg, ToastLength.Long)!.Show());
        _host.NetplayEnded += () => RunOnUiThread(() =>
        {
            SetInputConfig(_manualCfg, false);
            _host.RemoveSpriteLimit = GetSharedPreferences(Prefs, FileCreationMode.Private)!.GetBoolean(PrefNoSpriteLimit, false);
        });
        _infoText.PostDelayed(_infoTick, 250);
    }

    void UpdateInfo()
    {
        if (_destroyed) return;
        string t = "";
        var np = _host.Netplay;
        if (np != null)
            t = $"Netplay P{(np.Role == NetplayRole.Host ? 1 : 2)} | ping {np.RttMs:0} ms | delay {np.Delay} | frame {np.Frame}";
        else if (_host.Movies.Active)
        {
            var li = _host.Movies.LastInput;
            t = _host.Movies.Describe() + "\n" + MovieSession.Buttons(li.Pad1) + (_host.Nes.InputConfig.PlayerCount > 1 ? "  " + MovieSession.Buttons(li.Pad2) : "");
        }
        if (_infoText.Text != t) _infoText.Text = t;
        _infoText.Visibility = t.Length == 0 ? ViewStates.Invisible : ViewStates.Visible;
        _infoText.PostDelayed(_infoTick, 250);
    }

    // ------------------------------------------------------------ files
    void PickMovieSave(bool fromPower)
    {
        _movieFromPower = fromPower;
        var i = new Intent(Intent.ActionCreateDocument);
        i.AddCategory(Intent.CategoryOpenable);
        i.SetType("application/octet-stream");
        i.PutExtra(Intent.ExtraTitle, (_host.RomName != null ? System.IO.Path.GetFileNameWithoutExtension(_host.RomName) : "movie") + ".nesmov");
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
        i.PutExtra(Intent.ExtraTitle, (_host.RomName != null ? System.IO.Path.GetFileNameWithoutExtension(_host.RomName) : "movie") + ".fm2");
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
                Toast.MakeText(this, "Recording movie (Menu > Movie > Stop to save)", ToastLength.Long)!.Show();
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
