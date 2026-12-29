using NesEmu.Viewers;
using NesCore.Systems;

namespace NesEmu;

// Selftest, debug viewers phase 2: each shared viewer and the processor debugger opened on the Super NES, the GBA, the Mega Drive
// and the Master System (test ROMs from testroms/), each saved as a screenshot. The debugger is broken into, stepped once and closed;
// nothing polls screen pixels.
static partial class Program
{
    static int OtherSystemsViewers(MainForm form, EmulatorHost host, Action<Form, string> shot, Action<bool, string> check)
    {
        int fail = 0;
        var roms = new (string Tag, ConsoleSystem System, string Path)[]
        {
            ("snes", ConsoleSystem.SuperNes, System.IO.Path.Combine("testroms", "snes", "peterlemon", "PPU", "Mode7", "RotZoom", "RotZoom.sfc")),
            ("gba", ConsoleSystem.GameBoyAdvance, System.IO.Path.Combine("testroms", "gba", "jsmolka", "ppu", "stripes.gba")),
            ("md", ConsoleSystem.MegaDrive, System.IO.Path.Combine("testroms", "md", "240p", "240pSuite-1.21.bin")),
            ("sms", ConsoleSystem.MasterSystem, System.IO.Path.Combine("testroms", "sms", "vdptest", "VDPTEST.sms")),
        };
        foreach (var (tag, system, rel) in roms)
        {
            string? rom = FindUp(rel);
            if (rom == null) { Console.WriteLine($"selftest: viewers: {tag}: {rel} not found, skipped"); continue; }
            host.Paused = false;
            if (!form.OpenRom(rom)) { check(false, $"{tag}: {rel} opens"); fail++; continue; }
            Pump(300);
            check(host.RunningSystem == system, $"{tag}: the running system is {system} ({host.RunningSystem})");
            foreach (var item in new[] { "&Memory Viewer", "&Pattern Tables", "&Nametable (Background) Viewer", "&Audio Viewer", "&Debugger" })
                check(form.SystemItemOffered(item), $"{tag} offers {item.Replace("&", "")}");
            fail += OpenEachViewer(tag, new (string, Func<ViewerForm>)[]
            {
                ("memory", () => form.ShowMemory()), ("pattern", () => form.ShowPatterns()),
                ("nametable", () => form.ShowNametables()), ("audio", () => form.ShowAudio()),
            }, shot, check);
            fail += CpuDebuggerPass(form, host, tag, shot, check);
        }
        fail += NewerSystemsViewers(form, host, shot, check);
        return fail;
    }

    /// <summary>The shared viewers on newer cores: the Atari 7800 and Lynx test programs (BeamRacer's own, run through the
    /// plugin host) and a Virtual Boy game from the ROM sets when it is there; each viewer opened and saved as a screenshot.</summary>
    static int NewerSystemsViewers(MainForm form, EmulatorHost host, Action<Form, string> shot, Action<bool, string> check)
    {
        int fail = 0;
        var roms = new (string Tag, string Path)[]
        {
            ("a7800", System.IO.Path.Combine("tools", "NesTest", "fixtures", "atari", "box7800.a78")),
            ("lynx", System.IO.Path.Combine("tools", "NesTest", "fixtures", "atari", "box_lynx.lnx")),
            ("vb", @"X:\Emulators\Roms\Nintendo - Virtual Boy\Virtual Boy Wario Land (Japan, USA) (En).zip"),
        };
        foreach (var (tag, rel) in roms)
        {
            string? rom = System.IO.Path.IsPathRooted(rel) ? (File.Exists(rel) ? rel : null) : FindUp(rel);
            if (rom == null) { Console.WriteLine($"selftest: viewers: {tag}: {rel} not found, skipped"); continue; }
            host.Paused = false;
            if (!form.OpenRom(rom)) { check(false, $"{tag}: {System.IO.Path.GetFileName(rel)} opens"); fail++; continue; }
            Pump(300);
            foreach (var item in new[] { "&Pattern Tables", "&Nametable (Background) Viewer", "&Audio Viewer" })
            {
                bool offered = form.SystemItemOffered(item);
                check(offered, $"{tag} offers {item.Replace("&", "")}");
                if (!offered) fail++;
            }
            fail += OpenEachViewer(tag, new (string, Func<ViewerForm>)[]
            {
                ("pattern", () => form.ShowPatterns()), ("nametable", () => form.ShowNametables()), ("audio", () => form.ShowAudio()),
            }, shot, check);
        }
        return fail;
    }

