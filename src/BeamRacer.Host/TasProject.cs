using NesCore;
using NesCore.Systems;
using NesCore.Tas;

namespace NesEmu;

/// <summary>
/// The TAS editor's project for both desktop apps' windows (the Windows app's TasEditorForm, the cross-platform app's
/// TasEditorWindow): the project's file, new projects, opening, saving, exporting and autosaving, markers and branches, the
/// status lines and the window's texts. The editing itself is <see cref="TasEditor"/> (NesCore.Tas), run under the emulation lock.
/// </summary>
public sealed class TasProject(EmulatorHost host, Settings settings)
{
    // ---- texts
    public const string RecordTip = "On: buttons you press are written at the cursor; off: the input log only plays.";
    public const string FollowTip = "Keep the playing frame in view.";
    public const string PlayTip = "Play or pause.";
    public const string BackTip = "One frame back.";
    public const string ForwardTip = "One frame forward.";
    public const string StartTip = "Go to frame 0.";
    public const string SeekTip = "Go to the frame typed beside it.";
    public const string SeekBoxTip = "A frame number; Enter or Seek goes there.";
    public const string MarkersTip = "Markers and their notes; double-click one to go there.";
    public const string BranchesTip = "Saved branches; double-click one to load it.";
    public const string BranchSaveTip = "Keep the input log and the state at the cursor as a new branch.";
    public const string BranchLoadTip = "Go back to the selected branch: its input log and its state (double-click).";
    public const string BranchDeleteTip = "Delete the selected branch.";
    public const string PromptOkTip = "Use the name typed (Enter).";
    public const string PromptCancelTip = "Close without saving anything (Esc).";
    public const string DiscardQuestion = "Discard the changes to the current TAS project? (File > Save keeps them.)";
    public const string NoInputRows = "Clipboard has no input rows (fm2 \"|0|RLDUTSBA|…\" or bk2 \"|..|UDLRSsBA|…\")";
    /// <summary>The "no rows" message for the project's system (its clipboard row format).</summary>
    public string NoInputRowsText { get { lock (host.EmuLock) return Editor is { } e ? "Clipboard has no input rows (" + e.Layout.RowExample + ")" : NoInputRows; } }
    /// <summary>The most controllers the window offers a Record box for (the PC Engine's multitap).</summary>
    public const int MaxRecordPads = 5;
    /// <summary>The fm2 export item's reason while another system's project is open.</summary>
    public const string Fm2NesOnly = " - NES games only";
    /// <summary>The TAS editor hotkey with the music player running.</summary>
    public const string NotForMusic = "The TAS editor is for games, not the music player";
    public static string PadTip(int pad) => $"Record player {pad + 1}'s buttons; untick to keep what the log has for them.";
    public static readonly int[] GreenzoneChoicesMb = [128, 256, 512, 1024, 2048];
    public static readonly int[] AutosaveChoicesMin = [0, 1, 2, 5, 10];
    public static string AutosaveName(int minutes) => minutes == 0 ? "Off" : "Every " + minutes + " min";

    /// <summary>A marker in the side list.</summary>
    public sealed record MarkerItem(int Frame, string Note)
    {
        public override string ToString() => Frame + ": " + Note;
    }

    /// <summary>The project open in the host (null: none).</summary>
    public TasEditor? Editor => host.Tas;
    /// <summary>The project's .nesmov (null: not saved yet, or opened from another format).</summary>
    public string? Path { get; private set; }
    public int Length { get { lock (host.EmuLock) return Editor?.Length ?? 0; } }
    public bool Dirty { get { lock (host.EmuLock) return Editor?.Dirty == true; } }
    public int GreenzoneMb => settings.TasGreenzoneMb;
    public int AutosaveMinutes => settings.TasAutosaveMinutes;

    /// <summary>"TAS Editor - name *": the file and unsaved changes.</summary>
    public string Title
    {
        get
        {
            var e = Editor;
            return "TAS Editor" + (Path != null ? " - " + System.IO.Path.GetFileName(Path) : e != null ? " - (new project)" : "") + (e?.Dirty == true ? " *" : "");
        }
    }

