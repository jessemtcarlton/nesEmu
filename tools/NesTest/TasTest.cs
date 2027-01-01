using NesCore;
using NesCore.Tas;

// TAS tools (part of movietest): lag frames, movie v2 extensions, bk2/fm2 round trips, editor operations + undo, greenzone seek determinism.
static class TasTest
{
    static int _fail;
    static void Check(bool ok, string what) { Console.WriteLine((ok ? "PASS  " : "FAIL  ") + what); if (!ok) _fail++; }

    static Nes Fresh(string rom) { var n = new Nes(); n.LoadCartridge(Cartridge.Load(n, rom)); return n; }

    /// <summary>Hash of CPU RAM + frame buffer + lag counter.</summary>
    static ulong Hash(Nes nes)
    {
        ulong h = 14695981039346656037;
        foreach (var b in nes.Ram) h = (h ^ b) * 1099511628211;
        foreach (var px in nes.Ppu.FrameBuffer) h = (h ^ (uint)px) * 1099511628211;
        h = (h ^ (uint)nes.LagCount) * 1099511628211;
        return h;
    }

    /// <summary>Straight replay of the first <paramref name="n"/> frames of a movie from power on.</summary>
    static ulong Straight(string rom, Movie m, int n)
    {
        var nes = Fresh(rom);
        nes.InputConfig = m.InputConfig;
        nes.PowerOn();
        for (int i = 0; i < n; i++) { nes.ApplyInput(i < m.Frames.Count ? m.Frames[i] : default); nes.RunFrame(); }
        return Hash(nes);
    }

