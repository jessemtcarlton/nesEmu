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
    readonly float[] _scratch = new float[4096 * 2];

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
    /// <summary>The engine of the current entry's file.</summary>
    public IMusicEngine? Engine => _engine;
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
        if (i == Index) { Index = -1; Stopped = true; }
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

    /// <summary>The tracks of a music file as entries (its own play order), with the file's titles.</summary>
    public List<MusicEntry> TracksOf(string path)
    {
        var engine = EngineFor(path);
        string code = MusicFormats.CodeOfName(path);
        return engine.PlayOrder.Select(t => new MusicEntry { Path = path, Name = Path.GetFileName(path), Format = code, Track = t }).ToList();
    }

    IMusicEngine EngineFor(string path)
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
        // not handed over: opened here, under the caller's lock. The hosts open a file first (PathToOpen, OpenAhead) for every
        // start they make, so this is reached only when the list changed between that and the start.
        e ??= _open(path);
        _engine = e; _enginePath = path;
        return e;
    }

    // the next file, opened off the emulation thread (OpenAhead) and taken here: a start then does no file I/O under the lock
    readonly object _prefetchLock = new();
    (string Path, IMusicEngine Engine)? _prefetched;
    (string Path, string Message)? _prefetchFailed; // the last open that failed: its start refuses the entry with the message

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
        if (index < 0 || index >= Entries.Count) return null;
        var e = Entries[index];
        if (e.Error != null) return null;
        if (_engine != null && string.Equals(_enginePath, e.Path, StringComparison.OrdinalIgnoreCase)) return null;
        lock (_prefetchLock)
        {
            if (_prefetched is { } p && string.Equals(p.Path, e.Path, StringComparison.OrdinalIgnoreCase)) return null;
            if (_prefetchFailed is { } f && string.Equals(f.Path, e.Path, StringComparison.OrdinalIgnoreCase)) return null;
        }
        return e.Path;
    }

    /// <summary>Opens a file ahead of its start, on the calling thread (a worker: no lock held) and hands the engine over
    /// (<see cref="Prefetch"/>). A failure is kept for the start, which refuses the entry with its message. Thread-safe.</summary>
    public void OpenAhead(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try { Prefetch(path, _open(path)); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // the same rule as a start's: an engine's failure is the entry's error, not the host's
            lock (_prefetchLock) _prefetchFailed = (path, ex.Message);
        }
    }

    /// <summary>Hands over an engine opened for <paramref name="path"/> ahead of time. Thread-safe (the only member that is): called
    /// from a worker, not under the emulation lock. Ignored when the path is not the next file's by the time the track starts.</summary>
    public void Prefetch(string path, IMusicEngine engine)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(engine);
        lock (_prefetchLock) _prefetched = (path, engine);
    }

    /// <summary>Runs a transport step (<see cref="Start"/>, <see cref="Next"/>, <see cref="Previous"/>) with its file opened first, on a
    /// worker and outside the lock. <paramref name="withLock"/> runs an action on the player under the host's emulation lock;
    /// <paramref name="target"/> gives the entry the step starts and <paramref name="step"/> does the step, both under that lock. The
    /// file is opened between the two lock sections, so the step reads nothing from disk under the lock (the rare step that still
    /// needs a file, because the list changed meanwhile, opens it under the lock, as a gapless switch does). Call it from the host's
    /// UI or input thread; the task completes when the step has run.</summary>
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
                path = attempt < 4 ? p.PathToOpen(target(p)) : null; // bounded: after a few rounds the step runs as it is
                if (path == null) step(p);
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
        var tags = _engine?.Tags;
        string artist = tags == null ? "" : string.Join(" · ", new[] { tags.Artist, tags.Game }.Where(s => s.Length > 0));
        string info = tags == null ? "" : $"{tags.Format} · {NesCore.Systems.ConsoleSystems.Name(tags.System)} · {tags.Chips}"
            + (tags.Copyright.Length > 0 ? " · " + tags.Copyright : "") + (tags.Ripper.Length > 0 ? " · ripped by " + tags.Ripper : "");
        return new MusicSnapshot(count, index, e == null ? "Music player" : TitleOf(e), artist, info, ElapsedMs, TotalMs, _unknownLength,
            Stopped, Shuffle, Repeat);
    }

    /// <summary>The title shown for an entry: the list's, else the file's (when it is the open file), else "file #n".</summary>
    public string TitleOf(MusicEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        if (e.Title.Length > 0) return e.Title;
        string file = Path.GetFileNameWithoutExtension(e.Name.Length > 0 ? e.Name : e.Path);
        if (e.Track < 0) return file;
        if (_engine != null && string.Equals(_enginePath, e.Path, StringComparison.OrdinalIgnoreCase) && e.Track < _engine.TrackCount)
        {
            string t = _engine.Track(e.Track).Title;
            if (t.Length > 0) return t;
            if (_engine.TrackCount == 1 && _engine.Tags.Title.Length > 0) return _engine.Tags.Title;
        }
        return $"{file} #{e.Track + 1}";
    }

    // ------------------------------------------------------------------ playing

    /// <summary>Starts entry <paramref name="index"/>. An entry for a whole file is replaced by its tracks first. An entry that
    /// cannot play gets its <see cref="MusicEntry.Error"/> and the next playable one starts instead; false when none can.</summary>
    public bool Start(int index)
    {
        for (int tries = 0; tries <= Entries.Count && Entries.Count > 0; tries++)
        {
            index = (index % Entries.Count + Entries.Count) % Entries.Count;
            var e = Entries[index];
            if (e.Error == null && TryStart(index)) return true;
            index = NextIndex(index, wrap: true);
            if (index < 0) break;
        }
        Index = -1;
        Stopped = true;
        return false;
    }

    bool TryStart(int index)
    {
        var e = Entries[index];
        IMusicEngine engine;
        try { engine = EngineFor(e.Path); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            e.Error = ex.Message;
            _engine = null; _enginePath = null;
            return false;
        }
        if (e.Track < 0)
        {
            // a whole file: its tracks take the entry's place
            string code = MusicFormats.CodeOfName(e.Path);
            var tracks = engine.PlayOrder.Select(t => new MusicEntry { Path = e.Path, Name = e.Name, Format = code, Track = t }).ToList();
            if (tracks.Count == 0) { e.Error = "The file holds no tracks."; return false; }
            // the entry becomes the tracks that fit under the cap (not all of them: Index moves by what was inserted); the shuffle
            // keeps its order, with the tracks' positions put where the entry was
            int oldCount = Entries.Count;
            Entries.RemoveAt(index);
            int inserted = Math.Min(tracks.Count, MusicLimits.MaxPlaylistEntries - Entries.Count);
            Entries.InsertRange(index, tracks.Take(inserted));
            if (Index > index) Index += inserted - 1;
            if (_shuffleOn)
            {
                if (_shuffle.Length == oldCount) SpreadShuffle(index, inserted); else Reshuffle();
            }
            e = Entries[index];
            int first = tracks.FindIndex(t => t.Track == engine.DefaultTrack);
            if (first > 0 && ListPath == null) { index += first; e = Entries[index]; } // a single file opens at its start track
        }
        if (e.Track >= engine.TrackCount) { e.Error = $"The file has {engine.TrackCount} track{(engine.TrackCount == 1 ? "" : "s")}; the list asks for track {e.Track + 1}."; return false; }
        // an engine's slip on a damaged file (its Start or Track) ends this entry with its message, not the playlist
        MusicTrackInfo info;
        try { engine.Start(e.Track, SampleRate); info = engine.Track(e.Track); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            e.Error = ex.Message;
            _engine = null; _enginePath = null;
            return false;
        }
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

    /// <summary>Next entry (wraps around).</summary>
    public bool Next() => Start(NextTarget);

    /// <summary>Previous entry; restarts the current one after 3 s (like most players).</summary>
    public bool Previous() => Start(PreviousTarget);

    /// <summary>Fills <paramref name="stereo"/> with the next samples: the track with its fade, then (playing on) the next track.</summary>
    public void Render(Span<float> stereo)
    {
        float peakL = 0, peakR = 0;
        int frames = stereo.Length / 2, done = 0;
        int guard = 0;
        while (done < frames)
        {
            bool failed = _seekTo >= 0 && !CatchUp(); // a seek's silent catch-up; false when the engine threw: the track ends
            if (!failed && _seekTo >= 0) { stereo[(done * 2)..].Clear(); break; } // still catching up: silence for the rest of the call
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

    /// <summary>Moves the current track to <paramref name="ms"/>: restarts it when the target is behind, then plays silently up to
    /// the target (the engines keep no snapshots; seeking far ahead in a slow engine takes a moment).</summary>
    public void Seek(double ms)
    {
        if (_engine == null || Current is not { } e) return;
        long target = (long)(Math.Clamp(ms, 0, Math.Max(0, TotalMs - 1)) * SampleRate / 1000);
        if (target < _pos)
        {
            try { _engine.Start(e.Track, SampleRate); }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                e.Error = ex.Message; _engine = null; _enginePath = null; _seekTo = -1;
                Stopped = true;
                return;
            }
            _pos = 0;
        }
        _seekTo = target; // the catch-up runs in Render, a slice a call (SeekSliceMs), not here under the caller's lock
        _silent = 0;
        TrackFinished = Stopped = false;
    }

    /// <summary>Most audio a seek renders silently in one <see cref="Render"/> call (50 ms): a seek is caught up a slice a frame, so
    /// no call holds the emulation lock for long (a second of audio took 214 ms of it in the slow engines).</summary>
    public const int SeekSliceMs = 50;

    /// <summary>A seek is under way: the output is silent until the engine has caught up to the target.</summary>
    public bool SeekPending => _seekTo >= 0;

    long _seekTo = -1;

    /// <summary>Renders the seek's catch-up silently, at most <see cref="SeekSliceMs"/> of audio. True while the catch-up goes on;
    /// false when the engine threw (the entry gets its error, and the caller ends the track).</summary>
    bool CatchUp()
    {
        if (_engine == null) { _seekTo = -1; return true; }
        long budget = (long)SeekSliceMs * SampleRate / 1000;
        try
        {
            while (_pos < _seekTo && budget > 0)
            {
                int n = (int)Math.Min(Math.Min(_scratch.Length / 2, _seekTo - _pos), budget);
                _engine.Render(_scratch.AsSpan(0, n * 2));
                _pos += n; budget -= n;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Entries[Index].Error = ex.Message;
            _engine = null; _enginePath = null; _seekTo = -1;
            return false;
        }
        if (_pos >= _seekTo) _seekTo = -1;
        return true;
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
