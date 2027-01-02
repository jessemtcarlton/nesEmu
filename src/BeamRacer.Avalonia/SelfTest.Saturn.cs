using System.Diagnostics;
using NesCore.Inspect.Cpu;
using NesCore.Systems;
using NesEmu;
using SaturnCore;

namespace BeamRacer.CrossPlatform;

static partial class SelfTest
{
    /// <summary>The Saturn: BeamRacer's own test BIOS and disc (SaturnTestImages: no Sega code), the disc opened as a game; the
    /// BIOS's program runs (its counter in high work RAM), the menus follow it, Settings has its page, the processor debugger has
    /// the two SH-2s, and a state saved and loaded brings the frame back.</summary>
    static void SaturnChecks(AppSession session, AppCommands commands, List<MenuNode> menus, string outDir)
    {
        var host = session.Host;
        string bios = Path.Combine(outDir, "saturn-test-bios.bin"), iso = Path.Combine(outDir, "saturntest.iso");
        File.WriteAllBytes(bios, SaturnTestImages.Bios());
        File.WriteAllBytes(iso, SaturnTestImages.DiscIso());
        string? chosen = SaturnBiosFile.Chosen;
        SaturnBiosFile.Chosen = bios;
        try
        {
            if (!commands.OpenGame(iso)) { Check(false, "saturn: the test disc (.iso) opens"); return; }
            var sw = Stopwatch.StartNew();
            long start = Interlocked.Read(ref host.FramesRun);
            while (Interlocked.Read(ref host.FramesRun) < start + 120 && sw.Elapsed.TotalSeconds < 30) Thread.Sleep(10);
            uint count;
            lock (host.EmuLock) count = host.SaturnConsole is { } s ? SaturnTestImages.Counter(s) : 0;
            Check(host.RunningSystem == ConsoleSystem.Saturn && count > 0, $"saturn: an .iso with a Saturn header runs on the Saturn (its counter {count})");
            MenuScope(menus, ConsoleSystem.Saturn);
            Check(SettingsModel.Pages.Any(p => p.Id == "saturn" && p.Systems is { } sy && sy.Contains(ConsoleSystem.Saturn)), "saturn: Settings has a Saturn page");
            var cpus = (host.Core as ICpuDebugger)?.DebugCpus;
            Check(cpus is { Count: 2 } && cpus[0].Name == "Master SH-2" && cpus[1].Name == "Slave SH-2", "saturn: the processor debugger lists the two SH-2s");
            commands.SaveState();
            long saved = host.FrameCounter;
            long until = Interlocked.Read(ref host.FramesRun) + 30;
            sw.Restart();
            while (Interlocked.Read(ref host.FramesRun) < until && sw.Elapsed.TotalSeconds < 10) Thread.Sleep(10);
            commands.LoadState();
            long back = host.FrameCounter - saved; // the game keeps running while the counter is read, so it can be a frame or two off; 30 or more means the load did nothing
            Check(back is >= -2 and <= 2, $"saturn: load state restores the frame ({host.FrameCounter}, saved at {saved})");
        }
        finally { SaturnBiosFile.Chosen = chosen; }
    }
}
