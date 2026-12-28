using System.Text;
using NesCore.Systems;

namespace NesCore.Tas;

/// <summary>
/// The TAS editor model (piano roll): a <see cref="Movie"/> edited frame by frame, its <see cref="Greenzone"/>, lag flags, markers,
/// branches and undo/redo. The emulation follows the input log: the host calls <see cref="NextInput"/> before and
/// <see cref="AfterFrame"/> after every frame it runs, and <see cref="SeekStep"/> while <see cref="Seeking"/>.
/// <see cref="Frame"/> is the playback cursor = frames emulated since the movie start (the next frame to run).
/// Editing frame e drops the greenzone after e; if the emulation is already past e it is re-synchronised by a seek back to the
/// cursor (from the nearest greenzone state, emulation only: no audio, no pictures in between).
/// Works for every system: the frames are the core's own <see cref="InputFrame"/> bytes (kept as <see cref="PortInput"/>, which
/// carries all 32), the columns come from the core's layout (<see cref="Layout"/>), the greenzone holds the core's raw states.
/// The NES keeps its own paths (its input devices, turbo, the Lua bus hooks).
/// Not thread-safe: call every member under the host's emulation lock.
/// </summary>
public sealed class TasEditor
{
    public Movie Movie { get; }
    public readonly Greenzone Greenzone = new();
    /// <summary>Playback cursor: frames emulated since the movie start.</summary>
    public int Frame { get; private set; }
    /// <summary>Lag flags (<see cref="Movie.Lag"/>) are known for frames below this one.</summary>
    public int ValidEnd { get; private set; }
    /// <summary>Recording: live input of the pads in <see cref="RecordPads"/> (bit n = pad n+1) overwrites the input log.</summary>
    public bool Recording;
    public int RecordPads = 0xF;
    /// <summary>Stop (pause) when playback reaches the end of the input log instead of appending live input.</summary>
    public bool PauseAtEnd = true;
    /// <summary>Re-synchronise the emulation when a frame before the cursor is edited (seek back to the cursor).</summary>
    public bool AutoRestore = true;
    /// <summary>Set when anything changed since the last save (autosave).</summary>
    public bool Dirty;
    /// <summary>Raised after the input log, markers or branches changed (under the emulation lock).</summary>
    public event Action? Changed;

    int _seekTarget = -1;
    bool _stale;           // emulation state does not match the input log any more (edited before the cursor)
    InputConfig _savedCfg;
    bool _started;
    int _pendingFlags;

    TasLayout? _layout;

    /// <summary>An editor of <paramref name="movie"/>. A movie of another system than the NES gets its columns when it is started on
    /// its game (<see cref="Start"/>), or from <paramref name="layout"/>.</summary>
    public TasEditor(Movie movie, TasLayout? layout = null)
    {
        ArgumentNullException.ThrowIfNull(movie);
        Movie = movie;
        _layout = layout ?? (movie.System == ConsoleSystem.Nes ? TasLayout.ForNes(TasLayout.PadsOf(movie)) : null);
    }

    /// <summary>The piano roll's columns, the clipboard rows and the cell access for the movie's system.</summary>
    public TasLayout Layout => _layout ?? throw new InvalidOperationException("The TAS editor has not been started on the game yet");

    public int Length => Movie.Frames.Count;
    /// <summary>Controllers shown (and recordable).</summary>
    public int Pads => Layout.Groups.Count;
    public bool Seeking => _seekTarget >= 0;
    public int SeekTarget => _seekTarget;
    public bool IsLag(int frame) => frame < ValidEnd && Movie.IsLag(frame);
    public bool IsEmulated(int frame) => frame < ValidEnd;
    /// <summary>The next frame would not run (end of the log, not recording, pause at end): the host pauses.</summary>
    public bool WillStop => !Seeking && Frame >= Movie.Frames.Count && !Recording && PauseAtEnd && _pendingFlags == 0;

