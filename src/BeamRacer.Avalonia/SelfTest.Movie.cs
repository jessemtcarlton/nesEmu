using NesCore;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// File > Movie (headless): record from now, stop, play from the start, export as FCEUX .fm2, play the .fm2 back, and the
// menu's disabled items saying why. The emulation thread runs the frames.
static partial class SelfTest
{
    static bool _movieChecked;

    static void MovieChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string tag, string outDir)
    {
        _movieChecked = true;
        var h = session.Host;
        var movie = menus.SelectMany(m => m.All()).First(n => n.Text == "_Movie");
        var stop = movie.Items.First(n => n.Text == "_Stop");
        Check(stop.Enabled?.Invoke() == false && stop.DisabledReason?.Invoke() == " - no movie is playing or recording" && movie.Items.All(n => n.IsSeparator || n.Text.Length > 0),
            $"{tag}: File > Movie > Stop is disabled with its reason before a movie runs");
        string nesmov = Path.Combine(outDir, "selftest" + Movie.Extension), fm2 = Path.Combine(outDir, "selftest.fm2");
        ui.Files.Enqueue(nesmov);
        commands.RecordMovie(false);
        WaitFrames(h, 90);
        bool recording = h.Movies.Mode == MovieMode.Recording;
        commands.StopMovie();
        int length = h.Movies.Movie?.Length ?? 0;
        Check(recording && length >= 60 && File.Exists(nesmov), $"{tag}: File > Movie > Record from now records ({length} frames) and Stop writes the file");
        commands.PlayMovieFromStart();
        WaitFrames(h, 20);
        Check(h.Movies.Mode == MovieMode.Playing && h.Movies.Frame > 0, $"{tag}: Play from start plays the movie (frame {h.Movies.Frame} of {length})");
        commands.StopMovie();
        ui.Files.Enqueue(fm2);
        commands.ExportFm2();
        bool fm2Ok = File.Exists(fm2) && File.ReadAllText(fm2).Contains("romFilename", StringComparison.Ordinal);
        ui.Files.Enqueue(fm2);
        commands.PlayMovie();
        WaitFrames(h, 10);
        Check(fm2Ok && h.Movies.Mode == MovieMode.Playing && h.Movies.Movie?.Length == length,
            $"{tag}: the movie exports as FCEUX .fm2 and plays back from it ({h.Movies.Movie?.Length} frames)");
        commands.StopMovie();
        bool ro = h.Movies.ReadOnly;
        commands.ToggleMovieReadOnly();
        Check(h.Movies.ReadOnly != ro, $"{tag}: File > Movie > Read-only toggles ({ui.Last})");
        commands.ToggleMovieReadOnly();
        foreach (var f in new[] { nesmov, fm2 }) File.Delete(f);
    }

    static void WaitFrames(EmulatorHost h, int n)
    {
        long end = Interlocked.Read(ref h.FramesRun) + n;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (Interlocked.Read(ref h.FramesRun) < end && sw.Elapsed.TotalSeconds < 10) Thread.Sleep(5);
    }
}
