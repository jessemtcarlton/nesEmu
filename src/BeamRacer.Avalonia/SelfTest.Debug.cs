using NesCore.Inspect;
using NesEmu;

namespace BeamRacer.CrossPlatform;

// The Debug menu's debuggers and viewers. On the NES game: the debugger stops, steps one instruction and a frame, changes a
// register, adds and ticks off a breakpoint and a watch, takes a condition and refuses a bad one, toggles a breakpoint from
// the margin, writes a trace and runs on; the code/data logger logs, maps, saves and loads; the CPU / PPU status reads the
// console; the audio viewer solos a channel (the others muted in the core) and clears the mutes when it closes. On the Game
// Boy (dmg-acid2): the processor debugger stops, steps, lists its disassembly and registers, adds, toggles and removes
// breakpoints and refuses a bad address; closing it ends the host's session. Every window: a shot, the dark theme, tooltips
// by the house rules, no failed refresh.
static partial class SelfTest
{
    static void DebugChecks(AppSession session, TestUi ui, List<MenuNode> menus, string tag, string outDir)
    {
        var h = session.Host;
        var all = menus.SelectMany(m => m.All()).ToList();
        foreach (var (text, tool) in new[] { ("_Debugger…", ToolWindow.Debugger), ("_Code/Data Logger…", ToolWindow.Cdl), ("CPU / PPU _Status", ToolWindow.Status), ("_Audio viewer", ToolWindow.Audio),
            ("C_hip Debugger", ToolWindow.ChipDebugger), ("Chip _Studio…", ToolWindow.ChipStudio),
            ("Strict hardware _warnings & profiler…", ToolWindow.Strict) })
        {
            var node = all.FirstOrDefault(n => n.Text == text);
            node?.Click?.Invoke();
            Check(node != null && node.Enabled?.Invoke() != false && node.Visible?.Invoke() != false && ui.Tools.LastOrDefault() == tool,
                $"{tag}: {text.Replace("_", "", StringComparison.Ordinal)} is in the menus and opens its window");
        }
        NesDebuggerChecks(h, ui, outDir);
        CdlChecks(h, ui, outDir);
        StatusChecks(h);
        AudioViewerChecks(h, "NES");
        ChipDebuggerChecks(h, ui, "NES", outDir); // SelfTest.Chips.cs
        StrictChecks(session, all);
    }

    // Debug > Strict hardware mode and its window: the menu item turns the mode on (the setting kept), the window shows the warning
    // list instead of the "off" text, the profiler starts and reports by function, and the item turns it off again. The IDE servers'
    // items are there, unchecked; they are not started (a test run opens no port).
    static void StrictChecks(AppSession session, List<MenuNode> all)
    {
        var h = session.Host;
        var item = all.FirstOrDefault(n => n.Text == "_Strict hardware mode");
        var dap = all.FirstOrDefault(n => n.Text == "_IDE debug server");
        var gdb = all.FirstOrDefault(n => n.Text == "_GDB server");
        Check(dap != null && gdb != null && dap.Checked?.Invoke() == false && gdb.Checked?.Invoke() == false
            && dap.Label?.Invoke().Contains("port 4711", StringComparison.Ordinal) == true, $"Strict: the IDE and GDB server items are there, off ({dap?.Label?.Invoke()})");
        var w = new StrictWindow(h, session.Settings);
        w.Show();
        Pump();
        try
        {
            w.Tick();
            Check(w.WarningsShown == IdeToolsModel.StrictOff, "Strict: the window says the mode is off");
            item?.Click?.Invoke();
            Check(item != null && h.StrictMode && item.Checked?.Invoke() == true && session.Settings.StrictHardware, "Strict: the menu item turns strict hardware mode on and keeps the setting");
            w.Profile("start");
            long end = Interlocked.Read(ref h.FramesRun) + 30;
            PumpUntil(() => Interlocked.Read(ref h.FramesRun) >= end, 5000);
            w.Tick();
            Check(w.WarningsShown != IdeToolsModel.StrictOff && w.WarningsShown.Length > 0, $"Strict: the window shows the warnings ({w.WarningsShown.Split('\n')[0]})");
            w.Profile("report 60");
            Check(w.ProfileShown.Length > 0 && w.ProfileShown != IdeToolsModel.ProfilerHelp, $"Strict: the profiler reports ({w.ProfileShown.Split('\n')[0]})");
            w.Profile("stop");
            using (var shot = Shot(w, "avalonia-strict")) Check(shot != null && DarkCorner(shot), "Strict: drawn in the dark theme");
            TipsAudit(w, "Strict");
        }
        finally { w.Close(); Pump(); }
        item?.Click?.Invoke();
        Check(!h.StrictMode && !session.Settings.StrictHardware, "Strict: the item turns it off again");
    }

