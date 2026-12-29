using NesCore;

namespace NesEmu;

/// <summary>File menu video recording: record / stop (also the Record video hotkey), the options, rendering a movie to video,
/// and the REC indicator in the status bar.</summary>
public sealed partial class MainForm
{
    readonly ToolStripMenuItem _videoItem = new("Record &video…");
    /// <summary>File &gt; Video options (moved to Settings &gt; Recording): the picture, size, quality and sound are on that page.</summary>
    ToolStripMenuItem _videoOptions = null!;
    /// <summary>"REC 1:23" while recording (magenta: red is the slowdown mark's alone).</summary>
    readonly ToolStripStatusLabel _recLabel = new() { Text = "", ForeColor = Theme.Magenta, Visible = false };

    void AddVideoMenu(ToolStripMenuItem file)
    {
        _videoItem.Click += (_, _) => { if (Host.RecordingVideo) StopVideo(); else RecordVideoAs(); };
        file.DropDownItems.Add(_videoItem);
        file.DropDownItems.Add(new ToolStripMenuItem("Render &movie to video…", null, (_, _) => RenderMovieToVideo()));
        _videoOptions = MovedItem("Video options", "recording");
        file.DropDownItems.Add(_videoOptions);
        file.DropDownItems.Add(new ToolStripMenuItem("Open videos folder", null, (_, _) =>
        {
            ShellOpen.Folder(VideoDir(), create: true);
        }));
        file.DropDownItems.Add(new ToolStripSeparator());
        file.DropDownOpening += (_, _) => RefreshVideoUi();
        Host.VideoEnded += msg => BeginInvokeSafe(() => { _statusLabel.Text = msg; RefreshVideoUi(); });
    }

    string VideoDir() => _settings.EffectiveVideoDir;

    string VideoFileName() => Host.VideoFileName();

    /// <summary>File > Record video...: asks where, then starts.</summary>
    void RecordVideoAs()
    {
        if (!Host.IsLoaded) { _statusLabel.Text = "No ROM loaded"; return; }
        var dir = VideoDir();
        try { Directory.CreateDirectory(dir); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        using var dlg = new SaveFileDialog { Filter = "MP4 video (*.mp4)|*.mp4", Title = "Record video", InitialDirectory = dir, FileName = VideoFileName(), OverwritePrompt = true };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        StartVideo(dlg.FileName);
    }

    /// <summary>The Record video hotkey: starts a recording in the videos folder with a dated name, or stops the running one.</summary>
    void ToggleVideoHotkey()
    {
        if (Host.RecordingVideo) { StopVideo(); return; }
        if (!Host.IsLoaded) { _statusLabel.Text = "No ROM loaded"; return; }
        StartVideo(Path.Combine(VideoDir(), VideoFileName()));
    }

    internal bool StartVideo(string path)
    {
        try
        {
            Host.StartVideo(path, _settings.Video, _display.Options);
            _settings.VideoFolder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
            _statusLabel.Text = EmulatorHost.VideoStartedText(path, _inputMap.HotkeyText(Hotkey.RecordVideo));
            return true;
        }
        catch (NotSupportedException ex) { ShowError("Video recording is not available\n\n" + ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        { _statusLabel.Text = "Could not start the recording: " + ex.Message; }
        finally { RefreshVideoUi(); }
        return false;
    }

    internal void StopVideo()
    {
        Cursor = Cursors.WaitCursor;
        try { if (Host.StopVideo() is { } msg) _statusLabel.Text = msg; }
        finally { Cursor = Cursors.Default; RefreshVideoUi(); }
    }

    void ShowError(string text)
    {
        if (TestAnswer != null) { Console.WriteLine("selftest: error box: " + text.Split('\n')[0]); return; }
        MessageBox.Show(this, text, "BeamRacer", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    void RefreshVideoUi()
    {
        bool rec = Host.RecordingVideo;
        _videoItem.Text = rec ? "Stop &video recording" : "Record &video…";
        _videoItem.ShortcutKeyDisplayString = _inputMap.HotkeyText(Hotkey.RecordVideo);
        _videoOptions.Enabled = !rec;
        UpdateRecLabel();
    }

    /// <summary>The status bar's REC field (title timer).</summary>
    void UpdateRecLabel()
    {
        var v = Host.Video;
        if (v == null) { if (_recLabel.Visible) { _recLabel.Visible = false; _recLabel.Text = ""; } return; }
        string t = Host.VideoRecText();
        if (_recLabel.Text != t) _recLabel.Text = t;
        _recLabel.ToolTipText = Host.VideoPath + (v.DroppedFrames > 0 ? "\nFrames were dropped: the encoder could not keep up (try a smaller size or Raw pixels)" : "");
        _recLabel.ForeColor = v.DroppedFrames > 0 ? Theme.Amber : Theme.Magenta;
        _recLabel.Visible = !HintHoldsStatusLine; // a menu description that holds the status line hides the REC field too (MenuHints)
    }

    // ------------------------------------------------------------------ movie to video
    void RenderMovieToVideo()
    {
        if (!Host.IsLoaded) { _statusLabel.Text = "Open the movie's game first"; return; }
        using var open = new OpenFileDialog { Filter = "Movies (*.nesmov;*.fm2;*.bk2)|*.nesmov;*.fm2;*.bk2|All files (*.*)|*.*", Title = "Render movie to video: choose the movie" };
        if (open.ShowDialog(this) != DialogResult.OK) return;
        Movie movie;
        try { movie = NesEmu.Viewers.TasEditorForm.LoadMovieFile(open.FileName, new List<string>()); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException)
        { ShowError("Cannot read the movie\n\n" + ex.Message); return; }
        var dir = VideoDir();
        try { Directory.CreateDirectory(dir); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        using var save = new SaveFileDialog
        {
            Filter = "MP4 video (*.mp4)|*.mp4", Title = "Render movie to video", InitialDirectory = dir, OverwritePrompt = true,
            FileName = Path.GetFileNameWithoutExtension(open.FileName) + ".mp4",
        };
        if (save.ShowDialog(this) != DialogResult.OK) return;
        RenderMovie(movie, save.FileName, Path.GetFileName(open.FileName));
    }

    /// <summary>Renders with a progress window (modal; Cancel deletes the partial file). Returns the error, or null.</summary>
    internal string? RenderMovie(Movie movie, string path, string movieName)
    {
        using var dlg = new VideoRenderForm(Host, movie, path, movieName, _settings.Video.Clone(), _display.Options);
        dlg.ShowDialog(this);
        _statusLabel.Text = dlg.Result;
        if (dlg.Error == null) _settings.VideoFolder = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        return dlg.Error;
    }
}
