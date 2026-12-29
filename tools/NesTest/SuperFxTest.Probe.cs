using System.Globalization;

// gsutest --probe-rom <file> / gsutest --probe-read <work RAM dump>
//   A Super FX timing probe for any emulator (docs/cleanroom/SNESCORE.md, "Super FX timing against other emulators"): a 32 KB
//   GSU-2 cartridge built here (no game bytes) that times GSU programs against the Super NES's own H/V counters. For each test
//   the 65C816 (from work RAM) sets CLSR, waits for the end of vblank, latches the counters, starts the GSU and polls SFR's GO
//   bit until STOP, and latches them again; the four counters go to work RAM 1C00h + 8 x test, and A55Ah to 1BFEh when all are
//   done (after about 80 frames). Each GSU program is CACHE (or none, for the uncached tests), IWT R12,#512, MOVE R13,R15, the
//   snippet, LOOP, NOP, STOP: 512 rounds of the snippet. A 4 KB pattern is copied to work RAM 2000h so that the RAM can be found
//   in a save state (lrcompare replay --locate). Then 12 uploads of 256 bytes through the sound CPU's boot ROM, timed the same
//   way, with 0 to 11 NOPs after each acknowledge. --probe-read prints each test's clocks per round less the empty loop's, in
//   GSU clocks (master clocks at 21.4 MHz, half of them at 10.7 MHz), from a dump of work RAM (bank 7E first).
static partial class SuperFxTest
{
    const int ProbeRounds = 512;
    /// <summary>The boot ROM uploads, with 0 to IplRuns - 1 NOPs after each acknowledge.</summary>
    const int IplRuns = 12;

    /// <summary>The probe's tests: a name, the clock (true = 21.4 MHz), set-up bytes run once before the loop, the snippet, and
    /// whether the loop runs from the cache. Test 0 and the first of each clock are the empty loops the others are measured
    /// against.</summary>
    static readonly (string Name, bool Fast, byte[] Setup, byte[] Snippet, bool Cached)[] ProbeTests =
    [
        ("empty loop", true, [], [], true),
        ("4 x NOP", true, [], [0x01, 0x01, 0x01, 0x01], true),
        ("ADC R3 (3D 53)", true, [], [0x3D, 0x53], true),
        ("MOVE R3,R4 (24 13)", true, [], [0x24, 0x13], true),
        ("STW (R1)", true, [], [0x31], true),
        ("STW (R1); STW (R2)", true, [], [0x31, 0x32], true),
        ("book II example 3 (17)", true, [], [0xB8, 0x3A, 0x3B, 0x11, 0xB2, 0x53, 0xB5, 0x56], true),
        ("book II example 4 (14)", true, [], [0xB8, 0x3A, 0x11, 0xB2, 0x53, 0x3B, 0xB5, 0x56], true),
        ("book II example 5 (19)", true, [], [0x3D, 0xF0, 0x34, 0x12, 0xD0, 0x3E, 0xF0, 0x34, 0x12], true),
        ("book II example 6 (16)", true, [], [0x3D, 0xF0, 0x34, 0x12, 0xD0, 0x90], true),
        ("book II example 1 (14)", true, [], [0x21, 0x1E, 0xEF, 0x11, 0xB2, 0x53, 0x14, 0xB5, 0x56, 0x58], true),
        ("book II example 2 (10)", true, [], [0x21, 0x1E, 0x11, 0xB2, 0x53, 0x14, 0xB5, 0x56, 0xEF, 0x58], true),
        ("LDW (R3)", true, [], [0x43], true),
        ("LDB (R3) (3D 43)", true, [], [0x3D, 0x43], true),
        ("LM R3,(0000) (3D F3)", true, [], [0x3D, 0xF3, 0x00, 0x00], true),
        ("LMS R3,(00) (3D A3)", true, [], [0x3D, 0xA3, 0x00], true),
        ("SM (0000),R3 (3E F3)", true, [], [0x3E, 0xF3, 0x00, 0x00], true),
        ("STB (R1) (3D 31)", true, [], [0x3D, 0x31], true),
        ("STW (R1); 8 x NOP", true, [], [0x31, 1, 1, 1, 1, 1, 1, 1, 1], true),
        ("STW (R1); LDW (R2)", true, [], [0x31, 0x42], true),
        ("INC R14; GETB", true, [], [0xDE, 0xEF], true),
        ("GETB", true, [], [0xEF], true),
        ("INC R14; ROMB (3F DF)", true, [], [0xDE, 0x3F, 0xDF], true),
        ("STW (R1); RAMB (3E DF)", true, [], [0x31, 0x3E, 0xDF], true),
        ("FMULT", true, [], [0x9F], true),
        ("8 x PLOT, 4 bpp, colour 1", true, [0xA0, 0x01, 0x4E], [0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C], true),
        ("PLOT, 4 bpp, one pixel a row", true, [0xA0, 0x01, 0x4E], [0x4C, 0xD2], true),
        ("RPIX (3D 4C)", true, [], [0x3D, 0x4C], true),
        ("4 x NOP from ROM", true, [], [0x01, 0x01, 0x01, 0x01], false),
        ("empty loop from ROM", true, [], [], false),
        ("empty loop, 10.7 MHz", false, [], [], true),
        ("4 x NOP, 10.7 MHz", false, [], [0x01, 0x01, 0x01, 0x01], true),
        ("STW (R1); STW (R2), 10.7 MHz", false, [], [0x31, 0x32], true),
        ("LDW (R3), 10.7 MHz", false, [], [0x43], true),
        ("LM R3,(0000), 10.7 MHz", false, [], [0x3D, 0xF3, 0x00, 0x00], true),
        ("INC R14; GETB, 10.7 MHz", false, [], [0xDE, 0xEF], true),
        ("8 x PLOT, 10.7 MHz", false, [0xA0, 0x01, 0x4E], [0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C], true),
        ("4 x NOP from ROM, 10.7 MHz", false, [], [0x01, 0x01, 0x01, 0x01], false),
        ("empty loop from ROM, 10.7 MHz", false, [], [], false),
    ];

