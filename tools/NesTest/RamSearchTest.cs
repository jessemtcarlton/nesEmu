using NesCore;

/// <summary>RAM search / address list checks. Usage: ramsearchtest [smb-rom-path]  (the SMB part is skipped when the ROM is missing)</summary>
static class RamSearchTest
{
    static int _fail;
    static void Check(bool ok, string what)
    {
        if (!ok) { _fail++; Console.WriteLine("FAIL: " + what); }
    }

    const string DefaultSmb = @"X:\Emulators\Roms\Nintendo - Nintendo Entertainment System (Headered)\Super Mario Bros. 1.zip";

    public static int Run(string[] a)
    {
        Synthetic();
        Formats();
        WatchTests();
        Smb(a.Length > 1 ? a[1] : DefaultSmb);
        Console.WriteLine(_fail == 0 ? "ramsearchtest: all checks passed" : $"ramsearchtest: {_fail} FAILURES");
        return _fail == 0 ? 0 : 1;
    }

    static RamSearch Make(byte[] mem) => new(() => (byte[])mem.Clone(), new[] { (0, mem.Length, 0) });

    static bool Has(RamSearch s, int addr)
    {
        for (int k = 0; k < s.Count; k++) if (s.Address(k) == addr) return true;
        return false;
    }

    static void Synthetic()
    {
        var m = new byte[256];
        for (int i = 0; i < m.Length; i++) m[i] = (byte)i;
        var s = Make(m);
        var u8 = RamFormat.U8;

        Check(s.FirstScan(u8, ScanCompare.Unknown) == 256 && s.Active && s.ScanCount == 1, "unknown first scan keeps everything");
        s.Reset();
        Check(!s.Active && s.Count == 0, "reset");
        Check(s.FirstScan(u8, ScanCompare.Equal, 42) == 1 && s.Address(0) == 42, "exact first scan");
        s.Reset();
        Check(s.FirstScan(u8, ScanCompare.Between, 10, 19) == 10, "range first scan");
        s.Reset();
        Check(s.FirstScan(u8, ScanCompare.Greater, 250) == 5, "greater than first scan");
        s.Reset();
        Check(s.FirstScan(u8, ScanCompare.Less, 3) == 3, "less than first scan");

        // next-scan comparisons on a known mutation: bytes 0..9 are changed in specific ways
        void Fresh() { for (int i = 0; i < m.Length; i++) m[i] = (byte)(i < 100 ? 100 : 50); s.Reset(); s.FirstScan(u8, ScanCompare.Unknown); }
        Fresh();
        m[0] = 101; m[1] = 99; m[2] = 100; m[3] = 105; m[4] = 95; m[5] = 0; m[6] = 255;
        void Try(ScanCompare c, long v1, long v2, int[] expectInFirst7, string name, int expectTotal = -1)
        {
            // restore the state "after first scan" by undoing the previous next-scan
            int n = s.NextScan(c, v1, v2);
            foreach (int addr in Enumerable.Range(0, 7))
                Check(Has(s, addr) == expectInFirst7.Contains(addr), $"{name}: address {addr} {(expectInFirst7.Contains(addr) ? "should" : "should not")} remain");
            if (expectTotal >= 0) Check(n == expectTotal, $"{name}: count {n} != {expectTotal}");
            Check(s.Undo(), name + ": undo available");
            Check(s.Count == 256 && s.ScanCount == 1, name + ": undo restores candidates");
        }
        Try(ScanCompare.Increased, 0, 0, new[] { 0, 3, 6 }, "increased");            // 6 unchanged-from-100 ... 5 and 6: 0 / 255 vs 100
        Try(ScanCompare.Decreased, 0, 0, new[] { 1, 4, 5 }, "decreased");
        Try(ScanCompare.IncreasedBy, 5, 0, new[] { 3 }, "increased by 5");
        Try(ScanCompare.DecreasedBy, 5, 0, new[] { 4 }, "decreased by 5");
        Try(ScanCompare.Changed, 0, 0, new[] { 0, 1, 3, 4, 5, 6 }, "changed");
        Try(ScanCompare.Unchanged, 0, 0, new[] { 2 }, "unchanged");
        Try(ScanCompare.Equal, 101, 0, new[] { 0 }, "equal to value", 1);
        Try(ScanCompare.NotEqual, 100, 0, new[] { 0, 1, 3, 4, 5, 6 }, "not equal to value");
        Try(ScanCompare.Greater, 100, 0, new[] { 0, 3, 6 }, "greater than value");
        Try(ScanCompare.Less, 100, 0, new[] { 1, 4, 5 }, "less than value");
        Try(ScanCompare.GreaterOrEqual, 100, 0, new[] { 0, 2, 3, 6 }, "greater or equal");
        Try(ScanCompare.LessOrEqual, 100, 0, new[] { 1, 2, 4, 5 }, "less or equal");
        Try(ScanCompare.Between, 99, 101, new[] { 0, 1, 2 }, "between");
        Try(ScanCompare.EqualToFirst, 0, 0, new[] { 2 }, "equal to first");
        Try(ScanCompare.NotEqualToFirst, 0, 0, new[] { 0, 1, 3, 4, 5, 6 }, "not equal to first");

        // chained scans, compare to previous scan vs first scan, undo chain
        Fresh();
        m[10] = 101; s.NextScan(ScanCompare.Increased);
        Check(s.Count == 1 && s.Address(0) == 10 && s.Previous(0) == 101 && s.First(0) == 100, "chain step 1 (previous = value at last scan)");
        m[10] = 102; s.NextScan(ScanCompare.IncreasedBy, 1);
        Check(s.Count == 1 && s.Previous(0) == 102 && s.First(0) == 100, "chain step 2 (previous updates, first stays)");
        s.NextScan(ScanCompare.Unchanged);
        Check(s.Count == 1, "unchanged keeps it");
        m[10] = 100; s.NextScan(ScanCompare.EqualToFirst);
        Check(s.Count == 1, "back to first value");
        s.NextScan(ScanCompare.Changed);
        Check(s.Count == 0, "now unchanged so changed empties list");
        Check(s.Undo() && s.Count == 1, "undo after empty list");
        Check(s.Undo() == false, "single level undo");
        // undoing the first scan resets
        s.Reset(); s.FirstScan(u8, ScanCompare.Equal, 100);
        Check(s.Undo() && !s.Active && s.Count == 0, "undo of first scan resets search");
        bool threw = false;
        try { s.NextScan(ScanCompare.Changed); } catch (InvalidOperationException) { threw = true; }
        Check(threw, "next scan without first scan throws");
        threw = false;
        try { s.FirstScan(u8, ScanCompare.Changed); } catch (ArgumentException) { threw = true; }
        Check(threw, "first scan with a delta comparison throws");

        // 16-bit little / big endian, signed, alignment: every byte offset is a candidate, regions don't straddle
        var w = new byte[0x100];
        w[0x10] = 0x34; w[0x11] = 0x12;           // LE 0x1234 / BE 0x3412
        w[0x20] = 0xFE; w[0x21] = 0xFF;           // LE -2 / 65534
        var sw = Make(w);
        Check(sw.FirstScan(new RamFormat(2), ScanCompare.Equal, 0x1234) == 1 && sw.Address(0) == 0x10, "16-bit LE exact");
        sw.Reset();
        Check(sw.FirstScan(new RamFormat(2, BigEndian: true), ScanCompare.Equal, 0x3412) == 1 && sw.Address(0) == 0x10, "16-bit BE exact");
        sw.Reset();
        Check(sw.FirstScan(new RamFormat(2, Signed: true), ScanCompare.Equal, -2) == 1 && sw.Address(0) == 0x20, "16-bit signed exact");
        sw.Reset();
        Check(sw.FirstScan(new RamFormat(2), ScanCompare.Unknown) == 255, "16-bit unknown: 255 start addresses");
        w[0x10] = 0x35; sw.NextScan(ScanCompare.IncreasedBy, 1);
        Check(sw.Count == 1 && sw.Address(0) == 0x10, "16-bit increased by 1");
        // two regions: a 16-bit value never straddles the gap
        var two = new RamSearch(() => new byte[0x20], new[] { (0, 0x10, 0), (0x10, 0x10, 0x6000) });
        Check(two.FirstScan(new RamFormat(2), ScanCompare.Unknown) == 30, "2-byte candidates exclude region straddle (15+15)");
        two.Reset();
        two.FirstScan(RamFormat.U8, ScanCompare.Equal, 0);
        Check(two.Count == 32 && two.Address(0) == 0 && two.Address(16) == 0x6000 && two.Address(31) == 0x600F, "regions map to CPU addresses");
        Check(two.Count == 32, "32 candidates");
    }

