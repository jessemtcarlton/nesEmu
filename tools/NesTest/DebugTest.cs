using NesCore;

/// <summary>
/// "debugtest nestest.nes nestest.log": exercises the Debugger API headlessly against the nestest golden log
/// (automation mode, starts at $C000): breakpoints, step into/over/out, run to cursor, watchpoints, scanline/frame
/// stepping, trace output, and that a run interrupted by a debugger ends bit-identical to an undisturbed run.
/// </summary>
static class DebugTest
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

    /// <summary>Runs until the debugger stops (bounded).</summary>
    static void RunUntilBroken(Nes n)
    {
        for (int i = 0; i < 200 && !n.Debugger!.Broken; i++) n.RunFrame();
        Check(n.Debugger!.Broken, "debugger stopped");
    }

    static uint StateHash(Nes n)
    {
        uint h = 2166136261;
        void M(uint v) { h = (h ^ v) * 16777619; }
        foreach (var px in n.Ppu.FrameBuffer) M(px);
        foreach (var b in n.Ram) M(b);
        var c = n.Cpu;
        M(c.PC); M(c.A); M(c.X); M(c.Y); M(c.SP); M(c.P);
        M((uint)n.CycleCount); M((uint)(n.CycleCount >> 32)); M((uint)n.Ppu.FrameCount);
        M((uint)n.Ppu.Scanline); M((uint)n.Ppu.Dot);
        return h;
    }

    public static int Run(string[] a)
    {
        if (a.Length < 3) { Console.WriteLine("usage: debugtest <nestest.nes> <nestest.log>"); return 2; }
        _log = File.ReadAllLines(a[2]);
        string rom = a[1];

        // index of first log line after `from` whose PC == pc
        int Next(int from, string pc) { for (int i = from + 1; i < _log.Length; i++) if (_log[i].StartsWith(pc)) return i; return -1; }

        Console.WriteLine("-- breakpoint + step into");
        {
            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            d.AddBreakpoint(0xC5F9);
            bool done = nes.RunFrame();
            Check(!done && d.Broken && d.Reason == BreakKind.Breakpoint, "break mid-frame on breakpoint");
            AtLine(nes, 3, "breakpoint $C5F9");
            Console.WriteLine("  stopped: " + d.ReasonText + "  " + Got(nes));
            for (int i = 4; i < 8; i++) { d.StepInto(); nes.RunFrame(); AtLine(nes, i, "step into"); }
            // a breakpoint on the current PC must not re-trigger immediately when continuing
            d.AddBreakpoint(nes.Cpu.PC);
            d.StepInto(); nes.RunFrame();
            AtLine(nes, 8, "step into with bp on previous pc");
        }

        Console.WriteLine("-- step over / step out / run to cursor");
        {
            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            d.AddBreakpoint(0xC5FD);                       // JSR $C72D
            RunUntilBroken(nes); AtLine(nes, 5, "at JSR");
            int ret = Next(5, "C600");
            d.StepOver(); RunUntilBroken(nes);
            AtLine(nes, ret, "step over JSR");
            Check(d.ReasonText == "Step over", "reason text: " + d.ReasonText);

            // step over a non-call = step into
            d.StepOver(); RunUntilBroken(nes);
            AtLine(nes, Next(ret, "C603"), "step over second JSR");

            // step into JSR then step out
            nes = Boot(rom); d = new Debugger(nes); nes.AttachDebugger(d);
            d.AddBreakpoint(0xC5FD); RunUntilBroken(nes);
            d.StepInto(); RunUntilBroken(nes); AtLine(nes, 6, "step into JSR -> $C72D");
            d.StepOut(); RunUntilBroken(nes);
            AtLine(nes, ret, "step out of subroutine");
            Console.WriteLine("  step out landed at " + Got(nes));

            // run to cursor
            nes = Boot(rom); d = new Debugger(nes); nes.AttachDebugger(d);
            d.RunToCursor(0xC603); RunUntilBroken(nes);
            AtLine(nes, Next(-1, "C603"), "run to cursor $C603");
            Check(d.Reason == BreakKind.Cursor, "cursor reason");

            // breakpoint hit inside a stepped-over call interrupts the step
            nes = Boot(rom); d = new Debugger(nes); nes.AttachDebugger(d);
            d.AddBreakpoint(0xC5FD); RunUntilBroken(nes);
            d.AddBreakpoint(0xC72D); d.StepOver(); RunUntilBroken(nes);
            Check(nes.Cpu.PC == 0xC72D && d.Reason == BreakKind.Breakpoint, "breakpoint inside step over wins");
            // disabled breakpoints do not fire
            d.FindBreakpoint(0xC72D)!.Enabled = false; d.Rebuild();
            d.AddBreakpoint(0xC600); d.Continue();
            RunUntilBroken(nes); Check(nes.Cpu.PC == 0xC600, "disabled breakpoint skipped, next one hit");
        }

        Console.WriteLine("-- watchpoints");
        {
            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            d.AddWatchpoint(0x0000, 0x0000, false, true);   // first write: STX $00 at $C5F7 (log line 3)
            RunUntilBroken(nes);
            AtLine(nes, 3, "write watch stops after the storing instruction");
            Check(d.Reason == BreakKind.Watch && d.ReasonText.Contains("write $0000"), "watch text: " + d.ReasonText);
            Console.WriteLine("  " + d.ReasonText + "  " + Got(nes));
            // range watch: next write in $10-$10 is STX $10
            d.Watchpoints.ToList().ForEach(d.RemoveWatchpoint);
            d.AddWatchpoint(0x0010, 0x0010, false, true);
            d.Continue(); RunUntilBroken(nes);
            AtLine(nes, 4, "range watch STX $10");
            // read watch on $10 fires on a later read
            d.Watchpoints.ToList().ForEach(d.RemoveWatchpoint);
            d.AddWatchpoint(0x0010, 0x0010, true, false);
            d.Continue(); RunUntilBroken(nes);
            Check(d.Reason == BreakKind.Watch && d.ReasonText.Contains("read $0010"), "read watch: " + d.ReasonText);
            Console.WriteLine("  " + d.ReasonText + "  " + Got(nes));
        }

        Console.WriteLine("-- scanline / frame stepping, user break");
        {
            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            d.BreakNow();
            int sl0 = nes.Ppu.Scanline;
            d.StepScanline(); RunUntilBroken(nes);
            Check(nes.Ppu.Scanline != sl0 && d.Reason == BreakKind.Scanline, $"scanline step {sl0}->{nes.Ppu.Scanline}");
            int sl1 = nes.Ppu.Scanline;
            d.StepScanline(); RunUntilBroken(nes);
            Check(nes.Ppu.Scanline == sl1 + 1 || nes.Ppu.Scanline == 0, $"next scanline {sl1}->{nes.Ppu.Scanline}");
            long f0 = nes.Ppu.FrameCount;
            d.StepFrame(); bool done = nes.RunFrame();
            Check(done && d.Broken && d.Reason == BreakKind.Frame && nes.Ppu.FrameCount == f0 + 1, "step frame");
            Console.WriteLine("  " + d.ReasonText);
            d.Continue(); d.RequestBreak(); nes.RunFrame();
            Check(d.Broken && d.Reason == BreakKind.User, "RequestBreak");
        }

        Console.WriteLine("-- trace logger");
        {
            string path = Path.Combine(Path.GetTempPath(), "nes_trace_test.log");
            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            d.StartTrace(path);
            nes.RunFrame(); nes.RunFrame();
            d.StopTrace();
            var tr = File.ReadAllLines(path);
            int bad = 0;
            for (int i = 0; i < 8991; i++)
            {
                string t = tr[i], l = _log[i];
                if (t[..4] != l[..4] || t[t.IndexOf(" A:")..t.IndexOf(" PPU:")] != l[l.IndexOf(" A:")..l.IndexOf(" PPU:")] || t[t.IndexOf("CYC:")..] != l[l.IndexOf("CYC:")..])
                    if (bad++ == 0) Console.WriteLine($"  trace line {i + 1}:\n   {t}\n   {l}");
            }
            Check(bad == 0, $"trace matches nestest log registers/cycles ({bad} bad lines)");
            File.Delete(path);
        }

        Console.WriteLine("-- bit-identical with debugger vs without");
        {
            const int N = 12;
            var plain = Boot(rom);
            while (plain.Ppu.FrameCount < N) plain.RunFrame();
            uint hPlain = StateHash(plain);

            var nes = Boot(rom); var d = new Debugger(nes); nes.AttachDebugger(d);
            d.AddBreakpoint(0xC5F9); d.AddBreakpoint(0xC72D);
            d.AddWatchpoint(0x0000, 0x07FF, true, true);
            d.BreakOnNmi = d.BreakOnIrq = d.BreakOnBrk = true;
            int stops = 0, k = 0;
            while (nes.Ppu.FrameCount < N)
            {
                nes.RunFrame();
                if (!d.Broken) continue;
                if (nes.Ppu.FrameCount >= N) break;
                stops++;
                switch (k++ % 5)   // vary how we resume
                {
                    case 0: d.Continue(); break;
                    case 1: d.StepInto(); break;
                    case 2: d.StepOver(); break;
                    case 3: d.StepOut(); break;
                    default: d.StepScanline(); break;
                }
                if (stops == 400) { d.BreakOnNmi = d.BreakOnIrq = d.BreakOnBrk = false; d.Watchpoints.ToList().ForEach(d.RemoveWatchpoint); d.Breakpoints.ToList().ForEach(b => d.RemoveBreakpoint(b.Address)); d.Continue(); }
            }
            Check(nes.Ppu.FrameCount == N, "reached frame N");
            uint hDbg = StateHash(nes);
            Console.WriteLine($"  {stops} stops; plain hash {hPlain:X8}, debugger hash {hDbg:X8}");
            Check(hPlain == hDbg, "state hash identical");

            // attached-but-idle debugger over many frames
            var p2 = Boot(rom); var n2 = Boot(rom); n2.AttachDebugger(new Debugger(n2));
            for (int i = 0; i < 30; i++) { p2.RunFrame(); n2.RunFrame(); }
            Check(StateHash(p2) == StateHash(n2), "idle attached debugger identical");
            // save states do not include debugger state
            var s1 = p2.SaveState(); var s2 = n2.SaveState();
            Check(s1.AsSpan().SequenceEqual(s2), "save state independent of debugger");
        }

        Console.WriteLine($"debugtest: {_pass} checks passed, {_fail} failed");
        return _fail == 0 ? 0 : 1;
    }
}