    public static int Run(string rom)
    {
        _fail = 0;
        // prefer a real game for lag frames (Super Mario Bros. lags while it initialises and between areas)
        const string Smb = "X:/Emulators/Roms/Nintendo - Nintendo Entertainment System (Headered)/Definitive/Super Mario Bros. (W).nes";
        string game = File.Exists(Smb) ? Smb : rom;
        Console.WriteLine("tas: using " + Path.GetFileName(game));

        // ---- 1. lag frames
        var nes = Fresh(game);
        int lagSeen = 0;
        for (int i = 0; i < 400; i++) { nes.ApplyInput(MovieTest.Script(i)); nes.RunFrame(); if (nes.LagFrame) lagSeen++; }
        Check(nes.LagCount == lagSeen, $"LagCount ({nes.LagCount}) = number of frames with LagFrame set ({lagSeen})");
        if (game == Smb) Check(lagSeen > 0 && lagSeen < 400, "Super Mario Bros. has some (not only) lag frames in 400 frames");
        var st = nes.SaveState(); int lc = nes.LagCount; bool lf = nes.LagFrame;
        for (int i = 0; i < 100; i++) nes.RunFrame();
        nes.ResetLagCount();
        nes.LoadState(st);
        Check(nes.LagCount == lc && nes.LagFrame == lf, "lag count / flag are part of save states");
        var raw = new MemoryStream(); nes.SaveStateRaw(raw); nes.LagCount += 5; nes.LoadStateRaw(raw.ToArray());
        Check(nes.LagCount == lc, "lag count restored by raw snapshots (rewind / greenzone)");
        nes.PowerOn();
        Check(nes.LagCount == 0, "power on resets the lag count");

        // movie session records lag per frame
        nes = Fresh(game);
        var ms = new MovieSession();
        var mv = ms.StartRecording(nes, true);
        int lagRec = 0;
        for (int i = 0; i < 300; i++) { nes.ApplyInput(ms.Process(MovieTest.Script(i))); nes.RunFrame(); ms.AfterFrame(nes); if (nes.LagFrame) lagRec++; }
        ms.Stop(nes);
        Check(mv.Lag.Count == 300 && mv.LagFrameCount == lagRec, $"movie session logs lag per frame ({lagRec} lag frames)");

        // ---- 2. .nesmov version 2 extensions
        mv.Markers[10] = "first"; mv.Markers[200] = "boss \u00e9";
        var branchMovie = new Movie(); branchMovie.Frames.AddRange(mv.Frames.Take(50)); branchMovie.Markers[3] = "b";
        mv.Branches.Add(new MovieBranch { Name = "alt", Frame = 42, Input = branchMovie, State = new byte[] { 1, 2, 3 } });
        var b2 = mv.ToBytes();
        var back = Movie.FromBytes(b2);
        Check(b2[4] == 2 && back.Frames.SequenceEqual(mv.Frames) && back.Lag.SequenceEqual(mv.Lag) && back.Markers.SequenceEqual(mv.Markers)
              && back.Branches.Count == 1 && back.Branches[0].Name == "alt" && back.Branches[0].Frame == 42 && back.Branches[0].Input.Frames.SequenceEqual(branchMovie.Frames)
              && back.Branches[0].Input.Markers[3] == "b" && back.Branches[0].State!.SequenceEqual(new byte[] { 1, 2, 3 }), $"v2 file round trip: markers, lag, branches ({b2.Length} bytes)");
        var plain = new Movie { Author = "x" }; plain.Frames.AddRange(mv.Frames);
        var b1 = plain.ToBytes();
        Check(b1[4] == 1 && Movie.FromBytes(b1).Frames.SequenceEqual(mv.Frames), "movie without extras is still written as version 1");

        // ---- 3. bk2 / fm2
        var src = new Movie { Author = "tas tester", Rerecords = 77, Description = "desc" };
        for (int i = 0; i < 500; i++) src.Frames.Add(MovieTest.Script(i, 5));
        src.Frames[0] = new PortInput { Flags = PortInput.FlagPower };
        var r = src.Frames[123]; r.Flags |= PortInput.FlagReset; src.Frames[123] = r;
        var warn = new List<string>();
        var bk = Movie.FromBk2(src.ToBk2("Test Game", "0123456789ABCDEF"), warn);
        Check(bk.Frames.SequenceEqual(src.Frames) && bk.Rerecords == 77 && bk.Author == "tas tester" && warn.Count == 0, "bk2 export/import round trip (2 pads, power/reset)");
        var fs = new Movie { InputConfig = new InputConfig { FourScore = true } };
        for (int i = 0; i < 100; i++) { var p = MovieTest.Script(i, 8); p.Pad3 = (byte)(i * 7); p.Pad4 = (byte)(i * 13); fs.Frames.Add(p); }
        var fsBk = Movie.FromBk2(fs.ToBk2());
        Check(fsBk.InputConfig.FourScore && fsBk.Frames.SequenceEqual(fs.Frames), "bk2 round trip with Four Score (4 pads)");
        Check(Movie.FromFm2(fs.ToFm2()).Frames.SequenceEqual(fs.Frames) && Movie.FromFm2(src.ToFm2()).Frames.SequenceEqual(src.Frames), "fm2 round trip (2 and 4 pads)");
        // a hand-written BizHawk log with another column order and an unknown column
        string log = "[Input]\nLogKey:#Power|Reset|#P1 A|P1 B|P1 Up|P1 Foo|\n|P.|A.U.|\n|.r|.B..|\n|..|...X|\n[/Input]\n";
        var zipMs = new MemoryStream();
        using (var z = new System.IO.Compression.ZipArchive(zipMs, System.IO.Compression.ZipArchiveMode.Create, true))
        {
            using (var w = new StreamWriter(z.CreateEntry("Input Log.txt").Open())) w.Write(log);
            using (var w = new StreamWriter(z.CreateEntry("Header.txt").Open())) w.Write("MovieVersion BizHawk v2.0\nPlatform NES\nrerecordCount 5\nAuthor someone\n");
        }
        warn.Clear();
        var hw = Movie.FromBk2(zipMs.ToArray(), warn);
        Check(hw.Length == 3 && hw.Frames[0].Has(PortInput.FlagPower) && hw.Frames[0].Pad1 == (Controller.A | Controller.Up) && hw.Frames[1].Has(PortInput.FlagReset)
              && hw.Frames[1].Pad1 == Controller.B && hw.Frames[2].Pad1 == 0 && warn.Count == 1 && hw.Rerecords == 5, "bk2 import follows the LogKey (column order, unknown buttons warned)");

        // ---- 4. editor operations + undo
        var em = new Movie();
        for (int i = 0; i < 20; i++) em.Frames.Add(new PortInput { Pad1 = (byte)i });
        var ed = new TasEditor(em);
        em.Markers[5] = "five"; em.Markers[15] = "fifteen";
        var orig = em.Frames.ToArray();
        ed.Insert(10, 3);
        Check(em.Length == 23 && em.Frames[10].Pad1 == 0 && em.Frames[13].Pad1 == 10 && em.Markers.ContainsKey(18) && em.Markers.ContainsKey(5), "insert 3 frames at 10 (markers after move)");
        ed.Delete(4, 2);
        Check(em.Length == 21 && em.Frames[4].Pad1 == 6 && !em.Markers.ContainsKey(5) && em.Markers.ContainsKey(16), "delete 2 frames at 4 (marker inside dropped, later moves up)");
        ed.Clone(0, 2);
        Check(em.Length == 23 && em.Frames[2].Pad1 == 0 && em.Frames[3].Pad1 == 1, "clone 2 frames");
        ed.SetButtons(1, 1, Controller.A | Controller.Start, true);
        Check((em.Frames[1].Pad2 & (Controller.A | Controller.Start)) == (Controller.A | Controller.Start), "set buttons on pad 2");
        string text = ed.Copy(0, 4);
        ed.Paste(20, text, false);
        Check(em.Length == 24 && em.Frames[21].Equals(em.Frames[1]), "copy / paste (overwrite, extends the log)");
        ed.Paste(0, "|..|.......A|UDLRSsBA|\n", true);
        Check(em.Frames[0].Pad1 == Controller.A && em.Frames[0].Pad2 == 0xFF && em.Length == 25, "paste insert of a bk2-style row");
        ed.BeginBatch("drag");
        for (int f = 2; f < 8; f++) ed.SetButtons(f, 0, Controller.Right, true);
        ed.EndBatch();
        int undos = 0;
        while (ed.Undo()) undos++;
        Check(undos == 7 && em.Frames.SequenceEqual(orig) && em.Markers.Count == 2 && em.Markers[5] == "five" && em.Markers[15] == "fifteen", $"undo all ({undos} steps, drag = 1 step) restores input and markers");
        int redos = 0; while (ed.Redo()) redos++;
        Check(redos == 7 && em.Length == 25 && (em.Frames[3].Pad1 & Controller.Right) != 0, "redo all");
        ed.Clear(0, 25);
        Check(em.Frames.All(f => f.Equals(default(PortInput))), "clear");

        // ---- 5. greenzone seek determinism
        var tm = new Movie();
        for (int i = 0; i < 700; i++) tm.Frames.Add(MovieTest.Script(i, 11));
        nes = Fresh(game);
        var tas = new TasEditor(tm);
        tas.Start(nes);
        tas.SeekTo(nes, 500);
        Check(tas.Frame == 500 && Hash(nes) == Straight(game, tm, 500), "seek forward to 500 == straight replay (RAM + frame buffer + lag count)");
        tas.SeekTo(nes, 200);
        Check(Hash(nes) == Straight(game, tm, 200), "seek back to 200 via greenzone == straight replay");
        tas.SeekTo(nes, 650);
        Check(Hash(nes) == Straight(game, tm, 650) && tas.ValidEnd == 650, "seek forward past the earlier end, lag known up to the cursor");
        tas.SetButtons(300, 0, Controller.Start, true);
        Check(tas.Seeking && !tas.Greenzone.Has(301) && tas.Greenzone.Has(300) && tas.ValidEnd == 300, "editing frame 300 invalidates the greenzone after it and re-syncs (seek pending)");
        while (!tas.SeekStep(nes, 5)) { }
        Check(tas.Frame == 650 && Hash(nes) == Straight(game, tm, 650), "auto-restore after the edit == straight replay of the edited movie");
        tas.Undo(); while (!tas.SeekStep(nes)) { }
        Check(Hash(nes) == Straight(game, tm, 650), "undo + re-sync == straight replay of the original");
        // tiny budget: forces thinning, seeks must still be exact
        tas.Greenzone.MemoryBudget = tas.Greenzone.MemoryUsed / 20; tas.Greenzone.DenseWindow = 30; tas.Greenzone.SparseInterval = 25;
        tas.Greenzone.Prune(tas.Frame);
        long used = tas.Greenzone.MemoryUsed;
        tas.SeekTo(nes, 333);
        Check(used <= tas.Greenzone.MemoryBudget && Hash(nes) == Straight(game, tm, 333), $"seek with a thinned greenzone ({tas.Greenzone.Count} states) == straight replay");
        tas.Greenzone.MemoryBudget = 512L << 20;
        tas.SeekTo(nes, 0);
        var f0 = Fresh(game); f0.PowerOn();
        Check(tas.Frame == 0 && nes.Ram.SequenceEqual(f0.Ram) && nes.Cpu.PC == f0.Cpu.PC && nes.CycleCount == f0.CycleCount, "seek to frame 0 = power-on state");

        // ---- 6. recording through the host interface + branches
        nes = Fresh(game);
        var rm = new Movie();
        for (int i = 0; i < 100; i++) rm.Frames.Add(MovieTest.Script(i, 2));
        tas = new TasEditor(rm);
        tas.Start(nes);
        tas.SeekTo(nes, 50);
        tas.Recording = true; tas.RecordPads = 1; // pad 1 only
        for (int i = 0; i < 80; i++)
        {
            var live = new PortInput { Pad1 = (byte)(0x80 | i), Pad2 = 0x55 };
            if (!tas.NextInput(nes, live, out var inp)) break;
            nes.ApplyInput(inp); nes.RunFrame(); tas.AfterFrame(nes);
        }
        tas.Recording = false;
        Check(rm.Length == 130 && rm.Frames[60].Pad1 == (0x80 | 10) && rm.Frames[60].Pad2 == MovieTest.Script(60, 2).Pad2 && rm.Frames[120].Pad2 == 0x55,
            "recording pad 1 over frames 50-99 keeps pad 2 from the log; past the end the live input is appended");
        Check(Hash(nes) == Straight(game, rm, 130), "recorded movie replays identically");
        Check(!tas.NextInput(nes, default, out _), "playback stops at the end of the log (pause at end)");
        tas.Undo(); // recording = one undo step
        Check(rm.Length == 100 && rm.Frames[60].Equals(MovieTest.Script(60, 2)), "recording undone in one step");
        while (!tas.SeekStep(nes)) { }
        tas.SeekTo(nes, 80);
        var br = tas.SaveBranch(nes, "b1");
        ulong at80 = Hash(nes);
        tas.SetButtons(40, 0, 0xFF, true);
        tas.SeekTo(nes, 90);
        tas.LoadBranch(nes, br);
        Check(tas.Frame == 80 && Hash(nes) == at80 && rm.Frames[40].Equals(MovieTest.Script(40, 2)), "load branch restores input and state at its frame");
        tas.SeekTo(nes, 95);
        Check(Hash(nes) == Straight(game, rm, 95), "continuing after a branch load == straight replay");
        var proj = Movie.FromBytes(tas.ToBytes());
        Check(proj.Branches.Count == 1 && proj.Branches[0].Frame == 80 && proj.Frames.SequenceEqual(rm.Frames), "project (.nesmov v2) keeps branches");

        // ---- 7. 100k-frame movie: editor ops stay fast
        var big = new Movie();
        for (int i = 0; i < 100_000; i++) big.Frames.Add(MovieTest.Script(i, 3));
        var bed = new TasEditor(big);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int i = 0; i < 20; i++) bed.SetButtons(50_000 + i, 0, Controller.A, true);
        bed.Insert(10, 5); bed.Delete(10, 5);
        double ms20 = sw.Elapsed.TotalMilliseconds;
        Check(ms20 < 2000, $"22 edits on a 100k-frame movie: {ms20:0} ms");
        var bigBytes = big.ToBytes();
        Check(Movie.FromBytes(bigBytes).Frames.SequenceEqual(big.Frames), $"100k-frame movie file round trip ({bigBytes.Length / 1024} KB)");

        Console.WriteLine(_fail == 0 ? "tas: all passed" : $"tas: {_fail} FAILED");
        return _fail;
    }
}