    /// <summary>A file name for the game: its name (or "movie") and <paramref name="extension"/>.</summary>
    public string DefaultName(string extension) => (host.RomName.Length > 0 ? host.RomName : "movie") + extension;

    // ---- projects
    Movie BlankMovie()
    {
        lock (host.EmuLock) return TasEditor.NewMovie(host.Core);
    }

    /// <summary>Opens a movie as the project (the main window and the selftest too).</summary>
    public void NewFrom(Movie movie, string? path)
    {
        var ed = new TasEditor(movie);
        host.OpenTas(ed, settings.TasGreenzoneMb * 1024L * 1024);
        Path = path;
    }

    /// <summary>A copy of the movie session's movie (current or last) as the project, when it is for this game. Returns the status line.</summary>
    public string FromLastMovie()
    {
        Movie copy;
        string? path;
        lock (host.EmuLock)
        {
            var m = host.Movies.Movie;
            if (m == null || m.System != host.Core.System || (m.RomCrc != 0 && m.RomCrc != host.Core.ContentCrc)) return "No movie for this game in the movie session";
            copy = Movie.FromBytes(m.ToBytes());
            path = host.MoviePath;
        }
        NewFrom(copy, path);
        return $"Opened the movie session's movie ({copy.Length} frames)";
    }

    /// <summary>When the window opens with no project: the movie session's movie, else a new project from power on.</summary>
    public string OpenDefault()
    {
        try
        {
            string said = FromLastMovie();
            if (Editor == null) { NewFrom(BlankMovie(), null); said = "New project from power on"; }
            return said;
        }
        catch (InvalidOperationException e) { return e.Message; }
    }

    /// <summary>A new project from power on or from the current state. Throws <see cref="InvalidOperationException"/> without a game.</summary>
    public string NewProject(bool fromState)
    {
        var m = BlankMovie();
        if (fromState) lock (host.EmuLock) m.StartState = host.Core.SaveState();
        NewFrom(m, null);
        return fromState ? "New project starting from the current state" : "New project from power on";
    }

    /// <summary>Opens a .nesmov, FCEUX .fm2 or BizHawk .bk2 as the project. Throws what <see cref="MovieFiles.Load(string, List{string}, EmulatorHost?)"/> throws.</summary>
    public string Open(string path)
    {
        var warnings = new List<string>();
        var m = MovieFiles.Load(path, warnings, host);
        NewFrom(m, MovieFiles.IsNative(path) ? path : null);
        return $"Opened {System.IO.Path.GetFileName(path)}: {m.Length} frames" + (warnings.Count > 0 ? " - " + string.Join("; ", warnings) : "");
    }

    /// <summary>Saves the project to <paramref name="path"/> (.nesmov). Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/>.</summary>
    public string Save(string path)
    {
        var e = Editor ?? throw new InvalidOperationException("No project");
        byte[] data;
        lock (host.EmuLock) data = e.ToBytes();
        File.WriteAllBytes(path, data);
        lock (host.EmuLock) e.Dirty = false;
        Path = path;
        return "Saved " + System.IO.Path.GetFileName(path);
    }

    /// <summary>Writes the input log as FCEUX .fm2 or BizHawk .bk2.</summary>
    public string Export(string path, bool bk2)
    {
        var e = Editor ?? throw new InvalidOperationException("No project");
        var warnings = new List<string>();
        if (bk2) { byte[] d; lock (host.EmuLock) d = host.Bk2Bytes(e.Movie, warnings); File.WriteAllBytes(path, d); }
        else
        {
            if (e.Movie.System != ConsoleSystem.Nes) throw new InvalidOperationException("FCEUX .fm2 is a NES format");
            string t; lock (host.EmuLock) t = e.Movie.ToFm2(); File.WriteAllText(path, t);
        }
        return "Exported " + System.IO.Path.GetFileName(path) + (warnings.Count > 0 ? " - " + string.Join("; ", warnings) : "");
    }

