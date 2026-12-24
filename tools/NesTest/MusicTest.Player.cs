using MusicCore;
using NesCore.Music;
using NesCore.Nsf;

static partial class MusicTest
{
    /// <summary>An engine that fails where a damaged file's engine could: its Start or its Render throws.</summary>
    sealed class FaultyEngine : IMusicEngine
    {
        public bool FailStart, FailRender;
        public MusicTags Tags { get; } = new();
        public int TrackCount => 1;
        public int DefaultTrack => 0;
        public IReadOnlyList<int> PlayOrder => [0];
        public MusicTrackInfo Track(int track) => new("Faulty", 1000, 0);
        public void Start(int track, int sampleRate) { if (FailStart) throw new InvalidOperationException("The faulty engine fails in Start."); }
        public void Render(Span<float> stereo) { if (FailRender) throw new InvalidOperationException("The faulty engine fails in Render."); stereo.Fill(0.25f); }
    }

    /// <summary>A synthetic engine for a long track: Render fills a constant level and spends a fixed time a call (0.5 ms for a 4096-frame
    /// block: a 10-minute track costs about 3.5 s of engine time), so the lock checks measure a real cost and not the speed of a fill.</summary>
    sealed class RampEngine : IMusicEngine
    {
        /// <summary>Frames rendered since the last Start.</summary>
        public long Frames { get; private set; }
        public MusicTags Tags { get; } = new() { Format = "RAMP" };
        public int TrackCount => 1;
        public int DefaultTrack => 0;
        public IReadOnlyList<int> PlayOrder => [0];
        public MusicTrackInfo Track(int track) => new("Ramp", 600_000, 0);
        public void Start(int track, int sampleRate) => Frames = 0;
        public void Render(Span<float> stereo)
        {
            var spin = System.Diagnostics.Stopwatch.GetTimestamp();
            while (System.Diagnostics.Stopwatch.GetElapsedTime(spin).TotalMilliseconds < 0.5 * stereo.Length / 8192.0) { }
            stereo.Fill(0.1f);
            Frames += stereo.Length / 2;
        }
    }

