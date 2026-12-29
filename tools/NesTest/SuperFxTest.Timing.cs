using SnesCore;

// gsutest, part 3: the Super FX's clocks (SnesSuperFx.cs, SnesSuperFx.Ops.cs). The programs of SNES Development Manual book II
// chapter 7 (examples 1 to 6, run from the cache at 21.4 MHz, with the cycle totals the manual prints), the instruction pages'
// figures at 10.7 MHz (the prefix byte is part of an ALT opcode's figure), the ROM and RAM buffers' waits (ROMB, RAMB, a load
// after a store), opcodes fetched from ROM and the cost of loading a cache line. Each program is built here; no game bytes.
static partial class SuperFxTest
{
    static void TimingChecks(Action<string, bool, string> check, Action<string, long, long> eq)
    {
        EmulatorTimingChecks(check, eq);
        // ---- book II chapter 7, 21.4 MHz, code in the cache ----
        {
            // example 1: MOVE R14,R1; GETB; TO R1 FROM R2 ADD R3; TO R4 FROM R5 ADD R6; ADD R8 = 14 cycles
            eq("book II 7.1.1 example 1: GETB right after MOVE R14 waits for the ROM buffer (14 clocks at 21.4 MHz)",
                Cached([0x21, 0x1E, 0xEF, 0x11, 0xB2, 0x53, 0x14, 0xB5, 0x56, 0x58], true), 14);
            // example 2: the GETB moved down to just before ADD R8 = 10 cycles
            eq("book II 7.1.1 example 2: GETB six clocks after the R14 write does not wait (10 clocks)",
                Cached([0x21, 0x1E, 0x11, 0xB2, 0x53, 0x14, 0xB5, 0x56, 0xEF, 0x58], true), 10);
            // example 3: FROM R8 STW (R10); STW (R11); TO R1 FROM R2 ADD R3; FROM R5 ADD R6 = 17 cycles (the second STW 10)
            eq("book II 7.2.1 example 3: a STW right after a STW waits for the RAM write buffer (17 clocks)",
                Cached([0xB8, 0x3A, 0x3B, 0x11, 0xB2, 0x53, 0xB5, 0x56], true), 17);
            // example 4: the second STW three instructions later = 14 cycles (that STW 7)
            eq("book II 7.2.1 example 4: a STW three clocks after a STW waits 6 (14 clocks)",
                Cached([0xB8, 0x3A, 0x11, 0xB2, 0x53, 0x3B, 0xB5, 0x56], true), 14);
            // example 5: LM R0,(1234h); INC R0; SM (1234h),R0 = 14 + 1 + 4 = 19 cycles
            eq("book II 7.3 example 5: LM 14, INC 1, SM 4 at 21.4 MHz (19 clocks)",
                Cached([0x3D, 0xF0, 0x34, 0x12, 0xD0, 0x3E, 0xF0, 0x34, 0x12], true), 19);
            // example 6: SBK in place of the SM = 16 cycles
            eq("book II 7.3 example 6: LM, INC, SBK (16 clocks)", Cached([0x3D, 0xF0, 0x34, 0x12, 0xD0, 0x90], true), 16);
        }

        // ---- the instruction pages (10.7 MHz), code in the cache: the prefix is part of the figure ----
        {
            eq("ADC Rn (3D 5n) is 2 clocks with its prefix", Cached([0x3D, 0x51], false), 2);
            eq("ADD #n (3E 5n) is 2 clocks", Cached([0x3E, 0x51], false), 2);
            eq("CMP Rn (3F 6n) is 2 clocks", Cached([0x3F, 0x61], false), 2);
            eq("MOVE R1,R2 (2s 1d) is 2 clocks with WITH", Cached([0x22, 0x11], false), 2);
            eq("MOVES R1,R2 (2d Bs) is 2 clocks with WITH", Cached([0x21, 0xB2], false), 2);
            eq("UMULT #n (3F 8n) is 3 clocks in the standard speed", Cached([0x3F, 0x81], false), 3);
            eq("LDW (Rn) is 7 clocks at 10.7 MHz", Cached([0x41], false), 7);
            eq("LDB (Rn) (3D 4n) is 6 clocks with its prefix", Cached([0x3D, 0x41], false), 6);
            eq("LM (3D Fn) is 11 clocks with its prefix", Cached([0x3D, 0xF1, 0x00, 0x00], false), 11);
            eq("LMS (3D An) is 10 clocks with its prefix", Cached([0x3D, 0xA1, 0x00], false), 10);
            eq("STW (Rn) alone is 1 clock", Cached([0x31], false), 1);
            eq("STW right after STW is 6 at 10.7 MHz (the page's 1-6)", Cached([0x31, 0x32], false), 1 + 6);
            eq("SM (3E Fn) alone is 4 clocks with its prefix", Cached([0x3E, 0xF1, 0x00, 0x00], false), 4);
            eq("SM right after STW waits for the word write (STW 1, SM 4 + 4)", Cached([0x31, 0x3E, 0xF1, 0x00, 0x00], false), 1 + 4 + 4);
        }

        // ---- the buffers ----
        {
            // INC R14, then ROMB (3F DF): the ROM buffer is still loading, ROMB waits for it (book II 7.1.1)
            eq("ROMB right after INC R14 waits for the ROM buffer's 5-clock load (INC 1, ROMB 2 + 3)", Cached([0xDE, 0x3F, 0xDF], true), 1 + 2 + 3);
            // STW (R1), then RAMB: waits for the write (book II 7.2.1)
            eq("RAMB right after STW waits for the 10-clock word write (STW 1, RAMB 2 + 8)", Cached([0x31, 0x3E, 0xDF], true), 1 + 2 + 8);
            eq("LDW right after STW waits for the write (unverified: fullsnes leaves it open)", Cached([0x31, 0x42], false), 1 + 5 + 7);
        }

        // ---- opcodes from ROM and cache lines ----
        {
            eq("ADD from ROM is 3 clocks at 10.7 MHz (book II: ROM execution time 3)", FromRom([0x51], false), 3);
            eq("IWT from ROM is 9 clocks at 10.7 MHz", FromRom([0xF1, 0x34, 0x12], false), 9);
            eq("ADC Rn from ROM is 6 clocks at 10.7 MHz", FromRom([0x3D, 0x51], false), 6);
            eq("ADD from ROM is 5 clocks at 21.4 MHz (the ROM read; unverified)", FromRom([0x51], true), 5);
            // CACHE at 8000h, 30 NOPs and STOP: the two lines from 8000h are loaded, each at 16 ROM reads (fullsnes "Code-Cache
            // Loading Notes": the line is loaded whole, the bytes before the CACHE's target too)
            var code = new byte[0x20];
            code[0] = 0x02;
            for (int i = 1; i < 0x1F; i++) code[i] = 0x01;
            eq("after CACHE each 16-byte line costs 16 ROM reads once (CACHE 3, two lines 2 x 16 x 2 more, 30 NOPs 1, STOP 1)",
                FromRomRaw(code, false), 3 + 2 * 32 + 30 + 1);
        }
    }

