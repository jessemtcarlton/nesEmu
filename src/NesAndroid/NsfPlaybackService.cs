using Android.Content;
using Android.Content.PM;
using Android.Graphics.Drawables;
using Android.Media;
using Android.Media.Session;
using Android.OS;

namespace NesAndroid;

/// <summary>
/// Background NSF playback: while an NSF plays and the app is in the background, this foreground service (type
/// mediaPlayback) keeps the process alive and shows a media-style notification (previous / play-pause / next, track
/// title) backed by a MediaSession, so headset buttons and the system media controls work too. The emulation itself
/// keeps running on the <see cref="EmulatorHost"/> thread owned by <see cref="MainActivity"/>; the activity starts the
/// service when it goes to the background with music playing and stops it when it comes back.
/// </summary>
[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
public sealed class NsfPlaybackService : Service
{
    public const string ActionPrev = "io.github.jessemtcarlton.beamracer.nsf.PREV", ActionToggle = "io.github.jessemtcarlton.beamracer.nsf.TOGGLE",
        ActionNext = "io.github.jessemtcarlton.beamracer.nsf.NEXT", ActionStop = "io.github.jessemtcarlton.beamracer.nsf.STOP";
    const string Channel = "nsf_playback";
    const int NotificationId = 0x4E53;

    /// <summary>The host whose NSF is playing (set by the activity before starting the service).</summary>
    internal static EmulatorHost? Host;

    MediaSession? _session;
    EmulatorHost? _subscribed;
    readonly Handler _main = new(Looper.MainLooper!);

    public override IBinder? OnBind(Intent? intent) => null;

    public override void OnCreate()
    {
        base.OnCreate();
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            var ch = new NotificationChannel(Channel, "Music playback", NotificationImportance.Low) { Description = "NSF music player controls" };
            ch.SetShowBadge(false);
            ((NotificationManager)GetSystemService(NotificationService)!).CreateNotificationChannel(ch);
        }
        _session = new MediaSession(this, "BeamRacerNsf");
        _session.SetCallback(new SessionCallback(this));
        _session.Active = true;
        if (Host is { } h) { _subscribed = h; h.NsfStateChanged += OnStateChanged; }
    }

    void OnStateChanged() => _main.Post(() => { if (_session != null) Show(); });

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        var h = Host;
        switch (intent?.Action)
        {
            case ActionPrev: h?.NsfPrevious(); break;
            case ActionNext: h?.NsfNext(); break;
            case ActionToggle: h?.NsfTogglePlay(); break;
            case ActionStop:
                if (h != null) h.UserPaused = true;
                StopSelf();
                return StartCommandResult.NotSticky;
        }
        if (h?.Nsf == null) { StopSelf(); return StartCommandResult.NotSticky; }
        Show();
        return StartCommandResult.NotSticky;
    }

    PendingIntent Action(string action, int code) =>
        PendingIntent.GetService(this, code, new Intent(this, typeof(NsfPlaybackService)).SetAction(action), PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent)!;

    /// <summary>Builds the notification for the current track and (re)enters the foreground.</summary>
    void Show()
    {
        var h = Host;
        var p = h?.Nsf;
        if (h == null || p == null || _session == null) return;
        bool playing = h.NsfPlaying;
        string title = p.File.TrackLabel(p.Song);
        string album = p.File.Title.Length > 0 ? p.File.Title : (h.RomName ?? "NSF");
        string artist = p.File.Artist;

        _session.SetMetadata(new MediaMetadata.Builder()
            .PutString(MediaMetadata.MetadataKeyTitle, title)!
            .PutString(MediaMetadata.MetadataKeyAlbum, album)!
            .PutString(MediaMetadata.MetadataKeyArtist, artist)!
            .PutLong(MediaMetadata.MetadataKeyDuration, p.Repeat == NesCore.Nsf.NsfRepeat.One ? -1 : p.TotalMs(p.Song))!
            .Build());
        _session.SetPlaybackState(new PlaybackState.Builder()
            .SetActions(PlaybackState.ActionPlay | PlaybackState.ActionPause | PlaybackState.ActionPlayPause | PlaybackState.ActionSkipToNext | PlaybackState.ActionSkipToPrevious | PlaybackState.ActionStop)!
            .SetState(playing ? PlaybackStateCode.Playing : PlaybackStateCode.Paused, (long)p.ElapsedMs, playing ? 1f : 0f)!
            .Build());

        var open = PackageManager!.GetLaunchIntentForPackage(PackageName!);
        var content = open == null ? null : PendingIntent.GetActivity(this, 0, open, PendingIntentFlags.Immutable | PendingIntentFlags.UpdateCurrent);
#pragma warning disable CA1422 // Notification.Builder(Context) for API 24-25
        var b = OperatingSystem.IsAndroidVersionAtLeast(26) ? new Notification.Builder(this, Channel) : new Notification.Builder(this);
#pragma warning restore CA1422
        b.SetSmallIcon(Android.Resource.Drawable.IcMediaPlay)
         .SetContentTitle(title)
         .SetContentText(artist.Length > 0 ? album + " — " + artist : album)
         .SetOngoing(playing)
         .SetVisibility(NotificationVisibility.Public)
         .SetShowWhen(false)
         .SetDeleteIntent(Action(ActionStop, 4));
        if (content != null) b.SetContentIntent(content);
        Notification.Action Act(int icon, string label, string action, int code) =>
            new Notification.Action.Builder(Icon.CreateWithResource(this, icon), label, Action(action, code)).Build()!;
        b.AddAction(Act(Android.Resource.Drawable.IcMediaPrevious, "Previous", ActionPrev, 1));
        b.AddAction(playing ? Act(Android.Resource.Drawable.IcMediaPause, "Pause", ActionToggle, 2) : Act(Android.Resource.Drawable.IcMediaPlay, "Play", ActionToggle, 2));
        b.AddAction(Act(Android.Resource.Drawable.IcMediaNext, "Next", ActionNext, 3));
        b.SetStyle(new Notification.MediaStyle().SetMediaSession(_session!.SessionToken)!.SetShowActionsInCompactView(0, 1, 2));
        var n = b.Build()!;
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29)) StartForeground(NotificationId, n, ForegroundService.TypeMediaPlayback);
            else StartForeground(NotificationId, n);
        }
        catch (Exception)
        {
            // not allowed to (re)enter the foreground (background start restrictions): just update the notification
            ((NotificationManager)GetSystemService(NotificationService)!).Notify(NotificationId, n);
        }
    }

    public override void OnDestroy()
    {
        if (_subscribed != null) _subscribed.NsfStateChanged -= OnStateChanged;
        _subscribed = null;
        _session?.Release();
        _session = null;
        if (OperatingSystem.IsAndroidVersionAtLeast(24)) StopForeground(StopForegroundFlags.Remove);
        base.OnDestroy();
    }

    sealed class SessionCallback(NsfPlaybackService s) : MediaSession.Callback
    {
        public override void OnPlay() { if (Host is { NsfPlaying: false } h) h.NsfTogglePlay(); s.Show(); }
        public override void OnPause() { if (Host is { NsfPlaying: true } h) h.NsfTogglePlay(); s.Show(); }
        public override void OnSkipToNext() { Host?.NsfNext(); s.Show(); }
        public override void OnSkipToPrevious() { Host?.NsfPrevious(); s.Show(); }
        public override void OnStop() { if (Host != null) Host.UserPaused = true; s.StopSelf(); }
    }
}