    /// <summary>Takes a player's seek once it is done (bounded: a broken seek cannot hang the test). The calls render no frames, so the
    /// position stays where the seek put it (a block of playing frames would move it on).</summary>
    static void DrainSeek(MusicPlayer p, double maxSeconds = 60)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (p.SeekPending && clock.Elapsed.TotalSeconds < maxSeconds) { p.Render(Span<float>.Empty); Thread.Sleep(1); }
    }

    /// <summary>The host's state load (EmulatorHost.LoadStateFile): a music state whose file is not open is opened off the lock first, then
    /// the state loads under the lock. Twice at most, as the host does.</summary>
    static void LoadLikeHost(MusicCore.MusicConsole core, byte[] data, object gate)
    {
        for (int attempt = 0; ; attempt++)
        {
            (MusicPlayer Player, string Path)? open = null;
            lock (gate)
            {
                open = attempt < 2 ? core.StateFileToOpen(data) : null;
                if (open == null) { core.LoadState(data); return; }
            }
            open.Value.Player.OpenAhead(open.Value.Path);
        }
    }

    /// <summary>The player's behaviour around its engines, the file reads, the seeks and the export (MusicPlayer).</summary>
    static void PlayerChecks()
    {
        string nsf = WriteFile("player.nsf", TestNsf());

        // an engine that throws in Render ends its entry (with its message); the list plays on with the next entry
        var faulty = new FaultyEngine { FailRender = true };
        IMusicEngine Open(string path) => path == "faulty.fake" ? faulty : MusicEngines.Open(path);
        var f = new MusicPlayer(Open) { SampleRate = 48000 };
        f.Entries.Add(new MusicEntry { Path = "faulty.fake", Name = "faulty.fake", LengthMs = 5000 });
        f.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 1, LengthMs = 5000 });
        f.Start(0);
        var fbuf = new float[48000 * 2];
        f.Render(fbuf);
        Check("an engine that throws in Render: its entry gets the error and the next track plays",
            f.Entries[0].Error != null && f.Index == 1 && !f.Stopped && Peak(fbuf.AsSpan(48000 * 2 - 2000)) > 0.01f, $"(error {f.Entries[0].Error})");

        // an engine that throws in Start: the same, when it is started (the list's first entry)
        var broken = new FaultyEngine { FailStart = true };
        var g = new MusicPlayer(path => path == "broken.fake" ? broken : MusicEngines.Open(path)) { SampleRate = 48000 };
        g.Entries.Add(new MusicEntry { Path = "broken.fake", Name = "broken.fake" });
        g.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 0, LengthMs = 5000 });
        bool started = g.Start(0);
        Check("an engine that throws in Start: refused with its message, the next entry starts", started && g.Index == 1 && g.Entries[0].Error != null);

        // a seek runs on a worker, outside the caller's lock: the output is silent until the worker is done, then plays from the target
        var s = new MusicPlayer(MusicEngines.Open) { SampleRate = 48000 };
        s.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 0, LengthMs = 10_000 });
        s.Start(0);
        s.Seek(5000);
        Check("a seek reports its target at once", s.SeekPending && Math.Abs(s.ElapsedMs - 5000) < 1);
        var sbuf = new float[48000 * 2];
        float silentPeak = 0;
        var seekWait = System.Diagnostics.Stopwatch.StartNew();
        while (s.SeekPending && seekWait.Elapsed.TotalSeconds < 60)
        {
            s.Render(sbuf);
            if (s.SeekPending) silentPeak = Math.Max(silentPeak, Peak(sbuf));
            Thread.Sleep(1);
        }
        Check("a 5 s seek is silent until its worker is done, then plays from 5 s", !s.SeekPending && silentPeak == 0 && Peak(sbuf) > 0.01f && Math.Abs(s.ElapsedMs - 6000) < 1,
            $"(elapsed {s.ElapsedMs:0.0} ms, silent peak {silentPeak:0.000})");

        // a 10-minute seek on a synthetic rip: the caller's lock is held for each call only (under 5 ms), and the seek is rendered on its
        // worker, so the seek call itself returns at once. Other work on the machine can stall one run: the best of three runs must pass.
        bool LongSeekRun(out string detail)
        {
            var gate10 = new object();
            var long10 = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000 };
            long10.Entries.Add(new MusicEntry { Path = "long.ramp", Name = "long.ramp", LengthMs = 600_000, FadeMs = 0 });
            double maxHold = 0;
            void Held(Action a) { var t = System.Diagnostics.Stopwatch.StartNew(); lock (gate10) a(); maxHold = Math.Max(maxHold, t.Elapsed.TotalMilliseconds); }
            Held(() => long10.Start(0));
            var seekClock = System.Diagnostics.Stopwatch.StartNew();
            Held(() => long10.Seek(599_000));
            double planMs = seekClock.Elapsed.TotalMilliseconds;
            var ten = new float[4096 * 2];
            bool pendingLong = true;
            while (pendingLong && seekClock.Elapsed.TotalSeconds < 60)
            {
                Held(() => { long10.Render(ten); pendingLong = long10.SeekPending; });
                Thread.Sleep(1);
            }
            double seekSeconds = seekClock.Elapsed.TotalSeconds;
            detail = $"(max hold {maxHold:0.00} ms, planned in {planMs:0.00} ms, done in {seekSeconds:0.00} s, elapsed {long10.ElapsedMs:0} ms)";
            return !pendingLong && maxHold < 5 && planMs < 5 && Math.Abs(long10.ElapsedMs - 599_000) < 200 && seekSeconds < 60;
        }
        bool longPass = false;
        var longRuns = new List<string>();
        for (int run = 0; run < 3 && !longPass; run++) { longPass = LongSeekRun(out string runDetail); longRuns.Add(runDetail); }
        Check("a 10-minute seek holds the lock under 5 ms a call (best of three runs), plans at once and is done in engine time", longPass, string.Join(" ", longRuns));

        // a newer seek discards the one under way: a backward seek's worker (its own engine, opened) is held at its open, the newer seek
        // finishes first, and the older engine is never the one that plays
        var gateA = new ManualResetEventSlim(false);
        int opens = 0;
        RampEngine? engA = null, engB = null;
        var older = new MusicPlayer(_ =>
        {
            int n = Interlocked.Increment(ref opens);
            if (n == 1) return new RampEngine();                              // the track that starts
            if (n == 2) { gateA.Wait(20_000); return engA = new RampEngine(); } // the older seek's worker, held here (a bound: a broken build must not hang)
            return engB = new RampEngine();                                    // the newer seek's worker
        }) { SampleRate = 48000 };
        older.Entries.Add(new MusicEntry { Path = "ramp.ramp", Name = "ramp.ramp", LengthMs = 600_000, FadeMs = 0 });
        older.Start(0);
        var newerWait = System.Diagnostics.Stopwatch.StartNew();
        var ob = new float[4096 * 2];
        older.Seek(30_000); // forward: the playing engine renders it, no open
        while (older.SeekPending && newerWait.Elapsed.TotalSeconds < 30) { older.Render(ob); Thread.Sleep(1); }
        older.Seek(20_000); // backward: a fresh engine, opened on the worker and held at the gate
        while (Volatile.Read(ref opens) < 2 && newerWait.Elapsed.TotalSeconds < 10) Thread.Sleep(1);
        older.Seek(10_000);
        var nb = new float[4096 * 2];
        bool pendingNewer = true;
        while (pendingNewer && newerWait.Elapsed.TotalSeconds < 30) { older.Render(nb); pendingNewer = older.SeekPending; Thread.Sleep(1); }
        gateA.Set(); // the older worker goes on: its epoch has moved on, so it stops
        for (int i = 0; i < 50; i++) { older.Render(nb); Thread.Sleep(2); }
        Check("a newer seek discards the one under way: the older seek's engine never plays",
            !pendingNewer && ReferenceEquals(older.Engine, engB) && !ReferenceEquals(older.Engine, engA) && engB != null && older.ElapsedMs >= 10_000 && older.ElapsedMs < 15_000,
            $"(pending {pendingNewer}, elapsed {older.ElapsedMs:0} ms, opened {opens} times)");

        // a file the engine refuses once (InvalidDataException) is kept for its start: the prefetch's failure is what the user's click
        // forgets, so the click opens the file again and it plays
        int cReads = 0;
        var refused = new MusicPlayer(path =>
        {
            if (path == "c.ramp" && Interlocked.Increment(ref cReads) == 1) throw new InvalidDataException("The file's header is damaged (first try).");
            return new RampEngine();
        }) { SampleRate = 48000 };
        refused.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", LengthMs = 500, FadeMs = 0 });
        refused.Entries.Add(new MusicEntry { Path = "c.ramp", Name = "c.ramp", LengthMs = 500, FadeMs = 0 });
        refused.Start(0);
        refused.PrefetchNext();
        var refusedWait = System.Diagnostics.Stopwatch.StartNew();
        while (refused.PathToOpen(1) != null && refusedWait.Elapsed.TotalSeconds < 10) Thread.Sleep(1); // the refusal is recorded
        var clickGate = new object();
        MusicPlayer.RunStepAsync(act => { lock (clickGate) act(refused); }, p => p.NextTarget, p => p.Next()).GetAwaiter().GetResult();
        Check("a refused file plays when the user clicks it again (the recorded failure is forgotten)", refused.Index == 1 && refused.Entries[1].Error == null && cReads == 2,
            $"(index {refused.Index}, error {refused.Entries[1].Error}, opened {cReads} times)");

        // a read failure (IOException) is kept for nothing: the prefetch's failed open does not stop the click, which opens the file again
        int bReads = 0;
        var flaky = new MusicPlayer(path =>
        {
            if (path == "b.ramp" && Interlocked.Increment(ref bReads) == 1) throw new IOException("The file is in use by another program.");
            return new RampEngine();
        }) { SampleRate = 48000 };
        flaky.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", LengthMs = 500, FadeMs = 0 });
        flaky.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", LengthMs = 500, FadeMs = 0 });
        flaky.Start(0);
        flaky.PrefetchNext();
        var flakyWait = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref bReads) < 1 && flakyWait.Elapsed.TotalSeconds < 10) Thread.Sleep(1);
        Thread.Sleep(20); // the failed open returns (it records nothing)
        var flakyGate = new object();
        MusicPlayer.RunStepAsync(act => { lock (flakyGate) act(flaky); }, p => p.NextTarget, p => p.Next()).GetAwaiter().GetResult();
        Check("a file that fails to read once plays on the second attempt (prefetch, then the user's click)", flaky.Index == 1 && flaky.Entries[1].Error == null && bReads == 2,
            $"(index {flaky.Index}, error {flaky.Entries[1].Error}, opened {bReads} times)");

        // a WAV export streams to the file: the sizes are patched in at the end
        var ms = new MemoryStream();
        long frames = MusicPlayer.ExportWav(ms, MusicEngines.Open, new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 2, LengthMs = 300, FadeMs = 100 }, 48000);
        var bytes = ms.GetBuffer();
        Check("WAV export: the header's sizes match the samples written", frames == 19200 && ms.Length == 44 + frames * 4
            && BitConverter.ToUInt32(bytes, 40) == frames * 4 && BitConverter.ToUInt32(bytes, 4) == 36 + frames * 4 && bytes[0] == 'R' && bytes[8] == 'W',
            $"(frames {frames}, length {ms.Length})");
        Check("WAV export: the same audio as the offline render", frames == MusicPlayer.RenderEntry(MusicEngines.Open,
            new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 2, LengthMs = 300, FadeMs = 100 }, 48000).Length / 2);

        // the next file opens on a worker thread (PrefetchNext), so the switch into it reads nothing on the rendering thread
        string nsf2 = WriteFile("player2.nsf", TestNsf());
        var opened = new List<int>();
        var pf = new MusicPlayer(path => { lock (opened) opened.Add(Environment.CurrentManagedThreadId); return MusicEngines.Open(path); }) { SampleRate = 48000 };
        pf.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 0, LengthMs = 500, FadeMs = 0 });
        pf.Entries.Add(new MusicEntry { Path = nsf2, Name = "player2.nsf", Format = "NSF", Track = 0, LengthMs = 500, FadeMs = 0 });
        int renderThread = Environment.CurrentManagedThreadId;
        pf.Start(0);
        pf.PrefetchNext();
        for (int i = 0; i < 1000 && opened.Count < 2; i++) Thread.Sleep(5);
        for (int i = 0; i < 1000 && pf.PathToOpen(1) != null; i++) Thread.Sleep(5); // the worker has handed the engine over
        var pbuf = new float[48000 * 2];
        pf.Render(pbuf);
        int secondOpen, openCount; lock (opened) { secondOpen = opened.Count >= 2 ? opened[1] : -1; openCount = opened.Count; }
        Check("the next file is opened off the rendering thread, and the switch takes it (opened once each)", pf.Index == 1 && secondOpen != -1 && secondOpen != renderThread && openCount == 2,
            $"(index {pf.Index}, opened {openCount} times, the second on {secondOpen}, rendering on {renderThread})");

        // a whole file expanded in a shuffled list keeps the shuffle's order; next visits every entry once
        var q = new MusicPlayer(MusicEngines.Open, seed: 11) { SampleRate = 48000 };
        q.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf" });
        q.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 1 });
        q.Shuffle = true;
        var before = q.ShuffleOrder.ToArray();
        q.Start(0);
        var expected = before.SelectMany(v => v == 0 ? new[] { 0, 1, 2 } : new[] { 3 }).ToArray();
        Check("shuffle: an expansion keeps the order (the tracks take the file's place)", q.ShuffleOrder.SequenceEqual(expected), $"(before {string.Join(",", before)}, after {string.Join(",", q.ShuffleOrder)})");
        var visits = new HashSet<int> { q.Index };
        for (int i = 0; i < 3; i++) { q.Next(); visits.Add(q.Index); }
        Check("next visits every entry once (plain-line list, shuffled)", visits.Count == 4 && q.Entries.Count == 4, $"(visited {visits.Count} of {q.Entries.Count})");

        // the transport steps (Start, Next, Previous) open the file they start off the lock: MusicPlayer.RunStep opens it on this
        // thread between two lock sections, so the open delegate never runs with the emulation lock held
        string nsf3 = WriteFile("player3.nsf", TestNsf());
        var gate = new object();
        int openedLocked = 0, opensTotal = 0;
        var steps = new MusicPlayer(path =>
        {
            if (Monitor.IsEntered(gate)) Interlocked.Increment(ref openedLocked);
            Interlocked.Increment(ref opensTotal);
            return MusicEngines.Open(path);
        }) { SampleRate = 48000 };
        foreach (var file in new[] { nsf, nsf2, nsf3 }) steps.Entries.Add(new MusicEntry { Path = file, Name = Path.GetFileName(file), Format = "NSF", Track = 0, LengthMs = 500, FadeMs = 0 });
        Action<Action<MusicPlayer>> withLock = act => { lock (gate) act(steps); }; // the host's WithMusic: the lock for the action only
        MusicPlayer.RunStepAsync(withLock, _ => 1, p => p.Start(1)).GetAwaiter().GetResult();
        MusicPlayer.RunStepAsync(withLock, p => p.NextTarget, p => p.Next()).GetAwaiter().GetResult();
        MusicPlayer.RunStepAsync(withLock, p => p.PreviousTarget, p => p.Previous()).GetAwaiter().GetResult();
        MusicPlayer.RunStepAsync(withLock, _ => 0, p => p.Start(0)).GetAwaiter().GetResult();
        Check("the transport steps open their files off the lock (Start, Next, Previous)", openedLocked == 0 && opensTotal == 4 && steps.Index == 0,
            $"(opened under the lock {openedLocked}, opened {opensTotal} times, index {steps.Index})");

        // the next track is the file that is open already (one file, two tracks): nothing is opened for it again
        int sameOpens = 0;
        var same = new MusicPlayer(path => { Interlocked.Increment(ref sameOpens); return MusicEngines.Open(path); }) { SampleRate = 48000, Repeat = NsfRepeat.All };
        same.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 0, LengthMs = 500, FadeMs = 0 });
        same.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 1, LengthMs = 500, FadeMs = 0 });
        same.Start(0);
        same.PrefetchNext();
        bool noNext = same.NextFilePath == null;
        same.Next();
        Check("the next track of the same file opens nothing: no path to prefetch, the engine is kept", noNext && same.Index == 1 && sameOpens == 1,
            $"(next path null {noNext}, index {same.Index}, opened {sameOpens} times)");

        // a music state (MusicConsole.LoadState) of a track whose file is not open is refused, with no file read under the lock; the state
        // of the open track restores its position (the seek is planned, not read here)
        string list2 = WriteFile("states.m3u", System.Text.Encoding.UTF8.GetBytes($"{Path.GetFileName(nsf)}::NSF,1\n{Path.GetFileName(nsf2)}::NSF,1\n"));
        var console = new MusicCore.MusicConsole();
        console.Load(list2);
        console.Player.Start(0);
        byte[] State(int index, int track, int ms)
        {
            var b = new byte[16];
            "BRMU"u8.CopyTo(b);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), index);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), track);
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), ms);
            return b;
        }
        string refusal = "";
        try { console.LoadState(State(1, console.Player.Entries[1].Track, 2000)); }
        catch (InvalidDataException e) { refusal = e.Message; }
        Check("a state of a track whose file is not open is refused (opened off the lock first)", refusal.Contains("not open yet", StringComparison.Ordinal) && console.Player.Index == 0,
            $"(message \"{refusal}\", index {console.Player.Index})");
        console.LoadState(State(0, console.Player.Entries[0].Track, 2000));
        Check("a state of the open track restores its position", Math.Abs(console.Player.ElapsedMs - 2000) < 1 && console.Player.Index == 0, $"(elapsed {console.Player.ElapsedMs:0} ms)");

        // a forward seek continues from the playing position: the playing engine renders the difference only (a 10 s seek at 9:50 into a
        // 10-minute track renders 10 s, not 9:50 more), and it opens no file; a backward seek opens the file again and renders from its start
        int fwdOpens = 0;
        RampEngine? fwdEng = null;
        var fwd = new MusicPlayer(_ => { Interlocked.Increment(ref fwdOpens); return fwdEng = new RampEngine(); }) { SampleRate = 48000 };
        fwd.Entries.Add(new MusicEntry { Path = "fwd.ramp", Name = "fwd.ramp", LengthMs = 600_000, FadeMs = 0 });
        fwd.Start(0);
        fwd.Seek(590_000);
        DrainSeek(fwd);
        long fwdBefore = fwdEng!.Frames;
        var tenWait = System.Diagnostics.Stopwatch.StartNew();
        fwd.Seek(600_000);
        DrainSeek(fwd);
        double tenSeconds = tenWait.Elapsed.TotalSeconds;
        long rendered = fwdEng.Frames - fwdBefore;
        Check("a 10 s forward seek at 9:50 renders the 10 s difference on the playing engine (no file opened)",
            !fwd.SeekPending && fwdOpens == 1 && Math.Abs(rendered - 480_000) < 8192 && ReferenceEquals(fwd.Engine, fwdEng) && Math.Abs(fwd.ElapsedMs - 600_000) < 2 && tenSeconds < 5,
            $"(rendered {rendered} frames, opened {fwdOpens} times, {tenSeconds:0.00} s)");
        fwd.Seek(5_000);
        DrainSeek(fwd);
        Check("a backward seek opens the file again and renders from its start", fwdOpens == 2 && !fwd.SeekPending && Math.Abs(fwd.ElapsedMs - 5_000) < 1,
            $"(opened {fwdOpens} times, elapsed {fwd.ElapsedMs:0} ms)");

        // a music state saved by one session loads in a fresh one (the app restarted, or the state written on close): the host opens the
        // state's file off the lock, then loads the state, which plays at the saved position
        string restartList = WriteFile("restart.m3u", System.Text.Encoding.UTF8.GetBytes($"{Path.GetFileName(nsf)}::NSF,1\n{Path.GetFileName(nsf2)}::NSF,1\n"));
        var first = new MusicCore.MusicConsole();
        first.Load(restartList);
        first.Player.Start(1);
        first.Player.Seek(2000);
        DrainSeek(first.Player);
        byte[] saved = first.SaveState();
        var restartGate = new object();
        int restartOpens = 0, restartLocked = 0;
        var second = new MusicPlayer(path =>
        {
            Interlocked.Increment(ref restartOpens);
            if (Monitor.IsEntered(restartGate)) Interlocked.Increment(ref restartLocked);
            return MusicEngines.Open(path);
        }) { SampleRate = 48000 };
        second.Entries.AddRange(MusicPlaylist.Load(restartList));
        second.ListPath = System.IO.Path.GetFullPath(restartList); // what MusicConsole.Load does: the fresh session has the list
        var restarted = new MusicCore.MusicConsole();
        restarted.Use(second);
        second.Start(0);
        string restartError = "";
        try { LoadLikeHost(restarted, saved, restartGate); }
        catch (InvalidDataException e) { restartError = e.Message; }
        DrainSeek(second);
        Check("a state saved by a session loads in a fresh one: its file opens off the lock, and it plays at the saved position",
            restartError.Length == 0 && second.Index == 1 && Math.Abs(second.ElapsedMs - 2000) < 1 && restartLocked == 0 && restartOpens == 2 && !second.SeekPending,
            $"(index {second.Index}, elapsed {second.ElapsedMs:0} ms, opened {restartOpens} times, under the lock {restartLocked}, error \"{restartError}\")");

        // a load of the playing track's state (a rewind or a rollback to the same track, at or after the position) opens no file
        int rwOpens = 0;
        var rw = new MusicPlayer(path => { Interlocked.Increment(ref rwOpens); return MusicEngines.Open(path); }) { SampleRate = 48000 };
        rw.Entries.AddRange(MusicPlaylist.Load(restartList));
        var rwCore = new MusicCore.MusicConsole();
        rwCore.Use(rw);
        rw.Start(0);
        byte[] at2 = State(0, rw.Entries[0].Track, 2000);
        rwCore.LoadState(at2);
        DrainSeek(rw);
        rwCore.LoadState(at2);
        DrainSeek(rw);
        Check("a load of the playing track's state opens no file (the same track, forward or the same position)",
            rwOpens == 1 && rwCore.StateFileToOpen(at2) == null && Math.Abs(rw.ElapsedMs - 2000) < 1,
            $"(opened {rwOpens} times, elapsed {rw.ElapsedMs:0} ms)");

        // M1: a state load after a forward seek has finished (a paused host never took it in Render): the seek's engine is taken back, the
        // state's file opens off the lock, and the state plays at its saved time with audio
        int m1Opens = 0, m1Locked = 0;
        var m1Gate = new object();
        var m1p = new MusicPlayer(path =>
        {
            Interlocked.Increment(ref m1Opens);
            if (Monitor.IsEntered(m1Gate)) Interlocked.Increment(ref m1Locked);
            return MusicEngines.Open(path);
        }) { SampleRate = 48000 };
        m1p.Entries.AddRange([
            new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF" }, new MusicEntry { Path = nsf2, Name = "player2.nsf", Format = "NSF" },
            new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF" }, new MusicEntry { Path = nsf2, Name = "player2.nsf", Format = "NSF" },
        ]);
        var m1 = new MusicCore.MusicConsole();
        m1.Use(m1p);
        m1p.Start(0);     // a whole file: its first track
        m1p.Seek(60_000); // planned; no Render (the host is paused)
        var m1Wait = System.Diagnostics.Stopwatch.StartNew();
        while (m1p.SeekProgress < 1 && m1Wait.Elapsed.TotalSeconds < 60) Thread.Sleep(5);
        Thread.Sleep(100); // the worker has stopped (its last block is in)
        // the state names another whole-file entry of the held engine's file: the held engine does not count as that file's open engine
        int sameFile = m1p.Entries.FindIndex(e => e.Track < 0 && e.Path == nsf);
        string m1Error = "";
        try { LoadLikeHost(m1, State(sameFile, 0, 2000), m1Gate); }
        catch (InvalidDataException e) { m1Error = e.Message; }
        DrainSeek(m1p);
        int m1Index = m1p.Index;
        double m1Elapsed = m1p.ElapsedMs;
        var m1Buf = new float[4096 * 2];
        m1p.Render(m1Buf);
        Check("a state load after a finished forward seek: the held engine is taken back (no open), and it plays at its time with audio",
            sameFile >= 0 && m1Error.Length == 0 && m1Index == sameFile && Math.Abs(m1Elapsed - 2000) < 1 && Peak(m1Buf) > 0.01f && m1Opens == 1 && m1Locked == 0,
            $"(index {m1Index}, elapsed {m1Elapsed:0} ms, peak {Peak(m1Buf):0.000}, error \"{m1Error}\", opened {m1Opens} times, under the lock {m1Locked})");

        // M3.1: a file whose read fails once while it is prefetched is not kept: the next track opens it again and plays with no error
        int bReads2 = 0;
        var rdp = new MusicPlayer(path =>
        {
            if (path == "b.ramp" && Interlocked.Increment(ref bReads2) == 1) throw new IOException("The file is in use by another program.");
            return new RampEngine();
        }) { SampleRate = 48000 };
        rdp.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", LengthMs = 300, FadeMs = 0 });
        rdp.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", LengthMs = 300, FadeMs = 0 });
        rdp.Start(0);
        rdp.PrefetchNext();
        var rdWait = System.Diagnostics.Stopwatch.StartNew();
        while (Volatile.Read(ref bReads2) < 1 && rdWait.Elapsed.TotalSeconds < 10) Thread.Sleep(1);
        Thread.Sleep(100);
        var rdBuf = new float[4096 * 2];
        while (rdp.Index == 0 && rdWait.Elapsed.TotalSeconds < 20) rdp.Render(rdBuf);
        Check("a read that fails once while prefetching is not kept: the next track opens the file again and plays with no error",
            rdp.Index == 1 && rdp.Entries[1].Error == null && bReads2 == 2,
            $"(index {rdp.Index}, error \"{rdp.Entries[1].Error}\", opened b {bReads2} times)");

        // S1: a seek during a forward seek raises its target: the engine renders on to 9:05 once, with no restart from 0
        int raiseOpens = 0;
        RampEngine? raiseEng = null;
        var raise = new MusicPlayer(_ => { Interlocked.Increment(ref raiseOpens); return raiseEng = new RampEngine(); }) { SampleRate = 48000 };
        raise.Entries.Add(new MusicEntry { Path = "raise.ramp", Name = "raise.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        raise.Start(0);
        raise.Seek(540_000);
        raise.Seek(545_000);
        DrainSeek(raise);
        Check("a seek during a forward seek raises its target: one engine renders to 9:05, no restart",
            raiseOpens == 1 && raiseEng!.Frames == 545_000L * 48 && Math.Abs(raise.ElapsedMs - 545_000) < 1,
            $"(opened {raiseOpens} times, rendered {raiseEng?.Frames} frames, elapsed {raise.ElapsedMs:0} ms)");

        // S2: a list replaced by another stops the seek under way: its worker does not render on to the end
        RampEngine? cEng = null;
        var cOld = new MusicPlayer(_ => cEng = new RampEngine()) { SampleRate = 48000 };
        cOld.Entries.Add(new MusicEntry { Path = "old.ramp", Name = "old.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var cConsole = new MusicCore.MusicConsole();
        cConsole.Use(cOld);
        cOld.Start(0);
        cOld.Seek(590_000);
        Thread.Sleep(300);
        cConsole.Use(new MusicPlayer(MusicEngines.Open) { SampleRate = 48000 });
        long cAtReplace = cEng!.Frames;
        Thread.Sleep(300);
        long cLater = cEng.Frames;
        Check("a replaced list stops its seek under way: the worker renders no more after the replacement",
            cLater - cAtReplace < 8192 && cAtReplace < 28_320_000L,
            $"(frames at replacement {cAtReplace}, 300 ms later {cLater})");

        // S3: a file that will not open in the step's tries refuses its entry; no open is made under the caller's lock
        int stuckOpens = 0, stuckLocked = 0;
        var stuckGate = new object();
        var stuck = new MusicPlayer(path =>
        {
            if (path != "stuck.ramp") return new RampEngine();
            Interlocked.Increment(ref stuckOpens);
            if (Monitor.IsEntered(stuckGate)) Interlocked.Increment(ref stuckLocked);
            throw new IOException("The file is in use by another program.");
        }) { SampleRate = 48000 };
        stuck.Entries.Add(new MusicEntry { Path = "ok.ramp", Name = "ok.ramp", Track = 0, LengthMs = 300, FadeMs = 0 });
        stuck.Entries.Add(new MusicEntry { Path = "stuck.ramp", Name = "stuck.ramp", Track = 0, LengthMs = 300, FadeMs = 0 });
        stuck.Start(0);
        MusicPlayer.RunStepAsync(act => { lock (stuckGate) act(stuck); }, _ => 1, p => p.Start(1)).GetAwaiter().GetResult();
        Check("a file that will not open in a step's tries refuses its entry: four opens off the lock, none under it, then the entry is refused",
            stuckLocked == 0 && stuckOpens == 4 && stuck.Entries[1].Error != null && stuck.Index == 0,
            $"(opened {stuckOpens} times, under the lock {stuckLocked}, error \"{stuck.Entries[1].Error}\", index {stuck.Index})");

        SnapshotStress(nsf);
    }

    /// <summary>
    /// The views' snapshot (MusicPlayer.Snapshot, read by the desktop and Android views) against the emulation thread: whole files
    /// (plain lines) are switched on the rendering thread, each switch replacing the entry by its tracks, while another thread polls
    /// the snapshot for 2.5 s. Both sides take the host's lock as the host and the views do. A torn snapshot (an index outside the
    /// list, an empty title) or an exception on either thread fails the check.
    /// </summary>
    static void SnapshotStress(string nsf)
    {
        var p = new MusicPlayer(MusicEngines.Open) { SampleRate = 48000 };
        for (int i = 0; i < 3; i++) p.Entries.Add(new MusicEntry { Path = nsf, Name = "stress.nsf", Format = "NSF" }); // Track -1: a whole file
        p.Start(0);
        var gate = new object();
        var errors = new List<string>();
        int switches = 0, polls = 0, torn = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var renderDone = new System.Threading.ManualResetEventSlim(false);
        var render = new System.Threading.Thread(() =>
        {
            var buf = new float[960];
            try
            {
                // a fixed number of switches (not a time: the count does not depend on the machine), while the poller polls
                for (int i = 0; i < 200 && clock.ElapsedMilliseconds < 10_000; i++)
                {
                    lock (gate) { p.Next(); p.Render(buf); }
                    switches++;
                }
            }
            catch (Exception ex) { lock (errors) errors.Add("render: " + ex.GetType().Name + ": " + ex.Message); }
            finally { renderDone.Set(); }
        });
        var poll = new System.Threading.Thread(() =>
        {
            try
            {
                // at least 100 polls, then until the switches are done (or 5000 polls, or 10 s)
                while (clock.ElapsedMilliseconds < 10_000 && (polls < 100 || (!renderDone.IsSet && polls < 5000)))
                {
                    MusicSnapshot s;
                    lock (gate) s = p.Snapshot();
                    polls++;
                    if (s.Index < 0 || s.Index >= s.Count || s.Title.Length == 0) torn++;
                }
            }
            catch (Exception ex) { lock (errors) errors.Add("poll: " + ex.GetType().Name + ": " + ex.Message); }
        });
        render.Start(); poll.Start();
        render.Join(); poll.Join();
        Check("the views' snapshot under the lock: 200 switches against the polls, no exception, no torn row",
            errors.Count == 0 && torn == 0 && switches == 200 && polls >= 100,
            $"(switches {switches}, polls {polls}, torn {torn}{(errors.Count > 0 ? ", " + string.Join("; ", errors) : "")})");
    }
}