    /// <summary>The checks of the "Match emulators" timing (<see cref="SuperFxTiming.Emulators"/>): the figures Mesen 2, Mesen-S and
    /// bsnes give in the probe (docs/cleanroom/SNESCORE.md "Super FX timing against other emulators"), and a state that keeps the
    /// chip's timing whatever the setting is when it is loaded.</summary>
    static void EmulatorTimingChecks(Action<string, bool, string> check, Action<string, long, long> eq)
    {
        SuperFxTiming saved = SnesSuperFx.DefaultTiming;
        SnesSuperFx.DefaultTiming = SuperFxTiming.Emulators;
        try
        {
            check("a chip inserted with the setting at \"Match emulators\" has that timing", Chip([0x00]).Timing == SuperFxTiming.Emulators, "");
            eq("Match emulators: LDW (Rn) is 1 clock at 21.4 MHz (the references 1.1)", Cached([0x41], true), 1);
            eq("Match emulators: LDW (Rn) is 1 clock at 10.7 MHz (the references 1.1)", Cached([0x41], false), 1);
            eq("Match emulators: LDB (Rn) is 2 clocks with its prefix", Cached([0x3D, 0x41], true), 2);
            eq("Match emulators: LM is 4 clocks, its bytes (the references 4.1)", Cached([0x3D, 0xF1, 0x00, 0x00], true), 4);
            eq("Match emulators: LMS is 3 clocks (the references 3.2)", Cached([0x3D, 0xA1, 0x00], true), 3);
            eq("Match emulators: a load still waits for the RAM write buffer (STW 1, LDW 1 + 9)", Cached([0x31, 0x42], true), 1 + 9 + 1);
            eq("Match emulators: stores as documented (STW right after STW 1 + 10)", Cached([0x31, 0x32], true), 1 + 10);
            byte[] color = [0xA0, 0x01, 0x4E]; // IBT R0,#1; COLOR
            byte[] row = [.. color, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C, 0x4C];
            eq("Match emulators: the eighth PLOT of a 2 bpp row stalls for its write (8 PLOTs 8 + 2 planes x 5)", Cached(row, true) - Cached(color, true), 8 + 2 * 5);
            eq("Match emulators: and at 10.7 MHz (8 + 2 x 3)", Cached(row, false) - Cached(color, false), 8 + 2 * 3);
            SnesSuperFx.DefaultTiming = SuperFxTiming.Documentation;
            eq("Match documentation: the same row does not stall (the secondary cache writes it)", Cached(row, true) - Cached(color, true), 8);

            // the timing is the chip's, saved with it: a state made with one setting replays with it under the other
            SnesSuperFx.DefaultTiming = SuperFxTiming.Emulators;
            var a = RunCart([0x00], frames: 1);
            byte[] state = a.SaveState();
            SnesSuperFx.DefaultTiming = SuperFxTiming.Documentation;
            var b = new Snes();
            b.Apu.DiscardOutput = true;
            b.Load(Cart([0x00]));
            SuperFxTiming before = b.SuperFx!.Timing;
            b.LoadState(state);
            check("a state keeps the Super FX timing it was made with (made with Match emulators, loaded under Match documentation)",
                before == SuperFxTiming.Documentation && b.SuperFx!.Timing == SuperFxTiming.Emulators, $"inserted {before}, after the load {b.SuperFx!.Timing}");
        }
        finally
        {
            SnesSuperFx.DefaultTiming = saved;
        }
    }