    static void NesDebuggerChecks(EmulatorHost h, TestUi ui, string outDir)
    {
        var w = new NesDebuggerWindow(h, ui);
        w.Show();
        Pump();
        var dbg = w.Debugger;
        try
        {
            Check(ReferenceEquals(h.Nes.Debugger, dbg), "NES debugger: the window attaches the shared debugger");
            w.TestCommand("break");
            bool stopped = PumpUntil(() => dbg.Broken, 3000);
            w.SafeRefresh();
            Check(stopped && w.StatusText.StartsWith("Stopped", StringComparison.Ordinal), $"NES debugger: Break stops the CPU ({w.StatusText})");
            if (!stopped) return;
            int stops = dbg.StopCount;
            ushort pc = h.Nes.Cpu.PC;
            w.TestCommand("into");
            bool stepped = PumpUntil(() => dbg.Broken && dbg.StopCount > stops, 3000);
            Check(stepped && h.Nes.Cpu.PC != pc, $"NES debugger: Step into runs one instruction (${pc:X4} -> ${h.Nes.Cpu.PC:X4})");
            long frame = h.Nes.Ppu.FrameCount;
            stops = dbg.StopCount;
            w.TestCommand("frame");
            Check(PumpUntil(() => dbg.Broken && dbg.StopCount > stops, 3000) && h.Nes.Ppu.FrameCount > frame, "NES debugger: Frame runs to the next frame and stops");
            w.TestSetRegister("A", "42");
            Check(h.Nes.Cpu.A == 0x42, $"NES debugger: a register typed while stopped reaches the CPU (A = ${h.Nes.Cpu.A:X2})");
            w.SafeRefresh();
            Check(w.StackText.StartsWith("01", StringComparison.Ordinal), "NES debugger: the stack shows from $0100 + SP");

            w.TestAdd("$C000", watch: false);
            w.TestAdd("$0000-$00FF", watch: true);
            w.SafeRefresh();
            var row0 = w.List.Cell(0, 0) + " " + w.List.Cell(0, 1);
            var row1 = w.List.Cell(1, 0) + " " + w.List.Cell(1, 1) + " " + w.List.Cell(1, 2);
            Check(dbg.Breakpoints.Count == 1 && dbg.Watchpoints.Count == 1 && w.List.RowCount() == 2 && row0.StartsWith("Execute $C000", StringComparison.Ordinal)
                && row1 == "Watch $0000-$00FF W", $"NES debugger: +BP and +Watch add their rows ({row0}; {row1})");
            w.TestTickRow(0);
            Check(!dbg.Breakpoints[0].Enabled && w.List.Ticked?.Invoke(0) == false, "NES debugger: unticking a row turns the breakpoint off");
            string? bad = w.SetProperties(dbg.Breakpoints[0], "A ==", "0", "");
            string? good = w.SetProperties(dbg.Breakpoints[0], "A == $10", "3", "");
            Check(bad != null && good == null && dbg.Breakpoints[0].Condition == "A == $10" && dbg.Breakpoints[0].BreakAfter == 3,
                $"NES debugger: a condition and a hit count are kept, a bad condition refused ({bad})");
            w.TestRemoveRow(1);
            w.TestRemoveRow(0);
            Check(dbg.Breakpoints.Count == 0 && dbg.Watchpoints.Count == 0, "NES debugger: Remove takes the selected rows away");

            using (Shot(w, "avalonia-debugger-nes")) { }
            int row = w.View.RowOf(h.Nes.Cpu.PC);
            w.View.Click(row, margin: true);
            Check(row >= 0 && dbg.FindBreakpoint(h.Nes.Cpu.PC) != null, $"NES debugger: a click in the margin of the PC's line sets a breakpoint (line {row})");
            w.View.Click(row, margin: true);
            Check(dbg.FindBreakpoint(h.Nes.Cpu.PC) == null, "NES debugger: a second click clears it");
            w.TestGoto("$C000");
            using (Shot(w, "avalonia-debugger-nes-goto")) { }
            Check(w.View.ShowsAddress(0xC000), "NES debugger: Go to shows the address in the disassembly");

            string trace = Path.Combine(Path.GetFullPath(outDir), "avalonia-nes.trace.log");
            w.StartTrace(trace);
            stops = dbg.StopCount;
            w.TestCommand("into");
            PumpUntil(() => dbg.Broken && dbg.StopCount > stops, 3000);
            lock (h.EmuLock) dbg.StopTrace();
            Check(File.Exists(trace) && new FileInfo(trace).Length > 0, "NES debugger: the trace writes the instructions run");

            using (var shot = Shot(w, "avalonia-debugger-nes")) Check(shot != null && DarkCorner(shot), "NES debugger: drawn in the dark theme");
            TipsAudit(w, "NES debugger");
            w.TestCommand("continue");
            Check(PumpUntil(() => !dbg.Broken, 2000), "NES debugger: Continue runs on");
            Check(w.RefreshFailures == 0, $"NES debugger: {w.RefreshFailures} failed refreshes");
        }
        finally
        {
            w.Close();
            Pump();
        }
        Check(h.Nes.Debugger == null && !dbg.Broken, "NES debugger: closing the window detaches the debugger and the game runs");
    }

