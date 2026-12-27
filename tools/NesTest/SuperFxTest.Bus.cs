using SnesCore;

// gsutest, part 2: the Super FX on a cartridge (SnesSuperFx.Bus.cs, SnesCartridge.SuperFx.cs, Snes.SuperFx.cs): the header, the
// buses' ownership (RON / RAN, the dummy vectors, the waits), the register window's mirrors, STOP's IRQ through the console,
// the battery RAM, the clock against the master clock and a save state in the middle of a program. Every cartridge is built
// here: a 32 KB LoROM image with a header, a 65C816 program and a GSU program, no game bytes.
static partial class SuperFxTest
{
    static void BusChecks(Action<string, bool, string> check, Action<string, long, long> eq)
    {
        // ---- the chip alone: who has the buses ----
        {
            // a loop from ROM (IWT R12,#1000; MOVE R13,R15; LOOP; NOP; STOP)
            byte[] loop = [0xFC, 0xE8, 0x03, 0x2F, 0x1D, 0x3C, 0x01, 0x00, 0x01];
            var g = Chip(loop);
            g.WritePort(0x303A, 0x08); // RAN only: the SNES has the ROM
            g.WritePort(0x301E, 0x00); g.WritePort(0x301F, 0x80);
            g.Run(2000);
            check("RON clear: a GSU running from ROM waits (R12 not counted, still running)", g.Running && g.GetRegister(12) == 0, Describe(g));
            g.WritePort(0x303A, 0x18);
            g.Run(100000);
            check("RON set again: the GSU goes on and finishes", !g.Running && g.GetRegister(12) == 0 && g.GetRegister(13) == 0x8005, Describe(g));

            // code in the cache RAM needs neither bus (manual 6.1.2) unless it reads or writes data
            var c = Chip([]);
            WriteCache(c, [0xD0, 0xD0, 0x00, 0x01]);
            c.WritePort(0x301E, 0); c.WritePort(0x301F, 0);
            c.Run(1000);
            check("code in the cache runs with RON and RAN clear", !c.Running && c.GetRegister(0) == 2, Describe(c));
            var ram = new byte[0x8000];
            c = Chip([], ram);
            WriteCache(c, [0xF0, 0x34, 0x12, 0xF1, 0x10, 0x00, 0x31, 0x00, 0x01]); // IWT R0; IWT R1,#10h; STW (R1); STOP
            c.WritePort(0x301E, 0); c.WritePort(0x301F, 0);
            c.Run(1000);
            check("a store from the cache waits while RAN is clear", c.Running && ram[0x10] == 0, Describe(c));
            c.WritePort(0x303A, 0x08);
            c.Run(1000);
            check("and is done once RAN is set", !c.Running && ram[0x10] == 0x34, Describe(c));
            c = Chip([0x5A]);
            WriteCache(c, [0xEF, 0x00, 0x01]); // GETB; STOP
            c.WritePort(0x301C, 0x00); c.WritePort(0x301D, 0x80);
            c.WritePort(0x301E, 0); c.WritePort(0x301F, 0);
            c.Run(1000);
            check("GETB from the cache waits while RON is clear", c.Running && c.GetRegister(0) == 0, Describe(c));

            // the SNES's view of ROM and RAM while the GSU runs
            var rom = new byte[0x8000];
            loop.CopyTo(rom, 0);
            rom[0x7FEA] = 0x50; rom[0x7FEB] = 0x80;
            ram = new byte[0x8000];
            ram[0x10] = 0x42;
            g = new SnesSuperFx(4);
            g.Attach(rom, ram);
            g.WritePort(0x303A, 0x18);
            eq("GSU stopped: the SNES reads ROM (FFEAh)", g.Read(SnesSuperFx.RomRegister + 0x7FEA, 0xEE), 0x50);
            g.WritePort(0x301E, 0x00); g.WritePort(0x301F, 0x80);
            eq("GSU running with RON: FFEAh reads the dummy 08h", g.Read(SnesSuperFx.RomRegister + 0x7FEA, 0xEE), 0x08);
            eq("... FFEBh reads 01h (odd addresses)", g.Read(SnesSuperFx.RomRegister + 0x7FEB, 0xEE), 0x01);
            eq("... FFEEh reads 0Ch (the IRQ vector is 010Ch)", g.Read(SnesSuperFx.RomRegister + 0x7FEE, 0xEE), 0x0C);
            eq("... FFE4h reads 04h, FFE6h 00h", g.Read(SnesSuperFx.RomRegister + 0x7FE4, 0xEE) << 8 | g.Read(SnesSuperFx.RomRegister + 0x7FE6, 0xEE), 0x0400);
            eq("GSU running with RAN: RAM reads are open bus", g.Read(SnesSuperFx.RamRegister + 0x10, 0xEE), 0xEE);
            g.Write(SnesSuperFx.RamRegister + 0x11, 0x99);
            eq("... and RAM writes are lost", ram[0x11], 0);
            g.WritePort(0x303A, 0x00);
            eq("RON and RAN cleared while it runs: the SNES reads ROM again", g.Read(SnesSuperFx.RomRegister + 0x7FEA, 0xEE), 0x50);
            eq("... and RAM", g.Read(SnesSuperFx.RamRegister + 0x10, 0xEE), 0x42);
            g.Write(SnesSuperFx.RamRegister + 0x11, 0x99);
            eq("... and writes RAM", ram[0x11], 0x99);
            eq("the 6000-7FFF window is the first 8 KB of RAM (register RAM + 10h)", g.Peek(SnesSuperFx.RamRegister + 0x10, 0), 0x42);

            // the register window's mirrors (fullsnes, GSU-2)
            g = Chip([0xF0, 0x34, 0x12]);
            g.WritePort(0x303A, 0x18);
            g.WritePort(0x301E, 0x00); g.WritePort(0x301F, 0x80);
            g.Run(1000);
            eq("3040h mirrors R0's low byte", g.ReadPort(0x3040, 0xEE), 0x34);
            eq("3341h mirrors R0's high byte", g.ReadPort(0x3341, 0xEE), 0x12);
            eq("3020h mirrors SFR (3030h)", g.ReadPort(0x3020, 0xEE), g.ReadPort(0x3030, 0xEE));
            eq("347Bh mirrors VCR", g.ReadPort(0x347B, 0xEE), 4);
            eq("3500h is open bus", g.ReadPort(0x3500, 0xEE), 0xEE);
            eq("write-only 3037h (CFGR) reads 00h", g.ReadPort(0x3037, 0xEE), 0);
            g.WritePort(0x3074, 0x21);
            eq("a write to 3074h is PBR (mirror of 3034h)", g.ReadPort(0x3034, 0xEE), 0x21);
        }

        // ---- the cartridge ----
        {
            var cart = SnesCartridge.Parse(Cart([0x00]));
            check("header chipset 15h with FFBDh = 5: Super FX, 32 KB battery RAM, not refused", cart.Chip == SnesChip.SuperFx && cart.Sram.Length == 0x8000 && cart.HasBattery,
                $"{cart.Chip} RAM {cart.Sram.Length} battery {cart.HasBattery}");
            var big = new byte[0x200000];
            Cart([0x00]).CopyTo(big, 0);
            var s = new Snes();
            s.Load(big);
            eq("a 2 MB ROM is a GSU-2 (VCR 4)", s.SuperFx!.ReadPort(0x303B, 0), 4);
            s = new Snes();
            s.Load(Cart([0x00]));
            eq("a 32 KB ROM is a GSU-1 (VCR 1)", s.SuperFx!.ReadPort(0x303B, 0), 1);
            var noBattery = Cart([0x00]);
            noBattery[0x7FD6] = 0x14;
            check("chipset 14h: no battery", !SnesCartridge.Parse(noBattery).HasBattery, "");
            var old = Cart([0x00]);
            old[0x7FDA] = 0x01;
            eq("no extended header: 32 KB RAM", SnesCartridge.Parse(old).Sram.Length, 0x8000);
        }

        // ---- the console: a 65C816 program starts the GSU, reads ROM and RAM while it runs, waits for its IRQ ----
        {
            byte[] gsu = [0xFC, 0xE8, 0x03, 0x2F, 0x1D, 0x3C, 0x01, 0xA0, 0x42, 0x3E, 0xF0, 0x10, 0x00, 0x00, 0x01];
            var s = RunCart(gsu, frames: 3);
            byte W(int a) => (byte)s.PeekBus(a);
            check("the SNES read the dummy NMI vector (08 01) while the GSU ran", W(0) == 0x08 && W(1) == 0x01, $"{W(0):X2} {W(1):X2}");
            check("its read of 70:0010 while the GSU had the RAM did not see the GSU's value", W(2) != 0x42, $"{W(2):X2}");
            eq("STOP's IRQ reached the CPU: the handler read SFR's high byte with the IRQ bit", W(5), 0x80);
            eq("after the IRQ the SNES reads the GSU's store at 70:0010", W(3), 0x42);
            eq("after STOP the SNES reads the ROM's own vector at FFEAh (90h)", W(4), 0x90);
            check("the IRQ line dropped after the SFR read", !s.Cpu.IrqLine && !s.SuperFx!.IrqRaised, $"line {s.Cpu.IrqLine}");
            var bat = s.GetBatteryRam();
            check("the GSU's RAM is the battery RAM (.srm)", bat != null && bat.Length == 0x8000 && bat[0x10] == 0x42, bat == null ? "none" : $"{bat.Length} {bat[0x10]:X2}");
            eq("the bus peek shows ROM through the chip pages (00:8100)", s.PeekBus(0x008100), 0xFC);

            s = RunCart(gsu, frames: 3, cfgr: 0x80);
            check("CFGR bit 7 masks the IRQ: SFR has it, the CPU line does not", s.SuperFx!.IrqRaised && !s.Cpu.IrqLine && s.PeekBus(5) == 0x55, $"flag {s.SuperFx.IrqRaised} line {s.Cpu.IrqLine}");
        }

        // ---- the console: STOP's IRQ is taken before a 16-bit poll of SFR can clear it; the H/V IRQ in the refresh ----
        {
            // the CPU starts a GSU program that stops at once, then counts in work RAM without touching the chip. The chip is
            // caught up after every CPU instruction, so the IRQ comes within an instruction or two of STOP; caught up only at
            // the end of the scanline, the CPU would count on for up to a line.
            byte[] count =
            [
                0xA9, 0x18, 0x8D, 0x3A, 0x30,       // SCMR: RON, RAN
                0x9C, 0x37, 0x30, 0x9C, 0x39, 0x30, // STZ CFGR; STZ CLSR
                0x9C, 0x34, 0x30,                   // STZ PBR
                0x64, 0x10, 0x64, 0x05,             // STZ $10; STZ $05
                0xA9, 0x00, 0x8D, 0x1E, 0x30,       // R15 low
                0x58,                               // CLI
                0x2C, 0x12, 0x42, 0x50, 0xFB,       // BIT $4212; BVC: wait for an H-blank
                0x2C, 0x12, 0x42, 0x70, 0xFB,       // BIT $4212; BVS: wait for its end, so the GSU starts early in a line
                0xA9, 0x81, 0x8D, 0x1F, 0x30,       // R15 high: the GSU starts at 8100
                0xE6, 0x10, 0x80, 0xFC,             // INC $10; BRA the INC
            ];
            var rom = Cart([0x01, 0x00, 0x01]); // NOP; STOP
            count.CopyTo(rom, 0x40);
            new byte[] { 0xAD, 0x31, 0x30, 0xA5, 0x10, 0x85, 0x05, 0x40 }.CopyTo(rom, 0x80); // IRQ: LDA $3031; LDA $10; STA $05; RTI
            var s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(rom);
            for (int f = 0; f < 3; f++) s.RunFrame();
            check("STOP's IRQ reaches the CPU within 2 rounds of its counting loop", s.PeekBus(5) <= 2 && !s.SuperFx!.Running, $"count {s.PeekBus(5)}");

            // an H/V IRQ whose dot falls in the DRAM refresh (HTIME 8Ch: dot 574 of 536-575) still fires (Vortex sets it)
            byte[] timer =
            [
                0xA9, 0x8C, 0x8D, 0x07, 0x42, 0x9C, 0x08, 0x42, // HTIME 8Ch
                0xA9, 0x64, 0x8D, 0x09, 0x42, 0x9C, 0x0A, 0x42, // VTIME 100
                0x64, 0x07,                                     // STZ $07
                0xA9, 0x30, 0x8D, 0x00, 0x42,                   // NMITIMEN: H and V IRQ
                0x58,                                           // CLI
                0xCB, 0x80, 0xFD,                               // WAI; BRA the WAI
            ];
            rom = Cart([0x00]);
            timer.CopyTo(rom, 0x40);
            new byte[] { 0xAD, 0x11, 0x42, 0xE6, 0x07, 0x40 }.CopyTo(rom, 0x80); // IRQ: LDA $4211; INC $07; RTI
            s = new Snes();
            s.Apu.DiscardOutput = true;
            s.Load(rom);
            for (int f = 0; f < 4; f++) s.RunFrame();
            check("an HTIME inside the DRAM refresh raises the H/V IRQ once a frame", s.PeekBus(7) >= 2, $"IRQs {s.PeekBus(7)}");
        }

        // ---- the clock against the master clock, and a save state in the middle of a program ----
        {
            // R14 set first (the ROM buffer loads 42h from 8140h), 65536 PLOTs in a loop whose colour is the loop counter's low
            // byte (COLOR R12, so it differs from pixel to pixel), then GETB from the buffer, a store of it and STOP. A state saved
            // in the loop must carry the buffer and the pixel cache's part-filled row.
            var plots = new byte[0x41];
            new byte[] { 0xFE, 0x40, 0x81, 0xFC, 0x00, 0x00, 0x2F, 0x1D, 0x2C, 0x4E, 0x4C, 0x3C, 0x01, 0xEF, 0x3E, 0xF0, 0x10, 0x7F, 0x00, 0x01 }.CopyTo(plots, 0);
            plots[0x40] = 0x42;
            var slow = RunCart(plots, frames: 1, scmr: 0x19);
            var fast = RunCart(plots, frames: 1, scmr: 0x19, clsr: 1);
            double ratio = (double)fast.SuperFx!.Clock / slow.SuperFx!.Clock;
            check("CLSR 1 gives the GSU twice the clocks of CLSR 0 in the same frame", slow.SuperFx.Running && ratio is > 1.9 and < 2.1, $"{fast.SuperFx.Clock} / {slow.SuperFx.Clock} = {ratio:F3}");
            long master = 357368; // one NTSC frame's master clocks, roughly; the GSU started during the first frame
            check("at 10.7 MHz the GSU's clock is at most half the master clocks of the first frame", slow.SuperFx.Clock > 0 && slow.SuperFx.Clock < master / 2,
                $"{slow.SuperFx.Clock} of {master / 2}");

            // 128 rows of 256 PLOTs, each pixel plotted once in its row's colour (FROM R2; COLOR), then the same GETB, store and
            // STOP: a pixel lost from the cache at the save is never drawn again, so the bitmaps differ
            var rows = new byte[0x41];
            new byte[] { 0xFE, 0x40, 0x81, 0xF3, 0x80, 0x00, 0xFC, 0x00, 0x01, 0xA1, 0x00, 0x2F, 0x1D, 0xB2, 0x4E, 0x4C, 0x3C, 0x01,
                0xD2, 0xE3, 0x08, 0xF0, 0x01, 0xEF, 0x3E, 0xF0, 0x10, 0x7F, 0x00, 0x01 }.CopyTo(rows, 0);
            rows[0x40] = 0x42;
            // a frame's end with pixels waiting in the cache
            var a = RunCart(rows, frames: 1, scmr: 0x19);
            int frames = 1;
            while (PixFlags(a.SuperFx!) == 0 && frames < 4) { a.RunFrame(); frames++; }
            check("the program is still running with a part-filled pixel cache row at a frame's end", a.SuperFx!.Running && PixFlags(a.SuperFx) != 0,
                $"running {a.SuperFx.Running} flags {PixFlags(a.SuperFx):X2} after {frames} frames, R1 {a.SuperFx.GetRegister(1):X4} R2 {a.SuperFx.GetRegister(2):X4} R3 {a.SuperFx.GetRegister(3):X4} R15 {a.SuperFx.GetRegister(15):X4}");
            byte[] state = a.SaveState();
            var b = new Snes();
            b.Load(Cart(rows, scmr: 0x19));
            b.LoadState(state);
            check("a state loaded mid-program has the same GSU registers and clock", Same(a.SuperFx, b.SuperFx!), "");
            for (int f = 0; f < 10; f++) { a.RunFrame(); b.RunFrame(); }
            check("both consoles finish the program the same way (registers, clock, RAM, work RAM)", Same(a.SuperFx, b.SuperFx!) && a.StateHash() == b.StateHash() && !a.SuperFx.Running,
                $"running {a.SuperFx.Running} hash {a.StateHash():X8} {b.StateHash():X8}");
            check("the pixels in the cache at the save reach RAM the same way on both (the bitmap is equal and drawn)", a.GetBatteryRam()!.AsSpan(0, 0x7F00).SequenceEqual(b.GetBatteryRam()!.AsSpan(0, 0x7F00)) && a.GetBatteryRam()!.AsSpan(0, 0x4000).ContainsAnyExcept((byte)0),
                $"first difference at {a.GetBatteryRam()!.AsSpan(0, 0x7F00).CommonPrefixLength(b.GetBatteryRam()!.AsSpan(0, 0x7F00)):X4}");
            check("the program's store landed after the state round trip", b.GetBatteryRam()![0x7F10] == 0x42, "");
            var ms = new MemoryStream();
            a.SaveStateRaw(ms);
            var c = new Snes();
            c.Load(Cart(rows, scmr: 0x19));
            c.LoadStateRaw(ms.ToArray());
            check("the raw state (rewind, run-ahead, netplay) round-trips the chip", Same(a.SuperFx, c.SuperFx!), "");

            // the MSU-1 chip beside the Super FX game: its section follows the GSU state. A state saved with the chip loads with it and
            // the two consoles finish the program alike; a state saved without the chip loads into a game with the files at the chip's
            // power-on state (no section in the state)
            var files = () => new SnesMsuMedia("gsu", f => f == "gsu.msu" ? new MemoryStream(new byte[16]) : null);
            var withChip = new Snes { MsuMedia = files() };
            withChip.Apu.DiscardOutput = true;
            withChip.Load(Cart(rows, scmr: 0x19));
            for (int f = 0; f < 2; f++) withChip.RunFrame();
            withChip.Msu!.Write(4, 1); withChip.Msu.Write(5, 0);
            withChip.Msu.Write(7, 0x01);
            byte[] msuState = withChip.SaveState();
            var back = new Snes { MsuMedia = files() };
            back.Apu.DiscardOutput = true;
            back.Load(Cart(rows, scmr: 0x19));
            back.LoadState(msuState);
            check("a Super FX state saved with the MSU-1 files loads with the chip (the chip's track select and play come back)",
                back.Msu != null && back.Msu.SelectedTrack == withChip.Msu.SelectedTrack && back.Msu.PlayBit == withChip.Msu.PlayBit && Same(withChip.SuperFx!, back.SuperFx!),
                $"chip {back.Msu != null}");
            for (int f = 0; f < 10; f++) { withChip.RunFrame(); back.RunFrame(); }
            check("the Super FX state with the chip: both consoles then have the same state", withChip.StateHash() == back.StateHash(),
                $"hash {withChip.StateHash():X8} {back.StateHash():X8}");

            var bare = RunCart(rows, frames: 1, scmr: 0x19);
            byte[] bareState = bare.SaveState();
            var into = new Snes { MsuMedia = files() };
            into.Apu.DiscardOutput = true;
            into.Load(Cart(rows, scmr: 0x19));
            string? bareErr = null;
            try { into.LoadState(bareState); }
            catch (Exception e) { bareErr = e.GetType().Name + ": " + e.Message; }
            check("a Super FX state saved without the files loads into a game with them (the chip at power-on, the GSU as saved)",
                bareErr == null && into.Msu != null && !into.Msu.PlayBit && into.Msu.SelectedTrack == 0 && Same(bare.SuperFx!, into.SuperFx!),
                bareErr ?? "loaded");
        }

        // ---- a state with Super FX fields out of range is refused, and the console keeps its own ----
        {
            var plots = new byte[0x41];
            new byte[] { 0xFE, 0x40, 0x81, 0xFC, 0x00, 0x00, 0x2F, 0x1D, 0x2C, 0x4E, 0x4C, 0x3C, 0x01, 0xEF, 0x3E, 0xF0, 0x10, 0x7F, 0x00, 0x01 }.CopyTo(plots, 0);
            static void Set(object o, string name, object value) =>
                o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(o, value);
            static long Get(object o, string name) =>
                Convert.ToInt64(o.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(o),
                    System.Globalization.CultureInfo.InvariantCulture);
            var damages = new (string What, Action<SnesSuperFx> Damage)[]
            {
                ("Sreg 99", g => Set(g, "_sreg", 99)),
                ("Dreg -1", g => Set(g, "_dreg", -1)),
                ("RAM bank -1", g => Set(g, "_ramb", -1)),
                ("RAM bank 2", g => Set(g, "_ramb", 2)),
                ("4 registers", g => Set(g, "_r", new ushort[4])),
                ("a 3-byte code cache", g => Set(g, "_cache", new byte[3])),
                ("2 cache line bits", g => Set(g, "_cacheValid", new bool[2])),
                ("a 1-pixel cache row", g => Set(g, "_pix", new byte[1])),
                ("a ROM buffer ready in 10^15 clocks", g => Set(g, "_romReadyAt", Get(g, "_clock") + 1_000_000_000_000_000)),
                ("a pixel cache busy for 10^9 clocks", g => Set(g, "_pixBusyUntil", Get(g, "_clock") + 1_000_000_000)),
                ("10^15 master clocks owed", g => Set(g, "_masterOwed", 1_000_000_000_000_000L)),
                ("a schedule synced 10^12 clocks ahead", g => Set(g, "_masterSynced", Get(g, "_masterSynced") + 1_000_000_000_000)),
                ("an SBK address in bank 5", g => Set(g, "_lastRamAddr", 0x50000u)),
                ("a clock of -5", g => Set(g, "_clock", -5L)),
            };
            foreach (var (what, damage) in damages)
            {
                var src = RunCart(plots, frames: 1, scmr: 0x19);
                damage(src.SuperFx!);
                byte[] bad = src.SaveState();
                var dst = RunCart(plots, frames: 2, scmr: 0x19); // another moment: a load that went through would change the hash
                uint h = dst.StateHash();
                long clock = dst.SuperFx!.Clock;
                string got;
                try { dst.LoadState(bad); got = "loaded"; }
                catch (InvalidDataException) { got = "refused"; }
                catch (Exception e) { got = "threw " + e.GetType().Name; }
                check($"a state with {what} is refused and the console unchanged ({got})", got == "refused" && dst.StateHash() == h && dst.SuperFx.Clock == clock, "");
            }
            var okState = RunCart(plots, frames: 1, scmr: 0x19).SaveState();
            var ok = RunCart(plots, frames: 2, scmr: 0x19);
            try { ok.LoadState(okState); ok.RunFrame(); check("the state of an undamaged console still loads and runs", true, ""); }
            catch (Exception e) { check("the state of an undamaged console still loads and runs", false, $"{e.GetType().Name}: {e.Message}"); }
        }
    }

