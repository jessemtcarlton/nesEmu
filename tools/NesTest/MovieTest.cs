using NesCore;

static class MovieTest
{
    static uint FbHash(Nes nes)
    {
        uint h = 2166136261;
        foreach (var px in nes.Ppu.FrameBuffer) h = (h ^ px) * 16777619;
        return h;
    }

    public static PortInput Script(int k, int seed = 1)
    {
        uint x = (uint)(k / 3 + seed * 977) * 2654435761u;
        var p = new PortInput { Pad1 = (byte)((x >> 13) & (x >> 5) & 0xFF), Pad2 = (byte)((x >> 7) & (x >> 17) & 0xFF) };
        if ((k & 63) == 5) p.Pad1 |= Controller.Start;
        return p;
    }

    static Nes Fresh(string rom)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        return nes;
    }

    static uint Step(Nes nes, MovieSession ms, PortInput live)
    {
        nes.ApplyInput(ms.Process(live));
        nes.RunFrame();
        return FbHash(nes);
    }

    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    // movietest [rom]
    /// <summary>A Super NES movie keeps the core's options (IMovieOptionsCore: the pad latch, the Super FX timing) in its
    /// "options" block, and one without the block plays with the pad latch of the builds before it.</summary>
    static void SnesOptionChecks()
    {
        var s = new SnesCore.Snes();
        s.Apu.DiscardOutput = true;
        s.Load(SnesTest.TimingRom(SnesTest.PadEchoProgram));
        var session = new MovieSession();
        var m = session.StartRecording(s, true);
        for (int i = 0; i < 40; i++) s.RunFrame();
        session.Stop(s);
        var back = Movie.FromBytes(m.ToBytes());
        Check(back.Options is [1, 0xFF], $"a Super NES movie records its options (pad latch 1, no Super FX: {Convert.ToHexString(back.Options ?? [])})");
        back.Options = null;
        var old = Movie.FromBytes(back.ToBytes());
        Check(old.Options == null, "a movie without the options block reads back without it (an earlier build's)");
        int PressOnce()
        {
            s.SetButtons(0, 0);
            for (int i = 0; i < 30; i++) s.RunFrame();
            s.SetButtons(0, 0x0001); // B, for one frame
            s.RunFrame();
            return s.PeekBus(0x7E0010);
        }
        session.StartPlayback(s, old);
        int during = PressOnce();
        session.Stop(s);
        int after = PressOnce();
        Check((during & 0x80) == 0 && (after & 0x80) != 0,
            $"it plays with the earlier latch (a button a frame later), and the core's own comes back after it ($4219 {during:X2}, then {after:X2})");
    }

    public static int Run(string[] a)
    {
        string rom = a.Length > 1 ? a[1] : "testroms/other/nestest.nes";
        const int N = 300;

        // 1. record from power on, play back on a fresh instance
        var nes = Fresh(rom);
        for (int i = 0; i < 50; i++) nes.RunFrame(); // dirty state: recording from power-on must reset it
        var ms = new MovieSession();
        var mv = ms.StartRecording(nes, true, "tester", "unit test");
        var rec = new uint[N];
        for (int i = 0; i < N; i++) rec[i] = Step(nes, ms, Script(i));
        ms.Stop(nes);
        var endState = nes.SaveState();
        Check(mv.Length == N && ms.Frame == N, "recorded " + N + " frames");
        var bytes = mv.ToBytes();
        var mv2 = Movie.FromBytes(bytes);
        Check(mv2.Length == N && mv2.Author == "tester" && mv2.Id == mv.Id && mv2.RomCrc == mv.RomCrc && mv2.Frames.SequenceEqual(mv.Frames), $"file round trip ({bytes.Length} bytes)");
        var n2 = Fresh(rom);
        var ps = new MovieSession(); string? fin = null; ps.Finished += s => fin = s;
        ps.StartPlayback(n2, mv2);
        bool same = true;
        for (int i = 0; i < N; i++) if (Step(n2, ps, default) != rec[i]) { same = false; Console.WriteLine("  mismatch at frame " + i); break; }
        Check(same, "playback frame hashes identical");
        Check(n2.SaveState().AsSpan().SequenceEqual(endState), "playback final state identical");
        Step(n2, ps, default);
        Check(fin != null && ps.Mode == MovieMode.Idle, "finished event at end (" + fin + ")");

        // 2. rerecord: record, save a state (+marker) at frame 100, run to 200, load the state, record different input
        nes = Fresh(rom); ms = new MovieSession();
        mv = ms.StartRecording(nes, true);
        byte[]? st = null, marker = null;
        for (int i = 0; i < 200; i++)
        {
            if (i == 100) { st = nes.SaveState(); marker = ms.Marker(); }
            Step(nes, ms, Script(i));
        }
        Check(ms.ValidateLoad(marker) == null, "marker valid while recording");
        nes.LoadState(st!); ms.CommitLoad(marker);
        Check(ms.Frame == 100 && mv.Length == 100 && mv.Rerecords == 1 && ms.Mode == MovieMode.Recording, "load state truncates movie to frame 100, rerecords=1");
        var rec2 = new uint[100];
        for (int i = 0; i < 100; i++) rec2[i] = Step(nes, ms, Script(1000 + i, 7));
        ms.Stop(nes);
        Check(mv.Length == 200, "continued recording to 200 frames");
        n2 = Fresh(rom); ps = new MovieSession(); ps.StartPlayback(n2, Movie.FromBytes(mv.ToBytes()));
        same = true;
        for (int i = 0; i < 200; i++) { var h = Step(n2, ps, default); if (i >= 100 && h != rec2[i - 100]) { same = false; break; } }
        Check(same, "rerecorded movie plays back identically");
        var other = new MovieSession(); other.StartRecording(Fresh(rom), true);
        Check(other.ValidateLoad(marker) != null && other.ValidateLoad(null) != null, "state from another movie / without marker is refused during a movie");
        n2 = Fresh(rom); ps = new MovieSession();
        var m3 = Movie.FromBytes(mv.ToBytes());
        ps.StartPlayback(n2, m3, readOnly: false);
        byte[]? st2 = null, mk2 = null;
        for (int i = 0; i < 150; i++) { if (i == 60) { st2 = n2.SaveState(); mk2 = ps.Marker(); } Step(n2, ps, default); }
        n2.LoadState(st2!); ps.CommitLoad(mk2);
        Check(ps.Mode == MovieMode.Recording && m3.Length == 60 && m3.Rerecords == mv.Rerecords + 1, "read+write playback turns into recording on load");
        n2 = Fresh(rom); ps = new MovieSession(); m3 = Movie.FromBytes(mv.ToBytes());
        ps.StartPlayback(n2, m3, readOnly: true);
        for (int i = 0; i < 150; i++) { if (i == 60) { st2 = n2.SaveState(); mk2 = ps.Marker(); } Step(n2, ps, default); }
        n2.LoadState(st2!); ps.CommitLoad(mk2);
        Check(ps.Mode == MovieMode.Playing && m3.Length == 200 && ps.Frame == 60, "read-only playback seeks, movie untouched");
        var h60 = Step(n2, ps, default);
        var n3 = Fresh(rom); var p3 = new MovieSession(); p3.StartPlayback(n3, m3);
        uint r60 = 0; for (int i = 0; i <= 60; i++) r60 = Step(n3, p3, default);
        Check(h60 == r60, "frame after seek matches straight playback");

        // 3. CRC mismatch
        var bad = Movie.FromBytes(mv.ToBytes()); bad.RomCrc ^= 1;
        try { new MovieSession().StartPlayback(Fresh(rom), bad); Check(false, "wrong ROM rejected"); } catch (InvalidDataException) { Check(true, "wrong ROM rejected"); }

        // 4. movie from embedded state
        nes = Fresh(rom);
        for (int i = 0; i < 150; i++) { nes.ApplyInput(Script(i, 3)); nes.RunFrame(); }
        ms = new MovieSession();
        mv = ms.StartRecording(nes, false);
        var rec3 = new uint[120];
        for (int i = 0; i < 120; i++) rec3[i] = Step(nes, ms, Script(i, 9));
        ms.Stop(nes);
        mv2 = Movie.FromBytes(mv.ToBytes());
        n2 = Fresh(rom); ps = new MovieSession(); ps.StartPlayback(n2, mv2);
        same = true;
        for (int i = 0; i < 120; i++) if (Step(n2, ps, default) != rec3[i]) { same = false; break; }
        Check(mv2.StartState != null && same, "movie from embedded state plays back identically on a fresh instance");

        // 5. reset through the input stream
        nes = Fresh(rom); ms = new MovieSession(); mv = ms.StartRecording(nes, true);
        var rec4 = new uint[120];
        for (int i = 0; i < 120; i++) { if (i == 70) ms.QueueReset(false); rec4[i] = Step(nes, ms, Script(i, 4)); }
        ms.Stop(nes);
        n2 = Fresh(rom); ps = new MovieSession(); ps.StartPlayback(n2, Movie.FromBytes(mv.ToBytes()));
        same = true;
        for (int i = 0; i < 120; i++) if (Step(n2, ps, default) != rec4[i]) { same = false; break; }
        Check(same && mv.Frames[70].Has(PortInput.FlagReset), "soft reset recorded and replayed");

        // 6. fm2
        var sb = new System.Text.StringBuilder();
        sb.Append("version 3\nemuVersion 22020\nrerecordCount 12\npalFlag 0\nromFilename test\nfourscore 0\nport0 1\nport1 1\nport2 0\ncomment author Someone\n");
        sb.Append("|2|........|........||\n");
        for (int i = 0; i < 40; i++) sb.Append(i == 10 ? "|1|R.D.T.BA|.L.U.S..||\n" : "|0|........|........||\n");
        sb.Append("|0|.......A|........||\n");
        var warn = new List<string>();
        var fm = Movie.FromFm2(sb.ToString(), warn);
        Check(fm.Length == 42 && fm.Rerecords == 12 && fm.Author == "Someone" && fm.Frames[0].Has(PortInput.FlagPower) && fm.Frames[11].Has(PortInput.FlagReset)
            && fm.Frames[11].Pad1 == (Controller.Right | Controller.Down | Controller.Start | Controller.B | Controller.A)
            && fm.Frames[11].Pad2 == (Controller.Left | Controller.Up | Controller.Select) && fm.Frames[41].Pad1 == Controller.A, "fm2 import (42 frames, buttons, reset/power)");
        var fm2b = Movie.FromFm2(fm.ToFm2());
        Check(fm2b.Frames.SequenceEqual(fm.Frames), "fm2 export/import round trip");
        n2 = Fresh(rom); ps = new MovieSession(); ps.StartPlayback(n2, fm);
        for (int i = 0; i < 42; i++) Step(n2, ps, default);
        Check(ps.Frame == 42, "fm2 movie plays on the emulator");

        _fail += TasTest.Run(rom);

        _fail += CoreTest.BiosSuite("movies"); // the BIOS a power-on movie was recorded with (GBA)
        SnesOptionChecks();
        Console.WriteLine(_fail == 0 ? "movietest: all passed" : $"movietest: {_fail} FAILED");
        return _fail == 0 ? 0 : 1;
    }
}