    static void CdlChecks(EmulatorHost h, TestUi ui, string outDir)
    {
        var w = new CdlWindow(h, ui);
        w.Show();
        Pump();
        try
        {
            w.Toggle();
            long end = Interlocked.Read(ref h.FramesRun) + 30;
            PumpUntil(() => Interlocked.Read(ref h.FramesRun) >= end, 5000);
            for (int i = 0; i < 10; i++) w.SafeRefresh(); // the numbers and the map are redrawn every 8 refreshes while logging
            var cdl = w.Debugger.Cdl;
            bool mapped = w.Map.Pixels.Any(p => p != 0xFF18181C);
            Check(w.Debugger.CdlLogging && cdl != null && cdl.PrgCodeBytes > 0 && mapped && w.StatsText.StartsWith("LOGGING", StringComparison.Ordinal),
                $"code/data logger: logging marks code ({cdl?.PrgCodeBytes ?? 0} code bytes, logging {w.Debugger.CdlLogging}, map {mapped} {w.Map.ImageWidth}x{w.Map.ImageHeight}, stats {w.StatsText.Split('\n')[0]}) and the map shows it");
            string file = Path.Combine(Path.GetFullPath(outDir), "avalonia-nestest.cdl");
            w.SaveTo(file);
            int code = cdl?.PrgCodeBytes ?? 0;
            w.Toggle();
            lock (h.EmuLock) w.Debugger.Cdl?.Reset();
            w.LoadFrom(file);
            Check(File.Exists(file) && !w.Debugger.CdlLogging && w.Debugger.Cdl?.PrgCodeBytes == code, $"code/data logger: Save and Load keep the log ({w.StatusText})");
            using (var shot = Shot(w, "avalonia-cdl")) Check(shot != null && DarkCorner(shot), "code/data logger: drawn in the dark theme");
            TipsAudit(w, "Code/data logger");
            Check(w.RefreshFailures == 0, $"code/data logger: {w.RefreshFailures} failed refreshes");
        }
        finally
        {
            lock (h.EmuLock) if (w.Debugger.CdlLogging) w.Debugger.StopCdl();
            w.Close();
            Pump();
        }
    }

