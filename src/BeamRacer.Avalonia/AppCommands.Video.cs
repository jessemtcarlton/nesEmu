using NesCore;
using NesCore.Video;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// File > Record video, Video options, Open videos folder and Render movie to video, as the Windows app's MainForm.Video.cs,
// through the shared host (EmulatorHost.Video.cs, NesCore.Video). The encoder is the platform's: Media Foundation on Windows
// (BeamRacer.Host/Video/MfVideoWriter.cs); Linux and macOS have none yet, so starting says why.
sealed partial class AppCommands
{
    static readonly (string Name, string[] Patterns) Mp4 = ("MP4 video (*.mp4)", ["*.mp4"]);

    /// <summary>Whether this machine can record (an encoder for this platform exists).</summary>
    public static bool CanRecordVideo => OperatingSystem.IsWindows();

    string VideoDir()
    {
        string dir = session.Settings.EffectiveVideoDir;
        try { Directory.CreateDirectory(dir); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return dir;
    }

    /// <summary>File &gt; Record video… / Stop video recording.</summary>
    public async void RecordOrStopVideo()
    {
        if (Host.RecordingVideo) { StopVideo(); return; }
        if (!Host.IsLoaded) { ui.Status("No game loaded"); return; }
        string? path = await ui.PickSaveFile("Record video", Mp4, Host.VideoFileName()).ConfigureAwait(true);
        if (path != null) StartVideo(path);
    }

    /// <summary>The Record video hotkey: starts in the videos folder with a dated name, or stops the running recording.</summary>
    public void ToggleVideoHotkey()
    {
        if (Host.RecordingVideo) { StopVideo(); return; }
        if (!Host.IsLoaded) { ui.Status("No game loaded"); return; }
        StartVideo(Path.Combine(VideoDir(), Host.VideoFileName()));
    }

    /// <summary>Starts recording to <paramref name="path"/> with the Video options; false (with the reason shown) when it cannot.</summary>
    public bool StartVideo(string path)
    {
        try
        {
            Host.StartVideo(path, session.Settings.Video, session.View);
            session.Settings.VideoFolder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            session.Settings.Save();
            ui.Status(EmulatorHost.VideoStartedText(path, session.Map.HotkeyText(Hotkey.RecordVideo)));
            return true;
        }
        catch (NotSupportedException e) { ui.Warn("Video recording is not available", e.Message); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            ui.Status("Could not start the recording: " + e.Message);
        }
        return false;
    }

    /// <summary>Stops the recording and completes the file.</summary>
    public void StopVideo()
    {
        if (Host.StopVideo() is { } said) ui.Status(said);
    }

    /// <summary>File &gt; Open videos folder.</summary>
    public void OpenVideosFolder() => ui.OpenFolder(VideoDir());

    /// <summary>File &gt; Render movie to video…: a movie of the running game rendered as fast as the machine allows, with progress.</summary>
    public async void RenderMovieToVideo()
    {
        if (!Host.IsLoaded) { ui.Status("Open the movie's game first"); return; }
        string? moviePath = await ui.PickFile("Render movie to video: choose the movie", MovieFiles.PlayTypes, null).ConfigureAwait(true);
        if (moviePath == null) return;
        Movie movie;
        try { movie = MovieFiles.Load(moviePath, []); }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException or UnauthorizedAccessException)
        {
            ui.Warn("Cannot read the movie", e.Message);
            return;
        }
        VideoDir();
        string? path = await ui.PickSaveFile("Render movie to video", Mp4, Path.GetFileNameWithoutExtension(moviePath) + ".mp4").ConfigureAwait(true);
        if (path == null) return;
        string? error = await ui.RenderMovie(movie, path, Path.GetFileName(moviePath)).ConfigureAwait(true);
        if (error == null)
        {
            session.Settings.VideoFolder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            session.Settings.Save();
        }
    }

    /// <summary>Video options: picture, size, quality or sound changed (saved at once).</summary>
    public void SetVideoOptions(Action<VideoOptions> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        change(session.Settings.Video);
        session.Settings.Save();
    }
}