    /// <summary>An empty project for the game loaded in <paramref name="core"/> (from power on): its CRC, system and BIOS, the NES's
    /// region, revisions and input devices, the other cores' enhancements as a recording would keep them.</summary>
    public static Movie NewMovie(IConsoleCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (!core.IsLoaded) throw new InvalidOperationException("Load a ROM first");
        if (core is Nes nes)
            return new Movie { RomCrc = nes.Cart!.Crc, Region = nes.Region, CpuRevision = nes.CpuRevision, PpuRevision = nes.PpuRevision, InputConfig = nes.InputConfig };
        var m = new Movie { RomCrc = core.ContentCrc, System = core.System, Bios = (core as IBiosCore)?.BiosId };
        if (core is IEnhancedCore ec) m.Enhancements = Enhancements.Applied(ec);
        return m;
    }

    // ------------------------------------------------------------------ lifecycle
    /// <summary>Starts the movie on the console (power on or embedded state) and captures greenzone frame 0. Seeks to <paramref name="frame"/>
    /// right away when it is above 0 (call <see cref="SeekStep"/> or <see cref="SeekTo"/>).</summary>
    public void Start(IConsoleCore core, int frame = 0)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (!core.IsLoaded) throw new InvalidOperationException("No ROM loaded");
        if (Movie.System != core.System)
            throw new InvalidDataException($"This movie was recorded on the {Platforms.NameOf(Movie.System, Movie.PlatformId)}, not the {core.SystemName()}");
        if (Movie.RomCrc != 0 && Movie.RomCrc != core.ContentCrc)
            throw new InvalidDataException($"This movie was recorded with a different ROM (movie CRC {Movie.RomCrc:X8}, loaded ROM {core.ContentCrc:X8})");
        if (core is Nes nes)
        {
            if (!_started) _savedCfg = nes.InputConfig;
            nes.InputConfig = Movie.InputConfig;
            try
            {
                if (Movie.StartState != null) nes.LoadState(Movie.StartState);
                else { MovieSession.UseMovieBios(nes, Movie); if (Movie.Region != nes.Region) nes.Region = Movie.Region; nes.PowerOn(); Array.Clear(nes.Ppu.FrameBuffer); }
            }
            catch { nes.InputConfig = _savedCfg; throw; }
        }
        else
        {
            if (Movie.StartState != null) core.LoadState(Movie.StartState);
            else { MovieSession.UseMovieBios(core, Movie); core.PowerOn(); Array.Clear(core.FrameBuffer); }
            // the movie's enhancements, as a playback runs them (the user's colour choice stays); the host's gate puts its own back after
            if (core is IEnhancedCore ec) ec.Enhancements = Movie.Enhancements.Shared with { ColourCorrection = ec.Enhancements.ColourCorrection };
        }
        if (Movie.RomCrc == 0) Movie.RomCrc = core.ContentCrc;
        _layout = TasLayout.For(core, Movie);
        _started = true;
        Greenzone.Clear();
        Greenzone.Capture(0, core);
        Frame = 0; ValidEnd = 0; _stale = false; _seekTarget = -1;
        if (frame > 0) RequestSeek(frame);
    }

    /// <summary>Gives the console its own input devices back.</summary>
    public void Stop(IConsoleCore core)
    {
        if (_started && core is Nes nes) nes.InputConfig = _savedCfg;
        _started = false;
        _seekTarget = -1;
    }

    // ------------------------------------------------------------------ running
    /// <summary>A reset / power cycle requested while the editor runs: goes into the input of the next frame.</summary>
    public void QueueReset(bool power) => _pendingFlags |= _layout is { IsNes: false } l ? (power ? l.Input.PowerFlag : l.Input.ResetFlag)
        : power ? PortInput.FlagPower : PortInput.FlagReset;

    /// <summary>
    /// Input for the next frame (<see cref="Frame"/>). While recording, the live input of the recorded pads replaces the logged one
    /// (held turbo buttons are baked into plain presses). Returns false when the frame must not run: end of the input log with
    /// <see cref="PauseAtEnd"/> (not recording) or a seek is pending.
    /// </summary>
    public bool NextInput(IConsoleCore core, in PortInput live, out PortInput input)
    {
        ArgumentNullException.ThrowIfNull(core);
        var layout = Layout;
        input = default;
        if (Seeking) return false;
        int f = Frame;
        bool atEnd = f >= Movie.Frames.Count;
        if (atEnd && !Recording && PauseAtEnd && _pendingFlags == 0) return false;
        var p = atEnd ? default : Movie.Frames[f];
        if (Recording || atEnd)
        {
            var l = live;
            if (core is Nes nes) l.BakeTurbo(nes.Ppu.FrameCount); // the other cores' hosts bake turbo before (ForCore)
            var rec = atEnd ? l : p;
            if (!atEnd) rec = MergeRecorded(layout, p, l);
            p = rec;
        }
        if (_pendingFlags != 0)
        {
            if (layout.IsNes) p.Flags |= (byte)_pendingFlags;
            else { var fr = p.ToFrame(); fr[layout.Input.FlagsOffset] |= (byte)_pendingFlags; p = PortInput.FromFrame(fr); }
            _pendingFlags = 0;
        }
        if (atEnd || !p.Equals(Movie.Frames[f])) RecordFrame(f, p, atEnd);
        input = p;
        return true;
    }

    /// <summary>Recording over a logged frame: the recorded pads' buttons from the live input, the other pads from the log; the
    /// inputs that are not pads (light gun, paddle, mat, tilt, keys, media changes) follow the live input; the log's reset / power stay.</summary>
    PortInput MergeRecorded(TasLayout layout, in PortInput logged, in PortInput live)
    {
        if (layout.IsNes)
        {
            var rec = logged;
            for (int i = 0; i < 4; i++) if ((RecordPads >> i & 1) != 0) rec[i] = live[i];
            rec.ZapperX = live.ZapperX; rec.ZapperY = live.ZapperY; rec.Paddle = live.Paddle; rec.PowerPad = live.PowerPad;
            rec.Flags = (byte)((logged.Flags & (PortInput.FlagReset | PortInput.FlagPower)) | (live.Flags & ~(PortInput.FlagReset | PortInput.FlagPower)));
            return rec;
        }
        var input = layout.Input;
        var lg = logged.ToFrame();
        var r = live.ToFrame();
        for (int i = 0; i < input.Ports.Count; i++)
            if ((RecordPads >> i & 1) == 0) input.SetButtons(ref r, i, input.GetButtons(lg, i));
        byte cmd = layout.CommandFlags;
        r[input.FlagsOffset] = (byte)((lg[input.FlagsOffset] & cmd) | (r[input.FlagsOffset] & ~cmd));
        return PortInput.FromFrame(r);
    }

    /// <summary>After the frame ran: advance the cursor, store the lag flag and the greenzone state.</summary>
    public void AfterFrame(IConsoleCore core)
    {
        ArgumentNullException.ThrowIfNull(core);
        Frame++;
        Movie.SetLag(Frame - 1, core.LagFrame);
        if (Frame - 1 == ValidEnd) ValidEnd = Frame;
        Greenzone.Capture(Frame, core);
        if (Greenzone.MemoryUsed > Greenzone.MemoryBudget) Greenzone.Prune(Frame);
    }

    // ------------------------------------------------------------------ seeking
    /// <summary>Moves the playback cursor to <paramref name="frame"/> (0..Length). Carried out by <see cref="SeekStep"/>.</summary>
    public void RequestSeek(int frame)
    {
        frame = Math.Clamp(frame, 0, Movie.Frames.Count);
        if (frame == Frame && !_stale) { _seekTarget = -1; return; }
        _seekTarget = frame;
    }

    public void CancelSeek() => _seekTarget = -1;

    /// <summary>
    /// Emulates towards the seek target for at most <paramref name="budgetMs"/> (emulation only: audio dropped, Lua bus hooks
    /// detached). Returns true when the target is reached (the frame buffer then holds frame target-1's picture) or no seek is pending.
    /// </summary>
    public bool SeekStep(IConsoleCore core, double budgetMs = 20)
    {
        ArgumentNullException.ThrowIfNull(core);
        int target = _seekTarget;
        if (target < 0) return true;
        if (_stale || target < Frame)
        {
            // restart from the greenzone: the state before the target's last frame, so that frame renders the picture
            int from = Greenzone.NearestAtOrBefore(Math.Max(0, target - 1));
            if (from < 0) { Greenzone.Clear(); Start(core); from = 0; _seekTarget = target; }
            else Greenzone.Load(from, core);
            Frame = from; _stale = false;
            if (target == 0) Array.Clear(core.FrameBuffer);
        }
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        long limit = (long)(budgetMs * System.Diagnostics.Stopwatch.Frequency / 1000);
        var nes = core as Nes;
        var hooks = nes?.Hooks;
        if (nes != null) { nes.Hooks = null; nes.Apu.DiscardOutput = true; }
        else core.BeginSpeculation(); // emulation only: no sound, no script hooks
        try
        {
            while (Frame < target)
            {
                var p = Frame < Movie.Frames.Count ? Movie.Frames[Frame] : default;
                if (nes != null) nes.ApplyInput(p); else core.ApplyInput(p.ToFrame());
                if (!core.RunFrame()) { _seekTarget = -1; _stale = true; return true; } // stopped by the debugger
                AfterFrame(core);
                if (System.Diagnostics.Stopwatch.GetTimestamp() - t0 > limit) break;
            }
        }
        finally
        {
            if (nes != null) { nes.Apu.DiscardOutput = false; nes.Hooks = hooks; }
            else core.EndSpeculation();
        }
        core.ClearAudio();
        if (Frame < target) return false;
        _seekTarget = -1;
        return true;
    }

    /// <summary>Synchronous seek (tests, branch loads).</summary>
    public void SeekTo(IConsoleCore core, int frame)
    {
        RequestSeek(frame);
        while (!SeekStep(core, 1000)) { }
    }

    // ------------------------------------------------------------------ editing
    sealed class Edit
    {
        public int Start;
        public PortInput[] Old = Array.Empty<PortInput>(), New = Array.Empty<PortInput>();
        public KeyValuePair<int, string>[]? MarkersOld, MarkersNew;
        public string Name = "";
        public bool Record;
    }

    readonly List<Edit> _undo = new(), _redo = new();
    public int UndoLimit = 1000;
    PortInput[]? _batchFrames;
    KeyValuePair<int, string>[]? _batchMarkers;
    string _batchName = "";
    int _batchDepth;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string UndoName => _undo.Count > 0 ? _undo[^1].Name : "";
    public string RedoName => _redo.Count > 0 ? _redo[^1].Name : "";

    /// <summary>Groups the edits until <see cref="EndBatch"/> into one undo step (e.g. a mouse drag over many cells).</summary>
    public void BeginBatch(string name)
    {
        if (_batchDepth++ > 0) return;
        _batchFrames = Movie.Frames.ToArray();
        _batchMarkers = Movie.Markers.ToArray();
        _batchName = name;
    }

    public void EndBatch()
    {
        if (_batchDepth == 0 || --_batchDepth > 0) return;
        var before = _batchFrames!; var mBefore = _batchMarkers!;
        _batchFrames = null; _batchMarkers = null;
        var after = Movie.Frames;
        int pre = 0, n0 = before.Length, n1 = after.Count;
        while (pre < n0 && pre < n1 && before[pre].Equals(after[pre])) pre++;
        int suf = 0;
        while (suf < n0 - pre && suf < n1 - pre && before[n0 - 1 - suf].Equals(after[n1 - 1 - suf])) suf++;
        var mAfter = Movie.Markers.ToArray();
        bool markersChanged = !mBefore.SequenceEqual(mAfter);
        if (pre == n0 && pre == n1 && !markersChanged) return; // nothing changed
        var e = new Edit
        {
            Name = _batchName, Start = pre,
            Old = before.AsSpan(pre, n0 - pre - suf).ToArray(), New = after.GetRange(pre, n1 - pre - suf).ToArray(),
            MarkersOld = markersChanged ? mBefore : null, MarkersNew = markersChanged ? mAfter : null,
        };
        if (pre < n0 || pre < n1) InputChanged(pre);
        Push(e);
    }

    void Push(Edit e)
    {
        _undo.Add(e);
        if (_undo.Count > UndoLimit) _undo.RemoveAt(0);
        _redo.Clear();
        Dirty = true;
        Changed?.Invoke();
    }

    void Mutate(string name, Action body)
    {
        BeginBatch(name);
        try { body(); }
        finally { EndBatch(); }
    }

    /// <summary>The input of <paramref name="frame"/> changed: drop the greenzone after it; resynchronise if the emulation is past it.</summary>
    void InputChanged(int frame)
    {
        Greenzone.InvalidateAfter(frame);
        if (frame < ValidEnd) { ValidEnd = frame; Movie.Rerecords++; }
        if (frame < Frame)
        {
            _stale = true;
            if (AutoRestore) RequestSeek(Math.Min(Frame, Movie.Frames.Count));
        }
    }

    /// <summary>Recording: one frame overwritten / appended (consecutive recorded frames merge into one undo step).</summary>
    void RecordFrame(int f, PortInput p, bool append)
    {
        var last = _undo.Count > 0 ? _undo[^1] : null;
        var old = append ? Array.Empty<PortInput>() : new[] { Movie.Frames[f] };
        if (append) Movie.Frames.Add(p); else Movie.Frames[f] = p;
        Greenzone.InvalidateAfter(f);
        if (f < ValidEnd) { ValidEnd = f; }
        if (last != null && last.Record && last.Start + last.New.Length == f && _redo.Count == 0)
        {
            last.Old = last.Old.Concat(old).ToArray();
            last.New = last.New.Append(p).ToArray();
            Dirty = true;
            Changed?.Invoke();
        }
        else Push(new Edit { Name = "Record", Start = f, Old = old, New = new[] { p }, Record = true });
    }

    void Apply(Edit e, bool forward)
    {
        var remove = forward ? e.Old : e.New;
        var insert = forward ? e.New : e.Old;
        Movie.Frames.RemoveRange(e.Start, remove.Length);
        Movie.Frames.InsertRange(e.Start, insert);
        var mk = forward ? e.MarkersNew : e.MarkersOld;
        if (mk != null) { Movie.Markers.Clear(); foreach (var (k, v) in mk) Movie.Markers[k] = v; }
        if (remove.Length > 0 || insert.Length > 0) InputChanged(e.Start);
        Dirty = true;
        Changed?.Invoke();
    }

    public bool Undo()
    {
        if (_undo.Count == 0) return false;
        var e = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        Apply(e, false);
        _redo.Add(e);
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0) return false;
        var e = _redo[^1]; _redo.RemoveAt(_redo.Count - 1);
        Apply(e, true);
        _undo.Add(e);
        return true;
    }

    void EnsureLength(int n) { while (Movie.Frames.Count < n) Movie.Frames.Add(default); }

    /// <summary>Sets (or clears) buttons <paramref name="mask"/> (the port's bits in the core's layout; NES: <see cref="Controller"/>
    /// bits) of one port on one frame (the log grows to reach it).</summary>
    public void SetButtons(int frame, int pad, uint mask, bool on)
    {
        var layout = Layout;
        if (frame < 0 || pad < 0 || pad >= (layout.IsNes ? 4 : layout.Input.Ports.Count)) return;
        Mutate("Edit input", () =>
        {
            EnsureLength(frame + 1);
            Movie.Frames[frame] = layout.With(Movie.Frames[frame], pad, mask, on);
        });
    }

    /// <summary>Whether any of <paramref name="mask"/> of a port is pressed on a frame.</summary>
    public bool GetButton(int frame, int pad, uint mask) => frame >= 0 && frame < Movie.Frames.Count && (Layout.Buttons(Movie.Frames[frame], pad) & mask) != 0;

    /// <summary>Sets the soft reset (or, with <paramref name="power"/>, the power cycle) request on a frame.</summary>
    public void SetCommand(int frame, bool power, bool on)
    {
        if (frame < 0) return;
        var layout = Layout;
        Mutate(on ? "Set reset" : "Clear reset", () =>
        {
            EnsureLength(frame + 1);
            Movie.Frames[frame] = layout.WithCommand(Movie.Frames[frame], power, on);
        });
    }

    /// <summary>The frame requests a soft reset.</summary>
    public bool HasReset(int frame) => frame >= 0 && frame < Movie.Frames.Count && Layout.HasReset(Movie.Frames[frame]);

    /// <summary>NES: sets a console command flag (<see cref="PortInput.FlagReset"/> / <see cref="PortInput.FlagPower"/>) on a frame.</summary>
    public void SetFlag(int frame, byte flag, bool on) => SetCommand(frame, flag == PortInput.FlagPower, on);

    public void SetFrame(int frame, in PortInput p)
    {
        var v = p;
        Mutate("Edit input", () => { EnsureLength(frame + 1); Movie.Frames[frame] = v; });
    }

    /// <summary>Inserts <paramref name="count"/> empty frames before <paramref name="at"/> (markers after it move down).</summary>
    public void Insert(int at, int count)
    {
        if (count <= 0) return;
        at = Math.Clamp(at, 0, Movie.Frames.Count);
        Mutate("Insert " + count + " frame" + (count > 1 ? "s" : ""), () =>
        {
            Movie.Frames.InsertRange(at, new PortInput[count]);
            ShiftMarkers(at, count);
        });
    }

    /// <summary>Duplicates frames [at, at+count) right after themselves.</summary>
    public void Clone(int at, int count)
    {
        at = Math.Clamp(at, 0, Movie.Frames.Count);
        count = Math.Min(count, Movie.Frames.Count - at);
        if (count <= 0) return;
        Mutate("Clone " + count + " frame" + (count > 1 ? "s" : ""), () =>
        {
            Movie.Frames.InsertRange(at + count, Movie.Frames.GetRange(at, count));
            ShiftMarkers(at + count, count);
        });
    }

    /// <summary>Removes frames [at, at+count) (markers inside are dropped, later ones move up).</summary>
    public void Delete(int at, int count)
    {
        at = Math.Clamp(at, 0, Movie.Frames.Count);
        count = Math.Min(count, Movie.Frames.Count - at);
        if (count <= 0) return;
        Mutate("Delete " + count + " frame" + (count > 1 ? "s" : ""), () =>
        {
            Movie.Frames.RemoveRange(at, count);
            foreach (var k in Movie.Markers.Keys.Where(k => k >= at && k < at + count).ToList()) Movie.Markers.Remove(k);
            ShiftMarkers(at + count, -count);
        });
    }

    /// <summary>Releases every button (and drops reset/power) on frames [at, at+count).</summary>
    public void Clear(int at, int count)
    {
        at = Math.Max(0, at);
        int end = Math.Min(Movie.Frames.Count, at + count);
        if (end <= at) return;
        Mutate("Clear", () => { for (int f = at; f < end; f++) Movie.Frames[f] = default; });
    }

    /// <summary>Drops every frame from <paramref name="at"/> on.</summary>
    public void Truncate(int at)
    {
        if (at >= Movie.Frames.Count) return;
        Delete(at, Movie.Frames.Count - at);
    }

    void ShiftMarkers(int from, int delta)
    {
        var moved = Movie.Markers.Where(kv => kv.Key >= from).ToList();
        foreach (var kv in moved) Movie.Markers.Remove(kv.Key);
        foreach (var kv in moved) if (kv.Key + delta >= 0) Movie.Markers[kv.Key + delta] = kv.Value;
    }

    // ------------------------------------------------------------------ clipboard (fm2-style text)
    /// <summary>Frames [at, at+count) as clipboard rows, one per line (<see cref="TasLayout.Row"/>: fm2 rows "|0|RLDUTSBA|RLDUTSBA||" on
    /// the NES, .bk2 Input Log rows on the systems BizHawk's names are known for).</summary>
    public string Copy(int at, int count)
    {
        var sb = new StringBuilder();
        var layout = Layout;
        int end = Math.Min(Movie.Frames.Count, at + count);
        for (int f = Math.Max(0, at); f < end; f++) sb.Append(layout.Row(Movie.Frames[f])).Append('\n');
        return sb.ToString();
    }

    /// <summary>Parses clipboard rows of the editor's system (<see cref="TasLayout.ParseRows"/>); other lines are skipped.</summary>
    public List<PortInput> ParseRowsFor(string text) => Layout.ParseRows(text);

    /// <summary>NES: parses fm2 rows ("|0|RLDUTSBA|...") or bk2 rows ("|..|UDLRSsBA|...") from text; other lines are skipped.</summary>
    public static List<PortInput> ParseRows(string text) => ParseNesRows(text);

    /// <summary>NES rows: fm2 ("|0|RLDUTSBA|...") or bk2 ("|..|UDLRSsBA|...").</summary>
    public static List<PortInput> ParseNesRows(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var list = new List<PortInput>();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length < 3 || line[0] != '|') continue;
            int bar = line.IndexOf('|', 1);
            string cmd = bar > 0 ? line[1..bar] : "";
            if (cmd.Length > 0 && !cmd.All(char.IsDigit)) { if (Movie.TryParseBk2Row(line, out var b)) list.Add(b); }
            else if (Movie.TryParseFm2Row(line, 4, out var p, out _)) list.Add(p);
        }
        return list;
    }

    /// <summary>Pastes rows at <paramref name="at"/>: overwriting (the log grows if needed) or inserted. Returns the number of frames pasted.</summary>
    public int Paste(int at, string text, bool insert)
    {
        var rows = ParseRowsFor(text);
        if (rows.Count == 0) return 0;
        at = Math.Max(0, at);
        Mutate((insert ? "Paste insert " : "Paste ") + rows.Count + " frame" + (rows.Count > 1 ? "s" : ""), () =>
        {
            if (insert)
            {
                at = Math.Min(at, Movie.Frames.Count);
                Movie.Frames.InsertRange(at, rows);
                ShiftMarkers(at, rows.Count);
            }
            else
            {
                EnsureLength(at + rows.Count);
                for (int i = 0; i < rows.Count; i++) Movie.Frames[at + i] = rows[i];
            }
        });
        return rows.Count;
    }

    // ------------------------------------------------------------------ markers
    public void SetMarker(int frame, string note) => Mutate("Marker", () => Movie.Markers[Math.Max(0, frame)] = note ?? "");
    public void RemoveMarker(int frame) { if (Movie.Markers.ContainsKey(frame)) Mutate("Remove marker", () => Movie.Markers.Remove(frame)); }
    public int NextMarker(int frame) { foreach (var k in Movie.Markers.Keys) if (k > frame) return k; return -1; }
    public int PreviousMarker(int frame) { int r = -1; foreach (var k in Movie.Markers.Keys) { if (k >= frame) break; r = k; } return r; }

    // ------------------------------------------------------------------ branches
    /// <summary>Saves the input log + markers and the current emulation state (at the cursor) as a named branch.</summary>
    public MovieBranch SaveBranch(IConsoleCore core, string name)
    {
        ArgumentNullException.ThrowIfNull(core);
        if (Seeking || _stale) SeekTo(core, Seeking ? _seekTarget : Frame);
        var input = new Movie { RomCrc = Movie.RomCrc, System = Movie.System, Bios = Movie.Bios, Region = Movie.Region, CpuRevision = Movie.CpuRevision, PpuRevision = Movie.PpuRevision, InputConfig = Movie.InputConfig };
        input.Frames.AddRange(Movie.Frames);
        foreach (var (k, v) in Movie.Markers) input.Markers[k] = v;
        var b = new MovieBranch { Name = name, Frame = Frame, Input = input, State = core.SaveState(), Time = DateTimeOffset.UtcNow };
        Movie.Branches.Add(b);
        Dirty = true;
        Changed?.Invoke();
        return b;
    }

    /// <summary>Replaces the input log and markers with the branch's (one undo step) and puts the emulation at the branch's frame
    /// with its state (or by seeking when it has none / the state does not load).</summary>
    public void LoadBranch(IConsoleCore core, MovieBranch b)
    {
        ArgumentNullException.ThrowIfNull(core);
        ArgumentNullException.ThrowIfNull(b);
        _seekTarget = -1;
        Mutate("Load branch " + b.Name, () =>
        {
            Movie.Frames.Clear(); Movie.Frames.AddRange(b.Input.Frames);
            Movie.Markers.Clear(); foreach (var (k, v) in b.Input.Markers) Movie.Markers[k] = v;
        });
        _seekTarget = -1;
        int f = Math.Clamp(b.Frame, 0, Movie.Frames.Count);
        if (b.State != null)
        {
            try
            {
                core.LoadState(b.State);
                Frame = f; _stale = false;
                Greenzone.Capture(f, core);
                return;
            }
            catch (InvalidDataException) { }
        }
        _stale = true;
        SeekTo(core, f);
    }

    public void DeleteBranch(MovieBranch b) { if (Movie.Branches.Remove(b)) { Dirty = true; Changed?.Invoke(); } }

    /// <summary>A copy of the project to save (the input log with markers, lag and branches).</summary>
    public byte[] ToBytes() => Movie.ToBytes();
}
