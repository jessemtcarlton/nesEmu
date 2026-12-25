using NesCore.Music;

static partial class MusicTest
{
    /// <summary>A state in the 16-byte form (the entry's index, its track, the time in ms): the form the hosts wrote before the path form.</summary>
    static byte[] State16(int index, int track, int ms)
    {
        var b = new byte[16];
        "BRMU"u8.CopyTo(b);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(4), index);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(8), track);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(12), ms);
        return b;
    }

    /// <summary>A state load as the host makes it (<see cref="LoadLikeHost"/>): the message of its refusal, or "" when it loads.</summary>
    static string LoadRefusal(MusicCore.MusicConsole core, byte[] data, object gate)
    {
        try { LoadLikeHost(core, data, gate); return ""; }
        catch (InvalidDataException e) { return e.Message; }
    }

    /// <summary>A state load and a seek, a file that fails to open, and the refusal of a state for it.</summary>
    static void StateChecks()
    {
        // a file held by a finished forward seek needs no open: the state of that file (another entry of it) plays from the held engine
        int opens1 = 0;
        var s1 = new MusicPlayer(_ => { Interlocked.Increment(ref opens1); return new RampEngine(); }) { SampleRate = 48000 };
        s1.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        s1.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        s1.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var c1 = new MusicCore.MusicConsole();
        c1.Use(s1);
        s1.Start(0);
        s1.Seek(60_000);
        var w1 = System.Diagnostics.Stopwatch.StartNew();
        while (s1.SeekProgress < 1 && w1.Elapsed.TotalSeconds < 60) Thread.Sleep(5);
        Thread.Sleep(100); // the worker has finished (its engine is handed back on the next start)
        bool needsOpen = c1.StateFileToOpen(State16(2, 0, 1000)) != null;
        string err1 = LoadRefusal(c1, State16(2, 0, 1000), new object());
        DrainSeek(s1);
        Check("a state of a file held by a finished seek needs no open: one open, and the state plays at its time",
            !needsOpen && opens1 == 1 && err1.Length == 0 && s1.Index == 2 && Math.Abs(s1.ElapsedMs - 1000) < 1,
            $"(needs an open {needsOpen}, opened {opens1} times, error \"{err1}\", index {s1.Index}, elapsed {s1.ElapsedMs:0} ms)");

        // the same with the seek still running: the state's file opens off the lock (one more engine), and the state plays at its time
        int opens2 = 0;
        var s2 = new MusicPlayer(_ => { Interlocked.Increment(ref opens2); return new RampEngine(); }) { SampleRate = 48000 };
        s2.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        s2.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        s2.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var c2 = new MusicCore.MusicConsole();
        c2.Use(s2);
        s2.Start(0);
        s2.Seek(540_000);
        bool running2 = s2.SeekProgress < 1;
        string err2 = LoadRefusal(c2, State16(2, 0, 1000), new object());
        DrainSeek(s2);
        Check("a state of a file whose seek is still running: its file opens once more off the lock, and the state plays at its time",
            running2 && opens2 == 2 && err2.Length == 0 && s2.Index == 2 && Math.Abs(s2.ElapsedMs - 1000) < 1,
            $"(seek running {running2}, opened {opens2} times, error \"{err2}\", index {s2.Index}, elapsed {s2.ElapsedMs:0} ms)");

        // M2: a state whose file fails to open is refused with that file's reason, before the player is touched: the playing file keeps
        // its engine, its seek completes and it plays on
        int bTries = 0;
        var m2 = new MusicPlayer(path =>
        {
            if (path == "b.ramp")
            {
                if (Interlocked.Increment(ref bTries) == 1) throw new FileNotFoundException("Could not find b.ramp.", path);
                throw new InvalidDataException("b.ramp is not a RAMP file.");
            }
            return new RampEngine();
        }) { SampleRate = 48000 };
        m2.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        m2.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var c3 = new MusicCore.MusicConsole();
        c3.Use(m2);
        m2.Start(0);
        m2.Seek(540_000);
        bool running3 = m2.SeekProgress < 1;
        string err3 = LoadRefusal(c3, State16(1, 0, 2000), new object());
        bool stillOnA = m2.Index == 0 && m2.Engine != null && m2.Entries[0].Error == null;
        DrainSeek(m2);
        var buf3 = new float[4096 * 2];
        m2.Render(buf3);
        Check("a refused state names its file and reason; the playing file keeps its engine, its seek completes and it plays on",
            running3 && err3.Contains("b.ramp", StringComparison.Ordinal) && err3.Contains("cannot be", StringComparison.Ordinal)
            && err3.Contains("not a RAMP file", StringComparison.Ordinal) && stillOnA && bTries == 2
            && Math.Abs(m2.ElapsedMs - 540_000) < 200 && Peak(buf3) > 0.01f,
            $"(seek running {running3}, message \"{err3}\", still on a {stillOnA}, opened b {bTries} times, elapsed {m2.ElapsedMs:0} ms, peak {Peak(buf3):0.000})");

        // a start of another file whose open fails keeps the playing engine: the start goes on to the playing file, which is not opened again
        int aOpens5 = 0;
        var m3 = new MusicPlayer(path =>
        {
            if (path == "b.ramp") throw new InvalidDataException("b.ramp is damaged.");
            Interlocked.Increment(ref aOpens5);
            return new RampEngine();
        }) { SampleRate = 48000, Repeat = NesCore.Nsf.NsfRepeat.All }; // a refused last entry wraps to the playing file only when the list repeats
        m3.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        m3.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        m3.Start(0);
        m3.Start(1);
        Check("a start whose file fails to open keeps the playing engine: the start falls back to the playing file, opened once",
            m3.Index == 0 && m3.Engine != null && aOpens5 == 1 && m3.Entries[1].Error != null,
            $"(index {m3.Index}, engine {m3.Engine != null}, a opened {aOpens5} times, b error \"{m3.Entries[1].Error}\")");

        // S4: a step refuses the entry its file belongs to (not the step's target) when the file fails to open in its last try
        var s4 = new MusicPlayer(path => path == "stuck.ramp" ? throw new IOException("The file is in use by another program.") : new RampEngine()) { SampleRate = 48000 };
        s4.Entries.Add(new MusicEntry { Path = "ok.ramp", Name = "ok.ramp", Track = 0, LengthMs = 300, FadeMs = 0 });
        s4.Entries.Add(new MusicEntry { Path = "stuck.ramp", Name = "stuck.ramp", Track = 0, LengthMs = 300, FadeMs = 0 });
        s4.Start(0);
        var gate4 = new object();
        MusicPlayer.RunStepAsync(act => { lock (gate4) act(s4); }, _ => 0, p => p.Start(1)).GetAwaiter().GetResult();
        Check("a step refuses the entry its file belongs to: the target plays on, the other entry is refused",
            s4.Entries[1].Error != null && s4.Entries[0].Error == null && s4.Index == 0,
            $"(error of stuck \"{s4.Entries[1].Error}\", error of ok \"{s4.Entries[0].Error}\", index {s4.Index})");

        // M1: a state of a track the file no longer has (a.ramp held 5 tracks when the state was saved, 2 now) is refused with the file's name
        // and count, before the playing file is touched: b keeps its engine and its seek, completes it, and plays on
        int aOpens6 = 0;
        var m6 = new MusicPlayer(path => path == "a.ramp" ? new TracksEngine(Interlocked.Increment(ref aOpens6) == 1 ? 5 : 2) : new RampEngine()) { SampleRate = 48000 };
        m6.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = -1, LengthMs = 600_000, FadeMs = 0 });
        m6.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var c6 = new MusicCore.MusicConsole();
        c6.Use(m6);
        m6.Start(0); // a's five tracks take its place: b is the sixth entry
        m6.Start(5);
        m6.Seek(540_000);
        bool running6 = m6.SeekProgress < 1;
        string err6 = LoadRefusal(c6, State20(4, 4, 0, System.IO.Path.GetFullPath("a.ramp")), new object());
        bool keptB = m6.Index == 5 && m6.Engine != null && m6.Entries[5].Error == null;
        DrainSeek(m6);
        var buf6 = new float[4096 * 2];
        m6.Render(buf6);
        Check("a refused track-5 state names its file and count; the playing file keeps its engine, its seek completes and it plays on",
            running6 && err6.Contains("a.ramp has 2 tracks", StringComparison.Ordinal) && err6.Contains("asks for track 5", StringComparison.Ordinal)
            && keptB && aOpens6 == 2 && Math.Abs(m6.ElapsedMs - 540_000) < 200 && Peak(buf6) > 0.01f,
            $"(seek running {running6}, message \"{err6}\", kept b {keptB}, a opened {aOpens6} times, elapsed {m6.ElapsedMs:0} ms, peak {Peak(buf6):0.000})");

        // S3: a start that fails to open while a seek runs keeps the seek; so does a start deferred off the lock (the host opens the file)
        var m7 = new MusicPlayer(path => path == "b.ramp" ? throw new InvalidDataException("b.ramp is damaged.") : new RampEngine()) { SampleRate = 48000 };
        m7.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        m7.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        m7.Start(0);
        m7.Seek(540_000);
        bool running7 = m7.SeekProgress < 1;
        m7.StartEntry(1); // a state's start: no fall-through to the playing file (that is a restart, which drops the seek)
        DrainSeek(m7);
        Check("a start that fails to open while a seek runs keeps the seek: it completes on the playing file",
            running7 && m7.Index == 0 && m7.Engine != null && Math.Abs(m7.ElapsedMs - 540_000) < 200,
            $"(seek running {running7}, index {m7.Index}, engine {m7.Engine != null}, elapsed {m7.ElapsedMs:0} ms)");

        var m8 = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000 };
        m8.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        m8.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        m8.Start(0);
        m8.Seek(540_000);
        bool running8 = m8.SeekProgress < 1;
        m8.DeferOpens = true;
        m8.StartEntry(1);
        m8.DeferOpens = false;
        string need8 = m8.TakeDeferredPath() ?? "";
        DrainSeek(m8);
        Check("a start deferred off the lock while a seek runs keeps the seek: the deferred file is named, the seek completes",
            running8 && need8 == "b.ramp" && m8.Index == 0 && Math.Abs(m8.ElapsedMs - 540_000) < 200,
            $"(seek running {running8}, deferred \"{need8}\", index {m8.Index}, elapsed {m8.ElapsedMs:0} ms)");

        // S3: a state saved under one case of a file's path loads under another; the state is the 20-byte form with the key's CRC
        var m9 = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000 };
        m9.Entries.Add(new MusicEntry { Path = "Dir/Song.ramp", Name = "Song.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var c9 = new MusicCore.MusicConsole();
        c9.Use(m9);
        m9.Start(0);
        byte[] saved9 = c9.SaveState();
        var m10 = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000 };
        m10.Entries.Add(new MusicEntry { Path = "DIR/SONG.RAMP", Name = "SONG.RAMP", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var c10 = new MusicCore.MusicConsole();
        c10.Use(m10);
        string err10 = LoadRefusal(c10, saved9, new object());
        Check("a state saved under one case of a file's path loads under another, in the 20-byte form keyed by the file's CRC",
            saved9.Length == 20 && System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(saved9.AsSpan(16)) == NesCore.Cartridge.Crc32Of(System.Text.Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath("Dir/Song.ramp").ToUpperInvariant()))
            && err10.Length == 0 && m10.Index == 0,
            $"(length {saved9.Length}, message \"{err10}\", index {m10.Index})");

        // S2: a whole-file state for a track the file does not have is refused before the file expands: the playing file keeps its place, and the
        // list keeps its entries (the file is not expanded, nor is its first track started)
        var m11 = new MusicPlayer(path => path == "a.ramp" ? new TracksEngine(2) : new RampEngine()) { SampleRate = 48000 };
        m11.Entries.Add(new MusicEntry { Path = "a.ramp", Name = "a.ramp", Track = -1, LengthMs = 600_000, FadeMs = 0 });
        m11.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var c11 = new MusicCore.MusicConsole();
        c11.Use(m11);
        m11.Start(1);
        string err11 = LoadRefusal(c11, State20(0, 4, 0, System.IO.Path.GetFullPath("a.ramp")), new object());
        Check("a whole-file state for a track the file lacks is refused before the file expands; the playing file keeps its place",
            err11.Contains("a.ramp has 2 tracks", StringComparison.Ordinal) && m11.Index == 1 && m11.Entries.Count == 2 && m11.Entries[0].Track == -1
            && m11.Engine is RampEngine && m11.Entries[1].Error == null,
            $"(message \"{err11}\", index {m11.Index}, entries {m11.Entries.Count}, first track {m11.Entries[0].Track})");

        // M1: a state for a track whose start fails (a damaged track) is refused with its message: the playing file keeps its engine, its place and
        // its seek, and the list keeps its entries (nothing expands or moves before the track starts)
        foreach (bool withSeek in new[] { false, true })
        {
            var mm = new MusicPlayer(path => path == "bad.ramp" ? new StartFailEngine(5, 4) : new RampEngine()) { SampleRate = 48000 };
            mm.Entries.Add(new MusicEntry { Path = "bad.ramp", Name = "bad.ramp", Track = -1, LengthMs = 600_000, FadeMs = 0 });
            mm.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
            var cm = new MusicCore.MusicConsole();
            cm.Use(mm);
            mm.Start(1);
            if (withSeek) mm.Seek(540_000);
            bool seekRunning = !withSeek || mm.SeekProgress < 1;
            int entries = mm.Entries.Count;
            string msgM = LoadRefusal(cm, State20(0, 4, 0, System.IO.Path.GetFullPath("bad.ramp")), new object());
            bool keptBm = mm.Index == 1 && mm.Engine is RampEngine && mm.Entries[1].Error == null;
            DrainSeek(mm);
            var bufM = new float[4096 * 2];
            mm.Render(bufM);
            string label = withSeek ? "with a seek running" : "with no seek";
            Check($"a state for a track whose start fails is refused with its message, {label}: b keeps its engine, its place and its seek, and the list is unchanged",
                seekRunning && msgM.Contains("bad.ramp", StringComparison.Ordinal) && msgM.Contains("damaged", StringComparison.Ordinal) && keptBm
                && mm.Entries.Count == entries && (!withSeek || Math.Abs(mm.ElapsedMs - 540_000) < 200) && Peak(bufM) > 0.01f,
                $"(seek running {seekRunning}, message \"{msgM}\", kept b {keptBm}, entries {mm.Entries.Count} of {entries}, elapsed {mm.ElapsedMs:0} ms, peak {Peak(bufM):0.000})");
        }

        // the playing file's own damaged track: the state's track fails to start on the engine that plays; the start drops that engine, so its
        // file reopens at the position it was at (a seek job on a worker) and the track goes on; the refusal names the file
        // mode 0: no seek; 1: a seek running; 2: a seek finished but not taken (its result waits for the next Render, so the start meets a finished job)
        foreach (int mode in new[] { 0, 1, 2 })
        {
            bool withSeek = mode > 0;
            var pp = new MusicPlayer(path => path == "bad.ramp" ? new StartFailEngine(5, 4) : new RampEngine()) { SampleRate = 48000 };
            pp.Entries.Add(new MusicEntry { Path = "bad.ramp", Name = "bad.ramp", Track = -1, LengthMs = 600_000, FadeMs = 0 });
            pp.Entries.Add(new MusicEntry { Path = "b.ramp", Name = "b.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
            var cp = new MusicCore.MusicConsole();
            cp.Use(pp);
            pp.Start(0); // bad.ramp expands: its track 1 plays
            pp.Seek(30_000);
            DrainSeek(pp);
            if (withSeek) pp.Seek(540_000);
            if (mode == 2)
            {
                var wf = System.Diagnostics.Stopwatch.StartNew();
                while (pp.SeekProgress < 1 && wf.Elapsed.TotalSeconds < 60) Thread.Sleep(5);
                Thread.Sleep(100); // the worker has finished; nothing has taken its result yet
            }
            bool seekRunning = !withSeek || pp.SeekPending;
            double at = pp.ElapsedMs;
            int count = pp.Entries.Count;
            string msgP = LoadRefusal(cp, State20(0, 4, 0, System.IO.Path.GetFullPath("bad.ramp")), new object());
            DrainSeek(pp);
            var bufP = new float[4096 * 2];
            pp.Render(bufP);
            string labelP = mode switch { 0 => "with no seek", 1 => "with a seek running", _ => "with a finished seek not yet taken" };
            Check($"a state for a damaged track of the file that plays is refused with the file's name, {labelP}: the track goes on at its place",
                seekRunning && msgP.Contains("bad.ramp", StringComparison.Ordinal) && msgP.Contains("damaged", StringComparison.Ordinal)
                && pp.Index == 0 && pp.Engine != null && pp.Entries.Count == count && Math.Abs(pp.ElapsedMs - at) < 200 && Peak(bufP) > 0.01f,
                $"(seek running {seekRunning}, message \"{msgP}\", index {pp.Index}, engine {pp.Engine != null}, entries {pp.Entries.Count} of {count}, elapsed {pp.ElapsedMs:0} ms of {at:0}, peak {Peak(bufP):0.000})");
        }

        // S2: a list that ran out (Stopped, its last entry still the playing one) is refused a damaged track of its file: the refusal does not
        // restart the last track. A one-entry list refused by its own start (StartEntry, what a state's start calls for the entry it plays)...
        {
            var ps = new MusicPlayer(_ => new RestartFailEngine(1, 0)) { SampleRate = 48000 };
            ps.Entries.Add(new MusicEntry { Path = "once.ramp", Name = "once.ramp", Track = 0, LengthMs = 1000, FadeMs = 0 });
            ps.Start(0);
            var bufS = new float[4096 * 2];
            for (int i = 0; i < 200 && !ps.Stopped; i++) ps.Render(bufS);
            bool ranOutS = ps.Stopped;
            bool refusedS = !ps.StartEntry(0);
            Check("a one-entry list that ran out stays stopped when its damaged track is started again: no seek is planned",
                ranOutS && refusedS && ps.Stopped && !ps.SeekPending && ps.Index == 0,
                $"(ran out {ranOutS}, refused {refusedS}, stopped {ps.Stopped}, seek pending {ps.SeekPending}, index {ps.Index})");
        }
        // ...and the state of a two-entry list (two tracks of one file, the first damaged on its second start) that ran out on its second track
        {
            var pl = new MusicPlayer(_ => new RestartFailEngine(2, 0)) { SampleRate = 48000 };
            pl.Entries.Add(new MusicEntry { Path = "two.ramp", Name = "two.ramp", Track = 0, LengthMs = 1000, FadeMs = 0 });
            pl.Entries.Add(new MusicEntry { Path = "two.ramp", Name = "two.ramp", Track = 1, LengthMs = 1000, FadeMs = 0 });
            var cl = new MusicCore.MusicConsole();
            cl.Use(pl);
            pl.Start(0);
            var bufL = new float[4096 * 2];
            for (int i = 0; i < 400 && !pl.Stopped; i++) pl.Render(bufL);
            bool ranOutL = pl.Stopped && pl.Index == 1;
            string msgL = LoadRefusal(cl, State20(0, 0, 500, System.IO.Path.GetFullPath("two.ramp")), new object());
            Check("a state of the damaged track of a list that ran out is refused and the list stays stopped on its last track",
                ranOutL && msgL.Contains("damaged", StringComparison.Ordinal) && pl.Stopped && !pl.SeekPending && pl.Index == 1,
                $"(ran out {ranOutL}, message \"{msgL}\", stopped {pl.Stopped}, seek pending {pl.SeekPending}, index {pl.Index})");
        }

        // with no playlist, a state of another file says so (not that its file is missing from a list)
        {
            var pn = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000 };
            pn.Entries.Add(new MusicEntry { Path = System.IO.Path.GetFullPath("D:/other/Song.ramp"), Name = "Song.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
            var cn = new MusicCore.MusicConsole();
            cn.Use(pn);
            pn.Start(0);
            string mn = LoadRefusal(cn, State20(0, 0, 0, System.IO.Path.GetFullPath("C:/x/Song.ramp")), new object());
            Check("a state of another file, with no playlist, says that it is of another file", mn == "The state is of another file.", $"(message \"{mn}\")");
        }

        // M4: with no list, a state is keyed by the file's full path: a same-named file in another folder is not its state (slots are named by their file)
        var mSong = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000 };
        mSong.Entries.Add(new MusicEntry { Path = "C:/x/Song.ramp", Name = "Song.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var cSong = new MusicCore.MusicConsole();
        cSong.Use(mSong);
        mSong.Start(0);
        byte[] songState = cSong.SaveState();
        var mOther = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000 };
        mOther.Entries.Add(new MusicEntry { Path = "D:/other/Song.ramp", Name = "Song.ramp", Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var cOther = new MusicCore.MusicConsole();
        cOther.Use(mOther);
        string errOther = LoadRefusal(cOther, songState, new object());
        Check("a state of C:\\x\\Song.ramp is refused for D:\\other\\Song.ramp (same name, no list): the key is the full path",
            errOther == "The state is of another file.", // with no playlist, the state names its file as another
            $"(message \"{errOther}\", index {mOther.Index})");

        // S1: a state of the round-6 form (the CRC of the full path, which a list-based key does not name) still loads
        byte[] roundSixState = State20(0, 0, 0, System.IO.Path.GetFullPath("C:/x/Song.ramp"));
        string errSix = LoadRefusal(ListConsole("C:/x/list.m3u", "C:/x/Song.ramp", out var sixPlayer), roundSixState, new object());
        Check("a state of the round-6 form (the CRC of the full path) loads in a list: it still finds its file",
            errSix.Length == 0 && sixPlayer.Index == 0, $"(message \"{errSix}\", index {sixPlayer.Index})");

        // S1: the key is the file's path under the list's folder: a moved list, or the same folder on a UNC share and on a drive, keeps its states;
        // a file outside the list's folder is keyed by its full path, so a same-named file elsewhere is not its state
        var sourceA = ListConsole("C:/one/list.m3u", "C:/one/music/Song.ramp", out _);
        byte[] movedState = sourceA.SaveState();
        string movedErr = LoadRefusal(ListConsole("C:/two/list.m3u", "C:/two/music/Song.ramp", out var movedPlayer), movedState, new object());
        Check("a moved list keeps its states: the key is the song's path under the list's folder",
            movedErr.Length == 0 && movedPlayer.Index == 0, $"(message \"{movedErr}\", index {movedPlayer.Index})");
        byte[] uncState = ListConsole(@"\\server\share\list.m3u", @"\\server\share\music\Song.ramp", out _).SaveState();
        string uncErr = LoadRefusal(ListConsole(@"Z:\list.m3u", @"Z:\music\Song.ramp", out var drivePlayer), uncState, new object());
        Check("a list on a UNC share keeps its states on the same folder under a drive letter",
            uncErr.Length == 0 && drivePlayer.Index == 0, $"(message \"{uncErr}\", index {drivePlayer.Index})");
        byte[] outsideState = ListConsole("C:/one/list.m3u", "D:/elsewhere/Song.ramp", out _).SaveState();
        string outsideErr = LoadRefusal(ListConsole("C:/one/list.m3u", "C:/one/Song.ramp", out _), outsideState, new object());
        Check("a file outside the list's folder is keyed by its full path: a same-named file in the list's folder is not its state",
            outsideErr.Contains("not in this playlist", StringComparison.Ordinal), $"(message \"{outsideErr}\")");
    }

    /// <summary>A console over a one-file list (its path, and the path of its song), the song started: its state is saved by SaveState.</summary>
    static MusicCore.MusicConsole ListConsole(string listPath, string songPath, out MusicPlayer player)
    {
        player = new MusicPlayer(_ => new RampEngine()) { SampleRate = 48000, ListPath = listPath };
        player.Entries.Add(new MusicEntry { Path = songPath, Name = System.IO.Path.GetFileName(songPath), Track = 0, LengthMs = 600_000, FadeMs = 0 });
        var c = new MusicCore.MusicConsole();
        c.Use(player);
        player.Start(0);
        return c;
    }

    /// <summary>A state in the 20-byte form (SaveState): the entry's index, its track, the time in ms, and the CRC of the file's key (its file
    /// name: the player has no list folder here).</summary>
    static byte[] State20(int index, int track, int ms, string fileName)
    {
        var b = new byte[20];
        State16(index, track, ms).AsSpan(0, 16).CopyTo(b);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(16), NesCore.Cartridge.Crc32Of(System.Text.Encoding.UTF8.GetBytes(fileName.ToUpperInvariant())));
        return b;
    }

    /// <summary>An engine whose track <paramref name="bad"/> fails to start (a damaged track): the other tracks play as RAMP tones.</summary>
    sealed class StartFailEngine(int tracks, int bad) : IMusicEngine
    {
        readonly RampEngine _ramp = new();
        public MusicTags Tags { get; } = new() { Format = "RAMP" };
        public int TrackCount => tracks;
        public int DefaultTrack => 0;
        public IReadOnlyList<int> PlayOrder { get; } = Enumerable.Range(0, tracks).ToArray();
        public MusicTrackInfo Track(int track) => new("Ramp", 600_000, 0);
        public void Start(int track, int sampleRate)
        {
            if (track == bad) throw new InvalidDataException("track " + (track + 1) + " is damaged.");
            _ramp.Start(track, sampleRate);
        }
        public void Render(Span<float> stereo) => _ramp.Render(stereo);
    }

    /// <summary>An engine whose track <paramref name="bad"/> plays once and then fails to start again (a track that a second start damages):
    /// the first start of every track is good.</summary>
    sealed class RestartFailEngine(int tracks, int bad) : IMusicEngine
    {
        readonly RampEngine _ramp = new();
        readonly HashSet<int> _started = [];
        public MusicTags Tags { get; } = new() { Format = "RAMP" };
        public int TrackCount => tracks;
        public int DefaultTrack => 0;
        public IReadOnlyList<int> PlayOrder { get; } = Enumerable.Range(0, tracks).ToArray();
        public MusicTrackInfo Track(int track) => new("Ramp", 600_000, 0);
        public void Start(int track, int sampleRate)
        {
            if (track == bad && !_started.Add(track)) throw new InvalidDataException("track " + (track + 1) + " is damaged.");
            _started.Add(track);
            _ramp.Start(track, sampleRate);
        }
        public void Render(Span<float> stereo) => _ramp.Render(stereo);
    }

    /// <summary>An engine of a file with a given number of tracks (the RAMP tone on each).</summary>
    sealed class TracksEngine(int tracks) : IMusicEngine
    {
        readonly RampEngine _ramp = new();
        public MusicTags Tags { get; } = new() { Format = "RAMP" };
        public int TrackCount => tracks;
        public int DefaultTrack => 0;
        public IReadOnlyList<int> PlayOrder { get; } = Enumerable.Range(0, tracks).ToArray();
        public MusicTrackInfo Track(int track) => new("Ramp", 600_000, 0);
        public void Start(int track, int sampleRate) => _ramp.Start(track, sampleRate);
        public void Render(Span<float> stereo) => _ramp.Render(stereo);
    }
}