    /// <summary>Builds the probe cartridge.</summary>
    internal static byte[] ProbeRom()
    {
        var rom = new byte[0x8000];
        var cpu = new List<byte>();
        void E(params byte[] b) => cpu.AddRange(b);
        void Latch(int at)
        {
            // reset the counters' flip-flops, latch, then H low / high and V low / high
            E(0xAD, 0x3F, 0x21, 0xAD, 0x37, 0x21);
            for (int i = 0; i < 4; i++) E(0xAD, (byte)(i < 2 ? 0x3C : 0x3D), 0x21, 0x8D, (byte)(at + i), (byte)((at + i) >> 8));
        }
        E(0xA9, 0x19, 0x8D, 0x3A, 0x30);      // SCMR: RON, RAN, 4 bpp, 128 lines
        E(0xA9, 0x80, 0x8D, 0x37, 0x30);      // CFGR: the IRQ masked
        E(0x9C, 0x34, 0x30, 0x9C, 0x38, 0x30); // PBR 0, SCBR 0
        for (int t = 0; t < ProbeTests.Length; t++)
        {
            var (_, fast, _, _, _) = ProbeTests[t];
            int entry = 0x8100 + t * 0x100, at = 0x1C00 + t * 8;
            E(0x9C, 0x30, 0x30);                                       // STZ SFR: GO = 0 empties the cache, CBR = 0
            E(0xA9, fast ? (byte)1 : (byte)0, 0x8D, 0x39, 0x30);        // CLSR
            E(0xAD, 0x12, 0x42, 0x10, 0xFB, 0xAD, 0x12, 0x42, 0x30, 0xFB); // wait for vblank, then for its end (line 0)
            E(0xA9, (byte)entry, 0x8D, 0x1E, 0x30);                   // R15 low
            Latch(at);
            E(0xA9, (byte)(entry >> 8), 0x8D, 0x1F, 0x30);            // R15 high: GO
            E(0xAD, 0x30, 0x30, 0x29, 0x20, 0xD0, 0xF9);              // LDA $3030; AND #$20; BNE (until STOP)
            Latch(at + 4);
            byte[] prog = ProbeProgram(t);
            prog.CopyTo(rom, entry - 0x8000);
        }
        // the sound CPU's boot ROM upload (fullsnes "SNES APU Main CPU Communication Port"), 256 bytes of the pattern to 0200h
        // with k NOPs between seeing the acknowledge and the next byte: which k makes the boot ROM's loop wait a round longer
        // shows how late a port write reaches the SPC700 and an SPC700 write the CPU. The pattern starts with JMP $FFC0, the
        // upload's entry point, so the boot ROM starts again for the next upload.
        for (int k = 0; k < IplRuns; k++)
        {
            int at = 0x1C00 + (ProbeTests.Length + k) * 8;
            E(0xAD, 0x40, 0x21, 0xC9, 0xAA, 0xD0, 0xF9);                // wait until $2140 = AAh
            E(0xAD, 0x41, 0x21, 0xC9, 0xBB, 0xD0, 0xF9);                // and $2141 = BBh
            E(0xA2, 0x00, 0x02, 0x8E, 0x42, 0x21);                      // LDX #$0200; STX $2142
            E(0xA9, 0x01, 0x8D, 0x41, 0x21, 0xA9, 0xCC, 0x8D, 0x40, 0x21); // command 1, kick CCh
            E(0xCD, 0x40, 0x21, 0xD0, 0xFB);                            // until the kick comes back
            E(0xAD, 0x12, 0x42, 0x10, 0xFB, 0xAD, 0x12, 0x42, 0x30, 0xFB); // the end of vblank
            Latch(at);
            E(0xA2, 0x00, 0x00);                                        // LDX #0
            int loop = cpu.Count;
            E(0xBD, 0x00, 0xE0, 0x8D, 0x41, 0x21);                      // LDA $E000,X; STA $2141
            E(0x8A, 0x8D, 0x40, 0x21);                                  // TXA; STA $2140
            E(0xCD, 0x40, 0x21, 0xD0, 0xFB);                            // CMP $2140; BNE (the acknowledge)
            for (int i = 0; i < k; i++) E(0xEA);                        // k NOPs
            E(0xE8, 0xE0, 0x00, 0x01);                                  // INX; CPX #256
            int back = loop - (cpu.Count + 2);
            E(0xD0, (byte)back);                                        // BNE loop
            Latch(at + 4);
            E(0xA2, 0x00, 0x02, 0x8E, 0x42, 0x21, 0x9C, 0x41, 0x21);    // entry 0200h, command 0
            E(0xA9, 0x02, 0x8D, 0x40, 0x21);                            // kick 256 + 2 = 02h
            E(0xCD, 0x40, 0x21, 0xD0, 0xFB);                            // until it comes back
        }
        E(0xA9, 0x5A, 0x8D, 0xFE, 0x1B, 0xA9, 0xA5, 0x8D, 0xFF, 0x1B); // done marker A55Ah at 1BFEh
        E(0x80, 0xFE);                                               // BRA *
        if (cpu.Count > 0x1A00) throw new InvalidOperationException("probe program too long");
        cpu.CopyTo(rom, 0x3000);
        byte[] boot =
        [
            0x78, 0x18, 0xFB,                   // SEI; CLC; XCE
            0x9C, 0x00, 0x42,                   // STZ $4200: no NMI, no auto joypad
            0xA9, 0x80, 0x8D, 0x00, 0x21,       // INIDISP: forced blank
            0xC2, 0x30,                         // REP #$30
            0xA2, 0x00, 0xE0, 0xA0, 0x00, 0x20, // LDX #$E000; LDY #$2000
            0xA9, 0xFF, 0x0F, 0x54, 0x7E, 0x00, // LDA #$0FFF; MVN 7E,00 (the pattern to 7E:2000)
            0xA2, 0x00, 0xB0, 0xA0, 0x00, 0x02, // LDX #$B000; LDY #$0200
            0xA9, 0xFF, 0x19, 0x54, 0x00, 0x00, // LDA #$19FF; MVN 00,00 (the program to work RAM 0200h; the data bank 00 again)
            0xE2, 0x20,                         // SEP #$20 (8-bit A, 16-bit X and Y)
            0x4C, 0x00, 0x02,                   // JMP $0200
        ];
        boot.CopyTo(rom, 0);
        uint x = 0x2545F491; // the pattern: a xorshift sequence
        for (int i = 0; i < 0x1000; i++)
        {
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            rom[0x6000 + i] = (byte)x;
        }
        rom[0x6000] = 0x5F; rom[0x6001] = 0xC0; rom[0x6002] = 0xFF; // JMP $FFC0: the uploaded program restarts the boot ROM
        System.Text.Encoding.ASCII.GetBytes("GSU TIMING PROBE     ").CopyTo(rom, 0x7FC0);
        rom[0x7FBD] = 0x05;  // expansion RAM 32 KB
        rom[0x7FD5] = 0x20;  // LoROM, slow
        rom[0x7FD6] = 0x15;  // ROM + GSU + RAM + battery
        rom[0x7FD7] = 0x08;
        rom[0x7FD9] = 0x01;
        rom[0x7FDA] = 0x33;  // extended header
        rom[0x7FDE] = 0xFF; rom[0x7FDF] = 0xFF;
        rom[0x7FEA] = 0x90; rom[0x7FEB] = 0x80; rom[0x7FEE] = 0x80; rom[0x7FEF] = 0x80;
        rom[0x80] = 0x40; rom[0x90] = 0x40;     // RTI
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80;
        // the header's checksum, so that emulators that check it accept the image
        int sum = 0;
        rom[0x7FDC] = 0; rom[0x7FDD] = 0; rom[0x7FDE] = 0; rom[0x7FDF] = 0;
        foreach (byte b in rom) sum += b;
        sum += 0xFF * 2; // the complement and checksum bytes as FFFFh / 0000h count 1FEh
        sum &= 0xFFFF;
        rom[0x7FDE] = (byte)sum; rom[0x7FDF] = (byte)(sum >> 8);
        rom[0x7FDC] = (byte)~sum; rom[0x7FDD] = (byte)(~sum >> 8);
        return rom;
    }

