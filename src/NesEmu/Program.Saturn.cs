using NesCore.Inspect.Cpu;
using NesCore.Systems;
using SaturnCore;

namespace NesEmu;

static partial class Program
{
    /// <summary>
    /// The selftest's Saturn pass: BeamRacer's own test BIOS and disc (SaturnTestImages: no Sega code) opened through the main
    /// window; the system, the per-system menus with Emulation &gt; Saturn, the BIOS's program running (its counter in high work
    /// RAM), the processor debugger's two SH-2s, and a save state.
    /// </summary>
    static int SaturnSelfTest(MainForm form, EmulatorHost host, string outDir, Action<Form, string> shot)
    {
        int fail = 0;
        void Check(bool ok, string what) { if (!ok) { fail++; Console.Error.WriteLine("selftest: saturn: FAIL " + what); } }
        string bios = Path.Combine(outDir, "saturn-test-bios.bin"), iso = Path.Combine(outDir, "saturntest.iso");
        File.WriteAllBytes(bios, SaturnTestImages.Bios());
        File.WriteAllBytes(iso, SaturnTestImages.DiscIso());
        SaturnBiosFile.Chosen = bios;
        try
        {
            _selftestErrors = new();
            if (!OpenAndRun(form, host, iso, 120)) { Check(false, "open " + iso); return 98; }
            Check(host.RunningSystem == ConsoleSystem.Saturn && host.SaturnConsole != null, "an .iso with a Saturn header runs on the Saturn");
            Check(SystemMenusScoped(form, host, out var scopeWhy), "saturn: " + scopeWhy); // Program.CloseGame.cs
            uint count;
            lock (host.EmuLock) count = SaturnTestImages.Counter(host.SaturnConsole!);
            Check(count > 0, $"the BIOS's program runs (its counter in high work RAM: {count})");
            var cpus = (host.Core as ICpuDebugger)?.DebugCpus;
            Check(cpus is { Count: 2 } && cpus[0].Name == "Master SH-2" && cpus[1].Name == "Slave SH-2", "the processor debugger lists the two SH-2s");
            shot(form, "saturn-main");
            host.SaveState(9);
            long saved = host.FrameCounter;
            RunFrames(host, 60);
            host.LoadState(9);
            Check(host.FrameCounter == saved, "load state restores the frame");
            Check(_selftestErrors.Count == 0, "no errors");
        }
        // the test BIOS stays chosen for the rest of the run (the Close game pass reopens this disc; without it the window asked
        // for a BIOS and the run stopped at its time limit); the user's setting is not touched
        finally { _selftestErrors = null; host.Paused = true; }
        Console.WriteLine($"selftest: saturn pass {(fail == 0 ? "ok" : "FAILED")}");
        return fail == 0 ? 0 : 99;
    }
}