    static void StatusChecks(EmulatorHost h)
    {
        var w = new StatusWindow(h);
        w.Show();
        Pump();
        try
        {
            w.SafeRefresh();
            Check(w.Text.Contains("== CPU ==", StringComparison.Ordinal) && w.Text.Contains("Mapper    0", StringComparison.Ordinal) && w.Text.Contains("== Disassembly", StringComparison.Ordinal),
                "CPU / PPU status: the CPU, PPU, cartridge and disassembly are listed");
            using (var shot = Shot(w, "avalonia-status")) Check(shot != null && DarkCorner(shot), "CPU / PPU status: drawn in the dark theme");
            TipsAudit(w, "CPU / PPU status");
        }
        finally { w.Close(); Pump(); }
    }

    static void AudioViewerChecks(EmulatorHost h, string tag)
    {
        var snd = (ISoundInspector)InspectTarget.Of(h.Core)!;
        var w = new AudioViewerWindow(h);
        w.Show();
        Pump();
        try
        {
            int n = w.Channels;
            w.SetSolo(0, true);
            bool solo;
            lock (h.EmuLock) solo = !snd.SoundChannelMuted(0) && Enumerable.Range(1, n - 1).All(snd.SoundChannelMuted);
            Check(n > 1 && solo, $"{tag} audio viewer: Solo on channel 1 mutes the other {n - 1} in the core");
            w.SetSolo(0, false);
            w.SetMute(1, true);
            bool one;
            lock (h.EmuLock) one = snd.SoundChannelMuted(1) && !snd.SoundChannelMuted(0);
            Check(one, $"{tag} audio viewer: Mute on channel 2 mutes it alone");
            long end = Interlocked.Read(ref h.FramesRun) + 10;
            PumpUntil(() => Interlocked.Read(ref h.FramesRun) >= end, 3000);
            w.SafeRefresh();
            Check(w.Text.Length > 0, $"{tag} audio viewer: the sound hardware's registers are listed");
            using (var shot = Shot(w, "avalonia-audio-" + tag.ToLowerInvariant())) Check(shot != null && DarkCorner(shot), $"{tag} audio viewer: drawn in the dark theme");
            TipsAudit(w, tag + " audio viewer");
            Check(w.RefreshFailures == 0, $"{tag} audio viewer: {w.RefreshFailures} failed refreshes");
        }
        finally { w.Close(); Pump(); }
        bool clear;
        lock (h.EmuLock) clear = Enumerable.Range(0, snd.SoundChannelCount).All(c => !snd.SoundChannelMuted(c));
        Check(clear, $"{tag} audio viewer: closing clears the mutes");
    }

