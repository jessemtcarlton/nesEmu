using System.Globalization;
using NesCore.Music;
using NesCore.Nsf;

namespace NesEmu;

/// <summary>
/// The music player view of both desktop apps without its controls (GBS, VGM, SPC, SID, HES, KSS, SAP, GSF files, NSF tracks
/// and .m3u playlists): the list's rows, the playing track's lines, transport, seek, the list's edits, open and save, and the
/// WAV export, with every text the views show. Call from the UI thread; it takes the emulation lock where it reads the player.
/// </summary>
public sealed class MusicPlayerModel
{
    readonly EmulatorHost _host;

    public MusicPlayerModel(EmulatorHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        _host = host;
    }

    MusicPlayer Player => _host.Music.Player;

    // ---- texts
    public const string PrevTip = "Go back to the previous track, or to the start of this one after 3 s.";
    public const string PlayTip = "Pause or resume; after the end, play the list from the start.";
    public const string NextTip = "Play the next track (in shuffle order when Shuffle is on).";
    public const string ShuffleTip = "Play the tracks in a random order.";
    public const string RepeatTip = "Play the list once, repeat the list, or repeat the playing track without end.";
    public const string SeekTip = "Jump to a point in the track. Does nothing on a track of unknown length.";
    public const string AddTip = "Add music files to the list.";
    public const string RemoveTip = "Take the selected track out of the list (the file stays).";
    public const string UpTip = "Move the selected track up the list.";
    public const string DownTip = "Move the selected track down the list.";
    public const string EditTip = "Change the selected track's title, length, loop, fade and loop count.";
    public const string OpenTip = "Load a playlist (.m3u).";
    public const string SaveTip = "Save the list as a playlist (.m3u).";
    public const string ExportTip = "Write the track that is playing to a WAV file. Cancel stops it and leaves no file.";
    public const string EditOkTip = "Keep the changes to the track (Enter).";
    public static readonly string[] RepeatNames = ["Play list once", "Repeat list", "Repeat track"];

    /// <summary>The list's columns: header, width at 96 DPI, tip.</summary>
    public static readonly (string Header, int Width, string Tip)[] Columns =
    [
        ("#", 36, "The track's place in the list."), ("Title", 300, "The track's title, from its file or as you edited it."),
        ("File", 200, "The file the track is in."), ("Length", 70, "How long the track plays before it fades."),
        ("Fade", 56, "How long it takes to fade out at the end."),
    ];

    /// <summary>The edit dialog's fields: label, and the playlist field it is.</summary>
    public static readonly string[] EditLabels =
        ["Title", "Length (m:ss, empty: the file's)", "Loop (m:ss, \"-\": whole track)", "Fade (m:ss, empty: the file's)", "Loop count (empty: once)"];

    /// <summary>The music files a file dialog offers.</summary>
    public static string[] MusicPatterns => [.. MusicFormats.Extensions.Select(e => "*" + e)];

    // ---- what the view shows

    /// <summary>The list as rows (#, title, file and track, length, fade), copied under the lock.</summary>
    public List<string[]> Rows()
    {
        lock (_host.EmuLock)
        {
            var p = Player;
            return [.. p.Entries.Select((e, i) => new[]
            {
                (i + 1).ToString(CultureInfo.InvariantCulture), p.TitleOf(e),
                e.Name + (e.Track >= 0 ? "  #" + (e.Track + 1).ToString(CultureInfo.InvariantCulture) : ""),
                e.LengthMs >= 0 ? MusicPlaylist.FormatTime(e.LengthMs) : "", e.FadeMs >= 0 ? MusicPlaylist.FormatTime(e.FadeMs) : "",
            })];
        }
    }

    /// <summary>The player as it is now (taken under the lock: the emulation thread changes the list on a gapless switch).</summary>
    public MusicSnapshot Snapshot()
    {
        lock (_host.EmuLock) return Player.Snapshot();
    }

    public NsfRepeat Repeat { get { lock (_host.EmuLock) return Player.Repeat; } }

    public bool Shuffle { get { lock (_host.EmuLock) return Player.Shuffle; } }

