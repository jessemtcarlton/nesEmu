using System.Buffers.Binary;
using NesCore.Nsf;

namespace NesCore.Music;

/// <summary>
/// The music player's playlist and clock, shared by the desktop and Android apps: a list of <see cref="MusicEntry"/> (tracks of
/// music files, any format, mixed), the engine of the current file, the track's time in output samples, its fade, the end of the
/// track (time + fade, or silence when nothing gives a time) and what comes next (in order or shuffled, once or repeated). Tracks
/// follow each other without a gap: the next one starts inside the same <see cref="Render"/> call. Not thread-safe: the host
/// calls it under its emulation lock.
/// </summary>
public sealed class MusicPlayer
{
    public const int DefaultLengthMs = 150_000, DefaultFadeMs = 8_000, SilenceMs = 5_000;
    /// <summary>Output level below which the track counts as silent.</summary>
    public const float SilenceLevel = 0.0015f;

    readonly Func<string, IMusicEngine> _open;
    IMusicEngine? _engine;
    string? _enginePath;
    int[] _shuffle = [];
    readonly Random _random;
    long _pos, _playEnd, _fadeLen;
    long _silent;
    bool _unknownLength;
    /// <summary>Bumped by every change of the playing track or of its position: a seek's result is for one epoch only.</summary>
    long _epoch;
    SeekJob? _seekJob;
    bool _seekFailed;
    string? _deferredPath;

    /// <param name="open">Opens a music file by its full path (reads, parses; throws <see cref="InvalidDataException"/> for a file
    /// it cannot play).</param>
    /// <param name="seed">Shuffle seed (tests); null = a random one.</param>
    public MusicPlayer(Func<string, IMusicEngine> open, int? seed = null)
    {
        _open = open ?? throw new ArgumentNullException(nameof(open));
        _random = seed is int s ? new Random(s) : new Random();
    }

    /// <summary>The playlist. Change it through <see cref="Add"/>, <see cref="RemoveAt"/> and <see cref="Move"/> (they keep
    /// <see cref="Index"/> on the playing entry).</summary>
    public List<MusicEntry> Entries { get; } = [];
    /// <summary>Position of the playing entry in <see cref="Entries"/> (-1: none yet).</summary>
    public int Index { get; private set; } = -1;
    public MusicEntry? Current => Index >= 0 && Index < Entries.Count ? Entries[Index] : null;
    /// <summary>The engine of the current entry's file (also while a forward seek holds it on its worker, see <see cref="Seek"/>).</summary>
    public IMusicEngine? Engine => Playing;
    /// <summary>The playlist file this list came from (null: a single music file, or a new list).</summary>
    public string? ListPath;
    /// <summary>The list was changed since it was opened or saved.</summary>
    public bool Modified;
    public NsfRepeat Repeat = NsfRepeat.Off;
    /// <summary>When false, a finished track only sets <see cref="TrackFinished"/> (offline rendering, tests).</summary>
    public bool AutoAdvance = true;
    /// <summary>The current track reached its end.</summary>
    public bool TrackFinished { get; private set; }
    /// <summary>The list ran out (repeat off): silent until a track is started.</summary>
    public bool Stopped { get; private set; }
    /// <summary>Output sample rate (set before starting a track).</summary>
    public int SampleRate { get; set; } = 48000;
    /// <summary>Raised (on the emulation thread) after a track started.</summary>
    public event Action? TrackChanged;
    /// <summary>Highest output level of the last <see cref="Render"/> call, per side (meters).</summary>
    public float PeakLeft { get; private set; }
    public float PeakRight { get; private set; }
    /// <summary>Samples past full scale in the current track.</summary>
    public int ClipCount { get; private set; }

    bool _shuffleOn;
    /// <summary>Play the list in a shuffled order (a new order each time it is switched on; the playing entry stays first).</summary>
    public bool Shuffle
    {
        get => _shuffleOn;
        set { _shuffleOn = value; if (value) Reshuffle(); }
    }

    /// <summary>The playing engine: the one of the track, also while a forward seek holds it on its worker (the views read its tags
    /// and titles; an engine's tags and tracks do not change after its Start). Never used to start a track: a held engine is not free.</summary>
    IMusicEngine? Playing => _engine ?? (_seekJob is { Forward: true } j ? j.Engine : null);

    /// <summary>Milliseconds played in the current track.</summary>
    public double ElapsedMs => (_seekTo >= 0 ? _seekTo : _pos) * 1000.0 / SampleRate;
    /// <summary>Play time of the current track before its fade (ms).</summary>
    public int LengthMs => (int)(_playEnd * 1000 / SampleRate);
    /// <summary>Fade length of the current track (ms).</summary>
    public int FadeMs => (int)(_fadeLen * 1000 / SampleRate);
    /// <summary>Play time plus fade of the current track (ms).</summary>
    public int TotalMs => LengthMs + FadeMs;
    /// <summary>Neither the list nor the file gives the current track a time (it also ends after <see cref="SilenceMs"/> of silence).</summary>
    public bool UnknownLength => _unknownLength;

    // ------------------------------------------------------------------ the list

