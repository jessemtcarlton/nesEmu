using System.Diagnostics;
using System.IO.Compression;
using GwCore;
using NesCore;

// gwtest [--part cpu|games|state] [--roms dir] [--shots dir] [--frames n] [--json <compat data file>]
//   With --roms given, the games part also plays each game: Time, then Game A must start it (sound, a changing picture), and
//   Left and Right must each change the picture against a run without them (the player figure moving).
//   The Game & Watch core: instruction checks on tiny fake ROMs (expectations from Sharp's SM510 and SM500 / SM-5A data book
//   tables), a sweep of the set (read in place from the zips; per game: segments ever lit, picture changes, sound, a PNG of the
//   last frame), determinism, save state and raw state round trips and a rewind-style replay.
static class GwTest
{
    const string DefaultSet = @"X:\Emulators\Roms\Nintendo - Game & Watch";

    public static int Run(string[] a)
    {
        string? part = null, roms = null, shots = null, json = null;
        bool romsGiven = false;
        int frames = 3000;
        for (int i = 1; i < a.Length; i++)
        {
            switch (a[i])
            {
                case "--part": part = a[++i]; break;
                case "--roms": roms = a[++i]; romsGiven = true; break;
                case "--shots": shots = a[++i]; break;
                case "--json": json = a[++i]; break;
                case "--frames": frames = int.Parse(a[++i], System.Globalization.CultureInfo.InvariantCulture); break;
            }
        }
        roms ??= Environment.GetEnvironmentVariable("NES_ROMSETS") is { } r ? Path.Combine(r, "Nintendo - Game & Watch") : DefaultSet;
        int fails = 0;
        if (part is null or "cpu") fails += CpuChecks();
        if (part is null or "state") fails += StateChecks(roms);
        if (part is null or "games") fails += Sweep(roms, shots, frames, json);
        if ((part is null or "games") && romsGiven) fails += PlayChecks(roms);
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
        {   // LB: BL3, BL2 = I3 or I2 (the data book's circled plus read as OR, GWCORE.md)
            var gw = Boot(new Asm(4096).At(Acl510).B(0x4E, 0x49, 0x40, 0x46));
            Steps(gw, 1);
            Check("LB 4Eh: BL = 0Fh, BM = 2", gw.Cpu.Bl == 0xF && gw.Cpu.Bm == 2);
            Steps(gw, 1);
            Check("LB 49h: BL = 0Eh, BM = 1", gw.Cpu.Bl == 0xE && gw.Cpu.Bm == 1);
            Steps(gw, 1);
            Check("LB 40h: BL = 0, BM = 0", gw.Cpu.Bl == 0 && gw.Cpu.Bm == 0);
            Steps(gw, 1);
            Check("LB 46h: BL = 0Dh, BM = 2", gw.Cpu.Bl == 0xD && gw.Cpu.Bm == 2);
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
            var gw = Boot(new Asm(Gw.Sm5aRomSize).At(Acl5a).B(0x5F, 0x47, 0x64, 0x67, 0x4B, 0x40, 0x4D, 0x46));
            Steps(gw, 2);
            Check("LBL 47h: file 4; INCB at 7 skips", gw.Cpu.Bm == 4 && gw.Cpu.Bl == 8 && gw.Cpu.Skip);
            Steps(gw, 2);
            // LB reaches words 0, 9, 10, 11 (BL3 = I3 or I2): the words the games' display loops start from (GWCORE.md)
            Check("LB 4Bh: BL = 0Ah, BM = 3", gw.Cpu.Bl == 0xA && gw.Cpu.Bm == 3 && !gw.Cpu.Carry);
            Steps(gw, 1);
            Check("LB 40h: BL = 0, BM = 0", gw.Cpu.Bl == 0 && gw.Cpu.Bm == 0);
            Steps(gw, 1);
            Check("LB 4Dh: BL = 0Bh, BM = 1", gw.Cpu.Bl == 0xB && gw.Cpu.Bm == 1);
            Steps(gw, 1);
            Check("LB 46h: BL = 9, BM = 2", gw.Cpu.Bl == 9 && gw.Cpu.Bm == 2);
        }
        {   // DTW: the segment decoder's halves as the SM500 book's Fig. 4 wires them (CN = 1: b, a, g, c; CN = 0: m', f, e, d)
            var gw = Boot(new Asm(Gw.Sm5aRomSize).At(Acl5a).B(0x22, 0x60, 0x5D, 0x60, 0x69, 0x5D));
            Steps(gw, 3);
            Check("DTW of 2 with CN = 1: b, a, g on lines 1-3, c off",
                gw.Cpu.Wb[0] == 0x100 && gw.Cpu.Wb[1] == 0x100 && gw.Cpu.Wb[2] == 0x100 && gw.Cpu.Wb[3] == 0);
            Steps(gw, 3);
            Check("DTW of 2 with CN = 0 and m' set: m', e, d on lines 1, 3, 4, f off",
                gw.Cpu.Wb[0] == 0x180 && gw.Cpu.Wb[1] == 0x080 && gw.Cpu.Wb[2] == 0x180 && gw.Cpu.Wb[3] == 0x100);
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

        // ---- the button wiring (GwKeyMap: inferred by trying each line on the games, GWCORE.md); CRCs of the dumps
        {
            static int Line(GwChip chip, uint crc, uint button) => GwKeyMap.For(chip, crc)[System.Numerics.BitOperations.TrailingZeroCount(button)];
            const uint TurtleBridge = 0x284E7224, Squish = 0x79CD509C, OilPanic = 0x31C288C9, RainShower = 0x51A2C5C4, DonkeyKong = 0x5180CBF8;
            const uint Mickey = 0xCB820C32, Chef = 0x2806AB39, Octopus = 0xBD27781D, Parachute = 0x392B545E;
            Check("SM510: Time, Game B, Game A on S2 K1-K3",
                Line(GwChip.Sm510, Squish, GwInputLayout.Time) == 0x04 && Line(GwChip.Sm510, Squish, GwInputLayout.GameB) == 0x05
                && Line(GwChip.Sm510, Squish, GwInputLayout.GameA) == 0x06 && Line(GwChip.Sm510, TurtleBridge, GwInputLayout.GameA) == 0x06);
            Check("SM510: Left, Right on S1 K1, K2", Line(GwChip.Sm510, Squish, GwInputLayout.Left) == 0x00 && Line(GwChip.Sm510, Squish, GwInputLayout.Right) == 0x01);
            Check("Turtle Bridge walks left on S1 K4, right on S1 K2",
                Line(GwChip.Sm510, TurtleBridge, GwInputLayout.Left) == 0x03 && Line(GwChip.Sm510, TurtleBridge, GwInputLayout.Right) == 0x01);
            Check("Oil Panic moves on S1 K1 / K4", Line(GwChip.Sm510, OilPanic, GwInputLayout.Left) == 0x00 && Line(GwChip.Sm510, OilPanic, GwInputLayout.Right) == 0x03);
            Check("Rain Shower moves on S1 K3 / K4", Line(GwChip.Sm510, RainShower, GwInputLayout.Left) == 0x02 && Line(GwChip.Sm510, RainShower, GwInputLayout.Right) == 0x03);
            Check("Donkey Kong: Game A on S3 K3, movement on S2",
                Line(GwChip.Sm510, DonkeyKong, GwInputLayout.GameA) == 0x0A && Line(GwChip.Sm510, DonkeyKong, GwInputLayout.Left) == 0x04);
            Check("Donkey Kong jumps on S1 K4, Green House's Action is BA",
                Line(GwChip.Sm510, DonkeyKong, GwInputLayout.Action) == 0x03 && Line(GwChip.Sm510, 0x4DF12B4D, GwInputLayout.Action) == GwKeyMap.LineBa);
            Check("Chef, Octopus, Parachute have no Action line", Line(GwChip.Sm5a, Chef, GwInputLayout.Action) == GwKeyMap.None
                && Line(GwChip.Sm5a, Octopus, GwInputLayout.Action) == GwKeyMap.None && Line(GwChip.Sm5a, Parachute, GwInputLayout.Action) == GwKeyMap.None);
            Check("SM-5A: Time, Game B, Game A on R4 K1-K3, Left / Right on R3 K1 / K4",
                Line(GwChip.Sm5a, Mickey, GwInputLayout.Time) == 0x04 && Line(GwChip.Sm5a, Mickey, GwInputLayout.GameB) == 0x05
                && Line(GwChip.Sm5a, Mickey, GwInputLayout.GameA) == 0x06 && Line(GwChip.Sm5a, Mickey, GwInputLayout.Left) == 0x00
                && Line(GwChip.Sm5a, Mickey, GwInputLayout.Right) == 0x03);
            Check("Chef moves on R3 K3 / K4", Line(GwChip.Sm5a, Chef, GwInputLayout.Left) == 0x02 && Line(GwChip.Sm5a, Chef, GwInputLayout.Right) == 0x03);
            Check("Octopus moves on beta / R3 K4, Parachute on beta / alpha",
                Line(GwChip.Sm5a, Octopus, GwInputLayout.Left) == GwKeyMap.LineBeta && Line(GwChip.Sm5a, Parachute, GwInputLayout.Left) == GwKeyMap.LineBeta
                && Line(GwChip.Sm5a, Octopus, GwInputLayout.Right) == 0x03 && Line(GwChip.Sm5a, Parachute, GwInputLayout.Right) == GwKeyMap.LineBa);
            var gw = Boot(new Asm(4096).At(Acl510).B(0x00));
            GwKeyMap.Apply(gw.Cpu, GwKeyMap.For(GwChip.Sm510, Squish), GwInputLayout.GameA | GwInputLayout.Left);
            Check("Apply: Game A and Left close S2 K3 and S1 K1", gw.Cpu.KeyMatrix == ((1u << 6) | 1u) && !gw.Cpu.KeyBa);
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

    static int Sweep(string dir, string? shots, int frames, string? json = null)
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
        // --json: the documentation site's compat data for the program ROM dumps; ok, blank (no segment ever lit), static
        // (fewer than 4 pictures), exception
        if (json != null)
            CompatJson.Write(json, "gameandwatch", "Game & Watch (No-Intro program ROM dumps)",
                $"NesTest gwtest --part games, {frames} frames per game, scripted input", "NesTest gwtest --json", null,
                results.Select(r => new CompatJson.Entry(r.Name, r.Verdict,
                    r.Verdict == "exception" ? r.Error : $"{r.Chip}, {r.SegmentsEverLit} segments lit, {r.Pictures} pictures, sound {(r.Sound ? "yes" : "no")}")));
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

    // ---------------------------------------------------------------- playing the games (opt-in, --roms)

    const int PressTime = 100, PressGame = 300, StartLook = 490;
    // a game takes moves only in some phases (a figure mid-jump, a maze wall in the way): each move is tried at these frames
    static readonly int[] MoveAt = [400, 480, 560];

    /// <summary>Plays <paramref name="rom"/> with Time at frame 100, Game A at 300 and the given presses (12 frames each); returns
    /// the segments lit for at least half of frames <paramref name="look"/> to look + 15, the game's start (sound and picture
    /// changes in frames 300-490), and every segment lit at any frame of the game up to the look's end (from Game A's release:
    /// the clock's demo before it walks the figures everywhere).</summary>
    static (HashSet<int> Lit, bool Sound, int Changes, HashSet<int> Ever) Play(byte[] rom, int look, params (uint Button, int At)[] presses)
    {
        var ever = new HashSet<int>();
        int lookEnd = look + 15;
        var gw = new Gw { SampleRate = 48000 };
        gw.Load(rom);
        var audio = new float[8192];
        var count = new int[132];
        bool sound = false;
        int changes = 0;
        uint lastPicture = 0;
        for (int f = 0; f <= Math.Max(lookEnd, StartLook); f++)
        {
            uint b = 0;
            if (f is >= PressTime and < PressTime + 20) b |= GwInputLayout.Time;
            if (f is >= PressGame and < PressGame + 20) b |= GwInputLayout.GameA;
            foreach (var (button, at) in presses) if (f >= at && f < at + 12) b |= button;
            gw.Buttons = b;
            gw.RunFrame();
            int n = gw.ReadSamples(audio);
            if (f >= PressGame && f < StartLook) for (int i = 0; i < n && !sound; i++) if (Math.Abs(audio[i]) > 0.01f) sound = true;
            var lv = gw.SegmentLevels;
            uint h = 2166136261;
            for (int i = 0; i < lv.Length; i++)
            {
                bool on = lv[i] * 2 >= Gw.LcdSamplesPerFrame;
                if (on && f >= look && f <= lookEnd) count[i]++;
                if (on && f >= PressGame + 20 && f <= lookEnd) ever.Add(i);
                h = (h ^ (on ? 1u : 0u) ^ (uint)i) * 16777619;
            }
            if (f > PressGame && f < StartLook && h != lastPicture) changes++;
            lastPicture = h;
        }
        var lit = new HashSet<int>();
        for (int i = 0; i < count.Length; i++) if (count[i] * 2 >= lookEnd - look + 1) lit.Add(i);
        return (lit, sound, changes, ever);
    }

    /// <summary>Games whose figure does not move in play on this core (a known issue), with the outputs of the figure's walk
    /// (the places the clock's demo walks him through): the play check expects none of them to light in the game under Left and
    /// Right, so a core fix makes it fail and asks for the docs to be updated. A press does change such a game's picture (it
    /// shifts when the barrels come), so the picture alone cannot tell.</summary>
    static readonly Dictionary<uint, (string Why, int[] Walk)> NotWalking = new()
    {
        [0x5180CBF8] = ("Mario does not walk in play (known issue, GWARTWORK.md)", [7, 88, 87, 5]),   // Donkey Kong
    };

    static int PlayChecks(string dir)
    {
        if (!Directory.Exists(dir)) { Console.WriteLine($"play: {dir} not found, skipped"); return 0; }
        int bad = 0;
        foreach (string path in Directory.EnumerateFiles(dir, "*.zip").OrderBy(p => p, StringComparer.Ordinal))
        {
            using var slot = Limits.Slot();
            string name = Path.GetFileNameWithoutExtension(path);
            byte[] rom;
            try { rom = ReadRom(path); }
            catch (InvalidDataException) { continue; }
            // a game with an artwork map names its alarm display's outputs: lighting those is not a move (Parachute's Right on
            // R3 K4 once lit only them)
            uint crc = Cartridge.Crc32Of(rom);
            var alarm = NesCore.GameAndWatch.GwArtMap.BuiltIn(GwInputLayout.Buttons).Where(m => m.Roms.Contains(crc))
                .SelectMany(m => m.Items).Where(i => i.Picture.Contains("_alarm", StringComparison.OrdinalIgnoreCase))
                .SelectMany(i => i.Segments).ToHashSet();
            bool Same(HashSet<int> a, HashSet<int> b) => a.Except(alarm).ToHashSet().SetEquals(b.Except(alarm));
            bool knownStill = NotWalking.TryGetValue(crc, out var listed);
            // a move changes the picture against the run without the press; for a game listed as not walking: the press lights
            // one of the figure's walk outputs at any frame of the game
            bool Moved((HashSet<int> Lit, bool, int, HashSet<int> Ever) pressed, (HashSet<int> Lit, bool, int, HashSet<int> Ever) without) =>
                knownStill ? listed.Walk.Any(pressed.Ever.Contains) : !Same(pressed.Lit, without.Lit);
            var none = Play(rom, StartLook);
            var left = Play(rom, MoveAt[0] + 90, (GwInputLayout.Left, MoveAt[0]));
            var right = Play(rom, MoveAt[0] + 90, (GwInputLayout.Right, MoveAt[0]));
            // the button against no press, or (a figure at one end does not move that way) after the other button
            bool Moves(uint button, uint other)
            {
                foreach (int at in MoveAt)
                {
                    if (Moved(Play(rom, at + 90, (button, at)), Play(rom, at + 90))) return true;
                    if (Moved(Play(rom, at + 90, (other, at), (button, at + 45)), Play(rom, at + 90, (other, at)))) return true;
                }
                return false;
            }
            bool leftMoves = Moves(GwInputLayout.Left, GwInputLayout.Right), rightMoves = Moves(GwInputLayout.Right, GwInputLayout.Left);
            var still = Play(rom, MoveAt[0] + 90);
            left = (left.Lit.Except(still.Lit).ToHashSet(), left.Sound, left.Changes, left.Ever);
            right = (right.Lit.Except(still.Lit).ToHashSet(), right.Sound, right.Changes, right.Ever);
            bool started = none.Sound && none.Changes >= 5;
            // a game listed as not walking passes while neither button moves it, and fails once one does (the issue is fixed)
            bool ok = started && (knownStill ? !leftMoves && !rightMoves : leftMoves && rightMoves);
            if (!ok) bad++;
            string moves = knownStill && !leftMoves && !rightMoves ? $"does not walk ({listed.Why}; outputs {string.Join(" ", listed.Walk)} never lit)"
                : $"Left {(leftMoves ? "moves" : "does nothing")} ({left.Lit.Count} new at frame {MoveAt[0] + 90}), Right {(rightMoves ? "moves" : "does nothing")} ({right.Lit.Count} new)"
                  + (knownStill ? ": listed as not walking, so the known issue may be fixed (update GWARTWORK.md and NotWalking)" : "");
            Console.WriteLine($"  {name,-30} {(ok ? "ok" : "FAIL")}: Game A {(started ? "starts" : "does not start")} ({none.Changes} picture changes, sound {(none.Sound ? "yes" : "no")}), "
                + $"{none.Lit.Count} lit; {moves}");
        }
        Console.WriteLine(bad == 0 ? "play: all games start and move (or stand still where listed as not walking)" : $"play: {bad} game(s) failed");
        return bad + BoatChecks(dir) + WalkChecks(dir);
    }

    /// <summary>Parachute's boat (segments 47 in the middle, 56 and 63 at the ends; parachute.gwart) is walked to each end and
    /// back with Left and Right: both buttons must move it, so it reaches every place.</summary>
    static int BoatChecks(string dir)
    {
        string? path = Directory.EnumerateFiles(dir, "*.zip").FirstOrDefault(p =>
        {
            try { return Cartridge.Crc32Of(ReadRom(p)) == 0x392B545E; }
            catch (InvalidDataException) { return false; }
        });
        if (path == null) { Console.WriteLine("boat: no Parachute dump, skipped"); return 0; }
        var gw = new Gw();
        gw.Load(ReadRom(path));
        // a press moves the boat only in some phases of the game's step, so each move is pressed twice
        (uint Button, int At)[] presses = [(GwInputLayout.GameA, 100), (GwInputLayout.Left, 200), (GwInputLayout.Left, 300),
            (GwInputLayout.Right, 400), (GwInputLayout.Right, 500), (GwInputLayout.Right, 600), (GwInputLayout.Right, 700),
            (GwInputLayout.Left, 800), (GwInputLayout.Left, 900)];
        var seen = new List<int>();
        for (int f = 0; f < 1000; f++)
        {
            uint b = 0;
            foreach (var (button, at) in presses) if (f >= at && f < at + 10) b |= button;
            gw.Buttons = b;
            gw.RunFrame();
            if (f < 110) continue;   // the power-on test lights everything
            var lv = gw.SegmentLevels;
            foreach (int s in (int[])[47, 56, 63])
                if (lv[s] * 2 >= Gw.LcdSamplesPerFrame && (seen.Count == 0 || seen[^1] != s)) seen.Add(s);
        }
        // middle, Left to one end, Right back through the middle to the other end, Left back to the first end
        bool ok = string.Join(",", seen) == "47,63,47,56,47,63";
        Console.WriteLine(ok ? "boat: Parachute's boat goes both ways (47, 63, 47, 56, 47, 63)" : $"boat: FAIL, Parachute's boat went {string.Join(", ", seen)}");
        return ok ? 0 : 1;
    }

    /// <summary>A figure walked both ways with the unit's own buttons, for games whose button table was fixed with a map's help:
    /// per game, the presses, the figure's segments (from its map) with the place each stands for, and the places it must pass.</summary>
    static readonly (uint Crc, string Name, (uint Button, int At)[] Presses, (int Segment, int Place)[] Figure, int[] Places)[] Walks =
    [
        // Turtle Bridge: Right twice (onto turtles 1 and 2, carrying the bag), Left once (back onto turtle 1); hero_0..3 in
        // turtle-bridge.gwart. Left was S1 K1, which walks him right like K2 and K3; S1 K4 walks him left.
        (0x284E7224, "Turtle Bridge's hero", [(GwInputLayout.GameA, 100), (GwInputLayout.Right, 200), (GwInputLayout.Right, 300), (GwInputLayout.Left, 400)],
            [(106, 0), (122, 0), (88, 1), (89, 1), (23, 2), (61, 2), (29, 3), (95, 3)], [0, 1, 2, 1]),
        // Lifeboat: a boat on each screen, moved together by the same presses (lifeboat.gwart): Right twice, Left twice, before
        // the first passenger lands (a miss puts the boats back at the shore)
        (0x1F88F6A2, "Lifeboat's left-hand boat", [(GwInputLayout.GameA, 100), (GwInputLayout.Right, 150), (GwInputLayout.Right, 190), (GwInputLayout.Left, 230), (GwInputLayout.Left, 270)],
            [(71, 0), (72, 1), (89, 2)], [0, 1, 2, 1, 0]),
        (0x1F88F6A2, "Lifeboat's right-hand boat", [(GwInputLayout.GameA, 100), (GwInputLayout.Right, 150), (GwInputLayout.Right, 190), (GwInputLayout.Left, 230), (GwInputLayout.Left, 270)],
            [(92, 0), (77, 1), (95, 2)], [0, 1, 2, 1, 0]),
    ];

    static int WalkChecks(string dir)
    {
        int bad = 0;
        var dumps = new Dictionary<uint, string>();
        foreach (string p in Directory.EnumerateFiles(dir, "*.zip").Order(StringComparer.Ordinal))
        {
            try { dumps.TryAdd(Cartridge.Crc32Of(ReadRom(p)), p); }
            catch (InvalidDataException) { }
        }
        foreach (var (crc, name, presses, figure, places) in Walks)
        {
            if (!dumps.TryGetValue(crc, out string? path)) { Console.WriteLine($"walk: no dump for {name}, skipped"); continue; }
            var gw = new Gw { DiscardAudio = true };
            gw.Load(ReadRom(path));
            int end = presses.Max(p => p.At) + 100;
            var seen = new List<int>();
            for (int f = 0; f < end; f++)
            {
                uint b = 0;
                foreach (var (button, at) in presses) if (f >= at && f < at + 10) b |= button;
                gw.Buttons = b;
                gw.RunFrame();
                if (f < presses[0].At + 10) continue;   // the power-on test lights everything
                var lv = gw.SegmentLevels;
                foreach (var (segment, place) in figure)
                    if (lv[segment] * 2 >= Gw.LcdSamplesPerFrame && (seen.Count == 0 || seen[^1] != place)) seen.Add(place);
            }
            bool ok = seen.SequenceEqual(places);
            if (!ok) bad++;
            Console.WriteLine(ok ? $"walk: {name} goes both ways ({string.Join(", ", places)})" : $"walk: FAIL, {name} went {string.Join(", ", seen)} (expected {string.Join(", ", places)})");
        }
        return bad;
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
