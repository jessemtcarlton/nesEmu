using Android.Graphics;
using Android.Views;
using NesCore.Video;

namespace NesAndroid;

// Video recording: the menu's "Video recording" section (record / stop, picture, size, quality, sound), the Record video hotkey,
// and the REC indicator under the menu button. Files go to Movies/BeamRacer (VideoSink.cs). Leaving the app (another screen
// covering it, home) stops the recording and saves the file, so the system cannot kill the app with a recording half-written.
public partial class MainActivity
{
    const string PrefVideo = "video_options";
    VideoOptions _videoOptions = new() { Scale = 2 };
    TextView _recText = null!;
    readonly Action _recTick;
    bool _videoBusy;

    void InitVideo(GameLayout root)
    {
        _videoOptions = Store.GetString(PrefVideo, null) is { } saved ? VideoOptions.Parse(saved) : new VideoOptions { Scale = 2 }; // 2x by default on a phone
        _recText = new TextView(this) { Typeface = UiUtil.MonoFace(this), TextSize = 13, Visibility = ViewStates.Gone }; // magenta: red is the slowdown mark's alone
        _recText.SetShadowLayer(3, 1, 1, Color.Black);
        root.RecText = _recText;
        root.AddView(_recText); // after the SurfaceView, like the other overlays
        _host.VideoEnded += msg => RunOnUiThread(() => { Android.Util.Log.Info("BeamRacer", msg); Toast.MakeText(this, msg, ToastLength.Long)!.Show(); UpdateRec(); });
    }

    void SaveVideoOptions() => Store.Edit()!.PutString(PrefVideo, _videoOptions.Serialize())!.Apply();

    void BuildVideoRows()
    {
        Section(MenuScope.Video);
        var rec = PanelButton("Record video", ToggleVideo, () => _host.IsLoaded && !_videoBusy, primary: true);
        OnRefresh(() => rec.Text = _host.Video is { } v ? "Stop recording (" + VideoTiming.Clock(v.Seconds) + ")" : _videoBusy ? "Saving…" : "Record video");
        Row(rec);
        Caption(() => "Saved to Movies/BeamRacer as MP4 when you stop; the picture, size, quality and sound are in Settings > Recording.");
    }

    /// <summary>Settings > Recording: the video's picture, size, quality and sound (fixed while a recording runs).</summary>
    void BindVideoRecordingRows()
    {
        string? Busy() => _host.RecordingVideo || _videoBusy ? "Fixed while a video records." : null;
        Bind("video-picture", () =>
        {
            Choice(RL, ["Raw pixels", "As displayed"], () => (int)_videoOptions.Picture, i => { _videoOptions.Picture = (VideoPicture)i; SaveVideoOptions(); }, help: RT);
            Caption(() => "One video frame per game frame: fast-forward and slow motion play back at normal speed; rewinding and pauses are left out. "
                + "\"As displayed\" uses the filter, crop and TV frame (not the curved CRT glass); HD packs and Lua drawing are not recorded. Leaving the app stops the recording.");
        }, [PrefVideo], Busy, ResetVideoOptions);
        Bind("video-size", () => Choice(RL, ["1x", "2x", "3x", "4x"], () => _videoOptions.Scale - VideoOptions.MinScale,
            i => { _videoOptions.Scale = VideoOptions.MinScale + i; SaveVideoOptions(); }, help: RT), [PrefVideo], Busy, ResetVideoOptions);
        Bind("video-quality", () => Choice(RL, VideoOptions.QualityNames, () => (int)_videoOptions.Quality,
            i => { _videoOptions.Quality = (VideoQuality)i; SaveVideoOptions(); }, help: RT), [PrefVideo], Busy, ResetVideoOptions);
        Bind("video-sound", () => Toggle(RL, () => _videoOptions.Audio, on => { _videoOptions.Audio = on; SaveVideoOptions(); }, help: RT),
            [PrefVideo], Busy, ResetVideoOptions);
    }

    void ResetVideoOptions() => _videoOptions = new VideoOptions { Scale = 2 }; // 2x by default on a phone

    /// <summary>Menu button and hotkey: starts a recording or stops and saves the running one (off the UI thread).</summary>
    void ToggleVideo()
    {
        if (_videoBusy) return;
        if (!_host.IsLoaded) { Toast.MakeText(this, "Load a game first", ToastLength.Short)!.Show(); return; }
        bool stop = _host.RecordingVideo;
        var opts = _videoOptions.Clone();
        var display = _host.UserDisplay;
        _videoBusy = true;
        UpdateRec();
        ThreadPool.QueueUserWorkItem(_ =>
        {
            string msg;
            try
            {
                if (stop) msg = _host.StopVideo() ?? "";
                else { _host.StartVideo(this, opts, display); msg = "Recording video"; }
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or IOException or Java.Lang.Exception)
            { msg = "Could not start the recording: " + ex.Message; }
            RunOnUiThread(() =>
            {
                _videoBusy = false;
                if (_destroyed) return;
                if (msg.Length > 0) { Android.Util.Log.Info("BeamRacer", msg); Toast.MakeText(this, msg, stop ? ToastLength.Long : ToastLength.Short)!.Show(); }
                UpdateRec();
                RefreshPanel();
            });
        });
    }

    /// <summary>The REC indicator: shown while recording, ticking every half second.</summary>
    void UpdateRec()
    {
        if (_destroyed) return;
        _recText.RemoveCallbacks(_recTick);
        var v = _host.Video;
        if (v == null) { _recText.Visibility = ViewStates.Gone; return; }
        _recText.Text = "● REC " + VideoTiming.Clock(v.Seconds) + (v.DroppedFrames > 0 ? " (" + v.DroppedFrames + " dropped)" : "");
        _recText.SetTextColor(v.DroppedFrames > 0 ? UiUtil.Warn : new Color(unchecked((int)NesCore.Branding.Theme.Magenta)));
        if (_recText.Visibility != ViewStates.Visible) { _recText.Visibility = ViewStates.Visible; _recText.RequestLayout(); }
        _recText.PostDelayed(_recTick, 500);
    }

    /// <summary>OnStop: a recording is saved when the app leaves the screen.</summary>
    void StopVideoForBackground()
    {
        if (_host.RecordingVideo) _host.EndVideo("Recording stopped: the app left the screen");
    }
}
