using System.Diagnostics;
using System.IO.Compression;
using GwCore;

// gwtest [--part cpu|games|state] [--roms dir] [--shots dir] [--frames n]
//   The Game & Watch core: instruction checks on tiny fake ROMs (expectations from Sharp's SM510 and SM500 / SM-5A data book
//   tables), a sweep of the set (read in place from the zips; per game: segments ever lit, picture changes, sound, a PNG of the
//   last frame), determinism, save state and raw state round trips and a rewind-style replay.
static class GwTest
{
    const string DefaultSet = @"X:\Emulators\Roms\Nintendo - Game & Watch";

    public static int Run(string[] a)
    {
        string? part = null, roms = null, shots = null;
        int frames = 3000;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part": part = a[++i]; break;
                case "--roms": roms = a[++i]; break;
                case "--shots": shots = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
            }
        }
        roms ??= Environment.GetEnvironmentVariable("NES_ROMSETS") is { } r ? Path.Combine(r, "Nintendo - Game & Watch") : DefaultSet;
        int fails = 0;
        if (part is null or "cpu") fails += CpuChecks();
        if (part is null or "state") fails += StateChecks(roms);
        if (part is null or "games") fails += Sweep(roms, shots, frames);
        Console.WriteLine(fails == 0 ? "gwtest: all passed" : $"gwtest: {fails} failure(s)");
        return fails == 0 ? 0 : 1;
    }

    /// <summary>The program ROM in a zip (the first entry of a dump size) or a plain file, read in memory.</summary>
    public static byte[] ReadRom(string path)
    {
        if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return File.ReadAllBytes(path);
        using var zip = ZipFile.OpenRead(path);
        foreach (var e in zip.Entries)
        {
            if (e.Length is not (Gw.Sm5aRomSize or Gw.Sm510RomSize)) continue;
            using var s = e.Open();
            var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }
        throw new InvalidDataException("no Game & Watch ROM in " + path);
    }

    /// <summary>The sweep's input: nothing for 2 seconds, Game A, then Left / Right taps and Up / Down now and then, Time at the
    /// end of each minute.</summary>
    public static uint ScriptedInput(int f)
    {
        int b = 0;
        if (f is >= 128 and < 136) b |= GwInputLayout.GameA;
        if (f >= 200)
        {
            int t = f % 64;
            if (t < 6) b |= (f / 64 % 2 == 0) ? GwInputLayout.Left : GwInputLayout.Right;
            if (f % 256 is >= 32 and < 38) b |= (f / 256 % 2 == 0) ? GwInputLayout.Up : GwInputLayout.Down;
            if (f % 512 is >= 40 and < 44) b |= GwInputLayout.Action;
        }
        return (uint)b;
    }

    // ---------------------------------------------------------------- instruction checks

    /// <summary>A fake program ROM: code placed along the polynomial step order of one page.</summary>
    sealed class Asm(int size)
    {
        public readonly byte[] Rom = new byte[size];
        int _page, _pl;

        /// <summary>Continue at <paramref name="page"/> (Pu * 16 + PM, or CA * 16 + PU), step <paramref name="pl"/>.</summary>
        public Asm At(int page, int pl = 0) { _page = page; _pl = pl; return this; }

        public Asm B(params int[] bytes)
        {
            foreach (int v in bytes)
            {
                Rom[(_page * 64) + _pl] = (byte)v;
                _pl = GwCpu.NextStep(_pl);
            }
            return this;
        }

        /// <summary>The step the next byte goes to.</summary>
        public int Here => _pl;
    }

    static Gw Boot(Asm asm)
    {
        var gw = new Gw { DiscardAudio = true };
        gw.Load(asm.Rom);
        return gw;
    }

    static void Steps(Gw gw, int n) { for (int i = 0; i < n; i++) gw.Cpu.Step(); }

    static int CpuChecks()
    {
        int fails = 0, checks = 0;
        void Check(string what, bool ok)
        {
            checks++;
            if (!ok) { fails++; Console.WriteLine("  FAIL cpu: " + what); }
        }
        const int Acl510 = (3 * 16) + 7;

        // polynomial counter: 63 states from 0, 3Fh never reached
        {
            var seen = new HashSet<int>();
            int pl = 0;
            for (int i = 0; i < 63; i++) { seen.Add(pl); pl = GwCpu.NextStep(pl); }
            Check("polynomial counter runs 63 states and returns to 0", seen.Count == 63 && pl == 0 && !seen.Contains(63));
        }

        // ---- SM510
        {   // ACL address and LAX / ADX / skip on carry (an SC skipped)
            var gw = Boot(new Asm(4096).At(Acl510).B(0x27, 0x39, 0x67, 0x23));
            Check("SM510 starts at Pu 3, PM 7, PL 0", gw.Cpu.Pu == 3 && gw.Cpu.Pm == 7 && gw.Cpu.Pl == 0);
            Steps(gw, 2);
            Check("ADX 9 to 7 gives 0 and sets skip, carry untouched", gw.Cpu.Acc == 0 && gw.Cpu.Skip && !gw.Cpu.Carry);
            Steps(gw, 2);
            Check("skipped SC leaves carry 0, LAX 3 runs", !gw.Cpu.Carry && gw.Cpu.Acc == 3);
        }
        {   // LAX in succession
            var gw = Boot(new Asm(4096).At(Acl510).B(0x21, 0x22, 0x23, 0x0A));
            Steps(gw, 4);
            Check("LAX after LAX is skipped (COMA of 1 = E)", gw.Cpu.Acc == 0xE);
        }
        {   // DC: Acc + 10, no skip
            var gw = Boot(new Asm(4096).At(Acl510).B(0x29, 0x3A, 0x67));
            Steps(gw, 3);
            Check("DC adds 10 without a skip", gw.Cpu.Acc == 3 && gw.Cpu.Carry);
        }
        {   // LBL, EXC with BM XOR, EXCI with skip at F, LDA, ADD, ADD11
            var gw = Boot(new Asm(4096).At(Acl510).B(0x5F, 0x12, 0x2A, 0x11, 0x5F, 0x0F, 0x25, 0x14, 0x66, 0x5F, 0x12, 0x18, 0x08, 0x67, 0x09));
            Steps(gw, 3);
            Check("LBL 12h + LAX A + EXC 1: M(12h) = A, BM = 0", gw.Cpu.Ram[0x12] == 0xA && gw.Cpu.Bm == 0 && gw.Cpu.Bl == 2 && gw.Cpu.Acc == 0);
            Steps(gw, 3);
            Check("EXCI at BL = F stores, wraps BL to 0 and skips", gw.Cpu.Ram[0x0F] == 5 && gw.Cpu.Bl == 0 && gw.Cpu.Skip);
            Steps(gw, 1);
            Check("the skipped RC left carry alone", !gw.Cpu.Carry);
            Steps(gw, 2);
            Check("LDA 0 loads A", gw.Cpu.Acc == 0xA);
            Steps(gw, 1);
            Check("ADD M: A + A = 4, no carry", gw.Cpu.Acc == 4 && !gw.Cpu.Carry);
            Steps(gw, 2);
            Check("ADD11 4 + A + 1 = 0Fh, no carry, no skip", gw.Cpu.Acc == 0xF && !gw.Cpu.Carry && !gw.Cpu.Skip);
        }
        {   // EXCD skip at 0 and BM XOR on the exchange
            var gw = Boot(new Asm(4096).At(Acl510).B(0x5F, 0x20, 0x27, 0x1D));
            Steps(gw, 3);
            Check("EXCD 1 at BL 0: stores, BL = F, BM 2 -> 3, skips", gw.Cpu.Ram[0x20] == 7 && gw.Cpu.Bl == 15 && gw.Cpu.Bm == 3 && gw.Cpu.Skip);
        }
        {   // LB: BL3, BL2 = I3 xor I2
            var gw = Boot(new Asm(4096).At(Acl510).B(0x4E, 0x49, 0x40));
            Steps(gw, 1);
            Check("LB 4Eh: BL = 3, BM = 2", gw.Cpu.Bl == 3 && gw.Cpu.Bm == 2);
            Steps(gw, 1);
            Check("LB 49h: BL = 0Eh, BM = 1", gw.Cpu.Bl == 0xE && gw.Cpu.Bm == 1);
            Steps(gw, 1);
            Check("LB 40h: BL = 0, BM = 0", gw.Cpu.Bl == 0 && gw.Cpu.Bm == 0);
        }
        {   // SBM for one step only
            var gw = Boot(new Asm(4096).At(Acl510).B(0x5F, 0x03, 0x26, 0x02, 0x10, 0x27, 0x10));
            Steps(gw, 4);
            Check("SBM + EXC writes file 4", gw.Cpu.Ram[0x43] == 6 && gw.Cpu.Ram[0x03] == 0);
            Steps(gw, 2);
            Check("the next EXC writes file 0 again", gw.Cpu.Ram[0x03] == 7);
        }
        {   // INCB / DECB, EXBLA, TABL, TAM, TA0, TC, TMI, SM, RM
            var gw = Boot(new Asm(4096).At(Acl510).B(0x5F, 0x0F, 0x64, 0x6C, 0x2F, 0x0B, 0x5B, 0x67, 0x0D, 0x55, 0x67, 0x05, 0x55, 0x66, 0x52, 0x67));
            Steps(gw, 2);
            Check("INCB at F: BL 0, skip", gw.Cpu.Bl == 0 && gw.Cpu.Skip);
            Steps(gw, 1);   // DECB skipped
            Steps(gw, 2);
            Check("EXBLA: Acc 0, BL F", gw.Cpu.Acc == 0 && gw.Cpu.Bl == 0xF);
            Steps(gw, 2);
            Check("TABL with Acc 0, BL F: no skip, SC runs", gw.Cpu.Carry);
            Steps(gw, 2);
            Check("SM 1 then TMI 1 skips", gw.Cpu.Ram[0x0F] == 2 && gw.Cpu.Skip);
            Steps(gw, 3);
            Check("RM 1 then TMI 1 does not skip", gw.Cpu.Ram[0x0F] == 0 && !gw.Cpu.Skip);
            Steps(gw, 2);
            Check("RC then TC skips", gw.Cpu.Skip);
        }
        {   // ROT, COMA
            var gw = Boot(new Asm(4096).At(Acl510).B(0x67, 0x22, 0x6B, 0x6B));
            Steps(gw, 3);
            Check("ROT of 2 with carry 1 = 9, carry 0", gw.Cpu.Acc == 9 && !gw.Cpu.Carry);
            Steps(gw, 1);
            Check("ROT of 9 = 4, carry 1", gw.Cpu.Acc == 4 && gw.Cpu.Carry);
        }
        {   // T, TL, TML + RTN0, RTN1 skip, TM through IDX, ATPL
            var asm = new Asm(4096);
            asm.At(Acl510).B(0x80 | 0x10);                                   // T 10h
            asm.At(Acl510, 0x10).B(0x72, (1 << 6) | 0x05);                   // TL to Pu 1, PM 2, PL 5
            asm.At((1 * 16) + 2, 0x05).B(0x7D, (2 << 6) | 0x00, 0x21);       // TML to Pu 2, PM 1, PL 0; then LAX 1
            asm.At((2 * 16) + 1, 0x00).B(0x6F);                              // RTN1: back, skipping the LAX 1
            var gw = Boot(asm);
            Steps(gw, 1);
            Check("T 10h", gw.Cpu.Pu == 3 && gw.Cpu.Pm == 7 && gw.Cpu.Pl == 0x10);
            Steps(gw, 1);
            Check("TL", gw.Cpu.Pu == 1 && gw.Cpu.Pm == 2 && gw.Cpu.Pl == 5);
            Steps(gw, 1);
            Check("TML calls Pu 2, PM 1, PL 0", gw.Cpu.Pu == 2 && gw.Cpu.Pm == 1 && gw.Cpu.Pl == 0);
            Steps(gw, 2);
            Check("RTN1 returns after the TML and skips its next instruction", gw.Cpu.Acc == 0 && gw.Cpu.Pu == 1 && gw.Cpu.Pm == 2);
        }
        {
            var asm = new Asm(4096);
            asm.At(Acl510).B(0xC5, 0x23);                                    // TM 5, then LAX 3 after the return
            asm.At(0, 0x05).B((1 << 6) | 0x09);                              // IDX: Pu 1, PL 9 (PM 4)
            asm.At((1 * 16) + 4, 0x09).B(0x2C, 0x03);                        // LAX C, ATPL
            var gw = Boot(asm);
            Steps(gw, 1);
            Check("TM goes through the IDX byte to PM 4", gw.Cpu.Pu == 1 && gw.Cpu.Pm == 4 && gw.Cpu.Pl == 9);
            int atplStep = GwCpu.NextStep(9);
            Steps(gw, 2);
            Check("ATPL keeps its own PL5, PL4", gw.Cpu.Pl == ((atplStep & 0x30) | 0xC));
        }
        {   // W strobes and KTA, BA / beta tests
            var gw = Boot(new Asm(4096).At(Acl510).B(0x63, 0x62, 0x6A, 0x5E, 0x67, 0x51, 0x66));
            gw.Cpu.KeyMatrix = 1u << ((1 * 4) + 2);   // S2 - K3
            gw.Cpu.KeyBa = true;
            Steps(gw, 3);
            Check("WS, WR then KTA reads K3 through S2", gw.Cpu.W == 2 && gw.Cpu.Acc == 4);
            Steps(gw, 2);
            Check("TAL does not skip while BA is held low", gw.Cpu.Carry);
            Steps(gw, 1);
            Check("TB skips while beta idles high", gw.Cpu.Skip);
        }
        {   // divider, 1-second flag, TIS, CEND and the restart at 1-0-00
            var asm = new Asm(4096);
            asm.At(Acl510).B(0x58, 0x5D);
            asm.At(16, 0).B(0x2E);
            var gw = Boot(asm);
            Steps(gw, 1);
            Check("TIS skips while gamma is 0", gw.Cpu.Skip);
            gw = Boot(asm);
            Steps(gw, 1);
            gw.Cpu.Skip = false;
            Steps(gw, 1);
            Check("CEND stops the clock", gw.Cpu.Halted);
            int n = 0;
            while (gw.Cpu.Halted && n < GwCpu.CycleHz + 10) { gw.Cpu.Step(); n++; }
            Check($"the 1-second flag restarts it at 1-0-00 within a second ({n} cycles)", !gw.Cpu.Halted && gw.Cpu.Pu == 1 && gw.Cpu.Pm == 0 && gw.Cpu.Pl == 0);
            Steps(gw, 1);
            Check("and runs from there", gw.Cpu.Acc == 0xE);
        }
        {   // display RAM, BP, BDC
            var asm = new Asm(4096).At(Acl510).B(0x21, 0x01, 0x5F, 0x60, 0x25, 0x10, 0x5F, 0x7F, 0x28, 0x10);
            asm.B(0x80 | asm.Here);   // T to itself
            var gw = Boot(asm);
            gw.RunFrame();
            var lv = gw.SegmentLevels;
            int lit = 0;
            for (int i = 0; i < lv.Length; i++) if (lv[i] > 0) lit++;
            Check($"a1 on H1 and H3, b16 on H4 light ({lit} lit: {(lit > 0 ? gw.SegmentName(lv.IndexOfAnyExcept((byte)0)) : "-")})",
                lit == 3 && lv[0] > 0 && lv[66] > 0 && lv[(3 * 33) + 31] > 0);
        }
        {   // ATR and the buzzer
            var gw = Boot(new Asm(4096).At(Acl510).B(0x23, 0x61));
            Steps(gw, 2);
            Check("ATR sets R1, R2", gw.Cpu.ROut == 3);
        }

        // ---- SM-5A (SM500 table)
        const int Acl5a = 15;
        {
            var gw = Boot(new Asm(Gw.Sm5aRomSize).At(Acl5a).B(0x27, 0x39));
            Check("SM-5A starts at CA 0, PU F, PL 0", gw.Chip == GwChip.Sm5a && gw.Cpu.Pu == 0 && gw.Cpu.Pm == 15 && gw.Cpu.Pl == 0);
            Steps(gw, 2);
            Check("SM-5A ADX skips on carry", gw.Cpu.Acc == 0 && gw.Cpu.Skip);
        }
        {   // SSR + TR far jump, TRS call to field 1 page 0, RTN back, COMCB
            var asm = new Asm(Gw.Sm5aRomSize);
            asm.At(Acl5a).B(0x73, 0x80 | 0x20);                  // SSR 3, TR 20h -> page 3, step 20h
            asm.At(3, 0x20).B(0xC0 | 0x05, 0x24);                 // TRS 5 (call 1-0-05); LAX 4 after the return
            asm.At(16, 0x05).B(0x21, 0x6E);                       // LAX 1, RTN
            var gw = Boot(asm);
            Steps(gw, 2);
            Check("SSR + TR jumps to page 3", gw.Cpu.Pu == 0 && gw.Cpu.Pm == 3 && gw.Cpu.Pl == 0x20);
            Steps(gw, 1);
            Check("TRS calls field 1, page 0", gw.Cpu.Pu == 1 && gw.Cpu.Pm == 0 && gw.Cpu.Pl == 5 && gw.Cpu.InSubroutine);
            Steps(gw, 3);
            Check("RTN returns after the TRS", gw.Cpu.Acc == 4 && gw.Cpu.Pm == 3 && !gw.Cpu.InSubroutine);
        }
        {   // LBL with 3 BM bits, INCB skipping at 7, LB
            var gw = Boot(new Asm(Gw.Sm5aRomSize).At(Acl5a).B(0x5F, 0x47, 0x64, 0x67, 0x4B));
            Steps(gw, 2);
            Check("LBL 47h: file 4; INCB at 7 skips", gw.Cpu.Bm == 4 && gw.Cpu.Bl == 8 && gw.Cpu.Skip);
            Steps(gw, 2);
            Check("LB 4Bh: BL = 2, BM = 3", gw.Cpu.Bl == 2 && gw.Cpu.Bm == 3 && !gw.Cpu.Carry);
        }
        {   // WS / WR shift W', TW copies to W
            var gw = Boot(new Asm(Gw.Sm5aRomSize).At(Acl5a).B(0x25, 0x63, 0x22, 0x62, 0x5C));
            Steps(gw, 5);
            Check("WS 5 then WR 2 into W', TW to W",
                gw.Cpu.Wb[0] == 0x080 && gw.Cpu.Wb[1] == 0x100 && gw.Cpu.Wb[2] == 0x080 && gw.Cpu.Wb[3] == 0x080
                && gw.Cpu.Wa.AsSpan().SequenceEqual(gw.Cpu.Wb));
        }
        {   // GEND and DTA, KTA through R3
            var gw = Boot(new Asm(Gw.Sm5aRomSize).At(Acl5a).B(0x2B, 0x01, 0x6A, 0x5E, 0x04, 0x5E, 0x00));
            gw.Cpu.KeyMatrix = 0x22;   // K2 on R3 and on R4
            Steps(gw, 3);
            Check("KTA with R = 1011b reads the R3 keys", gw.Cpu.Acc == 2);
            Steps(gw, 1);
            Check("DTA reads the divider's last four stages", gw.Cpu.Acc == ((gw.Cpu.Divider >> 11) & 15));
            Steps(gw, 1);
            Check("GEND stops the clock", gw.Cpu.Halted);
        }
        Console.WriteLine(fails == 0 ? $"cpu: {checks} checks ok" : $"cpu: {fails} of {checks} failed");
        return fails;
    }

    // ---------------------------------------------------------------- states

    static int StateChecks(string dir)
    {
        string? path = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*.zip").OrderBy(p => p, StringComparer.Ordinal).FirstOrDefault() : null;
        if (path == null) { Console.WriteLine($"state: no games in {dir}, skipped"); return 0; }
        int fails = 0;
        void Fail(string m) { fails++; Console.WriteLine("  FAIL state: " + m); }
        byte[] rom = ReadRom(path);
        Gw Make()
        {
            var gw = new Gw { DiscardAudio = true };
            gw.Load(rom);
            return gw;
        }
        void Run(Gw gw, int from, int n)
        {
            for (int f = from; f < from + n; f++)
            {
                gw.Buttons = ScriptedInput(f);
                gw.RunFrame();
            }
        }
        var a = Make(); var b = Make();
        Run(a, 0, 700); Run(b, 0, 700);
        if (a.StateHash() != b.StateHash()) Fail("two runs differ");
        byte[] st = a.SaveState();
        Run(a, 700, 200);
        uint want = a.StateHash();
        var c = Make();
        c.LoadState(st);
        Run(c, 700, 200);
        if (c.StateHash() != want) Fail("SaveState / LoadState then 200 frames differ");
        if (!c.FrameBuffer.AsSpan().SequenceEqual(a.FrameBuffer)) Fail("picture after state load differs");
        uint before = c.StateHash();
        var bad = (byte[])st.Clone(); bad[^5] ^= 0x55;
        try { c.LoadState(bad); Fail("damaged state accepted"); } catch (InvalidDataException) { }
        try { c.LoadState([1, 2, 3]); Fail("garbage accepted"); } catch (InvalidDataException) { }
        var other = (byte[])st.Clone(); other[8] ^= 1;
        try { c.LoadState(other); Fail("state of another game accepted"); } catch (InvalidDataException) { }
        if (c.StateHash() != before) Fail("refused state changed the game");
        var d = Make();
        var snaps = new List<byte[]>();
        var hashes = new List<uint>();
        using var ms = new MemoryStream();
        for (int f = 0; f < 300; f++)
        {
            ms.SetLength(0);
            d.SaveStateRaw(ms);
            snaps.Add(ms.ToArray());
            d.Buttons = ScriptedInput(f + 200);
            d.RunFrame();
            hashes.Add(d.StateHash());
        }
        foreach (int back in new[] { 1, 37, 150, 299 })
        {
            int at = 300 - back;
            d.LoadStateRaw(snaps[at]);
            for (int f = at; f < 300; f++)
            {
                d.Buttons = ScriptedInput(f + 200);
                d.RunFrame();
                if (d.StateHash() != hashes[f]) { Fail($"replay from {back} frames back differs at frame {f}"); break; }
            }
        }
        var e = Make();
        e.DiscardAudio = false;
        Run(e, 0, 100);
        e.BeginSpeculation(); Run(e, 100, 5); e.EndSpeculation();
        if (e.DiscardAudio) Fail("speculation left audio off");
        if (a.GetBatteryRam() != null || a.HasBattery) Fail("a battery save is offered");
        foreach (int size in new[] { 100, 2048, 4097 })
        {
            try { new Gw().Load(new byte[size]); Fail($"{size}-byte file accepted"); } catch (InvalidDataException) { }
        }
        Console.WriteLine(fails == 0 ? $"state: ok ({Path.GetFileName(path)})" : $"state: {fails} failure(s)");
        return fails;
    }

    // ---------------------------------------------------------------- the set

    sealed record GameResult(string Name, string Chip, string Verdict, int SegmentsEverLit, int Pictures, bool Sound, long Ms, string Error);

    static int Sweep(string dir, string? shots, int frames)
    {
        if (!Directory.Exists(dir)) { Console.WriteLine($"games: {dir} not found, skipped"); return 0; }
        var files = Directory.EnumerateFiles(dir, "*.zip").OrderBy(p => p, StringComparer.Ordinal).ToList();
        if (shots != null) Directory.CreateDirectory(shots);
        var results = new List<GameResult>();
        foreach (string path in files)
        {
            using var slot = Limits.Slot();
            results.Add(RunGame(path, shots, frames));
        }
        int bad = 0;
        Console.WriteLine($"{"game",-34} {"chip",-6} {"verdict",-9} {"lit",4} {"pics",5} {"snd",4} {"ms",6}");
        foreach (var r in results)
        {
            Console.WriteLine($"{r.Name,-34} {r.Chip,-6} {r.Verdict,-9} {r.SegmentsEverLit,4} {r.Pictures,5} {(r.Sound ? "yes" : "no"),4} {r.Ms,6}{(r.Error.Length > 0 ? "  " + r.Error : "")}");
            if (r.Verdict is "exception" or "blank") bad++;
        }
        int ok = results.Count(r => r.Verdict == "ok");
        Console.WriteLine($"games: {ok}/{results.Count} ok, {bad} blank or failed");
        return bad;
    }

    static GameResult RunGame(string path, string? shots, int frames)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        var sw = Stopwatch.StartNew();
        var gw = new Gw();
        var everLit = new bool[132];
        var pictures = new HashSet<uint>();
        bool sound = false;
        var audio = new float[8192];
        try
        {
            gw.Load(ReadRom(path));
            gw.SampleRate = 48000;
            for (int f = 0; f < frames; f++)
            {
                gw.Buttons = ScriptedInput(f);
                gw.RunFrame();
                int n = gw.ReadSamples(audio);
                for (int i = 0; i < n && !sound; i++) if (Math.Abs(audio[i]) > 0.01f) sound = true;
                var lv = gw.SegmentLevels;
                uint h = 2166136261;
                for (int i = 0; i < lv.Length; i++)
                {
                    if (lv[i] > 0) everLit[i] = true;
                    h = (h ^ lv[i]) * 16777619;
                }
                pictures.Add(h);
            }
            if (shots != null) GbaTest.SavePng(Path.Combine(shots, Safe(name) + ".png"), Scale2(gw.FrameBuffer), Gw.FrameWidth * 2, Gw.FrameHeight * 2);
            int lit = everLit.Count(x => x);
            string verdict = lit == 0 ? "blank" : pictures.Count < 4 ? "static" : "ok";
            return new(name, gw.Chip.ToString(), verdict, lit, pictures.Count, sound, sw.ElapsedMilliseconds, "");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or IndexOutOfRangeException or ArgumentException or InvalidOperationException)
        {
            return new(name, gw.Chip.ToString(), "exception", 0, pictures.Count, sound, sw.ElapsedMilliseconds, ex.GetType().Name + ": " + ex.Message);
        }
    }

    static uint[] Scale2(uint[] src)
    {
        int w = Gw.FrameWidth, h = Gw.FrameHeight;
        var dst = new uint[w * h * 4];
        for (int y = 0; y < h * 2; y++)
            for (int x = 0; x < w * 2; x++)
                dst[(y * w * 2) + x] = src[((y / 2) * w) + (x / 2)];
        return dst;
    }

    static string Safe(string s) => string.Concat(s.Select(ch => Path.GetInvalidFileNameChars().Contains(ch) ? '_' : ch));
}