    /// <summary>Where autosave writes: the project's file, else "game.autosave.nesmov" in the saves folder.</summary>
    public string AutosavePath()
    {
        if (Path != null) return Path;
        Directory.CreateDirectory(Settings.SaveDir);
        return System.IO.Path.Combine(Settings.SaveDir, DefaultName(".autosave.nesmov"));
    }

    /// <summary>The autosave timer: writes the project when it has changes. The status line, or null when there was nothing to do.</summary>
    public string? Autosave()
    {
        var e = Editor;
        if (e == null || !Dirty) return null;
        try
        {
            byte[] data;
            lock (host.EmuLock) data = e.ToBytes();
            var p = AutosavePath();
            File.WriteAllBytes(p, data);
            if (p == Path) lock (host.EmuLock) e.Dirty = false;
            return "Autosaved " + System.IO.Path.GetFileName(p) + " at " + DateTime.Now.ToShortTimeString();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return "Autosave failed: " + ex.Message; }
    }

    public void SetGreenzoneMb(int mb)
    {
        settings.TasGreenzoneMb = mb;
        lock (host.EmuLock) if (Editor is { } e) { e.Greenzone.MemoryBudget = mb * 1024L * 1024; e.Greenzone.Prune(e.Frame); }
    }

    public void SetAutosaveMinutes(int minutes) => settings.TasAutosaveMinutes = minutes;

