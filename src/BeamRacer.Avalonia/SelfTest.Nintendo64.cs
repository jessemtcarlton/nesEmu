using System.Buffers.Binary;
using System.Diagnostics;
using N64Core;
using NesCore.Inspect.Cpu;
using NesCore.Systems;
using NesEmu;

namespace BeamRacer.CrossPlatform;

static partial class SelfTest
{
    /// <summary>The Nintendo 64: BeamRacer's own test cartridge (N64TestCartridge) in the .n64 byte order, opened as a game; it runs
    /// (its counter in RDRAM), the menus follow it, Settings has its page, the processor debugger has the VR4300 and the RSP, and
    /// a state saved and loaded brings the frame back.</summary>
    static void Nintendo64Checks(AppSession session, AppCommands commands, List<MenuNode> menus, string outDir)
    {
        var host = session.Host;
        string n64 = Path.Combine(outDir, "n64test.n64");
        File.WriteAllBytes(n64, N64TestCartridge.InOrder(N64TestCartridge.Build(), wordSwapped: true));
        if (!commands.OpenGame(n64)) { Check(false, "n64: the test cartridge (.n64) opens"); return; }
        var sw = Stopwatch.StartNew();
        long start = Interlocked.Read(ref host.FramesRun);
        while (Interlocked.Read(ref host.FramesRun) < start + 120 && sw.Elapsed.TotalSeconds < 30) Thread.Sleep(10);
        uint count;
        lock (host.EmuLock) count = host.N64 is { } m ? BinaryPrimitives.ReadUInt32BigEndian(m.Machine.Rdram.AsSpan(0x7000)) : 0;
        Check(host.RunningSystem == ConsoleSystem.Nintendo64 && count > 0, $"n64: a little-endian .n64 runs on the Nintendo 64 (its counter {count})");
        MenuScope(menus, ConsoleSystem.Nintendo64);
        Check(SettingsModel.Pages.Any(p => p.Id == "n64" && p.Systems is { } s && s.Contains(ConsoleSystem.Nintendo64)), "n64: Settings has a Nintendo 64 page");
        var cpus = (host.Core as ICpuDebugger)?.DebugCpus;
        Check(cpus is { Count: 2 } && cpus[0].Name == "VR4300" && cpus[1].Name == "RSP", "n64: the processor debugger lists the VR4300 and the RSP");
        commands.SaveState();
        long saved = host.FrameCounter;
        long until = Interlocked.Read(ref host.FramesRun) + 30;
        sw.Restart();
        while (Interlocked.Read(ref host.FramesRun) < until && sw.Elapsed.TotalSeconds < 10) Thread.Sleep(10);
        commands.LoadState();
        long back = host.FrameCounter - saved; // the game keeps running while the counter is read, so it can be a frame or two off; 30 or more means the load did nothing
        Check(back is >= -2 and <= 2, $"n64: load state restores the frame ({host.FrameCounter}, saved at {saved})");
    }
}
