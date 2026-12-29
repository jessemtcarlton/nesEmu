using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// File > Movie: record (from power on or from now), play (.nesmov, FCEUX .fm2, BizHawk .bk2), play from the start, stop,
// read-only, export as .fm2, as the Windows app's MainForm.Movie.cs, through the shared host (EmulatorHost.Movie.cs) and
// NesEmu.MovieFiles. The TAS editor is not in this app yet.
sealed partial class AppCommands
{
    static readonly (string Name, string[] Patterns) NativeMovie = ("BeamRacer movie (*.nesmov)", ["*.nesmov"]);

    /// <summary>Movies need a game and no netplay session (which keeps its own input).</summary>
    public bool CanUseMovies => Host.IsLoaded && Host.Netplay == null;

    /// <summary>File &gt; Movie &gt; Record from power on / from now.</summary>
    public async void RecordMovie(bool fromPowerOn)
    {
        if (!CanUseMovies) return;
        string? path = await ui.PickSaveFile(fromPowerOn ? "Record movie from power on" : "Record movie from the current state", NativeMovie, Host.RomName + Movie.Extension);
        if (path == null) return;
        try
        {
            Host.StartMovieRecording(path, fromPowerOn);
            ui.Status("Recording movie (File > Movie > Stop to finish)");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            ui.Warn("BeamRacer", e.Message);
        }
    }

    /// <summary>File &gt; Movie &gt; Play.</summary>
    public async void PlayMovie()
    {
        if (!CanUseMovies) return;
        string? path = await ui.PickFile("Play movie", MovieFiles.PlayTypes, null);
        if (path != null) PlayMovieFile(path);
    }

    /// <summary>Plays a movie file (read-only as File &gt; Movie &gt; Read-only says).</summary>
    public void PlayMovieFile(string path)
    {
        try
        {
            var warnings = new List<string>();
            var movie = MovieFiles.Load(path, warnings, Host);
            Host.StartMoviePlayback(movie, MovieFiles.IsNative(path) ? path : null, Host.Movies.ReadOnly);
            ui.Status($"Playing {Path.GetFileName(path)}: {movie.Length} frames" + (warnings.Count > 0 ? " - " + string.Join("; ", warnings) : ""));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException or FormatException or NotSupportedException)
        {
            ui.Warn("BeamRacer", e.Message);
        }
    }

    /// <summary>File &gt; Movie &gt; Play from start (and its hotkey).</summary>
    public void PlayMovieFromStart()
    {
        if (Host.Netplay != null) { ui.Status("Not during netplay"); return; }
        try { ui.Status(Host.PlayMovieFromStart()); }
        catch (Exception e) when (e is InvalidOperationException or IOException or InvalidDataException) { ui.Status(e.Message); }
    }

    /// <summary>File &gt; Movie &gt; Stop.</summary>
    public void StopMovie()
    {
        Host.StopMovie();
        ui.Status("Movie stopped");
    }

    /// <summary>File &gt; Movie &gt; Read-only: playback never records over the movie.</summary>
    public void ToggleMovieReadOnly() => ui.Status(Host.ToggleReadOnly());

    /// <summary>File &gt; Movie &gt; Export last movie as FCEUX .fm2.</summary>
    public async void ExportFm2()
    {
        var mv = Host.Movies.Movie;
        if (mv == null || Host.Movies.Active) return;
        string? path = await ui.PickSaveFile("Export movie", ("FCEUX movie (*.fm2)", ["*.fm2"]), Host.RomName + ".fm2");
        if (path == null) return;
        try
        {
            File.WriteAllText(path, mv.ToFm2());
            ui.Status("Exported " + Path.GetFileName(path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ui.Warn("BeamRacer", e.Message);
        }
    }
}