    // ---- editing
    /// <summary>Runs an edit under the emulation lock; the error's message, or null.</summary>
    public string? Do(Action<TasEditor> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        var e = Editor;
        if (e == null) return null;
        try { lock (host.EmuLock) edit(e); return null; }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IndexOutOfRangeException) { return ex.Message; }
    }

    public bool CanUndo { get { lock (host.EmuLock) return Editor?.CanUndo == true; } }
    public bool CanRedo { get { lock (host.EmuLock) return Editor?.CanRedo == true; } }
    public string UndoText { get { lock (host.EmuLock) return "_Undo" + (Editor is { CanUndo: true } e ? " " + e.UndoName : ""); } }
    public string RedoText { get { lock (host.EmuLock) return "_Redo" + (Editor is { CanRedo: true } e ? " " + e.RedoName : ""); } }

    /// <summary>The rows <paramref name="at"/>.. as fm2 text for the clipboard ("" without a project).</summary>
    public string Copy(int at, int count) { lock (host.EmuLock) return Editor?.Copy(at, count) ?? ""; }

    /// <summary>Pastes fm2 or bk2 rows; the status line.</summary>
    public string Paste(int at, string text, bool insert)
    {
        int n = 0;
        Do(e => n = e.Paste(at, text, insert));
        return n > 0 ? $"Pasted {n} frame(s)" : NoInputRowsText;
    }

    public string MarkerNote(int frame)
    {
        lock (host.EmuLock) return Editor != null && Editor.Movie.Markers.TryGetValue(frame, out var note) ? note : "";
    }

    /// <summary>The next or previous marker from <paramref name="frame"/>, or -1.</summary>
    public int JumpMarker(int frame, bool next)
    {
        lock (host.EmuLock) return Editor == null ? -1 : next ? Editor.NextMarker(frame) : Editor.PreviousMarker(frame);
    }

    public string NextBranchName { get { lock (host.EmuLock) return "Branch " + ((Editor?.Movie.Branches.Count ?? 0) + 1); } }

    public string SaveBranch(string name)
    {
        string said = "";
        if (Do(e => { var b = e.SaveBranch(host.Core, name); said = $"Branch \"{b.Name}\" saved at frame {b.Frame}"; }) is { } error) return error;
        return said;
    }

    /// <summary>Loads branch <paramref name="index"/>: its input log and its state (the picture too). The status line.</summary>
    public string LoadBranch(int index)
    {
        string said = "";
        string? error = Do(e =>
        {
            if (index >= e.Movie.Branches.Count) return;
            var b = e.Movie.Branches[index];
            e.LoadBranch(host.Core, b);
            lock (host.FrontLock) host.CopyTasPicture();
            said = $"Branch \"{b.Name}\" loaded (frame {b.Frame})";
        });
        return error ?? said;
    }

    public void DeleteBranch(int index) => Do(e => { if (index < e.Movie.Branches.Count) e.DeleteBranch(e.Movie.Branches[index]); });

    /// <summary>What the window shows: the cursor, the status and greenzone lines, and (when they changed since the version the
    /// window has, <see cref="View"/>) the markers and branches with their new version.</summary>
    public readonly record struct ViewState(int Cursor, bool Recording, string Status, string Greenzone, int Version, List<MarkerItem>? Markers, List<string>? Branches);

    public ViewState View(int version)
    {
        var e = Editor ?? throw new InvalidOperationException("No project");
        lock (host.EmuLock)
        {
            int frame = e.Seeking ? e.SeekTarget : e.Frame;
            var m = e.Movie;
            int hash = HashCode.Combine(m.Markers.Count, m.Branches.Count, m.Markers.Count > 0 ? m.Markers.Last().GetHashCode() : 0);
            List<MarkerItem>? markers = null;
            List<string>? branches = null;
            if (hash != version)
            {
                markers = [.. m.Markers.Select(kv => new MarkerItem(kv.Key, kv.Value))];
                branches = [.. m.Branches.Select(b => $"{b.Name}  (frame {b.Frame}, {b.Time.LocalDateTime:t})")];
            }
            string status = (e.Seeking ? "Seeking to " : "Frame ") + frame + " / " + e.Length + $"   lag {m.LagFrameCount}   rerecords {m.Rerecords}" + (e.Recording ? "   RECORDING" : "");
            var g = e.Greenzone;
            string gz = $"Greenzone: {g.Count} states, {g.MemoryUsed / (1024.0 * 1024):0.0} MB" + (g.StateBytes > 0 ? $" ({g.StateBytes / 1024.0:0.#} KB a state, about {g.FramesThatFit} fit)" : "");
            return new ViewState(frame, e.Recording, status, gz, hash, markers, branches);
        }
    }

    /// <summary>--selftest: draws some input, sets a marker, saves a branch and seeks (synchronously). Returns a summary line.</summary>
    public string Demo()
    {
        var e = Editor ?? throw new InvalidOperationException("no project");
        lock (host.EmuLock)
        {
            var core = host.Core;
            uint start = Mask(e, 0, "Start", "Run", "Pause", "Option"), right = Mask(e, 0, "Right", "Left Right"), a = Mask(e, 0, "A", "1", "I", "Fire");
            int pad2 = e.Pads > 1 ? e.Layout.Groups[1].Port : e.Layout.Groups[0].Port;
            uint b = Mask(e, pad2, "B", "2", "II", "Fire");
            for (int f = 0; f < 240; f++) if (f % 40 > 30) e.SetButtons(f, 0, start, f % 80 > 70);
            for (int f = 100; f < 200; f++) e.SetButtons(f, 0, f % 3 == 0 ? right : a, true);
            e.SetMarker(120, "selftest marker");
            e.SeekTo(core, 150);
            e.SaveBranch(core, "selftest branch");
            e.SetButtons(140, pad2, b, true);
            e.SeekTo(core, 180);
            lock (host.FrontLock) host.CopyTasPicture();
            return $"{core.SystemName()}: frame {e.Frame}/{e.Length}, greenzone {e.Greenzone.Count} states, lag {e.Movie.LagFrameCount}, branches {e.Movie.Branches.Count}, undo '{e.UndoName}'";
        }
    }

    /// <summary>The mask of the first of <paramref name="names"/> that <paramref name="port"/>'s columns have (0: none).</summary>
    public static uint Mask(TasEditor e, int port, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(names);
        foreach (var n in names)
            foreach (var c in e.Layout.Columns)
                if (c.Port == port && c.Name == n) return c.Mask;
        return 0;
    }
}