    static byte PixFlags(SnesSuperFx g) =>
        (byte)g.GetType().GetField("_pixFlags", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(g)!;

    static bool Same(SnesSuperFx x, SnesSuperFx y)
    {
        for (int r = 0; r < 16; r++) if (x.GetRegister(r) != y.GetRegister(r)) return false;
        return x.Sfr == y.Sfr && x.Clock == y.Clock && x.ColorRegister == y.ColorRegister && x.PlotOptions == y.PlotOptions;
    }

    static SnesSuperFx Chip(byte[] code, byte[]? ram = null)
    {
        var rom = new byte[0x8000];
        code.CopyTo(rom, 0);
        var g = new SnesSuperFx(4);
        g.Attach(rom, ram ?? new byte[0x8000]);
        return g;
    }

    static void WriteCache(SnesSuperFx g, byte[] code)
    {
        g.WritePort(0x3030, 0);
        for (int i = 0; i < 16; i++) g.WritePort(0x3100 + i, i < code.Length ? code[i] : (byte)0x01);
    }

    static Snes RunCart(byte[] gsu, int frames, byte cfgr = 0, byte clsr = 0, byte scmr = 0x18)
    {
        var s = new Snes();
        s.Apu.DiscardOutput = true;
        s.Load(Cart(gsu, cfgr, clsr, scmr));
        for (int f = 0; f < frames; f++) s.RunFrame();
        return s;
    }

    /// <summary>A 32 KB LoROM Super FX cartridge (chipset 15h, 32 KB battery RAM) whose 65C816 program, from work RAM, sets
    /// SCMR, CFGR and CLSR, starts the GSU program at 00:8100, reads 00:FFEA-FFEB and 70:0010 while it runs (into work RAM 0-2), waits for the
    /// IRQ (its handler stores SFR's high byte at 5), then reads 70:0010 and FFEA again (3 and 4).</summary>
    internal static byte[] Cart(byte[] gsu, byte cfgr = 0, byte clsr = 0, byte scmr = 0x18)
    {
        var rom = new byte[0x8000];
        // the reset code copies the rest to work RAM at 0200h and runs it there: while the GSU has the ROM, the Super NES
        // cannot run from it (it reads the dummy bytes), as the manual says games must arrange
        byte[] boot =
        [
            0x78, 0x18, 0xFB,                   // SEI; CLC; XCE (native)
            0xC2, 0x30,                         // REP #$30
            0xA2, 0x40, 0x80, 0xA0, 0x00, 0x02, // LDX #$8040; LDY #$0200
            0xA9, 0x3F, 0x00, 0x54, 0x00, 0x00, // LDA #63; MVN 00,00
            0xE2, 0x30,                         // SEP #$30 (8-bit A and X)
            0x4C, 0x00, 0x02,                   // JMP $0200
        ];
        boot.CopyTo(rom, 0);
        byte[] main =
        [
            0xA9, scmr, 0x8D, 0x3A, 0x30,       // SCMR
            0xA9, cfgr, 0x8D, 0x37, 0x30,       // CFGR
            0xA9, clsr, 0x8D, 0x39, 0x30,       // CLSR
            0x9C, 0x34, 0x30,                   // STZ PBR
            0xA9, 0x00, 0x8D, 0x1E, 0x30,       // R15 low
            0xA9, 0x81, 0x8D, 0x1F, 0x30,       // R15 high: the GSU starts at 8100
            0xAD, 0xEA, 0xFF, 0x85, 0x00,       // LDA $FFEA; STA $00
            0xAD, 0xEB, 0xFF, 0x85, 0x01,       // LDA $FFEB; STA $01
            0xAF, 0x10, 0x00, 0x70, 0x85, 0x02, // LDA $700010; STA $02
            0x58, 0xCB,                         // CLI; WAI
            0xAF, 0x10, 0x00, 0x70, 0x85, 0x03, // LDA $700010; STA $03
            0xAD, 0xEA, 0xFF, 0x85, 0x04,       // LDA $FFEA; STA $04
            0x80, 0xFE,                         // BRA *
        ];
        main.CopyTo(rom, 0x40);
        new byte[] { 0xAD, 0x31, 0x30, 0x85, 0x05, 0x40 }.CopyTo(rom, 0x80); // IRQ: LDA $3031; STA $05; RTI
        rom[0x90] = 0x40;                                                     // NMI: RTI
        gsu.CopyTo(rom, 0x100);
        System.Text.Encoding.ASCII.GetBytes("GSU BUS TEST         ").CopyTo(rom, 0x7FC0);
        rom[0x7FBD] = 0x05;  // expansion RAM 32 KB
        rom[0x7FD5] = 0x20;  // LoROM, slow
        rom[0x7FD6] = 0x15;  // ROM + GSU + RAM + battery
        rom[0x7FD7] = 0x08;
        rom[0x7FD9] = 0x01;
        rom[0x7FDA] = 0x33;  // extended header
        rom[0x7FDE] = 0xFF; rom[0x7FDF] = 0xFF; // checksum FFFFh, complement 0000h
        rom[0x7FEA] = 0x90; rom[0x7FEB] = 0x80; // native NMI 8090
        rom[0x7FEE] = 0x80; rom[0x7FEF] = 0x80; // native IRQ 8080
        rom[0x7FFC] = 0x00; rom[0x7FFD] = 0x80; // reset 8000
        return rom;
    }
}