    /// <summary>Adds entries at the end (or at <paramref name="at"/>).</summary>
    public void Add(IEnumerable<MusicEntry> entries, int at = -1)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var list = entries.ToList();
        if (Entries.Count + list.Count > MusicLimits.MaxPlaylistEntries) throw new InvalidDataException($"A playlist holds at most {MusicLimits.MaxPlaylistEntries:N0} entries.");
        if (at < 0 || at > Entries.Count) at = Entries.Count;
        Entries.InsertRange(at, list);
        if (Index >= at) Index += list.Count;
        Modified = true;
        if (_shuffleOn) Reshuffle();
    }

    /// <summary>Removes an entry; removing the playing one stops it.</summary>
    public void RemoveAt(int i)
    {
        if (i < 0 || i >= Entries.Count) return;
        Entries.RemoveAt(i);
        Modified = true;
        if (i == Index) { Index = -1; Stopped = true; _seekJob = null; _seekTo = -1; Interlocked.Increment(ref _epoch); }
        else if (i < Index) Index--;
        if (_shuffleOn) Reshuffle();
    }

    /// <summary>Moves an entry from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public void Move(int from, int to)
    {
        if (from < 0 || from >= Entries.Count || to < 0 || to >= Entries.Count || from == to) return;
        var e = Entries[from];
        Entries.RemoveAt(from);
        Entries.Insert(to, e);
        if (Index == from) Index = to;
        else if (from < Index && to >= Index) Index--;
        else if (from > Index && to <= Index) Index++;
        Modified = true;
    }

    /// <summary>Sets an entry's title in the list (empty: the file's own title). A line break becomes a space (a playlist line holds one
    /// entry), and the title is clipped like a title read from a list.</summary>
    public void Rename(int i, string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        if (i < 0 || i >= Entries.Count) return;
        string t = title.Replace('\r', ' ').Replace('\n', ' ').Trim();
        Entries[i].Title = t.Length > MusicLimits.MaxTextChars ? t[..MusicLimits.MaxTextChars] : t;
        Modified = true;
    }

    /// <summary>The tracks of the playing file, as entries of that file (its play order), for adding one of them to a list: none when no
    /// file is playing. Reads no file: the playing engine answers (a held seek's engine counts).</summary>
    public List<MusicEntry> CurrentFileTracks()
    {
        if (Current is not { } e || Playing is not { } engine || !string.Equals(_enginePath, e.Path, StringComparison.OrdinalIgnoreCase)) return [];
        string code = MusicFormats.CodeOfName(e.Path);
        return engine.PlayOrder.Select(t => new MusicEntry { Path = e.Path, Name = e.Name, Format = code, Track = t }).ToList();
    }

    /// <summary>The tracks of a music file as entries (its own play order), with the file's titles.</summary>
    public List<MusicEntry> TracksOf(string path)
    {
        var engine = EngineFor(path) ?? throw new InvalidOperationException("The file opens off the emulation lock first (RunStepAsync).");
        string code = MusicFormats.CodeOfName(path);
        return engine.PlayOrder.Select(t => new MusicEntry { Path = path, Name = Path.GetFileName(path), Format = code, Track = t }).ToList();
    }

    /// <summary>The engine of a file: the one open, handed over, or (a start with <see cref="DeferOpens"/> set) null with the path
    /// kept for <see cref="TakeDeferredPath"/>; otherwise the file is opened here.</summary>
    IMusicEngine? EngineFor(string path)
    {
        if (_engine != null && string.Equals(_enginePath, path, StringComparison.OrdinalIgnoreCase)) return _engine;
        IMusicEngine? e = null;
        lock (_prefetchLock)
        {
            if (_prefetched is { } p && string.Equals(p.Path, path, StringComparison.OrdinalIgnoreCase)) { e = p.Engine; _prefetched = null; }
            else if (_prefetchFailed is { } f && string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase))
            {
                _prefetchFailed = null; // refused once with its message; the entry keeps it
                throw new InvalidDataException(f.Message);
            }
        }
        // not handed over: a deferred start leaves the open to its host (off the lock); any other start opens it here, under the
        // caller's lock. The hosts open a file first (PathToOpen, OpenAhead) for every start they make, so this is reached only when
        // the list changed between that and the start.
        if (e == null && DeferOpens) { _deferredPath = path; return null; }
        e ??= _open(path);
        _engine = e; _enginePath = path;
        return e;
    }

    // the next file, opened off the emulation thread (OpenAhead) and taken here: a start then does no file I/O under the lock
    /// <summary>Set by a step that runs off the lock (<see cref="RunStepAsync"/>): a start whose file is not open stops there, with
    /// the file in <see cref="TakeDeferredPath"/>, instead of opening it under the caller's lock.</summary>
    public bool DeferOpens { get; set; }

    /// <summary>The file a deferred start needs (null: none); clears it.</summary>
    public string? TakeDeferredPath() { string? p = _deferredPath; _deferredPath = null; return p; }

    /// <summary>Forgets an entry's recorded failure (its error, and a failed open of its file): a start the user makes tries the file
    /// again.</summary>
    public void ForgetFailure(int index)
    {
        if (index < 0 || index >= Entries.Count) return;
        var e = Entries[index];
        e.Error = null;
        lock (_prefetchLock)
        {
            if (_prefetchFailed is { } f && string.Equals(f.Path, e.Path, StringComparison.OrdinalIgnoreCase)) _prefetchFailed = null;
            if (_readFailure is { } r && string.Equals(r.Path, e.Path, StringComparison.OrdinalIgnoreCase)) _readFailure = null;
        }
    }

    /// <summary>Why entry <paramref name="index"/> cannot be started now, from what is recorded (no file is read): its own error, or the last
    /// failure to open its file, named by the file. Null when nothing is recorded: the entry may be tried.</summary>
    public string? FailureOf(int index)
    {
        if (index < 0 || index >= Entries.Count) return null;
        var e = Entries[index];
        if (e.Error != null) return e.Error;
        lock (_prefetchLock)
        {
            if (_prefetchFailed is { } f && string.Equals(f.Path, e.Path, StringComparison.OrdinalIgnoreCase))
                return $"{Path.GetFileName(e.Path)} cannot be opened: {f.Message}";
            if (_readFailure is { } r && string.Equals(r.Path, e.Path, StringComparison.OrdinalIgnoreCase))
                return $"{Path.GetFileName(e.Path)} cannot be read: {r.Message}";
        }
        return null;
    }

    readonly object _prefetchLock = new();
    (string Path, IMusicEngine Engine)? _prefetched;
    (string Path, string Message)? _prefetchFailed; // the last open that failed: its start refuses the entry with the message
    (string Path, string Message)? _readFailure; // the last read that failed: for messages only (a state names the file); the next start reads it again

    /// <summary>The file the next track plays (null: none comes next). A host opens it on another thread and hands it over with
    /// <see cref="Prefetch"/>, so the switch into the track does no file reads under the emulation lock.</summary>
    public string? NextFilePath
    {
        get
        {
            if (Entries.Count == 0 || Index < 0) return null;
            int next = NextIndex(Index, wrap: Repeat == NsfRepeat.All);
            if (next < 0 || Entries[next].Error != null) return null;
            // the file that is open already (a whole-file list, or one file repeated) is not opened again
            return string.Equals(Entries[next].Path, _enginePath, StringComparison.OrdinalIgnoreCase) ? null : Entries[next].Path;
        }
    }

    string? _queuedPath;

    /// <summary>Starts opening the next file on a worker thread, once per file. The switch into it then finds the engine handed
    /// over (<see cref="Prefetch"/>) and reads nothing under the emulation lock. Called under the lock after a <see cref="Render"/>.</summary>
    public void PrefetchNext()
    {
        string? next = NextFilePath;
        if (next == null || string.Equals(next, _queuedPath, StringComparison.OrdinalIgnoreCase)) return;
        _queuedPath = next;
        Task.Run(() => OpenAhead(next));
    }

    /// <summary>The file that <see cref="Start"/> of entry <paramref name="index"/> would open: null when its engine is here or
    /// handed over, when the entry is refused, or when its file already failed to open (the start refuses it with that message,
    /// without reading it again). Reads no file: a host calls it under its lock, then calls <see cref="OpenAhead"/> outside it.</summary>
    public string? PathToOpen(int index)
    {
        TakeBackFinished(); // a finished forward seek's engine is held here, not a file to open
        if (index < 0 || index >= Entries.Count) return null;
        var e = Entries[index];
        if (e.Error != null) return null;
        if (_engine != null && string.Equals(_enginePath, e.Path, StringComparison.OrdinalIgnoreCase)) return null; // a held engine is not free: its file is opened here
        lock (_prefetchLock)
        {
            if (_prefetched is { } p && string.Equals(p.Path, e.Path, StringComparison.OrdinalIgnoreCase)) return null;
            if (_prefetchFailed is { } f && string.Equals(f.Path, e.Path, StringComparison.OrdinalIgnoreCase)) return null;
        }
        return e.Path;
    }

    /// <summary>Opens a file ahead of its start, on the calling thread (a worker: no lock held) and hands the engine over
    /// (<see cref="Prefetch"/>). A file the engine refuses (<see cref="InvalidDataException"/>) is kept for the start, which refuses
    /// the entry with its message. A read failure is kept for nothing: the next start reads the file again. Thread-safe.</summary>
    public void OpenAhead(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        IMusicEngine engine;
        try { engine = _open(path); }
        catch (InvalidDataException ex)
        {
            lock (_prefetchLock) _prefetchFailed = (path, ex.Message);
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_prefetchLock) _readFailure = (path, ex.Message);
            return;
        }
        Prefetch(path, engine);
    }

    /// <summary>Hands over an engine opened for <paramref name="path"/> ahead of time. Thread-safe (the only member that is): called
    /// from a worker, not under the emulation lock. Ignored when the path is not the next file's by the time the track starts.</summary>
    public void Prefetch(string path, IMusicEngine engine)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(engine);
        lock (_prefetchLock)
        {
            _prefetched = (path, engine);
            if (_readFailure is { } r && string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase)) _readFailure = null;
        }
    }

    /// <summary>Starts entry <paramref name="index"/> when its file is open (or handed over). Nothing is read here: when the file is not open,
    /// nothing is started and false is returned, and the caller opens the file off the lock first (<see cref="PathToOpen"/>,
    /// <see cref="OpenAhead"/>).</summary>
    public bool StartOpen(int index)
    {
        TakeBackFinished();
        if (index < 0 || index >= Entries.Count || PathToOpen(index) != null) return false;
        DeferOpens = true;
        try { return Start(index); }
        finally { DeferOpens = false; }
    }

    /// <summary>Refuses an entry whose file could not be opened off the lock in the last try of a step (<see cref="RunStepAsync"/>): the entry
    /// keeps the reason, and no file is read under the caller's lock to try again.</summary>
    public void RefuseUnopened(int index, string path)
    {
        if (index < 0 || index >= Entries.Count) return;
        Entries[index].Error = $"{Path.GetFileName(path)} could not be read: the file failed to open in several tries.";
    }

    /// <summary>Runs a transport step (<see cref="Start"/>, <see cref="Next"/>, <see cref="Previous"/>) with the file it starts opened
    /// first, on a worker and outside the lock. <paramref name="withLock"/> runs an action on the player under the host's emulation
    /// lock; <paramref name="target"/> gives the entry the step starts and <paramref name="step"/> does the step, both under that lock.
    /// The user's first try at the entry forgets its recorded failure. The step reads no file under the lock: when the file it needs is
    /// not open, the step stops there (<see cref="DeferOpens"/>), the file opens on the worker, and the step runs again. After four tries
    /// that did not open the file, the entry is refused with its reason (<see cref="RefuseUnopened"/>) and nothing is opened under the
    /// lock. Call it from the host's UI or input thread; the task completes when the step has run.</summary>
    public static async Task RunStepAsync(Action<Action<MusicPlayer>> withLock, Func<MusicPlayer, int> target, Action<MusicPlayer> step)
    {
        ArgumentNullException.ThrowIfNull(withLock);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(step);
        MusicPlayer? player = null;
        for (int attempt = 0; ; attempt++)
        {
            string? path = null;
            withLock(p =>
            {
                player = p;
                if (attempt == 0) p.ForgetFailure(target(p));
                path = p.PathToOpen(target(p));
                if (path == null)
                {
                    p.DeferOpens = true;
                    try { step(p); }
                    finally { p.DeferOpens = false; }
                    path = p.TakeDeferredPath();
                }
                if (path != null && attempt >= 4) // the last try refuses the entry the file belongs to
                {
                    int at = target(p);
                    if (at < 0 || at >= p.Entries.Count || !string.Equals(p.Entries[at].Path, path, StringComparison.OrdinalIgnoreCase))
                        at = p.Entries.FindIndex(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
                    if (at >= 0) p.RefuseUnopened(at, path);
                    path = null;
                }
            });
            if (path == null || player == null) return;
            string file = path;
            var opener = player;
            await Task.Run(() => opener.OpenAhead(file)).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The views' snapshot (see <see cref="MusicSnapshot"/>). The caller holds the host's lock: this reads the list, the track and
    /// the engine together, so the row, the title and the tags of one snapshot belong to the same track.
    /// </summary>
    public MusicSnapshot Snapshot()
    {
        int count = Entries.Count, index = Index;
        var e = index >= 0 && index < count ? Entries[index] : null;
        var tags = Playing?.Tags;
        string artist = tags == null ? "" : string.Join(" · ", new[] { tags.Artist, tags.Game }.Where(s => s.Length > 0));
        string info = tags == null ? "" : $"{tags.Format} · {NesCore.Systems.ConsoleSystems.Name(tags.System)} · {tags.Chips}"
            + (tags.Copyright.Length > 0 ? " · " + tags.Copyright : "") + (tags.Ripper.Length > 0 ? " · ripped by " + tags.Ripper : "");
        return new MusicSnapshot(count, index, e == null ? "Music player" : TitleOf(e), artist, info, ElapsedMs, TotalMs, _unknownLength,
            Stopped, Shuffle, Repeat, SeekProgress);
    }

    /// <summary>The title shown for an entry: the list's, else the file's (when it is the open file), else "file #n".</summary>
    public string TitleOf(MusicEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Title.Length > 0) return e.Title;
        string file = Path.GetFileNameWithoutExtension(e.Name.Length > 0 ? e.Name : e.Path);
        if (e.Track < 0) return file;
        if (Playing is { } engine && string.Equals(_enginePath, e.Path, StringComparison.OrdinalIgnoreCase) && e.Track < engine.TrackCount)
        {
            string t = engine.Track(e.Track).Title;
            if (t.Length > 0) return t;
            if (engine.TrackCount == 1 && engine.Tags.Title.Length > 0) return engine.Tags.Title;
        }
        return $"{file} #{e.Track + 1}";
    }

    // ------------------------------------------------------------------ playing

    /// <summary>The reason the last start of an entry was refused (its file's problem, or the track the entry asks for is not in the file); null
    /// when none. A state load names it.</summary>
    public string? LastRefusal { get; private set; }

    /// <summary>Starts entry <paramref name="index"/> alone: no move to the next entry when it cannot play (a state's track is refused, not
    /// replaced by another). <paramref name="wantTrack"/> (a whole file's track, or -1) is checked against the file before the file's tracks
    /// replace the entry. False when refused (<see cref="LastRefusal"/>) or deferred (<see cref="DeferOpens"/>); the player is then as it was.</summary>
    public bool StartEntry(int index, int wantTrack = -1)
    {
        _deferredPath = null;
        LastRefusal = null;
        if (index < 0 || index >= Entries.Count) { LastRefusal = "The state's entry is not in the list."; return false; }
        if (Entries[index].Error is { } error) { LastRefusal = error; return false; }
        return TryStart(index, wantTrack);
    }

    /// <summary>Starts entry <paramref name="index"/>. An entry for a whole file is replaced by its tracks first. An entry that
    /// cannot play gets its <see cref="MusicEntry.Error"/> and the next playable one starts instead; false when none can.</summary>
    public bool Start(int index) => StartFrom(index, forward: true, wrap: Repeat == NsfRepeat.All);

    /// <summary>Starts the entry at <paramref name="index"/> or, when it cannot play, the next one in the direction (<paramref name="forward"/>),
    /// skipping the refused entries. A forward step wraps to the first entry only when <paramref name="wrap"/> (a list that repeats, and the
    /// user's Next and Previous, which wrap around the list). Otherwise the list stops at its end on the refused entry, which keeps its
    /// error, as if it had run out; the list's position and length then say nothing about the file that played before.</summary>
    bool StartFrom(int index, bool forward, bool wrap)
    {
        _deferredPath = null;
        for (int tries = 0; tries <= Entries.Count && Entries.Count > 0; tries++)
        {
            index = (index % Entries.Count + Entries.Count) % Entries.Count;
            var e = Entries[index];
            if (e.Error == null && TryStart(index)) return true;
            if (_deferredPath != null) return false; // the file this entry needs opens off the lock first (RunStepAsync): not an error
            int next = forward ? NextIndex(index, wrap) : PreviousIndex(index);
            if (next < 0) { Index = index; Stopped = true; _playEnd = _fadeLen = _pos = 0; return false; }
            index = next;
        }
        Index = -1;
        Stopped = true;
        return false;
    }

    /// <summary>The message of a file that cannot be opened. The kinds a file raises on purpose (damaged data, a read error, a denied
    /// access, a format the engine does not support) give their message; any other exception is a bug or a host's own failure, so its type
    /// is named with the file, and its stack goes to the debug output.</summary>
    static string OpenMessage(string path, Exception ex)
    {
        if (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException) return ex.Message;
        System.Diagnostics.Debug.WriteLine(ex);
        return $"{Path.GetFileName(path)}: {ex.GetType().Name}: {ex.Message}";
    }

    bool TryStart(int index, int wantTrack = -1)
    {
        var e = Entries[index];
        TakeBackFinished(); // a finished forward seek keeps its engine when the track changes to another file (the same file restarts on it)
        IMusicEngine? prev = _engine;
        string? prevPath = _enginePath;
        IMusicEngine? engine;
        // any failure to open the file refuses the entry with its message, as a seek job's open does (a host's file layer throws its own
        // types: a document that is gone, a revoked permission, a missing key): the list goes on, and nothing escapes Render
        try { engine = EngineFor(e.Path); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // the playing engine stays when another file fails: only the engine of this file is dropped
            e.Error = OpenMessage(e.Path, ex);
            LastRefusal = e.Error;
            if (_enginePath != null && string.Equals(_enginePath, e.Path, StringComparison.OrdinalIgnoreCase)) { _engine = null; _enginePath = null; }
            return false;
        }
        if (engine == null) return false; // deferred: the file is in _deferredPath, nothing read here
        // what the file holds decides the start before anything changes: a refused start leaves the player as it was
        string name = Path.GetFileName(e.Path);
        int startTrack = e.Track, pick = 0, inserted = 0;
        List<MusicEntry>? tracks = null;
        if (e.Track < 0)
        {
            var order = engine.PlayOrder;
            if (order.Count == 0) return Refuse(e, $"{name} holds no tracks.", prev, prevPath, fileLevel: true);
            if (wantTrack >= 0 && !order.Contains(wantTrack))
                return Refuse(e, $"{name} has {Tracks(order.Count)}; the state asks for track {wantTrack + 1}.", prev, prevPath, fileLevel: false);
            // the file's tracks take the entry's place (as many as fit under the cap); the one that plays is the state's track, else a single
            // file's default track, else the list's first
            string code = MusicFormats.CodeOfName(e.Path);
            tracks = order.Select(t => new MusicEntry { Path = e.Path, Name = e.Name, Format = code, Track = t }).ToList();
            inserted = Math.Min(tracks.Count, MusicLimits.MaxPlaylistEntries - (Entries.Count - 1));
            pick = wantTrack >= 0 ? tracks.FindIndex(t => t.Track == wantTrack) : ListPath == null ? tracks.FindIndex(t => t.Track == engine.DefaultTrack) : 0;
            if (pick < 0 || pick >= inserted) pick = 0;
            startTrack = tracks[pick].Track;
        }
        else if (e.Track >= engine.TrackCount)
            return Refuse(e, $"{name} has {Tracks(engine.TrackCount)}; {(wantTrack >= 0 ? "the state" : "the list")} asks for track {e.Track + 1}.", prev, prevPath, fileLevel: wantTrack < 0);
        // the track starts before the player changes: an engine's slip on a damaged track (its Start or Track) ends this start with its message,
        // and the playing engine is put back as it was (a start of the same file drops it: that file is damaged)
        double at = ElapsedMs; // where the playing track is: a failed start on its engine reopens the file here
        MusicTrackInfo info;
        try { engine.Start(startTrack, SampleRate); info = engine.Track(startTrack); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (wantTrack < 0) e.Error = ex.Message;
            LastRefusal = $"{name}: {ex.Message}";
            if (engine == prev)
            {
                // the playing engine took the failed start, so it cannot play on: its file reopens (a seek job on a worker, off the lock)
                // at the position it was at, and the track goes on. A list that ran out stays stopped: its last track is not restarted
                // by a state that names a damaged track of the same file (Seek would clear Stopped)
                _engine = null;
                if (!Stopped) Seek(at);
            }
            else { _engine = prev; _enginePath = prevPath; }
            return false;
        }
        // the start is good: the track changes now, and a seek under way (its engine is the playing one) is for the track before
        Interlocked.Increment(ref _epoch);
        _seekJob = null; _seekTo = -1;
        if (tracks != null)
        {
            // the entry becomes the tracks that fit under the cap (Index moves by what was inserted); the shuffle keeps its order, with the
            // tracks' positions put where the entry was
            int oldCount = Entries.Count;
            Entries.RemoveAt(index);
            Entries.InsertRange(index, tracks.Take(inserted));
            if (Index > index) Index += inserted - 1;
            if (_shuffleOn)
            {
                if (_shuffle.Length == oldCount) SpreadShuffle(index, inserted); else Reshuffle();
            }
            index += pick;
        }
        e = Entries[index];
        Index = index;
        int baseMs = e.LengthMs >= 0 ? e.LengthMs : info.LengthMs >= 0 ? info.LengthMs : DefaultLengthMs;
        _unknownLength = e.LengthMs < 0 && info.LengthMs < 0;
        int play = e.PlayMs(baseMs);
        int fade = e.FadeMs >= 0 ? e.FadeMs : info.FadeMs >= 0 ? info.FadeMs : DefaultFadeMs;
        _playEnd = (long)play * SampleRate / 1000;
        _fadeLen = (long)Math.Min(fade, MusicLimits.MaxTrackMs) * SampleRate / 1000;
        _pos = 0; _silent = 0; ClipCount = 0; _seekTo = -1;
        TrackFinished = Stopped = false;
        TrackChanged?.Invoke();
        return true;
    }

    static string Tracks(int n) => $"{n} track{(n == 1 ? "" : "s")}";

    /// <summary>A refused start: the engine it opened is not played, so the playing engine is put back as it was. A file-level problem is kept
    /// on the entry (its later starts refuse with it too); <see cref="LastRefusal"/> is the reason for this start.</summary>
    bool Refuse(MusicEntry e, string message, IMusicEngine? prev, string? prevPath, bool fileLevel)
    {
        _engine = prev; _enginePath = prevPath;
        LastRefusal = message;
        if (fileLevel) e.Error = message;
        return false;
    }

    /// <summary>The entry after <paramref name="index"/> in play order (shuffled or not); -1 at the end when not wrapping.</summary>
    int NextIndex(int index, bool wrap)
    {
        if (Entries.Count == 0) return -1;
        if (_shuffleOn && _shuffle.Length == Entries.Count)
        {
            int at = Array.IndexOf(_shuffle, index);
            int nx = at + 1;
            if (nx >= _shuffle.Length) { if (!wrap) return -1; nx = 0; }
            return _shuffle[nx];
        }
        if (index + 1 < Entries.Count) return index + 1;
        return wrap ? 0 : -1;
    }

    int PreviousIndex(int index)
    {
        if (Entries.Count == 0) return -1;
        if (_shuffleOn && _shuffle.Length == Entries.Count)
        {
            int at = Array.IndexOf(_shuffle, index);
            return _shuffle[at > 0 ? at - 1 : _shuffle.Length - 1];
        }
        return index > 0 ? index - 1 : Entries.Count - 1;
    }

    void Reshuffle()
    {
        _shuffle = Enumerable.Range(0, Entries.Count).ToArray();
        for (int i = _shuffle.Length - 1; i > 0; i--) { int j = _random.Next(i + 1); (_shuffle[i], _shuffle[j]) = (_shuffle[j], _shuffle[i]); }
        // the playing entry goes first, so the rest of the list follows it
        int at = Array.IndexOf(_shuffle, Index);
        if (at > 0) (_shuffle[0], _shuffle[at]) = (_shuffle[at], _shuffle[0]);
    }

    /// <summary>One entry at <paramref name="at"/> became <paramref name="count"/> entries: the shuffled order keeps its sequence,
    /// the new entries taking the old one's place in it (a whole-file entry's tracks are played where the file was).</summary>
    void SpreadShuffle(int at, int count)
    {
        var next = new int[_shuffle.Length - 1 + count];
        int k = 0;
        foreach (int v in _shuffle)
        {
            if (v < at) next[k++] = v;
            else if (v == at) for (int j = 0; j < count; j++) next[k++] = at + j;
            else next[k++] = v + count - 1;
        }
        _shuffle = next;
    }

    /// <summary>The shuffled play order (tests).</summary>
    public IReadOnlyList<int> ShuffleOrder => _shuffle;

    /// <summary>The entry <see cref="Next"/> starts (wraps around).</summary>
    public int NextTarget => NextIndex(Math.Max(Index, 0), wrap: true);

    /// <summary>The entry <see cref="Previous"/> starts: the playing one again after 3 s (like most players).</summary>
    public int PreviousTarget => Index >= 0 && (ElapsedMs > 3000 || Entries.Count == 1) ? Index : PreviousIndex(Math.Max(Index, 0));

    /// <summary>Next entry: wraps around the list, and skips the entries that cannot play.</summary>
    public bool Next() => StartFrom(NextTarget, forward: true, wrap: true);

    /// <summary>Previous entry: wraps around the list and skips the entries that cannot play; restarts the current one after 3 s (like most players).</summary>
    public bool Previous() => StartFrom(PreviousTarget, forward: false, wrap: true);

    /// <summary>Fills <paramref name="stereo"/> with the next samples: the track with its fade, then (playing on) the next track.</summary>
    public void Render(Span<float> stereo)
    {
        float peakL = 0, peakR = 0;
        int frames = stereo.Length / 2, done = 0;
        int guard = 0;
        CompleteSeek();
        if (_seekJob != null) { stereo.Clear(); PeakLeft = 0; PeakRight = 0; return; } // a seek runs on its worker: silence until it is done
        while (done < frames)
        {
            bool failed = _seekFailed; // a seek that failed ends the track here, as a failed Render does
            _seekFailed = false;
            if (!failed && (Stopped || TrackFinished || _engine == null || Index < 0))
            {
                stereo[(done * 2)..].Clear();
                break;
            }
            bool loopForever = Repeat == NsfRepeat.One;
            long end = _playEnd + _fadeLen;
            int n = frames - done;
            if (!loopForever && end - _pos < n) n = (int)Math.Max(0, end - _pos);
            if (!failed && n > 0)
            {
                var span = stereo.Slice(done * 2, n * 2);
                try { _engine!.Render(span); }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // an engine's slip on a damaged file ends this entry with its message; the list goes on with the next one
                    Entries[Index].Error = ex.Message;
                    _engine = null; _enginePath = null;
                    span.Clear();
                    n = 0; // none of this call's frames are counted: the next track fills them
                    failed = true;
                }
                float chunkPeak = 0;
                for (int i = 0; i < n; i++)
                {
                    long at = _pos + i;
                    float g = loopForever || at < _playEnd ? 1f : _fadeLen <= 0 ? 0f : 1f - (float)(at - _playEnd) / _fadeLen;
                    float l = span[i * 2], r = span[i * 2 + 1];
                    float al = Math.Abs(l), ar = Math.Abs(r);
                    if (al > chunkPeak) chunkPeak = al;
                    if (ar > chunkPeak) chunkPeak = ar;
                    l *= g; r *= g;
                    if (Math.Abs(l) > 1f || Math.Abs(r) > 1f) ClipCount++;
                    span[i * 2] = l; span[i * 2 + 1] = r;
                    peakL = Math.Max(peakL, Math.Abs(l)); peakR = Math.Max(peakR, Math.Abs(r));
                }
                _pos += n;
                done += n;
                if (_unknownLength && !loopForever)
                {
                    _silent = chunkPeak < SilenceLevel ? _silent + n : 0;
                    if (_silent >= (long)SilenceMs * SampleRate / 1000) end = _pos;
                }
            }
            if (!failed && (loopForever || _pos < end)) continue;
            TrackFinished = true;
            if (!AutoAdvance) { stereo[(done * 2)..].Clear(); break; }
            if (++guard > Entries.Count + 1) { Stopped = true; break; } // every entry ended at once (all zero-length)
            int next = Repeat == NsfRepeat.All ? NextIndex(Index, wrap: true) : NextIndex(Index, wrap: false);
            if (next < 0 || !Start(next)) { Stopped = true; }
        }
        PeakLeft = peakL; PeakRight = peakR;
    }

    /// <summary>Moves the current track to <paramref name="ms"/>, rendered silently on a worker, outside the caller's lock: the output is
    /// silent until the seek is done and <see cref="SeekProgress"/> tells how far it is. A forward seek continues from the playing
    /// position: the playing engine is handed to the worker (no copy, no file read) and renders only the difference; a newer forward
    /// target raises a forward seek under way instead of restarting it. A backward seek, or one made while another seek holds the engine
    /// and cannot take its target, opens the file again and renders from the start. This call only plans the seek: no file read, no
    /// rendering. A track change discards a seek under way.</summary>
    public void Seek(double ms)
    {
        // a seek is of the file that plays: a list stopped on a refused entry keeps the engine of the file before it, which is not this entry's
        if (_enginePath == null || Current is not { } e || e.Error != null || !string.Equals(_enginePath, e.Path, StringComparison.OrdinalIgnoreCase)) return;
        long target = (long)(Math.Clamp(ms, 0, Math.Max(0, TotalMs - 1)) * SampleRate / 1000);
        if (_seekJob is { Forward: true } held && held.Epoch == Volatile.Read(ref _epoch) && RaiseSeek(held, target))
        {
            _seekTo = target; _silent = 0; TrackFinished = Stopped = false;
            return;
        }
        TakeBackFinished(); // a finished forward seek gives its engine back: the player is where that seek got to
        bool forward = _seekJob == null && _engine != null && target >= _pos;
        var job = new SeekJob
        {
            Path = _enginePath, Track = e.Track, SampleRate = SampleRate, Target = target, Epoch = Interlocked.Increment(ref _epoch),
            Forward = forward, From = forward ? _pos : 0, Engine = forward ? _engine : null,
        };
        if (forward) _engine = null; // the worker holds it now: nothing else may start or render it until the seek is taken or dropped
        _seekJob = job;
        _seekTo = target; // ElapsedMs reports the target while the seek runs
        _silent = 0;
        TrackFinished = Stopped = false;
        Task.Run(() => RunSeekJob(job));
    }

    /// <summary>A seek is under way: the output is silent until the engine has caught up to the target.</summary>
    public bool SeekPending => _seekTo >= 0;

    /// <summary>How far the seek under way has got, 0..1 (1 when none runs). Reads the worker's count, so a view may read it under the
    /// caller's lock.</summary>
    public double SeekProgress => _seekJob is { } j && j.Target > j.From ? Math.Min(1.0, Volatile.Read(ref j.Done) / (double)(j.Target - j.From)) : 1.0;

    long _seekTo = -1;

    /// <summary>One seek: an engine rendered silently from <see cref="SeekJob.From"/> to <see cref="SeekJob.Target"/> on a worker: the playing
    /// engine of a forward seek, else a fresh one opened for the track. <see cref="SeekJob.Target"/> and <see cref="SeekJob.Closing"/> change
    /// only under the job's lock, so a raise and the worker's last look at the target cannot cross; the emulation thread takes the results
    /// in <see cref="Render"/> after <see cref="SeekJob.Finished"/>.</summary>
    sealed class SeekJob
    {
        public required string Path { get; init; }
        public required int Track { get; init; }
        public required int SampleRate { get; init; }
        /// <summary>The sample the seek reaches. A newer forward seek raises it (<see cref="RaiseSeek"/>).</summary>
        public required long Target;
        /// <summary>The sample the engine is at when the seek starts (the playing position, or 0 for a fresh engine).</summary>
        public required long From { get; init; }
        public required bool Forward { get; init; }
        /// <summary>The player's epoch when the seek was planned: a track change or a newer seek moves it on.</summary>
        public required long Epoch { get; init; }
        /// <summary>Samples rendered so far, from <see cref="From"/> (the worker's count, under the lock).</summary>
        public long Done;
        /// <summary>The worker has stopped taking targets (it reached its target, or its epoch moved on).</summary>
        public bool Closing;
        public volatile bool Finished;
        public volatile IMusicEngine? Engine;
        public volatile string? Error;
    }

    /// <summary>The worker's part of a seek: it renders the engine (the playing one for a forward seek, else one it opened and started
    /// for the track) to the target, checking the target and the epoch before each block. It reads no mutable state of the player but the
    /// epoch, so it runs off the lock.</summary>
    void RunSeekJob(SeekJob job)
    {
        IMusicEngine? engine = job.Engine;
        string? error = null;
        try
        {
            if (engine == null)
            {
                engine = _open(job.Path);
                engine.Start(job.Track, job.SampleRate);
            }
            var buf = new float[4096 * 2];
            long pos = job.From;
            while (true)
            {
                long want;
                lock (job)
                {
                    want = job.Target;
                    if (pos >= want || Volatile.Read(ref _epoch) != job.Epoch) { job.Closing = true; break; }
                }
                int n = (int)Math.Min(buf.Length / 2, want - pos);
                engine.Render(buf.AsSpan(0, n * 2));
                pos += n;
                lock (job) job.Done = pos - job.From;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            error = ex.Message;
            engine = null;
        }
        lock (job) job.Closing = true;
        job.Engine = engine;
        job.Error = error;
        job.Finished = true;
    }

    /// <summary>Takes a finished seek (under the caller's lock, no file read): its engine becomes the track's, at the position it reached.
    /// A seek that a track change or a newer seek overtook is dropped.</summary>
    void CompleteSeek()
    {
        var job = _seekJob;
        if (job == null || !job.Finished) return;
        _seekJob = null;
        if (job.Epoch != Volatile.Read(ref _epoch)) { _seekTo = -1; return; }
        if (job.Error != null)
        {
            if (Index >= 0 && Index < Entries.Count) Entries[Index].Error = job.Error;
            _engine = null; _enginePath = null; _seekTo = -1;
            _seekFailed = true; // Render ends the track with the error, as a failed start does
            return;
        }
        if (job.Engine == null) { _seekTo = -1; return; }
        _engine = job.Engine; _enginePath = job.Path;
        _pos = job.From + Volatile.Read(ref job.Done); _seekTo = -1; _silent = 0;
    }

    /// <summary>A finished forward seek gives its engine back to the player, at the position it reached: a seek the host did not take in
    /// Render (a paused host), or a state load or track start that comes first, must not lose the playing engine. Reads no file.</summary>
    void TakeBackFinished()
    {
        if (_seekJob is not { Forward: true, Finished: true } job || job.Engine == null || job.Epoch != Volatile.Read(ref _epoch)) return;
        _engine = job.Engine; _enginePath = job.Path;
        _pos = job.From + Volatile.Read(ref job.Done);
        _seekJob = null; _seekTo = -1; _silent = 0;
    }

    /// <summary>Raises a forward seek under way to a later target, so its worker goes on to it without a restart. False when the worker has
    /// stopped taking targets, or the target is behind what it has rendered.</summary>
    static bool RaiseSeek(SeekJob job, long target)
    {
        lock (job)
        {
            if (job.Closing || target < job.From + job.Done) return false;
            job.Target = target;
            return true;
        }
    }

    /// <summary>Drops the seek under way: its worker stops at its next block, and its engine is not used. The player is being replaced.</summary>
    public void Cancel()
    {
        _seekJob = null; _seekTo = -1; _deferredPath = null;
        Interlocked.Increment(ref _epoch);
    }

    /// <summary>Renders one entry offline (a WAV export): interleaved stereo until its end (time + fade, or silence), at most
    /// <paramref name="maxMs"/>. <paramref name="progress"/> gets 0..1 and returns false to stop.</summary>
    public static float[] RenderEntry(Func<string, IMusicEngine> open, MusicEntry entry, int sampleRate, int maxMs = 15 * 60_000, Func<double, bool>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var p = new MusicPlayer(open) { SampleRate = sampleRate, AutoAdvance = false };
        p.Entries.Add(entry.Clone());
        if (!p.Start(0)) throw new InvalidDataException(p.Entries[0].Error ?? "The track cannot be played.");
        long max = Math.Min((long)maxMs, p.TotalMs) * sampleRate / 1000;
        var outp = new List<float>();
        var buf = new float[4096 * 2];
        int chunks = 0;
        while (!p.TrackFinished && outp.Count / 2 < max)
        {
            p.Render(buf);
            int n = (int)Math.Min(buf.Length / 2, max - outp.Count / 2);
            for (int i = 0; i < n * 2; i++) outp.Add(buf[i]);
            if (progress != null && (++chunks & 15) == 0 && !progress(Math.Min(1.0, outp.Count / 2.0 / max))) break;
        }
        return outp.ToArray();
    }

    /// <summary>Renders one entry offline into a 16-bit stereo WAV, a block at a time: the samples go to the stream as they are made
    /// (a 15-minute track is 100 MB of WAV, not held in memory), and the sizes in the header are written at the end. Returns the
    /// frames written. The stream must be seekable. <paramref name="progress"/> as in <see cref="RenderEntry"/>.</summary>
    public static long ExportWav(Stream s, Func<string, IMusicEngine> open, MusicEntry entry, int sampleRate, int maxMs = 15 * 60_000, Func<double, bool>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(s);
        ArgumentNullException.ThrowIfNull(entry);
        if (!s.CanSeek) throw new ArgumentException("The WAV stream must be seekable (the sizes are written after the samples).", nameof(s));
        var p = new MusicPlayer(open) { SampleRate = sampleRate, AutoAdvance = false };
        p.Entries.Add(entry.Clone());
        if (!p.Start(0)) throw new InvalidDataException(p.Entries[0].Error ?? "The track cannot be played.");
        long max = Math.Min((long)maxMs, p.TotalMs) * sampleRate / 1000;
        long start = s.Position;
        WriteWavHeader(s, sampleRate, 0);
        var buf = new float[4096 * 2];
        var bytes = new byte[buf.Length * 2];
        long frames = 0;
        int chunks = 0;
        while (!p.TrackFinished && frames < max)
        {
            p.Render(buf);
            int n = (int)Math.Min(buf.Length / 2, max - frames);
            for (int i = 0; i < n * 2; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)Math.Round(Math.Clamp(buf[i], -1f, 1f) * 32767f));
            s.Write(bytes, 0, n * 4);
            frames += n;
            if (progress != null && (++chunks & 15) == 0 && !progress(Math.Min(1.0, frames / (double)max))) break;
        }
        long end = s.Position;
        s.Position = start;
        WriteWavHeader(s, sampleRate, frames);
        s.Position = end;
        return frames;
    }

    /// <summary>Writes interleaved stereo float samples as a 16-bit PCM WAV file.</summary>
    public static void WriteWav(Stream s, float[] stereo, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(stereo);
        WriteWavHeader(s, sampleRate, stereo.Length / 2);
        var bytes = new byte[stereo.Length * 2];
        for (int i = 0; i < stereo.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)Math.Round(Math.Clamp(stereo[i], -1f, 1f) * 32767f));
        s.Write(bytes, 0, bytes.Length);
    }

    /// <summary>The 44-byte header of a 16-bit stereo PCM WAV of <paramref name="frames"/> frames.</summary>
    static void WriteWavHeader(Stream s, int sampleRate, long frames)
    {
        uint dataLen = (uint)(frames * 4);
        using var w = new BinaryWriter(s, System.Text.Encoding.ASCII, leaveOpen: true);
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(sampleRate); w.Write(sampleRate * 4);
        w.Write((short)4); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
    }
}