    /// <summary>The clocks of <paramref name="code"/> run from the code cache (written by the Super NES at 3100h, CBR 0, R15 0),
    /// without the STOP that ends it; at 21.4 MHz when <paramref name="fast"/>. R0-R15 start at 0 (so the loads and stores use
    /// RAM address 0-1 and the GETx bytes are ROM 00:0000).</summary>
    static long Cached(byte[] code, bool fast) => RunCached([.. code, 0x00], fast) - RunCached([0x00], fast);

    static long RunCached(byte[] code, bool fast)
    {
        var g = Chip([0x5A], new byte[0x8000]);
        g.WritePort(0x3030, 0);
        for (int i = 0; i < 32; i++) g.WritePort(0x3100 + i, i < code.Length ? code[i] : (byte)0x01);
        g.WritePort(0x303A, 0x18);
        g.WritePort(0x3039, fast ? (byte)1 : (byte)0);
        g.WritePort(0x301E, 0); g.WritePort(0x301F, 0);
        g.Run(10000);
        return g.Clock;
    }

    /// <summary>The clocks of <paramref name="code"/> run from ROM at 00:8000h without the cache, less the STOP that ends it.</summary>
    static long FromRom(byte[] code, bool fast) => FromRomRaw([.. code, 0x00], fast) - FromRomRaw([0x00], fast);

    static long FromRomRaw(byte[] code, bool fast)
    {
        var g = Chip(code, new byte[0x8000]);
        g.WritePort(0x303A, 0x18);
        g.WritePort(0x3039, fast ? (byte)1 : (byte)0);
        g.WritePort(0x301E, 0x00); g.WritePort(0x301F, 0x80);
        g.Run(10000);
        return g.Clock;
    }
}