    /// <summary>Test <paramref name="t"/>'s GSU program: set-up, CACHE (cached tests), IWT R12,#rounds, MOVE R13,R15, the
    /// snippet, LOOP, NOP, STOP, NOP.</summary>
    static byte[] ProbeProgram(int t)
    {
        var (_, _, setup, snippet, cached) = ProbeTests[t];
        var p = new List<byte>(setup);
        if (cached) p.Add(0x02);
        p.AddRange([0xFC, ProbeRounds & 0xFF, ProbeRounds >> 8, 0x2F, 0x1D]);
        p.AddRange(snippet);
        p.AddRange([0x3C, 0x01, 0x00, 0x01]);
        return [.. p];
    }

    /// <summary>Prints the probe's results from a work RAM dump.</summary>
    internal static int ProbeRead(string dump)
    {
        byte[] ram = File.ReadAllBytes(dump);
        if (ram.Length < 0x2000 || (ram[0x1BFE] | ram[0x1BFF] << 8) != 0xA55A)
        {
            Console.WriteLine("probe: not finished (no A55Ah at 1BFEh)");
            return 1;
        }
        long Master(int t)
        {
            int at = 0x1C00 + t * 8;
            int h1 = ram[at] | (ram[at + 1] & 1) << 8, v1 = ram[at + 2] | (ram[at + 3] & 1) << 8;
            int h2 = ram[at + 4] | (ram[at + 5] & 1) << 8, v2 = ram[at + 6] | (ram[at + 7] & 1) << 8;
            int lines = v2 - v1;
            if (lines < 0) lines += 262;
            return lines * 1364L + (h2 - h1) * 4L;
        }
        int Base(int t)
        {
            var (_, fast, _, _, cached) = ProbeTests[t];
            for (int i = 0; i < ProbeTests.Length; i++)
                if (ProbeTests[i].Fast == fast && ProbeTests[i].Cached == cached && ProbeTests[i].Snippet.Length == 0) return i;
            return 0;
        }
        for (int k = 0; k < IplRuns; k++)
            Console.WriteLine(FormattableString.Invariant($"probe ipl{k,2}  boot ROM upload, {k,2} NOPs after the acknowledge  {Master(ProbeTests.Length + k) / 256.0:F1} master clocks a byte"));
        for (int t = 0; t < ProbeTests.Length; t++)
        {
            var (name, fast, _, snippet, _) = ProbeTests[t];
            double perRound = (Master(t) - Master(Base(t))) / (double)ProbeRounds / (fast ? 1 : 2);
            string v = snippet.Length == 0
                ? (Master(t) / (double)ProbeRounds / (fast ? 1 : 2)).ToString("F2", CultureInfo.InvariantCulture) + " (the loop itself)"
                : perRound.ToString("F2", CultureInfo.InvariantCulture);
            Console.WriteLine($"probe {t,2}  {name,-34} {v}");
        }
        return 0;
    }
}