    /// <summary>Opens the processor debugger, breaks, steps one instruction of each processor, saves a screenshot per processor and
    /// closes it: the session must end and the console run on.</summary>
    static int CpuDebuggerPass(MainForm form, EmulatorHost host, string tag, Action<Form, string> shot, Action<bool, string> check)
    {
        int bad = 0;
        void Check(bool ok, string what) { check(ok, what); if (!ok) bad++; }
        var v = form.ShowCpuDebugger();
        Pump(150);
        var session = host.CpuDebug;
        Check(v.Visible && session != null, $"{tag} debugger opens with a session");
        if (session == null) { v.Close(); Pump(20); return bad; }
        session.RequestBreak();
        Check(session.WaitForStop(3000), $"{tag} debugger: Break stops the console");
        Pump(100);
        int stops = session.StopCount;
        for (int i = 0; i < v.ProcessorCountForTest; i++)
        {
            v.SelectProcessorForTest(i);
            v.StepIntoForTest();
            bool stepped = session.WaitForStop(3000);
            if (!stepped && i > 0)
            {
                // a second processor the game holds (the Mega Drive's Z80 in reset): the console runs on until Break
                Console.WriteLine($"selftest: viewers: {tag} debugger: {v.ProcessorNameForTest} did not run within 3 s (held by the game); Break");
                session.RequestBreak();
                stepped = session.WaitForStop(3000);
            }
            Check(stepped && session.StopCount == stops + 1, $"{tag} debugger: Step Into on {v.ProcessorNameForTest} stops again (or Break does, when the game holds it)");
            stops = session.StopCount;
            Pump(100);
            v.SafeRefresh();
            Check(v.RefreshFailures == 0, $"{tag} debugger refreshes without an error");
            shot(v, $"viewer-{tag}-debugger-{i}");
        }
        // the extras: a hit count with a logpoint, the frame step, the code/data logger
        string? added = v.AddForTest(NesCore.Inspect.Cpu.CpuBreakKind.Exec, "0-FFFFFF", "", "4", "pc={PC}");
        Check(added == "Breakpoint added", $"{tag} debugger: a hit count with a logpoint is added ({added})");
        if (session.Raster != null)
        {
            long f0 = session.Raster.DebugFrame;
            v.RunToFrameForTest();
            Check(session.WaitForStop(3000) && session.Raster.DebugFrame == f0 + 1, $"{tag} debugger: Frame runs to the next frame");
        }
        if (session.CanLogCodeData)
        {
            var c = form.ShowCpuCdl();
            Pump(100);
            c.ToggleForTest();
            session.Continue();
            Pump(300);
            c.SafeRefresh();
            long code = session.Cdl?.Count(NesCore.Inspect.Cpu.CodeDataLog.Code) ?? 0;
            Check(session.Cdl is { Logging: true } && code > 0 && c.StatsForTest.StartsWith("LOGGING", StringComparison.Ordinal) && c.RefreshFailures == 0,
                $"{tag} code/data logger logs ({code} bytes of code)");
            shot(c, $"viewer-{tag}-cdl");
            c.Close();
            Pump(50);
        }
        v.Close();
        Pump(100);
        Check(host.CpuDebug == null, $"{tag} debugger: closing the window ends the session");
        return bad;
    }
}
