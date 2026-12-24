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
        }) { SampleRate = 48000 };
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
    }
}
