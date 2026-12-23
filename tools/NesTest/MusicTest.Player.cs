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

        // a seek is applied a slice a call: the output is silent until the engine has caught up (SeekSliceMs of audio a call)
        var s = new MusicPlayer(MusicEngines.Open) { SampleRate = 48000 };
        s.Entries.Add(new MusicEntry { Path = nsf, Name = "player.nsf", Format = "NSF", Track = 0, LengthMs = 10_000 });
        s.Start(0);
        s.Seek(5000);
        Check("a seek reports its target at once", s.SeekPending && Math.Abs(s.ElapsedMs - 5000) < 1);
        var sbuf = new float[48000 * 2];
        int calls = 0;
        float silentPeak = 0;
        while (s.SeekPending && calls < 400)
        {
            s.Render(sbuf);
            calls++;
            if (s.SeekPending) silentPeak = Math.Max(silentPeak, Peak(sbuf));
        }
        Check("a 5 s seek takes 100 calls of 50 ms each, silent until it is done", calls == 100 && silentPeak == 0 && Peak(sbuf) > 0.01f, $"(calls {calls}, silent peak {silentPeak:0.000})");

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
        var pollsDone = new System.Threading.ManualResetEventSlim(false);
        var render = new System.Threading.Thread(() =>
        {
            var buf = new float[960];
            try
            {
                // switches for as long as the poller polls (a fixed count of polls, not a time: the count does not depend on the machine)
                while (!pollsDone.IsSet && clock.ElapsedMilliseconds < 10_000)
                {
                    lock (gate) { p.Next(); p.Render(buf); }
                    switches++;
                }
            }
            catch (Exception ex) { lock (errors) errors.Add("render: " + ex.GetType().Name + ": " + ex.Message); }
        });
        var poll = new System.Threading.Thread(() =>
        {
            try
            {
                while (polls < 500 && clock.ElapsedMilliseconds < 10_000)
                {
                    MusicSnapshot s;
                    lock (gate) s = p.Snapshot();
                    polls++;
                    if (s.Index < 0 || s.Index >= s.Count || s.Title.Length == 0) torn++;
                }
            }
            catch (Exception ex) { lock (errors) errors.Add("poll: " + ex.GetType().Name + ": " + ex.Message); }
            finally { pollsDone.Set(); }
        });
        render.Start(); poll.Start();
        render.Join(); poll.Join();
        Check("the views' snapshot under the lock: 500 polls against the switches, no exception, no torn row",
            errors.Count == 0 && torn == 0 && switches > 50 && polls >= 100,
            $"(switches {switches}, polls {polls}, torn {torn}{(errors.Count > 0 ? ", " + string.Join("; ", errors) : "")})");
    }
}
