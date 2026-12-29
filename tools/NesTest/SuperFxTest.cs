using SnesCore;

// gsutest [--verbose] | --probe-rom <file> | --probe-read <work RAM dump>
//   Super FX (GSU) core, unit checks on synthetic programs built here (no game bytes): the ALU and flags of each instruction
//   group, the ALT / TO / WITH / FROM prefixes, branches and their delay slot, LOOP, LINK, JMP and LJMP, the code cache (CBR,
//   CACHE, the SNES's writes to 3100-32FF), the ROM buffer's wait (CLSR), RAM words and bytes (odd addresses, RAMBR, LM / SM /
//   LMS), the multiplies (and their CFGR clocks), and STOP raising the IRQ. Written from fullsnes's "SNES Cart GSU-n" chapters
//   (docs/cleanroom/SNESCHIPS.md). Exit code 1 on a failure.
static partial class SuperFxTest
{
    public static int Run(string[] a)
    {
        int probe = Array.IndexOf(a, "--probe-rom");
        if (probe >= 0 && probe + 1 < a.Length) { File.WriteAllBytes(a[probe + 1], ProbeRom()); Console.WriteLine($"probe: {ProbeTests.Length} tests written to {a[probe + 1]}"); return 0; }
        int read = Array.IndexOf(a, "--probe-read");
        if (read >= 0 && read + 1 < a.Length) return ProbeRead(a[read + 1]); // SuperFxTest.Probe.cs
        bool verbose = a.Contains("--verbose");
        int failed = 0, total = 0;
        // the checks below were written for the manual's timing; the "Match emulators" ones set it themselves (SuperFxTest.Timing.cs)
        SuperFxTiming startDefault = SnesSuperFx.DefaultTiming;
        SnesSuperFx.DefaultTiming = SuperFxTiming.Documentation;
        void Check(string name, bool ok, string detail)
        {
            total++;
            if (!ok) failed++;
            if (!ok || verbose) Console.WriteLine($"{(ok ? "pass" : "FAIL")} {name}  {detail}");
        }
        void Eq(string name, long got, long want) => Check(name, got == want, $"got {got:X} want {want:X}");

        // ---- ALU, MOV and flags ----
        {
            var g = Exec([0xF0, 0xFF, 0xFF, 0xF2, 0x01, 0x00, 0x52]);
            Eq("ADD carries and sets Z (R0 = FFFFh + 1)", g.GetRegister(0), 0);
            Check("ADD flags: CY and Z set, S and OV clear", Flags(g, "C") && Flags(g, "Z") && !Flags(g, "S") && !Flags(g, "OV"), Describe(g));

            g = Exec([0xF0, 0xFF, 0x7F, 0xF2, 0x01, 0x00, 0x52]);
            Eq("ADD of two positives overflows to 8000h", g.GetRegister(0), 0x8000);
            Check("ADD overflow sets OV and S, clears CY", Flags(g, "OV") && Flags(g, "S") && !Flags(g, "C"), Describe(g));

            g = Exec([0xA0, 0x05, 0xA2, 0x03, 0x62]);
            Eq("SUB 5-3 = 2", g.GetRegister(0), 2);
            Check("SUB without borrow sets CY", Flags(g, "C") && !Flags(g, "Z") && !Flags(g, "S"), Describe(g));

            g = Exec([0xA0, 0x03, 0xA2, 0x05, 0x62]);
            Eq("SUB 3-5 wraps to FFFEh", g.GetRegister(0), 0xFFFE);
            Check("SUB with borrow clears CY and sets S", !Flags(g, "C") && Flags(g, "S"), Describe(g));

            g = Exec([0xA0, 0x03, 0xA2, 0x05, 0x3F, 0x62]);
            Eq("CMP leaves Rs alone", g.GetRegister(0), 3);
            Check("CMP sets the flags of Rs-Rn (borrow, S)", !Flags(g, "C") && Flags(g, "S"), Describe(g));

            g = Exec([0xF0, 0xFF, 0xFF, 0xF2, 0x01, 0x00, 0x52, 0xA0, 0x05, 0xF2, 0x03, 0x00, 0x3D, 0x62]);
            Eq("SBC with carry set subtracts without the borrow (5-3)", g.GetRegister(0), 2);
            g = Exec([0xF0, 0xFF, 0xFF, 0xF2, 0x01, 0x00, 0x52, 0xA0, 0x05, 0xF2, 0x03, 0x00, 0x3D, 0x52]);
            Eq("ADC with carry set adds it (5+3+1)", g.GetRegister(0), 9);

            g = Exec([0xF0, 0xF0, 0xF0, 0xF2, 0xFF, 0x0F, 0x72]);
            Eq("AND keeps the bits both have", g.GetRegister(0), 0x00F0);
            g = Exec([0xF0, 0xF0, 0xF0, 0xF2, 0x0F, 0x00, 0x72]);
            Check("AND to zero sets Z", g.GetRegister(0) == 0 && Flags(g, "Z"), Describe(g));

            g = Exec([0xF0, 0xFF, 0xFF, 0xF2, 0xFF, 0x00, 0x3D, 0x72]);
            Eq("BIC clears the bits of Rn (FFFFh & ~00FFh)", g.GetRegister(0), 0xFF00);
            g = Exec([0xF0, 0x0F, 0x0F, 0xF2, 0xF0, 0xF0, 0xC2]);
            Eq("OR of two words", g.GetRegister(0), 0xFFFF);
            g = Exec([0xF0, 0x00, 0xFF, 0xF2, 0x0F, 0x0F, 0x3D, 0xC2]);
            Eq("XOR (ALT1 CR) of FF00h and 0F0Fh", g.GetRegister(0), 0xF00F);

            g = Exec([0xF0, 0x10, 0x00, 0x3E, 0x53]);
            Eq("ADD #3 (ALT2) adds the immediate", g.GetRegister(0), 0x13);
            g = Exec([0xF0, 0x10, 0x00, 0x3E, 0x63]);
            Eq("SUB #3 (ALT2) subtracts the immediate", g.GetRegister(0), 0x0D);
            g = Exec([0xF0, 0xFF, 0x00, 0x3E, 0x7F]);
            Eq("AND #15 (ALT2) keeps the low nibble", g.GetRegister(0), 0x000F);
            g = Exec([0xF0, 0x00, 0x00, 0x3E, 0xC5]);
            Eq("OR #5 (ALT2) sets the bits", g.GetRegister(0), 0x0005);
            g = Exec([0xF0, 0x0F, 0x00, 0x3F, 0xC3]);
            Eq("XOR #3 (ALT3) flips the bits", g.GetRegister(0), 0x0C);
            g = Exec([0xF0, 0xFF, 0xFF, 0x3F, 0x74]);
            Eq("BIC #4 (ALT3) clears bit 2", g.GetRegister(0), 0xFFFB);

            g = Exec([0xD1]);
            Eq("INC R1 from zero", g.GetRegister(1), 1);
            g = Exec([0xE1]);
            Check("DEC R1 from zero wraps and sets S", g.GetRegister(1) == 0xFFFF && Flags(g, "S"), Describe(g));

            g = Exec([0xF0, 0x0F, 0x0F, 0x4F]);
            Eq("NOT inverts the word", g.GetRegister(0), 0xF0F0);
            g = Exec([0xF0, 0xAB, 0x12, 0x4D]);
            Eq("SWAP exchanges the bytes", g.GetRegister(0), 0xAB12);
            g = Exec([0xF0, 0x03, 0x00, 0x03]);
            Check("LSR shifts out bit 0 to CY", g.GetRegister(0) == 1 && Flags(g, "C") && !Flags(g, "S"), Describe(g));
            g = Exec([0xF0, 0x00, 0x80, 0x04]);
            Check("ROL shifts bit 15 out to CY and the carry in (0)", g.GetRegister(0) == 0 && Flags(g, "C") && Flags(g, "Z"), Describe(g));
            g = Exec([0xF0, 0x03, 0x00, 0x97]);
            Check("ROR shifts bit 0 out to CY (carry in 0)", g.GetRegister(0) == 1 && Flags(g, "C"), Describe(g));
            g = Exec([0xF0, 0x00, 0x80, 0x96]);
            Check("ASR keeps the sign", g.GetRegister(0) == 0xC000 && Flags(g, "S") && !Flags(g, "C"), Describe(g));
            g = Exec([0xF0, 0xFF, 0xFF, 0x3D, 0x96]);
            Eq("DIV2 of -1 is 0", g.GetRegister(0), 0);
            g = Exec([0xF0, 0x06, 0x00, 0x3D, 0x96]);
            Eq("DIV2 of 6 is 3", g.GetRegister(0), 3);
            g = Exec([0xF0, 0x80, 0x00, 0x95]);
            Check("SEX extends bit 7 (S set)", g.GetRegister(0) == 0xFF80 && Flags(g, "S"), Describe(g));
            g = Exec([0xF0, 0xF0, 0x12, 0x9E]);
            Check("LOB keeps the low byte, S from its bit 7", g.GetRegister(0) == 0x00F0 && Flags(g, "S"), Describe(g));
            g = Exec([0xF0, 0xF0, 0x12, 0xC0]);
            Check("HIB keeps the high byte, S from its bit 7", g.GetRegister(0) == 0x0012 && !Flags(g, "S"), Describe(g));
            g = Exec([0xF7, 0x34, 0x12, 0xF8, 0x78, 0x56, 0x70]);
            Eq("MERGE takes the high byte of R7 and of R8", g.GetRegister(0), 0x1256);
            g = Exec([0xA1, 0x80]);
            Eq("IBT sign-extends its byte", g.GetRegister(1), 0xFF80);
            g = Exec([0xF4, 0x34, 0x12, 0x24, 0x13]);
            Eq("WITH R4 then TO R3 is MOVE R3,R4", g.GetRegister(3), 0x1234);
            g = Exec([0xF4, 0x80, 0x00, 0x25, 0xB4]);
            Check("WITH R5 then FROM R4 is MOVES R5,R4 (OV from bit 7)", g.GetRegister(5) == 0x0080 && Flags(g, "OV") && !Flags(g, "Z"), Describe(g));
            g = Exec([0xF3, 0x80, 0x00, 0xB3, 0x15, 0x95]);
            Eq("FROM R3 and TO R5 select SEX R5,R3", g.GetRegister(5), 0xFF80);
            g = Exec([0xF0, 0x00, 0x80, 0x3D, 0x96]);
            Check("DIV2 of 8000h is a signed shift (C from bit 0)", g.GetRegister(0) == 0xC000 && !Flags(g, "C"), Describe(g));
        }

        // ---- prefixes ----
        {
            var g = Exec([0xF0, 0x00, 0x80, 0x3D, 0x04]);
            Check("ALT1 on an opcode without an ALT1 variant is ignored (ROL runs)", g.GetRegister(0) == 0 && Flags(g, "C"), Describe(g));

            var ram = new byte[0x20000];
            g = Exec([0xF0, 0xAA, 0x00, 0xF1, 0x10, 0x00, 0x3F, 0x31], ram: ram);
            Check("ALT3 on STW without an ALT3 variant acts as ALT1 (STB: one byte)", ram[0x10] == 0xAA && ram[0x11] == 0, $"ram10 {ram[0x10]:X2} ram11 {ram[0x11]:X2}");

            g = Exec([0xF0, 0x01, 0x00, 0x3E, 0xDF]);
            Check("ALT2 DF sets RAMBR from Rs", g.GetRegister(0) == 1 && g.Running == false, Describe(g));
        }

        // ---- branches, delay slot, loops, jumps ----
        {
            var g = Exec([0x05, 0x02, 0xD2, 0x00, 0xD3]);
            Check("BRA: the byte after it runs, then the jump lands 2 bytes further", g.GetRegister(2) == 1 && g.GetRegister(3) == 1, Describe(g));

            g = Exec([0xF0, 0x00, 0x00, 0x50, 0x08, 0x02, 0xD2, 0xD3]);
            Check("BNE not taken: the next bytes run in order", g.GetRegister(2) == 1 && g.GetRegister(3) == 1, Describe(g));

            g = Exec([0xF0, 0x00, 0x00, 0x50, 0x09, 0x02, 0xD2, 0xD3]);
            Check("BEQ taken: its delay byte runs, the byte after the skipped one does not", g.GetRegister(2) == 1 && g.GetRegister(3) == 0, Describe(g));

            g = Exec([0xFC, 0x03, 0x00, 0xFD, 0x06, 0x80, 0xD0, 0x3C, 0x01]);
            Check("LOOP counts R12 down and runs the body 3 times", g.GetRegister(0) == 3 && g.GetRegister(12) == 0, Describe(g));

            g = Exec([0xF8, 0x0A, 0x80, 0x98, 0xD2, 0xD3, 0x00, 0x00, 0x00, 0x00, 0xD4]);
            Check("JMP R8: its delay byte runs, the skipped bytes do not, the target does", g.GetRegister(2) == 1 && g.GetRegister(3) == 0 && g.GetRegister(4) == 1, Describe(g));

            g = Exec([0x91]);
            Eq("LINK #1 puts the address after it plus 1 in R11", g.GetRegister(11), 0x8002);

            // LJMP R8 (bank 1) to R1: the bank is the low byte of R8; bank 1 addresses the same 32 KB here
            var ljmp = new byte[] { 0xF8, 0x01, 0x00, 0xF1, 0x0A, 0x80, 0xB1, 0x3D, 0x98, 0xD2, 0xD4, 0x00 };
            g = Exec(ljmp);
            Check("LJMP sets PBR and jumps to R1 after its delay byte", g.GetRegister(2) == 1 && g.GetRegister(4) == 1 && g.ReadPort(0x3034, 0) == 1, Describe(g));
        }

        // ---- code cache ----
        {
            // the Super NES fills line 0 with STOPs; GO = 0 empties it, so the code at PBR:0000 (the ROM: INC R0 three times,
            // STOP) is fetched from ROM. Were the line kept, the stale STOP would run and R0 stay 0.
            var rom = new byte[0x8000];
            new byte[] { 0xD0, 0xD0, 0xD0, 0x00, 0x01 }.CopyTo(rom, 0);
            var g = new SnesSuperFx(4);
            g.Attach(rom, new byte[0x8000]);
            g.WritePort(0x303A, 0x18);
            for (int i = 0; i < 16; i++) g.WritePort(0x3100 + i, 0x00);
            g.WritePort(0x3030, 0x00);
            g.WritePort(0x301E, 0); g.WritePort(0x301F, 0);
            g.Run(1000);
            Check("a write of GO = 0 empties the code cache: the code is refetched from ROM (R0 = 3)", g.GetRegister(0) == 3 && !g.Running, Describe(g));
        }
        {
            var g = Exec([0x02, 0x00]);
            Check("CACHE sets CBR to R15 & FFF0h", g.ReadPort(0x303E, 0) == 0x00 && g.ReadPort(0x303F, 0) == 0x80, $"CBR {g.ReadPort(0x303F, 0):X2}{g.ReadPort(0x303E, 0):X2}");
            Eq("the cache holds the line's first byte after CACHE", g.ReadPort(0x3100, 0), 0x02);
            Eq("the cache holds the next byte", g.ReadPort(0x3101, 0), 0x00);

            g.WritePort(0x3030, 0); // SNES clears GO: CBR goes to 0 and the lines empty
            Check("a write of GO = 0 from the SNES resets CBR", g.ReadPort(0x303E, 0) == 0 && g.ReadPort(0x303F, 0) == 0, "");

            var code = new byte[32];
            code[0] = 0xD0; code[1] = 0xD0; code[2] = 0x00;
            var cg = new SnesSuperFx(4);
            cg.Attach(new byte[0x8000], new byte[0x20000]);
            for (int i = 0; i < 16; i++) cg.WritePort(0x3100 + i, code[i]);
            cg.WritePort(0x301E, 0); cg.WritePort(0x301F, 0);
            cg.Run(1000);
            Check("code written to 3100-32FF runs from PBR 0000-01FF (the last byte of a line marks it)", cg.GetRegister(0) == 2 && !cg.Running, Describe(cg));
        }

        // ---- ROM buffer and clock ----
        {
            var code = new byte[13];
            code[0] = 0xEF; code[1] = 0x00; code[12] = 0x5A;
            var g = Exec(code, setup: s => { s.WritePort(0x3039, 0); s.WritePort(0x301C, 0x0C); s.WritePort(0x301D, 0x80); });
            Eq("GETB reads [ROMBR:R14] zero-expanded", g.GetRegister(0), 0x5A);
            // from ROM the GETB's own fetch waits for the load (book II 7.1.2), 3 clocks, then 2 more for the fetch, GETB 1, STOP 3
            Eq("GETB right after the R14 write waits for the 3-clock ROM load (10.7 MHz)", g.Clock, 3 + 2 + 1 + 3);

            g = Exec(code, setup: s => { s.WritePort(0x3039, 1); s.WritePort(0x301C, 0x0C); s.WritePort(0x301D, 0x80); });
            Eq("the same read waits 5 clocks at 21.4 MHz (CLSR bit 0; a ROM fetch 5)", g.Clock, 5 + 4 + 1 + 5);
        }

        // ---- the ROM buffer is fetched when R14 changes, not when ROMBR does (fullsnes "ROM-Read-Data Cache") ----
        {
            var rom = new byte[0x10000];
            rom[0x000C] = 0x5A; // bank 0, 800Ch
            rom[0x800C] = 0xA5; // bank 1, 800Ch
            // IWT R14,#800Ch; IBT R0,#1; ROMB; TO R1 GETB; INC R14; DEC R14; TO R2 GETB; STOP
            byte[] prog = [0xFE, 0x0C, 0x80, 0xA0, 0x01, 0x3F, 0xDF, 0x11, 0xEF, 0xDE, 0xEE, 0x12, 0xEF, 0x00, 0x01];
            prog.CopyTo(rom, 0x100);
            var g = new SnesSuperFx(4);
            g.Attach(rom, new byte[0x8000]);
            g.WritePort(0x303A, 0x18);
            g.WritePort(0x301E, 0x00); g.WritePort(0x301F, 0x81);
            g.Run(2000);
            Eq("GETB after ROMB alone still reads the old bank's byte (bank 0: 5Ah)", g.GetRegister(1), 0x5A);
            Eq("INC / DEC of R14 refetch from the new bank (bank 1: A5h)", g.GetRegister(2), 0xA5);
        }

        // ---- the code cache has no bank: lines loaded at CBR serve any PBR (fullsnes "Code-Cache Loading Notes") ----
        {
            var rom = new byte[0x10000]; // bank 1's 0000-01FF (a mirror of its 8000h) is STOPs: from ROM, R0 would stay 0
            var g = new SnesSuperFx(4);
            g.Attach(rom, new byte[0x8000]);
            g.WritePort(0x303A, 0x18);
            byte[] code = [0xD0, 0xD0, 0x00, 0x01]; // INC R0; INC R0; STOP
            for (int i = 0; i < 16; i++) g.WritePort(0x3100 + i, i < code.Length ? code[i] : (byte)0x01);
            g.WritePort(0x3034, 0x01);
            g.WritePort(0x301E, 0); g.WritePort(0x301F, 0);
            g.Run(1000);
            Check("PBR 01h at 0000h runs the cache lines the Super NES wrote (R0 = 2)", g.GetRegister(0) == 2 && !g.Running, Describe(g));
        }

        // ---- GETBH / GETBL: the other byte comes from Rs (manual book II 9.36, 9.37) ----
        {
            var code = new byte[0x20];
            byte[] prog = [0xF2, 0xBD, 0x4A, 0xB2, 0x16, 0x3D, 0xEF, 0xB2, 0x17, 0x3E, 0xEF];
            prog.CopyTo(code, 0);
            code[0x1F] = 0x75;
            var g = Exec(code, setup: s => { s.WritePort(0x301C, 0x1F); s.WritePort(0x301D, 0x80); });
            Eq("GETBH with Sreg R2 = 4ABDh, Dreg R6 and the byte 75h gives 75BDh", g.GetRegister(6), 0x75BD);
            Eq("GETBL with Sreg R2 = 4ABDh, Dreg R7 and the byte 75h gives 4A75h", g.GetRegister(7), 0x4A75);
        }

        // ---- RAM: words, bytes, odd addresses, RAMBR, LM / SM / LMS ----
        {
            var ram = new byte[0x20000];
            var g = Exec([
                0xF0, 0x34, 0x12, 0xF1, 0x10, 0x00, 0x31,       // R0 = 1234h, R1 = 10h, STW (R1),R0
                0x3D, 0x41,                                      // LDB (R1) -> R0 = 34h
                0xF1, 0x11, 0x00, 0x41,                          // LDW at the odd address 11h -> R0 = 3412h
                0xF5, 0x57, 0x13, 0x3E, 0xF5, 0x40, 0x00,        // SM (40h),R5 = 1357h
                0x3D, 0xF6, 0x40, 0x00,                          // LM R6,(40h)
                0x3D, 0xA7, 0x08,                                // LMS R7,(10h)
            ], ram: ram);
            Eq("LDW at an odd address reads the aligned word with its bytes swapped", g.GetRegister(0), 0x3412);
            Check("STW stored the word low byte first at 10h", ram[0x10] == 0x34 && ram[0x11] == 0x12, $"{ram[0x10]:X2} {ram[0x11]:X2}");
            Check("SM stored R5 at 40h", ram[0x40] == 0x57 && ram[0x41] == 0x13, $"{ram[0x40]:X2} {ram[0x41]:X2}");
            Eq("LM loads R6 from 40h", g.GetRegister(6), 0x1357);
            Eq("LMS loads R7 from kk*2 (kk = 08h gives 10h)", g.GetRegister(7), 0x1234);

            ram = new byte[0x20000];
            g = Exec([0xF0, 0xCD, 0xAB, 0xF1, 0x21, 0x00, 0x31], ram: ram);
            Check("STW at odd 21h stores the swapped bytes (AB at 20h, CD at 21h)", ram[0x20] == 0xAB && ram[0x21] == 0xCD, $"{ram[0x20]:X2} {ram[0x21]:X2}");

            ram = new byte[0x20000];
            g = Exec([0xF0, 0x01, 0x00, 0x3E, 0xDF, 0xF1, 0x10, 0x00, 0x31], ram: ram);
            Check("RAMBR 1 (bank 71h): STW lands in the second 64 KB", ram[0x10010] == 0x01 && ram[0x10] == 0, $"{ram[0x10010]:X2} {ram[0x10]:X2}");
        }

        // ---- multiplies ----
        {
            var g = Exec([0xF0, 0xFE, 0x00, 0xF1, 0x03, 0x00, 0x81]);
            Eq("MULT signed bytes: -2 * 3 = -6", g.GetRegister(0), 0xFFFA);
            Check("MULT sets S", Flags(g, "S"), Describe(g));
            g = Exec([0xF0, 0xFE, 0x00, 0xF1, 0x03, 0x00, 0x3D, 0x81]);
            Eq("UMULT unsigned bytes: 254 * 3 = 762", g.GetRegister(0), 762);
            g = Exec([0xF0, 0x05, 0x00, 0x3E, 0x84]);
            Eq("MULT #4 (ALT2)", g.GetRegister(0), 20);
            g = Exec([0xF6, 0x00, 0x40, 0xF0, 0x00, 0x40, 0x9F]);
            Eq("FMULT: 4000h * 4000h >> 16 = 1000h", g.GetRegister(0), 0x1000);
            // IWT R4,#FFFFh; IWT R6,#4000h; IWT R0,#4000h; TO R4 FMULT: R4 gets the product (the GSUFMULT test program)
            g = Exec([0xF4, 0xFF, 0xFF, 0xF6, 0x00, 0x40, 0xF0, 0x00, 0x40, 0x14, 0x9F]);
            Eq("FMULT with Dreg = R4 writes R4 (1000h)", g.GetRegister(4), 0x1000);
            g = Exec([0xF6, 0x02, 0x00, 0xF0, 0xFF, 0xFF, 0x3D, 0x9F]);
            Eq("LMULT: -1 * 2 leaves the low word in R4", g.GetRegister(4), 0xFFFE);
            Eq("LMULT: the high word in Rd", g.GetRegister(0), 0xFFFF);

            var code = new byte[] { 0xF0, 0xFE, 0x00, 0xF1, 0x03, 0x00, 0x81, 0x00 };
            var std = Exec(code);
            var fast = Exec(code, setup: s => s.WritePort(0x3037, 0x20));
            Eq("CFGR MS0 makes MULT one clock faster (standard 2, fast 1)", std.Clock - fast.Clock, 1);
        }

        // ---- STOP, IRQ and the SNES side of the window ----
        {
            var g = Exec([0x00]);
            Check("STOP clears GO, raises IRQ and leaves R15 at its address + 1 (manual book II 5.2.1)", !g.Running && g.IrqRaised && g.GetRegister(15) == 0x8001, Describe(g));
            // BRA +4 (to 8006h) with STOP as its delay byte: R15 is the branch target + 1 (manual 5.2.1)
            g = Exec([0x05, 0x04, 0x00, 0x01, 0x01, 0x01, 0x00]);
            Eq("STOP in a branch's delay byte leaves R15 at the target + 1 (8007h)", g.GetRegister(15), 0x8007);
            Check("reading SFR's high byte gives IRQ and clears it", (g.ReadPort(0x3031, 0) & 0x80) != 0 && !g.IrqRaised, "");

            g = Exec([0xD0, 0xD0, 0x00]);
            Eq("R0 reads back through 3000 (low) and 3001 (high)", g.ReadPort(0x3000, 0) | g.ReadPort(0x3001, 0) << 8, g.GetRegister(0));
        }

        // ---- pixels: PLOT, RPIX, COLOR, GETC, CMODE, the pixel cache, the screen layouts (SnesSuperFx.Pixels.cs) ----
        {
            // SCMR: bits 0-1 the depth (0 = 2, 1 = 4, 3 = 8 bpp), bits 2 and 5 the height, 18h = RON and RAN
            byte[] Plots(int n) => Enumerable.Repeat((byte)0x4C, n).ToArray();
            byte[] Prog(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
            byte[] Color(int c) => [0xA0, (byte)c, 0x4E];        // IBT R0,#c; COLOR
            byte[] Cmode(int m) => [0xA0, (byte)m, 0x3D, 0x4E];  // IBT R0,#m; CMODE
            byte[] Rpix = [0x3D, 0x4C];

            var ram = new byte[0x20000];
            var g = Exec(Prog(Color(5), Plots(8)), ram: ram, setup: s => s.WritePort(0x303A, 0x19));
            Check("PLOT 4 bpp: a full row of colour 5 goes to RAM as planes 0-3 (FF 00 at +0/+1, FF 00 at +10h/+11h)",
                ram[0] == 0xFF && ram[1] == 0x00 && ram[0x10] == 0xFF && ram[0x11] == 0x00, Hex(ram, 0, 2) + " " + Hex(ram, 0x10, 2));
            Eq("PLOT moves R1 on by one per pixel", g.GetRegister(1), 8);

            ram = new byte[0x20000];
            Exec(Prog(Color(0xA5), Plots(8)), ram: ram, setup: s => s.WritePort(0x303A, 0x1B));
            Check("PLOT 8 bpp: colour A5h in the eight plane bytes (pairs at +0, +10h, +20h, +30h)",
                Hex(ram, 0, 2) + Hex(ram, 0x10, 2) + Hex(ram, 0x20, 2) + Hex(ram, 0x30, 2) == "FF00FF0000FF00FF",
                Hex(ram, 0, 2) + Hex(ram, 0x10, 2) + Hex(ram, 0x20, 2) + Hex(ram, 0x30, 2));

            ram = new byte[0x20000];
            Exec(Prog(Color(2), Plots(8)), ram: ram, setup: s => s.WritePort(0x303A, 0x18));
            Check("PLOT 2 bpp: colour 2 sets plane 1 only", ram[0] == 0x00 && ram[1] == 0xFF && ram[0x10] == 0, Hex(ram, 0, 2));

            // one pixel stays in the primary cache until a PLOT in another row or RPIX
            ram = new byte[0x20000];
            ram[0] = 0x81;
            Exec(Prog([0xA1, 0x03], Color(1), Plots(1)), ram: ram, setup: s => s.WritePort(0x303A, 0x18));
            Eq("a lone PLOT stays in the pixel cache (RAM unchanged)", ram[0], 0x81);
            ram = new byte[0x20000];
            ram[0] = 0x81;
            g = Exec(Prog([0xA1, 0x03], Color(1), Plots(1), [0xA1, 0x03], Rpix), ram: ram, setup: s => s.WritePort(0x303A, 0x18));
            Eq("RPIX flushes the cache; the row is merged with RAM's other pixels (81h | 10h)", ram[0], 0x91);
            Eq("RPIX reads the pixel back (colour 1 at x = 3)", g.GetRegister(0), 1);
            ram = new byte[0x20000];
            Exec(Prog(Color(1), Plots(1), [0xA1, 0x08], Plots(1)), ram: ram, setup: s => s.WritePort(0x303A, 0x18));
            Check("a PLOT in the next character flushes the previous row and keeps its own", ram[0] == 0x80 && ram[0x100] == 0, $"{ram[0]:X2} {ram[0x100]:X2}");
            ram = new byte[0x20000];
            Exec(Prog(Color(1), Plots(1), [0xA1, 0x00, 0xA2, 0x01], Plots(1)), ram: ram, setup: s => s.WritePort(0x303A, 0x18));
            Check("a PLOT on the next line flushes the previous row", ram[0] == 0x80 && ram[2] == 0, $"{ram[0]:X2} {ram[2]:X2}");

            // character layouts: the address of the pixel at (8, 0), (0, 8), (128, 0) and (0, 3)
            int At(int scmr, int x, int y, int por = 0, int scbr = 0)
            {
                var r = new byte[0x20000];
                Exec(Prog(Cmode(por), Color(1), [0xA1, (byte)x, 0xA2, (byte)y], Plots(1), Rpix), ram: r,
                    setup: s => { s.WritePort(0x303A, (byte)scmr); s.WritePort(0x3038, (byte)scbr); });
                return Array.FindIndex(r, b => b != 0);
            }
            Eq("128 lines: (8, 0) is character 10h (2 bpp: 100h)", At(0x18, 8, 0), 0x100);
            Eq("160 lines (HT0): (8, 0) is character 14h", At(0x1C, 8, 0), 0x140);
            Eq("192 lines (HT1): (8, 0) is character 18h", At(0x38, 8, 0), 0x180);
            Eq("OBJ mode (HT0 + HT1): (8, 0) is character 1", At(0x3C, 8, 0), 0x10);
            Eq("OBJ mode: (0, 8) is character 10h", At(0x3C, 0, 8), 0x100);
            Eq("OBJ mode: (128, 0) is character 100h", At(0x3C, 128, 0), 0x1000);
            Eq("OBJ mode: (0, 128) is character 200h", At(0x3C, 0, 128), 0x2000);
            Eq("POR bit 4 forces OBJ mode over a 128-line SCMR", At(0x18, 8, 0, por: 0x10), 0x10);
            Eq("line 3 of a character is 2 x 3 bytes in", At(0x18, 0, 3), 6);
            Eq("16-colour characters are 32 bytes: (8, 0) in 128 lines at 200h", At(0x19, 8, 0), 0x200);
            Eq("SCBR adds 400h per step", At(0x18, 0, 0, scbr: 3), 0xC00);

            // CMODE: transparency, dither, high nibble, freeze-high
            ram = new byte[0x20000];
            ram[0] = 0x55;
            g = Exec(Prog(Color(0), Plots(1), [0xA1, 0x00], Rpix), ram: ram, setup: s => s.WritePort(0x303A, 0x18));
            Eq("colour 0 is not plotted without POR bit 0 (RAM keeps 55h)", ram[0], 0x55);
            g = Exec(Prog(Color(0), Plots(1)), setup: s => s.WritePort(0x303A, 0x18));
            Eq("a transparent PLOT still moves R1 on", g.GetRegister(1), 1);
            ram = new byte[0x20000];
            ram[0] = 0xFF;
            Exec(Prog(Cmode(1), Color(0), Plots(1), [0xA1, 0x00], Rpix), ram: ram, setup: s => s.WritePort(0x303A, 0x18));
            Eq("POR bit 0 plots colour 0 (bit 7 of FFh cleared)", ram[0], 0x7F);

            ram = new byte[0x20000];
            Exec(Prog(Cmode(2), Color(0x31), Plots(2), Rpix), ram: ram, setup: s => s.WritePort(0x303A, 0x19));
            Check("dither: (0,0) takes COLR's low nibble (1), (1,0) its high nibble (3)",
                ram[0] == 0xC0 && ram[1] == 0x40, Hex(ram, 0, 2));
            ram = new byte[0x20000];
            Exec(Prog(Cmode(2), Color(0x31), Plots(2), Rpix), ram: ram, setup: s => s.WritePort(0x303A, 0x1B));
            Check("dither is ignored in 8 bpp (both pixels 31h)", ram[0] == 0xC0 && ram[0x10] == 0x00 && ram[0x20] == 0xC0 && ram[0x21] == 0xC0, Hex(ram, 0, 2) + Hex(ram, 0x20, 2));
            ram = new byte[0x20000];
            Exec(Prog(Cmode(2), Color(0x01), Plots(2), Rpix), ram: ram, setup: s => s.WritePort(0x303A, 0x19));
            Eq("dither with a high nibble of 0 leaves (1,0) transparent", ram[0], 0x80);

            g = Exec(Prog(Cmode(4), Color(0xA0)));
            Eq("high nibble (POR bit 2): COLOR A0h stores AAh", g.ColorRegister, 0xAA);
            g = Exec(Prog(Color(0x50), Cmode(8), Color(0x3C)));
            Eq("freeze-high (POR bit 3): COLOR 3Ch after 50h keeps the 5 (5Ch)", g.ColorRegister, 0x5C);
            ram = new byte[0x20000];
            Exec(Prog(Color(0x50), Cmode(8), Plots(1), [0xA1, 0x00], Rpix), ram: ram, setup: s => s.WritePort(0x303A, 0x1B));
            Check("8 bpp with freeze-high: colour 50h counts as transparent (low nibble 0)", ram.All(b => b == 0), Hex(ram, 0, 2));
            g = Exec(Prog(Cmode(0x1F)));
            Eq("CMODE keeps Rs's low 5 bits", g.PlotOptions, 0x1F);

            var getc = new byte[0x20];
            getc[0] = 0xDF; getc[0x1F] = 0x96;
            g = Exec(getc, setup: s => { s.WritePort(0x301C, 0x1F); s.WritePort(0x301D, 0x80); });
            Eq("GETC loads COLR from [ROMBR:R14]", g.ColorRegister, 0x96);

            // RPIX waits for the row being written: 8 planes take longer than 2, the difference is the wait
            long Wait(int scmr)
            {
                var a = Exec(Prog(Color(1), Plots(8)), setup: s => s.WritePort(0x303A, (byte)scmr));
                var b = Exec(Prog(Color(1), Plots(8), Rpix), setup: s => s.WritePort(0x303A, (byte)scmr));
                return b.Clock - a.Clock;
            }
            Check("RPIX waits for the pixel cache's RAM write (8 bpp waits longer than 2 bpp)", Wait(0x1B) > Wait(0x18), $"8 bpp {Wait(0x1B)} 2 bpp {Wait(0x18)}");
        }

        BusChecks(Check, Eq); // SuperFxTest.Bus.cs
        TimingChecks(Check, Eq); // SuperFxTest.Timing.cs
        Check("the Super FX timing a console starts with is \"Match emulators\"", startDefault == SuperFxTiming.Emulators, startDefault.ToString());
        SnesSuperFx.DefaultTiming = startDefault;

        Console.WriteLine($"gsutest: {failed} of {total} failed");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Runs a program from 00:8000 of a 32 KB ROM image: the program's bytes, then a STOP when the program has none.
    /// The GSU starts through its own register window, as the SNES does.</summary>
    static SnesSuperFx Exec(byte[] code, byte[]? ram = null, Action<SnesSuperFx>? setup = null, int clocks = 20000)
    {
        var rom = new byte[0x8000];
        Array.Copy(code, rom, Math.Min(code.Length, rom.Length));
        var g = new SnesSuperFx(4);
        g.Attach(rom, ram ?? new byte[0x20000]);
        g.WritePort(0x303A, 0x18); // RON and RAN: the GSU has the ROM and RAM buses, as a game sets them before a start
        setup?.Invoke(g);
        g.WritePort(0x301E, 0x00);
        g.WritePort(0x301F, 0x80);
        g.Run(clocks);
        return g;
    }

    /// <summary>The flag by its letter: Z, C, S, OV.</summary>
    static bool Flags(SnesSuperFx g, string flag)
    {
        ushort bit = flag switch { "Z" => SnesSuperFx.FlagZ, "C" => SnesSuperFx.FlagCy, "S" => SnesSuperFx.FlagS, _ => SnesSuperFx.FlagOv };
        return (g.Sfr & bit) != 0;
    }

    static string Hex(byte[] b, int at, int n) => Convert.ToHexString(b, at, n);

    static string Describe(SnesSuperFx g) =>
        $"R0 {g.GetRegister(0):X4} R2 {g.GetRegister(2):X4} SFR {g.Sfr:X4} running {g.Running}";
}
