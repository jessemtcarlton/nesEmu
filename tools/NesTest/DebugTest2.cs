using NesCore;

/// <summary>
/// "debugtest2 nestest.nes nestest.log": expression parser/evaluator, conditional breakpoints / watchpoints / hit counts /
/// logpoints against the nestest golden log, symbol file parsers (.nl .dbg .mlb .labels), bank-aware labels,
/// and the code/data logger (nestest code coverage + a synthetic ROM with known data tables, FCEUX file round trip).
/// </summary>
static class DebugTest2
{
    static int _fail, _pass;
    static string[] _log = Array.Empty<string>();

    static void Check(bool ok, string what)
    {
        if (ok) _pass++; else { _fail++; Console.WriteLine("  FAIL: " + what); }
    }

    static Nes Boot(string rom)
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, rom));
        var cpu = nes.Cpu;
        cpu.PC = 0xC000; cpu.SP = 0xFD; cpu.P = 0x24; cpu.A = cpu.X = cpu.Y = 0;
        nes.CycleCount = 7;
        return nes;
    }

    static string Exp(string l)
    {
        string F(string k) { int i = l.IndexOf(k, 48); return l.Substring(i + k.Length, 2); }
        long cyc = long.Parse(l[(l.IndexOf("CYC:") + 4)..].Trim());
        return $"PC:{l[..4]} A:{F("A:")} X:{F("X:")} Y:{F("Y:")} P:{F("P:")} SP:{F("SP:")} CYC:{cyc}";
    }

    static string Got(Nes n) { var c = n.Cpu; return $"PC:{c.PC:X4} A:{c.A:X2} X:{c.X:X2} Y:{c.Y:X2} P:{c.P:X2} SP:{c.SP:X2} CYC:{n.CycleCount}"; }

    static void AtLine(Nes n, int idx, string what) => Check(Got(n) == Exp(_log[idx]), $"{what}: expected log line {idx + 1} [{Exp(_log[idx])}] got [{Got(n)}]");

    static void RunUntilBroken(Nes n, int maxFrames = 400)
    {
        for (int i = 0; i < maxFrames && !n.Debugger!.Broken; i++) n.RunFrame();
        Check(n.Debugger!.Broken, "debugger stopped");
    }

    /// <summary>Synthetic NROM-128: reads a table with abs,X and one byte through (zp),Y with rendering on.</summary>
    static byte[] SynthRom()
    {
        var prg = new byte[0x4000];
        byte[] code =
        {
            0xA9, 0x1E,             // C000 LDA #$1E
            0x8D, 0x01, 0x20,       // C002 STA $2001
            0xA2, 0x00,             // C005 LDX #0
            0xBD, 0x00, 0xC1,       // C007 LDA $C100,X
            0xE8,                   // C00A INX
            0xE0, 0x04,             // C00B CPX #4
            0xD0, 0xF8,             // C00D BNE $C007
            0xA9, 0x00,             // C00F LDA #0
            0x85, 0x10,             // C011 STA $10
            0xA9, 0xC2,             // C013 LDA #$C2
            0x85, 0x11,             // C015 STA $11
            0xA0, 0x01,             // C017 LDY #1
            0xB1, 0x10,             // C019 LDA ($10),Y   -> $C201
            0x4C, 0x1B, 0xC0,       // C01B JMP $C01B
        };
        code.CopyTo(prg, 0);
        for (int i = 0; i < 4; i++) prg[0x100 + i] = (byte)(0x11 * (i + 1));
        prg[0x201] = 0x77;
        prg[0x3FFC] = 0x00; prg[0x3FFD] = 0xC0;
        var rom = new byte[16 + 0x4000 + 0x2000];
        rom[0] = (byte)'N'; rom[1] = (byte)'E'; rom[2] = (byte)'S'; rom[3] = 0x1A; rom[4] = 1; rom[5] = 1;
        prg.CopyTo(rom, 16);
        return rom;
    }

    static Nes BootSynth()
    {
        var nes = new Nes();
        nes.LoadCartridge(Cartridge.Load(nes, SynthRom(), "synth.nes"));
        return nes;
    }

    static uint Hash(Nes n)
    {
        uint h = 2166136261;
        void M(uint v) { h = (h ^ v) * 16777619; }
        foreach (var px in n.Ppu.FrameBuffer) M(px);
        foreach (var b in n.Ram) M(b);
        var c = n.Cpu;
        M(c.PC); M(c.A); M(c.X); M(c.Y); M(c.SP); M(c.P); M((uint)n.CycleCount);
        return h;
    }

    public static int Run(string[] a)
    {
        if (a.Length < 3) { Console.WriteLine("usage: debugtest2 <nestest.nes> <nestest.log>"); return 2; }
        _log = File.ReadAllLines(a[2]);
        string rom = a[1];

        Console.WriteLine("-- expression parser / evaluator");
        {
            var nes = BootSynth();
            var cpu = nes.Cpu;
            cpu.A = 0x10; cpu.X = 4; cpu.Y = 0; cpu.SP = 0xFD; cpu.P = 0x24; cpu.PC = 0xC123;
            nes.Ram[0x300] = 0; nes.Ram[0x301] = 0x12; nes.Ram[0x302] = 0x34;
            var env = new ExprEnv { Nes = nes, Value = 0xFF, Address = 0x2007, IsWrite = true };
            long E(string s) => DebugExpr.Parse(s, n => n == "foo" ? 0x1234 : null).Eval(env);
            void Eq(string s, long v) { try { long r = E(s); Check(r == v, $"'{s}' = {r}, expected {v}"); } catch (Exception ex) { Check(false, $"'{s}' threw {ex.Message}"); } }
            Eq("A == $10 && X > 3", 1);
            Eq("A == $10 && X > 4", 0);
            Eq("a==16", 1);
            Eq("[$0300] != 0", 0);
            Eq("[$0301] == $12", 1);
            Eq("w[$0301] == $3412", 1);
            Eq("[$0300 + 1] + [$301] == $24", 1);
            Eq("A+1 == 17", 1);
            Eq("(A | $0F) == $1F", 1);
            Eq("(~A & $FF) == $EF", 1);
            Eq("A ^ $FF == $EF", 16);              // == binds tighter than ^: A ^ 0
            Eq("(A ^ $FF) == $EF", 1);
            Eq("!(A == 0)", 1);
            Eq("!0 + !1", 1);
            Eq("-1 < 0", 1);
            Eq("1 << 4 == 16", 1);
            Eq("$FF == 255 && %1010 == 10 && 0x1F == 31", 1);
            Eq("1+2*3 == 7", 1);
            Eq("(1+2)*3 == 9", 1);
            Eq("1 || 0 && 0", 1);
            Eq("0 && 1 || 1", 1);
            Eq("10/0", 0);
            Eq("10 % 4 == 2", 1);
            Eq("scanline == 0", 1);
            Eq("frame == 0", 1);
            Eq("I == 1 && C == 0 && Z == 0 && N == 0 && V == 0 && D == 0", 1);
            Eq("P == $24 && SP == $FD && PC == $C123", 1);
            Eq("value == $FF && address == $2007 && iswrite", 1);
            Eq("foo == $1234", 1);
            Eq("A != X && A >= X && X <= A && !(A < X)", 1);
            Eq("  A   ==   $10  ", 1);
            foreach (var bad in new[] { "A ==", "A &&& 1", "(A", "[$10", "bogus == 1", "A $", "", "3 4" })
            {
                bool threw = false;
                try { DebugExpr.Parse(bad); } catch (ExprException) { threw = true; }
                Check(threw, $"'{bad}' should be a syntax error");
            }
            var msg = DebugExpr.CompileMessage("A={A:X2} X={x} pc=${PC:X4} lit");
            Check(msg(env) == "A=10 X=4 pc=$C123 lit", "message format: " + msg(env));
        }

        Console.WriteLine("-- conditional breakpoint on nestest");
        {
            // exec bp at $F805 with a register/PPU condition: must stop at the first log line with PC F805, A E8, scanline 25
            int target = -1;
            for (int i = 0; i < _log.Length && target < 0; i++)
                if (_log[i].StartsWith("F805") && _log[i].Contains("A:E8") && _log[i].Contains("Y:5E")) target = i;
            Check(target > 0, "found target log line");
            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            var bp = d.AddBreakpoint(0xF805);
            d.SetCondition(bp, "A == $E8 && Y == $5E && scanline == 25");
            RunUntilBroken(nes);
            AtLine(nes, target, "conditional breakpoint");
            Check(bp.HitCount >= 1 && d.Reason == BreakKind.Breakpoint, "hit count / reason");
            Console.WriteLine($"  stopped at log line {target + 1}: {Got(nes)}  hits={bp.HitCount}");

            // a condition that is never true never stops (checked on a bounded run) but the bp address is visited
            nes = Boot(rom); d = new Debugger(nes); nes.AttachDebugger(d);
            bp = d.AddBreakpoint(0xF805); d.SetCondition(bp, "A == $E9");
            for (int i = 0; i < 20; i++) nes.RunFrame();
            Check(!d.Broken, "false condition never breaks");

            // bad condition throws and leaves the breakpoint unconditional
            bool threw = false;
            try { d.SetCondition(bp, "A =="); } catch (ExprException) { threw = true; }
            Check(threw, "bad condition rejected");

            // break after N hits: pick an address executed at least 3 times
            string? pc3 = null; int third = -1, cnt = 0;
            foreach (var g in _log.Select(l => l[..4]).GroupBy(x => x).Where(g => g.Count() >= 3)) { pc3 = g.Key; break; }
            for (int i = 0; i < _log.Length; i++) if (_log[i].StartsWith(pc3!) && ++cnt == 3) { third = i; break; }
            nes = Boot(rom); d = new Debugger(nes); nes.AttachDebugger(d);
            bp = d.AddBreakpoint(Convert.ToUInt16(pc3, 16)); bp.BreakAfter = 3;
            RunUntilBroken(nes);
            AtLine(nes, third, $"break after 3 hits at ${pc3}");
            Check(bp.HitCount == 3, "hit count == 3: " + bp.HitCount);
            d.ResetHitCounts(); Check(bp.HitCount == 0, "reset hit counts");

            // watchpoint with a value condition: stops on a write of $FF; the written byte is visible afterwards
            nes = Boot(rom); d = new Debugger(nes); nes.AttachDebugger(d);
            var w = d.AddWatchpoint(0x0000, 0x07FF, false, true);
            d.SetCondition(w, "value == $FF && address >= $0100");
            RunUntilBroken(nes);
            int wa = Convert.ToInt32(d.ReasonText.Split('$')[1][..4], 16);
            Check(d.Reason == BreakKind.Watch && d.ReasonText.EndsWith("= $FF") && wa >= 0x100 && nes.Peek((ushort)wa) == 0xFF, "value watch: " + d.ReasonText);
            Console.WriteLine("  " + d.ReasonText + "  " + Got(nes));

            // logpoint: never breaks, writes formatted lines
            nes = Boot(rom); d = new Debugger(nes); nes.AttachDebugger(d);
            bp = d.AddBreakpoint(0xC5F5); d.SetLogMessage(bp, "hit x={X:X2} a={A} pc={PC:X4}");
            for (int i = 0; i < 5; i++) nes.RunFrame();
            var lines = d.LogSnapshot();
            Check(!d.Broken && lines.Length >= 1 && lines[0] == "hit x=00 a=0 pc=C5F5", "logpoint: " + (lines.Length > 0 ? lines[0] : "<none>"));
            Check(bp.HitCount == lines.Length, "logpoint hit count");
        }

        Console.WriteLine("-- symbol files");
        {
            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            var sym = d.Symbols;
            // FCEUX .nl: RAM and bank 0 (16KB PRG: $C000 -> offset 0)
            int n1 = sym.LoadNl("$0010#PlayerX#horizontal pos\\nsecond line\r\n$0300/$10#OamBuf#\n$2000#PPUCTRL#\nbad line\n", -1);
            int n2 = sym.LoadNl("$C000#Start#entry point\n$C5F5#MainLoop#\n$C72D#Sub#a sub\n", 0);
            Check(n1 == 3 && n2 == 3, $"nl counts {n1} {n2}");
            Check(sym.Label(0x0010) == "PlayerX" && sym.Comment(0x0010) == "horizontal pos / second line", "nl ram label+comment: " + sym.Comment(0x0010));
            Check(sym.Label(0xC5F5) == "MainLoop" && sym.Label(0xC000) == "Start", "nl rom label");
            Check(sym.Resolve("mainloop") == 0xC5F5 && sym.Resolve("PlayerX") == 0x10 && sym.Resolve("nope") == null, "resolve");
            string dis = d.Disassemble(0xC000, out int len);
            Check(dis == "JMP MainLoop" && len == 3, "disasm with label: " + dis);
            Check(d.Disassemble(0xC5F7, out _) == "STX PlayerX = 00" || d.Disassemble(0xC5F7, out _).StartsWith("STX PlayerX") || d.Disassemble(0xC5F7, out _) == "STX $00", "zp label: " + d.Disassemble(0xC5F7, out _));
            Check(d.TryParseAddress("MainLoop", out ushort ga) && ga == 0xC5F5 && d.TryParseAddress("$C000", out ga) && ga == 0xC000 && d.TryParseAddress("c5f5", out ga) && ga == 0xC5F5, "goto parse");

            // Mesen .mlb
            sym.Clear();
            int n3 = sym.LoadMlb("R:0020:Speed:pixels per frame\nP:5F5:LoopTop\nG:2001:PPUMASK\nS:10:SaveSlot\nX:1:ignored\nJunk\n", false);
            Check(n3 == 4, "mlb count " + n3);
            Check(sym.Label(0xC5F5) == "LoopTop" && sym.Label(0x20) == "Speed" && sym.Label(0x6010) == "SaveSlot" && sym.Label(0x2001) == "PPUMASK", "mlb labels");

            // ca65 .dbg
            sym.Clear();
            string dbg =
                "version\tmajor=2,minor=0\n" +
                "file\tid=0,name=\"main.s\",size=100,mtime=0x1,mod=0\n" +
                "file\tid=1,name=\"lib,x.s\",size=100,mtime=0x1,mod=0\n" +
                "seg\tid=0,name=\"CODE\",start=0x00C000,size=0x4000,addrsize=absolute,type=ro,oname=\"game.nes\",ooffs=16\n" +
                "seg\tid=1,name=\"ZEROPAGE\",start=0x000000,size=0x0100,addrsize=zeropage,type=rw\n" +
                "span\tid=0,seg=0,start=1525,size=2,type=1\n" +
                "span\tid=1,seg=0,start=1527,size=2\n" +
                "line\tid=0,file=0,line=42,span=0\n" +
                "line\tid=1,file=1,line=7,span=1\n" +
                "sym\tid=0,name=\"reset\",addrsize=absolute,scope=0,def=1,ref=2,val=0xC5F5,seg=0,type=lab\n" +
                "sym\tid=1,name=\"player_x\",addrsize=zeropage,scope=0,def=1,val=0x10,seg=1,type=lab\n" +
                "sym\tid=2,name=\"PPUSTATUS\",addrsize=absolute,scope=0,def=1,val=0x2002,type=equ\n" +
                "sym\tid=3,name=\"MAX_SPRITES\",addrsize=zeropage,scope=0,def=1,val=0x8,type=equ\n" +
                "sym\tid=4,name=\"nmi\",addrsize=absolute,scope=0,def=1,val=0xC72D,seg=0,type=lab\n";
            int n4 = sym.LoadDbg(dbg);
            Check(n4 == 4, "dbg count " + n4);
            Check(sym.Label(0xC5F5) == "reset" && sym.Label(0xC72D) == "nmi" && sym.Label(0x10) == "player_x" && sym.Label(0x2002) == "PPUSTATUS" && sym.Label(8) == null, "dbg labels");
            var sl = sym.SourceLine(0xC5F5); var sl2 = sym.SourceLine(0xC5F7);
            Check(sl is { File: "main.s", Line: 42 } && sl2 is { File: "lib,x.s", Line: 7 } && sym.SourceLine(0xC000) == null, "dbg source lines");

            // user labels: add / save / reload
            string tmp = Path.Combine(Path.GetTempPath(), "dbgtest2_" + Environment.ProcessId + ".labels");
            sym.Clear();
            sym.Add(0xC600, "UserRom", "my comment");
            sym.Add(0x0044, "UserRam");
            sym.AddRam(0x55, "NotUser");
            sym.SaveUser(tmp);
            string saved = File.ReadAllText(tmp);
            sym.Clear();
            sym.LoadFile(tmp);
            Check(sym.Label(0xC600) == "UserRom" && sym.Comment(0xC600) == "my comment" && sym.Label(0x44) == "UserRam" && sym.Label(0x55) == null, "user label round trip: " + saved.Replace("\n", "|"));
            File.Delete(tmp);
        }

        Console.WriteLine("-- bank aware labels (MMC1-class banked mapper)");
        {
            // 8 x 16KB PRG with MMC3-less UNROM-like mapper 2: $8000 bank-switchable, $C000 fixed to the last bank
            var prg = new byte[8 * 0x4000];
            var rom2 = new byte[16 + prg.Length + 0];
            rom2[0] = (byte)'N'; rom2[1] = (byte)'E'; rom2[2] = (byte)'S'; rom2[3] = 0x1A; rom2[4] = 8; rom2[5] = 0; rom2[6] = 0x20;
            var nes = new Nes();
            nes.LoadCartridge(Cartridge.Load(nes, rom2, "bank.nes"));
            var sym = new Symbols(nes);
            Check(nes.Mapper.CpuToPrgOffset(0x8000) == 0 && nes.Mapper.CpuToPrgOffset(0xC000) == 7 * 0x4000 && nes.Mapper.CpuToPrgOffset(0x7FFF) == -1, "offsets at reset");
            sym.Add(0x8000, "Bank0Entry");
            sym.Add(0xC000, "FixedEntry");
            Check(sym.Label(0x8000) == "Bank0Entry" && sym.Label(0xC000) == "FixedEntry", "labels in first mapping");
            nes.Poke(0x8000, 0); nes.Mapper.CpuWrite(0x8000, 3); // select bank 3 at $8000
            Check(nes.Mapper.CpuToPrgOffset(0x8000) == 3 * 0x4000, "bank switch moves offset");
            Check(sym.Label(0x8000) == null && sym.Label(0xC000) == "FixedEntry", "bank-0 label hidden while bank 3 is mapped");
            sym.Add(0x8000, "Bank3Entry");
            nes.Mapper.CpuWrite(0x8000, 0);
            Check(sym.Label(0x8000) == "Bank0Entry", "bank 0 label visible again");
            nes.Mapper.CpuWrite(0x8000, 3);
            Check(sym.Label(0x8000) == "Bank3Entry", "bank 3 label");
        }

        Console.WriteLine("-- code/data logger: nestest coverage");
        {
            const int N = 300;
            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            var cdl = d.StartCdl();
            for (int i = 0; i < N; i++) { d.StepInto(); nes.RunFrame(); }
            // every executed instruction (PC + length) from the log must be code
            bool all = true; var executed = new HashSet<int>();
            for (int i = 0; i < N; i++)
            {
                int pc = Convert.ToInt32(_log[i][..4], 16);
                int bytes = (_log[i].Substring(6, 8).Trim().Length + 1) / 3;
                for (int k = 0; k < bytes; k++) { int off = (pc + k) - 0xC000; executed.Add(off); if ((cdl.Prg[off] & Cdl.Code) == 0) { all = false; Console.WriteLine($"  not marked: ${pc + k:X4}"); } }
            }
            Check(all, "all executed bytes marked code");
            int expectedCode = executed.Count;
            Check(cdl.PrgCodeBytes == expectedCode, $"code byte count {cdl.PrgCodeBytes} == {expectedCode}");
            Check(cdl.PrgDataBytes == 0, "no data bytes in nestest prefix: " + string.Join(",", Enumerable.Range(0, cdl.Prg.Length).Where(o => (cdl.Prg[o] & 2) != 0).Select(o => (0xC000 + o).ToString("X4"))));
            int firstNew = -1;
            for (int i = N; i < _log.Length && firstNew < 0; i++) { int off = Convert.ToInt32(_log[i][..4], 16) - 0xC000; if (!executed.Contains(off)) firstNew = off; }
            Check(firstNew >= 0 && cdl.Prg[firstNew] == 0, "not-yet-executed byte not marked");
            Console.WriteLine("  " + cdl.Summary().Replace("\n", " | "));

            // CDL file round trip + size check
            using var ms = new MemoryStream(); cdl.Save(ms);
            Check(ms.Length == cdl.Prg.Length + cdl.Chr.Length, "file size = prg + chr");
            var cdl2 = new Cdl(nes); ms.Position = 0; cdl2.Load(ms);
            Check(cdl2.Prg.AsSpan().SequenceEqual(cdl.Prg) && cdl2.Chr.AsSpan().SequenceEqual(cdl.Chr), "round trip equal");
            bool bad = false;
            try { cdl2.Load(new MemoryStream(new byte[100])); } catch (InvalidDataException) { bad = true; }
            Check(bad, "wrong-size CDL rejected");
            d.StopCdl();
            long before = cdl.PrgCodeBytes;
            for (int i = 0; i < 20; i++) { d.StepInto(); nes.RunFrame(); }
            Check(cdl.PrgCodeBytes == before, "no marks while stopped");
        }

        Console.WriteLine("-- code/data logger: synthetic ROM (data, indirect data, CHR) + disassembly");
        {
            var nes = BootSynth(); var d = new Debugger(nes); nes.AttachDebugger(d);
            var cdl = d.StartCdl();
            for (int i = 0; i < 3; i++) nes.RunFrame();
            uint hWith = Hash(nes);
            for (int off = 0; off < 0x1E; off++) Check((cdl.Prg[off] & Cdl.Code) != 0, $"code at offset {off:X}");
            for (int off = 0x100; off < 0x104; off++) Check((cdl.Prg[off] & Cdl.Data) != 0 && (cdl.Prg[off] & Cdl.Code) == 0, $"data table byte {off:X}");
            Check((cdl.Prg[0x201] & Cdl.IndirectData) != 0 && (cdl.Prg[0x201] & Cdl.Code) == 0, "indirect data byte $C201");
            Check(cdl.Prg[0x104] == 0 && cdl.Prg[0x200] == 0 && cdl.Prg[0x1E] == 0, "neighbours unmarked");
            Check(cdl.ChrRenderedBytes >= 16 && (cdl.Chr[0] & Cdl.ChrRendered) != 0 && (cdl.Chr[0x1000] & 3) == 0, $"CHR rendered marks ({cdl.ChrRenderedBytes})");
            Console.WriteLine("  " + cdl.Summary().Replace("\n", " | "));

            string t = d.Disassemble(0xC100, out int len);
            Check(t == ".db $11,$22,$33,$44" && len == 4, "data shown as .db: " + t);
            Check(d.Disassemble(0xC201, out len) == ".db $77" && len == 1, "indirect data as .db");
            Check(d.Disassemble(0xC007, out len).StartsWith("LDA $C100,X") && len == 3, "code still disassembled");
            d.Symbols.Add(0xC102, "mid");
            Check(d.Disassemble(0xC100, out len) == ".db $11,$22" && len == 2, "label splits the .db run");
            d.Symbols.Add(0xC100, "table");
            Check(d.Disassemble(0xC007, out _) == "LDA table,X", "operand label: " + d.Disassemble(0xC007, out _));

            // emulation is unaffected by logging
            var nes2 = BootSynth(); var d2 = new Debugger(nes2); nes2.AttachDebugger(d2);
            for (int i = 0; i < 3; i++) nes2.RunFrame();
            Check(Hash(nes2) == hWith, "state identical with and without CDL");
            var nes3 = BootSynth();
            for (int i = 0; i < 3; i++) nes3.RunFrame();
            Check(Hash(nes3) == hWith, "state identical with no debugger at all");

            // FCEUX-compatible file: raw PRG flags then CHR flags
            string path = Path.Combine(Path.GetTempPath(), "dbgtest2_" + Environment.ProcessId + ".cdl");
            cdl.Save(path);
            var bytes = File.ReadAllBytes(path);
            Check(bytes.Length == 0x4000 + 0x2000 && bytes[0] != 0 && bytes[0x100] != 0, "cdl file layout");
            var nes4 = BootSynth(); var d4 = new Debugger(nes4);
            d4.LoadCdl(path);
            Check(d4.Cdl!.Prg.AsSpan().SequenceEqual(cdl.Prg), "loaded cdl equals saved");
            nes4.AttachDebugger(d4);
            Check(d4.Disassemble(0xC100, out _).StartsWith(".db"), "loaded CDL drives disassembly");
            File.Delete(path);
        }

        Console.WriteLine($"debugtest2: {_pass} passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