    /// <summary>Tools > Cheats on the Game Boy: offered, the window hints the Game Boy's codes, a GameShark code writes the RAM
    /// before each frame, and removing it leaves the list as it was.</summary>
    static void GameBoyCheatChecks(EmulatorHost h, TestUi ui)
    {
        Check(ToolWindows.Offered(ToolWindow.Cheats, h) && CheatEditing.System(h) == NesCore.Systems.ConsoleSystem.GameBoy,
            "cheats on the Game Boy: offered, and the list reads the Game Boy's codes");
        var w = new CheatsWindow(h, ui);
        w.Show();
        Pump();
        Check(w.CodeBox.Watermark == NesCore.CheatCodes.Hint(NesCore.Systems.ConsoleSystem.GameBoy), $"cheats on the Game Boy: the code box hints {w.CodeBox.Watermark}");
        int before = CheatEditing.List(h).Length;
        w.CodeBox.Text = "01A520C0";
        w.DescriptionBox.Text = "selftest gb";
        w.Add();
        var added = CheatEditing.List(h).FirstOrDefault(c => c.Description == "selftest gb");
        Check(added != null && w.Error.Length == 0, $"cheats on the Game Boy: a GameShark code is added ({added?.Describe()}{w.Error})");
        if (added != null)
        {
            if (!added.Enabled) CheatEditing.SetEnabled(h, added, true);
            WaitFrames(h, 3);
            byte held;
            lock (h.EmuLock) held = h.Core.Memory.First(m => m.Kind == NesCore.Systems.MemoryKind.Bus).Peek(0xC020);
            CheatEditing.Remove(h, added);
            Check(held == 0xA5 && CheatEditing.List(h).Length == before, $"cheats on the Game Boy: the code holds C020h (${held:X2}) and is removed");
        }
        w.Close();
        Pump();
    }