    /// <summary>The time line: elapsed / length, with the seek progress while a seek runs.</summary>
    public static string TimeText(in MusicSnapshot s)
    {
        string seeking = s.SeekFraction < 1 ? $"Seeking {(int)(s.SeekFraction * 100)}%   " : "";
        return seeking + MusicPlaylist.FormatTime((int)s.ElapsedMs) + (s.UnknownLength ? "" : " / " + MusicPlaylist.FormatTime(s.TotalMs));
    }

    /// <summary>The play button's text.</summary>
    public string PlayText(in MusicSnapshot s) => _host.Paused || s.Stopped ? "▶ Play" : "⏸ Pause";

    /// <summary>The seek bar's place, 0 to 1 (0 for a track of unknown length).</summary>
    public static double SeekPosition(in MusicSnapshot s) => s.TotalMs > 0 ? Math.Clamp((double)s.ElapsedMs / s.TotalMs, 0, 1) : 0;

    // ---- transport

    public void Play(int index)
    {
        _ = MusicPlayer.RunStepAsync(_host.WithMusic, _ => index, p => p.Start(index));
        _host.Paused = false;
    }

    public void Previous()
    {
        _ = MusicPlayer.RunStepAsync(_host.WithMusic, p => p.PreviousTarget, p => p.Previous());
        _host.Paused = false;
    }

    public void Next()
    {
        _ = MusicPlayer.RunStepAsync(_host.WithMusic, p => p.NextTarget, p => p.Next());
        _host.Paused = false;
    }

    /// <summary>The play button: after the end, the list from the start; else pause or resume through the app's own pause.</summary>
    public void PlayPause(Action togglePause)
    {
        ArgumentNullException.ThrowIfNull(togglePause);
        bool stopped;
        lock (_host.EmuLock) stopped = Player.Stopped;
        if (stopped) Play(0);
        else togglePause();
    }

    public void SetRepeat(int choice) => _host.WithMusic(p => p.Repeat = (NsfRepeat)Math.Clamp(choice, 0, RepeatNames.Length - 1));

    public void SetShuffle(bool on) => _host.WithMusic(p => p.Shuffle = on);

    /// <summary>Jumps to a point of the track (a fraction of its length); nothing on a track of unknown length.</summary>
    public void Seek(double fraction)
    {
        int total;
        lock (_host.EmuLock) total = Player.TotalMs;
        if (total > 0) { double ms = Math.Clamp(fraction, 0, 1) * total; _host.WithMusic(p => p.Seek(ms)); }
    }

    // ---- the list's edits

    public void Remove(int index) => _host.WithMusic(p => { if (index >= 0 && index < p.Entries.Count) { p.RemoveAt(index); p.Modified = true; } });

    /// <summary>Moves a track by <paramref name="by"/> places; false when it cannot go there.</summary>
    public bool Move(int index, int by)
    {
        int count;
        lock (_host.EmuLock) count = Player.Entries.Count;
        int to = index + by;
        if (index < 0 || index >= count || to < 0 || to >= count) return false;
        _host.WithMusic(p => { p.Move(index, to); p.Modified = true; });
        return true;
    }

    /// <summary>Adds music files to the list.</summary>
    public void AddFiles(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var add = paths.Select(f => new MusicEntry { Path = Path.GetFullPath(f), Name = Path.GetFileName(f), Format = MusicFormats.CodeOfName(f) }).ToList();
        if (add.Count == 0) return;
        _host.WithMusic(p => { p.Add(add); p.Modified = true; });
    }

    /// <summary>A track's fields for the edit dialog, in <see cref="EditLabels"/> order; null when there is no such track.</summary>
    public string[]? EditFields(int index)
    {
        MusicEntry e;
        lock (_host.EmuLock)
        {
            if (index < 0 || index >= Player.Entries.Count) return null;
            e = Player.Entries[index].Clone();
        }
        return
        [
            e.Title, e.LengthMs >= 0 ? MusicPlaylist.FormatTime(e.LengthMs) : "",
            e.LoopWhole ? "-" : e.LoopMs >= 0 ? MusicPlaylist.FormatTime(e.LoopMs) + (e.LoopIsStart ? "-" : "") : "",
            e.FadeMs >= 0 ? MusicPlaylist.FormatTime(e.FadeMs) : "", e.LoopCount > 0 ? e.LoopCount.ToString(CultureInfo.InvariantCulture) : "",
        ];
    }