    static void Formats()
    {
        var bcd = new RamFormat(1, Bcd: true);
        var m = new byte[] { 0x42, 0x1F, 0x09, 0x99 };
        Check(bcd.Decode(m, 0) == 42 && bcd.Decode(m, 1) == RamFormat.Invalid && bcd.Decode(m, 3) == 99, "BCD decode / invalid digit");
        var bcd3 = new RamFormat(3, Bcd: true);
        Check(bcd3.Decode(new byte[] { 0x56, 0x34, 0x12 }, 0) == 123456, "3-byte LE BCD (score)");
        Check(new RamFormat(3, BigEndian: true, Bcd: true).Decode(new byte[] { 0x12, 0x34, 0x56 }, 0) == 123456, "3-byte BE BCD");
        Check(bcd3.Encode(123456).SequenceEqual(new byte[] { 0x56, 0x34, 0x12 }), "BCD encode");
        Check(new RamFormat(4).Decode(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, 0) == 0xFFFFFFFFL, "32-bit unsigned");
        Check(new RamFormat(4, Signed: true).Decode(new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }, 0) == -1, "32-bit signed");
        Check(new RamFormat(1, Signed: true).Decode(new byte[] { 0x80 }, 0) == -128, "8-bit signed");
        foreach (var f in new[] { new RamFormat(1), new RamFormat(2, true), new RamFormat(2, false, true), new RamFormat(3, Bcd: true), new RamFormat(4, true, true) })
        {
            var (lo, hi) = f.Range;
            foreach (long v in new[] { lo, hi, (lo + hi) / 2 })
                Check(f.Decode(f.Encode(v), 0) == v, $"encode/decode round trip {f} {v}");
        }
        Check(RamFormat.U8.TryParse("$FF", false, out var p) && p == 255, "parse $FF");
        Check(RamFormat.U8.TryParse("ff", true, out p) && p == 255, "parse hex mode");
        Check(!RamFormat.U8.TryParse("256", false, out _) && !RamFormat.U8.TryParse("-1", false, out _) && !RamFormat.U8.TryParse("abc", false, out _), "parse rejects out of range / junk");
        Check(new RamFormat(1, Signed: true).TryParse("FF", true, out p) && p == -1, "signed hex literal is bit pattern");
        Check(new RamFormat(1, Signed: true).TryParse("-5", false, out p) && p == -5, "signed negative");
        Check(RamFormat.U8.Format(10, true) == "0A" && new RamFormat(2).Format(0x1234, true) == "1234" && new RamFormat(1, Signed: true).Format(-1, true) == "FF", "format hex");
        Check(RamFormat.U8.Format(RamFormat.Invalid, false) == "?", "format invalid");
    }

    static Nes Synth()
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.FromBytes(nes, CheatTest.SyntheticRom()));
        return nes;
    }

    static void WatchTests()
    {
        var nes = Synth();
        var w = nes.Watch;
        var e = w.Add(0x0075, RamFormat.U8, "lives");
        var e2 = w.Add(0x0100, new RamFormat(2, BigEndian: true), "big");
        var e3 = w.Add(0x0200, new RamFormat(3, Bcd: true), "score", hex: true);
        WatchList.Poke(nes, e, 9);
        WatchList.Poke(nes, e2, 0x1234);
        WatchList.Poke(nes, e3, 654321);
        Check(nes.Ram[0x75] == 9 && nes.Ram[0x100] == 0x12 && nes.Ram[0x101] == 0x34, "poke writes through bus");
        Check(nes.Ram[0x200] == 0x21 && nes.Ram[0x201] == 0x43 && nes.Ram[0x202] == 0x65, "BCD poke");
        Check(WatchList.Read(nes, e2) == 0x1234 && WatchList.Read(nes, e3) == 654321, "read back");
        nes.Ram[0x201] = 0xAB;
        Check(WatchList.Read(nes, e3) == RamFormat.Invalid, "invalid BCD reads as invalid");

        // freeze: re-applied every frame, also for multi-byte values, unfreeze stops
        w.SetFrozen(nes, e, true, 7); w.SetFrozen(nes, e2, true);
        nes.Ram[0x75] = 0; nes.Ram[0x101] = 0; nes.RunFrame();
        Check(nes.Ram[0x75] == 7 && nes.Ram[0x100] == 0x12 && nes.Ram[0x101] == 0x34, "freeze re-applies each frame");
        w.SetFrozen(nes, e, false);
        nes.Ram[0x75] = 3; nes.RunFrame();
        Check(nes.Ram[0x75] == 3, "unfreeze stops writing");
        // suspended (netplay) = no freeze
        nes.Cheats.Suspended = true; nes.Ram[0x100] = 0; nes.RunFrame();
        Check(nes.Ram[0x100] == 0, "suspended freezes do nothing");
        nes.Cheats.Suspended = false; nes.RunFrame();
        Check(nes.Ram[0x100] == 0x12, "freezes resume");
        Check(nes.Cheats.AnyActive, "freeze counts as active");

        // export as raw cheats
        w.SetFrozen(nes, e, true, 9);
        Check(w.ExportCheats(nes, e) == 1 && nes.Cheats.Items.Any(c => c.Code == "0075=09" && c.Description == "lives"), "export 1-byte freeze as 0075=09");
        Check(w.ExportCheats(nes, e2) == 2 && nes.Cheats.Items.Any(c => c.Code == "0100=12") && nes.Cheats.Items.Any(c => c.Code == "0101=34"), "export 2-byte value as two cheats");
        w.SetFrozen(nes, e, true, 8);
        w.ExportCheats(nes, e);
        Check(nes.Cheats.Items.Count(c => c.Address == 0x75) == 1 && nes.Cheats.Items.Any(c => c.Code == "0075=08"), "re-export replaces the existing cheat");
        Check(w.ExportCheats(nes, w.Add(0x8000, RamFormat.U8)) == 0, "ROM addresses cannot be exported");

        // JSON persistence
        string json = w.ToJson();
        var w2 = new WatchList();
        w2.LoadJson(json);
        Check(w2.Items.Count == w.Items.Count, "json count");
        for (int i = 0; i < w2.Items.Count; i++)
        {
            var x = w.Items[i]; var y = w2.Items[i];
            Check(x.Address == y.Address && x.Format == y.Format && x.Hex == y.Hex && x.Description == y.Description && x.Frozen == y.Frozen && x.FrozenValue == y.FrozenValue, "json entry " + i);
        }
        bool readable = w2.LoadJson("not json");
        Check(w2.Items.Count == 0 && !readable, "bad json yields empty list (reported as unreadable)");
        // a damaged per-game list file is kept as .bad before the list is cleared (the next edit rewrites the file)
        string tmp = Path.Combine(Path.GetTempPath(), $"nestest-watch-{Environment.ProcessId}.ramwatch.json");
        try
        {
            File.WriteAllText(tmp, "{ damaged");
            var w3 = new WatchList();
            string? msg = NesCore.Sync.GameListFile.Load(tmp, w3.LoadJson, w3.Items.Clear, "RAM watch list");
            Check(msg != null && File.Exists(tmp + ".bad") && File.ReadAllText(tmp + ".bad") == "{ damaged", "damaged list file kept as .bad: " + msg);
            File.WriteAllText(tmp, json);
            Check(NesCore.Sync.GameListFile.Load(tmp, w3.LoadJson, w3.Items.Clear, "RAM watch list") == null && w3.Items.Count == w.Items.Count, "good list file loads without a message");
            Check(NesCore.Sync.GameListFile.Save(tmp, Path.GetTempPath(), true, () => "", "RAM watch list") == null && !File.Exists(tmp), "empty list deletes the file");
        }
        finally { File.Delete(tmp); File.Delete(tmp + ".bad"); }

        // save states are independent of the watch list
        var s1 = nes.SaveState();
        w.Items.Clear(); w.Changed();
        nes.LoadState(s1);
        Check(!w.HasFrozen, "loading a state does not touch the address list");
    }


    static void Smb(string path)
    {
        if (!File.Exists(path)) { Console.WriteLine("ramsearchtest: SMB ROM not found, skipping game test (" + path + ")"); return; }
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, path));
        void Frames(int n, byte buttons) { for (int i = 0; i < n; i++) { nes.Pads[0].Buttons = buttons; nes.RunFrame(); } }

        Frames(120, 0);                 // title screen
        Frames(4, Controller.Start);
        Frames(260, 0);                 // intro screen -> world 1-1 (lives = 2 after the game started)
        var s = RamSearch.ForNes(nes, includePrgRam: true);
        int n1 = s.FirstScan(RamFormat.U8, ScanCompare.Equal, 2);
        Console.WriteLine($"ramsearchtest: SMB first scan (lives == 2): {n1} candidates");
        Check(Has(s, 0x075A), "lives address $075A is among the candidates for value 2");

        // run right into the first goomba until a life is lost
        int died = -1;
        for (int f = 0; f < 1500 && died < 0; f++)
        {
            Frames(1, Controller.Right);
            if (nes.Ram[0x075A] == 1) died = f;
        }
        Check(died >= 0, "Mario lost a life while holding right");
        Frames(1, 0);
        int n2 = s.NextScan(ScanCompare.Equal, 1);
        Console.WriteLine($"ramsearchtest: SMB next scan (lives == 1 after dying at +{died}f): {n2} candidates");
        Check(Has(s, 0x075A), "$075A survives the 'lives == 1' scan");
        // additional narrowing: lives doesn't change during a few quiet frames
        Frames(30, 0);
        int n3 = s.NextScan(ScanCompare.Unchanged);
        Check(n3 > 0 && Has(s, 0x075A) && n3 <= n2, "unchanged scan keeps lives");
        Console.WriteLine($"ramsearchtest: SMB after unchanged: {n3} candidates: " + string.Join(" ", Enumerable.Range(0, Math.Min(n3, 12)).Select(k => "$" + s.Address(k).ToString("X4"))));
        Check(n3 <= 40, "scan narrowed to a small list (<=40)");

        // add the best candidate to the address list; poke + freeze
        var e = nes.Watch.Add(0x075A, RamFormat.U8, "lives");
        WatchList.Poke(nes, e, 5);
        Check(nes.Ram[0x075A] == 5 && WatchList.Read(nes, e) == 5, "poke sets lives to 5");
        Frames(10, 0);
        Check(nes.Ram[0x075A] == 5, "poked value persists while unfrozen and idle");

        nes.Watch.SetFrozen(nes, e, true, 3);
        // let Mario die again (hold right); lives must never stay below 3 at frame boundaries following a rewrite
        int deaths = 0, lowFrames = 0;
        int prevState = nes.Ram[0x000E];
        for (int f = 0; f < 1800; f++)
        {
            Frames(1, Controller.Right);
            int st = nes.Ram[0x000E];
            if (st == 0x0B && prevState != 0x0B) deaths++;
            prevState = st;
            if (nes.Ram[0x075A] < 3) lowFrames++;
        }
        Console.WriteLine($"ramsearchtest: SMB frozen lives: deaths={deaths}, final lives={nes.Ram[0x075A]}, frames below 3={lowFrames}");
        Check(deaths >= 1, "Mario died at least once while lives were frozen (so the freeze was actually exercised)");
        Check(nes.Ram[0x075A] >= 3 && nes.Ram[0x075A] <= 3, "lives stayed at the frozen value");
        Check(lowFrames <= 3 * Math.Max(1, deaths), "only transient dips right after a death (<=3 frames each)");

        // without the freeze lives would be lost
        nes.Watch.SetFrozen(nes, e, false);
        WatchList.Poke(nes, e, 1);
        int lives = 1;
        for (int f = 0; f < 1200 && nes.Ram[0x075A] == lives; f++) Frames(1, Controller.Right);
        Check(nes.Ram[0x075A] != 1, "after unfreezing, lives change normally (death with 1 life -> game over / wrap)");
    }
}