    /// <summary>The processor debugger on the Game Boy (dmg-acid2 next to the NES test ROM).</summary>
    static void CpuDebuggerChecks(AppSession session, AppCommands commands, TestUi ui, List<MenuNode> menus, string rom)
    {
        string gb = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(rom))!, "..", "gb", "acid2", "dmg-acid2.gb"));
        if (!File.Exists(gb)) { Console.WriteLine("selftest: processor debugger skipped (no testroms/gb/acid2/dmg-acid2.gb)"); return; }
        if (!commands.OpenGame(gb)) { Check(false, "processor debugger: dmg-acid2.gb opens"); return; }
        var h = session.Host;
        GameBoyCheatChecks(h, ui);
        var node = menus.SelectMany(m => m.All()).FirstOrDefault(n => n.Text == "_Debugger…");
        Check(node != null && node.Visible?.Invoke() != false && ToolWindows.Offered(ToolWindow.Debugger, h), "processor debugger: Debug > Debugger is offered on the Game Boy");
        var w = new CpuDebuggerWindow(h, ui);
        w.Show();
        Pump();
        try
        {
            var s = w.Session;
            Check(s != null && ReferenceEquals(h.CpuDebug, s) && w.ProcessorCount >= 1, $"processor debugger: the window opens a session ({w.ProcessorName})");
            if (s == null) return;
            s.RequestBreak();
            Check(s.WaitForStop(3000), "processor debugger: Break stops the console");
            Pump();
            int stops = s.StopCount;
            w.StepInto();
            Check(s.WaitForStop(3000) && s.StopCount == stops + 1, "processor debugger: Step into stops again");
            Pump();
            w.SafeRefresh();
            Check(w.Rows.Count == 40 && w.Rows.Any(r => r.IsPc) && w.RegistersText.Contains("cycles", StringComparison.Ordinal),
                $"processor debugger: 40 lines of disassembly with the PC's line, and the registers ({(w.Rows.Count > 0 ? w.Rows[0].Instruction : "")})");
            w.TestAdd(0, "0150", "");
            w.TestAdd(2, "C000-C0FF", "A == $10");
            w.SafeRefresh();
            Check(w.Breakpoints.Count == 2, $"processor debugger: an execute and a conditional write breakpoint are added ({string.Join("; ", w.Breakpoints)})");
            w.TestAdd(0, "nothex", "");
            Check(w.StatusText.StartsWith("The address is not hex", StringComparison.Ordinal), $"processor debugger: a bad address is refused ({w.StatusText})");
            w.TestToggleRow(0);
            w.SafeRefresh();
            Check(w.Breakpoints.Count == 3, "processor debugger: toggling a line adds an execute breakpoint there");
            w.TestToggleRow(0);
            w.TestRemoveRow(0);
            w.TestRemoveRow(0);
            w.SafeRefresh();
            Check(w.Breakpoints.Count == 0, $"processor debugger: toggling again and Remove clear them ({string.Join("; ", w.Breakpoints)})");
            // the extras: a hit count with a logpoint, the frame step, the trace filter, the code/data logger
            w.TestAdd(0, "0000-7FFF", "", "3", "A={A:X2}");
            w.SafeRefresh();
            Check(w.Breakpoints.Count == 1 && w.Breakpoints[0].BreakAfter == 3 && w.Breakpoints[0].LogMessage == "A={A:X2}",
                $"processor debugger: a hit count and a logpoint message are added ({string.Join("; ", w.Breakpoints)})");
            s.Continue();
            Thread.Sleep(150);
            Pump();
            s.RequestBreak();
            Check(s.WaitForStop(3000), "processor debugger: Break stops the console again");
            Pump();
            w.SafeRefresh();
            Check(w.LogText.Contains("SM83", StringComparison.Ordinal) && w.LogText.Contains("A=", StringComparison.Ordinal), $"processor debugger: the logpoint writes the log ({w.LogText.Split('\n')[0]})");
            w.TestRemoveRow(0);
            long frame = h.Core is NesCore.Inspect.Cpu.IDebugRaster r ? r.DebugFrame : -1;
            w.TestRunToFrame();
            Check(s.WaitForStop(3000) && h.Core is NesCore.Inspect.Cpu.IDebugRaster r2 && r2.DebugFrame == frame + 1, "processor debugger: Frame runs to the next frame");
            w.TestTraceFilter(0, "0000-3FFF", "");
            string tracePath = Path.Combine(_outDir, "avalonia-debugger-trace.txt");
            w.StartTrace(tracePath);
            Check(s.Tracing && s.TraceFilter is { HasRange: true } && w.StatusText.StartsWith("Tracing SM83, $0-$3FFF", StringComparison.Ordinal), $"processor debugger: the trace starts with its filter ({w.StatusText})");
            lock (h.EmuLock) s.StopTrace();
            Check(ToolWindows.Offered(ToolWindow.Cdl, h), "code/data logger: offered on the Game Boy");
            var cdl = new CpuCdlWindow(h, ui);
            cdl.Show();
            Pump();
            cdl.Toggle();
            s.Continue();
            Thread.Sleep(300);
            Pump();
            cdl.SafeRefresh();
            Check(ReferenceEquals(cdl.Session, s) && s.Cdl is { Logging: true } && cdl.StatsText.StartsWith("LOGGING", StringComparison.Ordinal) && s.Cdl.Count(NesCore.Inspect.Cpu.CodeDataLog.Code) > 0,
                $"code/data logger: logs the Game Boy's code through the debugger's session ({s.Cdl?.Count(NesCore.Inspect.Cpu.CodeDataLog.Code)} bytes of code)");
            string cdlPath = Path.Combine(_outDir, "avalonia-dmg-acid2.cdl");
            cdl.SaveTo(cdlPath);
            cdl.LoadFrom(cdlPath);
            Check(File.Exists(cdlPath) && cdl.StatusText.StartsWith("Loaded", StringComparison.Ordinal), $"code/data logger: saves and loads its .cdl ({cdl.StatusText})");
            TipsAudit(cdl, "Code/data logger");
            cdl.Close();
            Pump();
            s.RequestBreak();
            s.WaitForStop(3000);
            using (var shot = Shot(w, "avalonia-debugger-gb")) Check(shot != null && DarkCorner(shot), "processor debugger: drawn in the dark theme");
            TipsAudit(w, "Processor debugger");
            s.Continue();
            Check(w.RefreshFailures == 0, $"processor debugger: {w.RefreshFailures} failed refreshes");
        }
        finally { w.Close(); Pump(); }
        Check(h.CpuDebug == null, "processor debugger: closing the window ends the session");
        if (h.Core is ISoundInspector) AudioViewerChecks(h, "Game Boy");
        ChipDebuggerChecks(h, ui, "Game Boy", _outDir);
        commands.CloseGame();
    }
}