    /// <summary>Applies the edit dialog's fields to a track. Null when done, else what is wrong with them.</summary>
    public string? Edit(int index, IReadOnlyList<string> fields)
    {
        ArgumentNullException.ThrowIfNull(fields);
        string format;
        lock (_host.EmuLock)
        {
            if (index < 0 || index >= Player.Entries.Count) return "That track is no longer in the list.";
            format = Player.Entries[index].Format;
        }
        // the fields as a playlist line reads them (MusicPlaylist.ParseLine), so the editor and the file agree
        string F(int i) => i < fields.Count ? fields[i] ?? "" : "";
        string line = $"x::{(format.Length > 0 ? format : "NSF")},1,{F(0).Replace(",", "\\,", StringComparison.Ordinal)},{F(1)},{F(2)},{F(3)},{F(4)}";
        var parsed = MusicPlaylist.ParseLine(line);
        if (parsed.Error != null) return parsed.Error;
        _host.WithMusic(p =>
        {
            if (index >= p.Entries.Count) return;
            var t = p.Entries[index];
            t.Title = parsed.Title; t.LengthMs = parsed.LengthMs; t.LoopMs = parsed.LoopMs; t.LoopIsStart = parsed.LoopIsStart;
            t.LoopWhole = parsed.LoopWhole; t.FadeMs = parsed.FadeMs; t.LoopCount = parsed.LoopCount;
            p.Modified = true;
        });
        return null;
    }

    /// <summary>Opens a playlist in place of the list. Null when done, else the error.</summary>
    public string? OpenList(string path)
    {
        try { _host.LoadRom(path); return null; }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { return ex.Message; }
    }

    /// <summary>Where the save dialog starts: the list's own name and folder, or the first track's folder.</summary>
    public (string Name, string Folder) SaveSuggestion()
    {
        string? listPath, firstPath;
        lock (_host.EmuLock) { listPath = Player.ListPath; firstPath = Player.Entries.FirstOrDefault()?.Path; }
        return (listPath != null ? Path.GetFileName(listPath) : "Playlist.m3u", Path.GetDirectoryName(listPath ?? firstPath ?? "") ?? "");
    }

    public const string SaveTitle = "Save the playlist (in the music's folder: a list names only files in its folder)";

    /// <summary>Saves the list as a playlist; returns the status line, or throws nothing: an error comes back as the text.</summary>
    public string SaveList(string path, out bool failed)
    {
        failed = false;
        try
        {
            List<MusicEntry> copy;
            lock (_host.EmuLock) copy = [.. Player.Entries.Select(e => e.Clone())];
            MusicPlaylist.Save(path, copy);
            _host.WithMusic(q => { q.ListPath = Path.GetFullPath(path); q.Modified = false; });
            return "Saved " + Path.GetFileName(path);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { failed = true; return ex.Message; }
    }

    /// <summary>The playing track and the file name to suggest for its export; null when nothing plays.</summary>
    public (MusicEntry Track, string Name)? ExportTarget()
    {
        MusicEntry? e;
        string name;
        lock (_host.EmuLock) { e = Player.Current?.Clone(); name = e == null ? "" : Player.TitleOf(e); }
        if (e == null) return null;
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return (e, name + ".wav");
    }

    /// <summary>Renders a track to a WAV file off the UI thread, streamed as it is rendered; a cancelled or failed export leaves
    /// no file. <paramref name="progress"/> gets the fraction done (on the export's thread). The result is the status line.</summary>
    public static Task<string> ExportWav(MusicEntry track, string path, Action<double> progress, CancellationToken cancel) => Task.Run(() =>
    {
        long frames = 0;
        bool done = false;
        try
        {
            using (var fs = File.Create(path))
                frames = MusicPlayer.ExportWav(fs, MusicCore.MusicEngines.Open, track, 44100, progress: f => { progress(f); return !cancel.IsCancellationRequested; });
            done = !cancel.IsCancellationRequested;
        }
        finally
        {
            // a partly written file goes; a file the system will not let go of stays (the export's error is what the user sees)
            if (!done) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
        }
        return done ? $"Exported {MusicPlaylist.FormatTime((int)(frames * 1000 / 44100))} to {Path.GetFileName(path)}" : "Export cancelled";
    }, CancellationToken.None);

    /// <summary>The status line of an export that threw.</summary>
    public static string ExportFailed(Exception e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return "Export failed: " + e.GetBaseException().Message;
    }
}
