using GbaCore;
using NesCore;
using NesCore.Systems;

/// <summary>
/// coretest on the real Game Boy Advance core (jsmolka's nes.gba from testroms/gba): determinism, rewind, run-ahead, rollback
/// netplay, movies with a power cycle, RAM search and the achievements map, through <see cref="IConsoleCore"/> only. The Game
/// Boy checks are system-neutral and are reused.
/// </summary>
static partial class CoreTest
{
    static void GameBoyAdvanceCore()
    {
        string rom = Path.Combine("testroms", "gba", "jsmolka", "nes", "nes.gba");
        if (!File.Exists(rom)) { Check(false, $"game boy advance: missing {rom} (scripts/fetch-gba-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        Func<IConsoleCore?> make = () =>
        {
            var g = new Gba { SampleRate = 48000, RtcStartTime = 1700000000 };
            g.Load(data);
            return g;
        };
        var probe = make()!;
        string sys = ConsoleSystems.Name(probe.System);
        probe.RunFrame();
        Check(probe.System == ConsoleSystem.GameBoyAdvance && Math.Abs(probe.FrameRate - 59.7275) < 1e-4 && probe.FrameWidth == 240
            && probe.FrameHeight == 160 && probe.AudioChannels == 2 && probe.Input.Ports.Count == 1
            && probe.Input.Ports[0].Buttons.Count == 10 && probe.Input.Ports[0].Buttons[3] == "Start" && probe.Input.FlagsOffset == 11,
            $"{sys}: system, {probe.FrameRate:F4} fps, 240x160, stereo, one 10-button port, flags at byte 11");
        GbDeterminism(make, sys);
        StateFileMutations(make, sys, 40);
        GbRewind(make, sys);
        GbRunAhead(make, sys);
        GbNetplay(make, sys);
        GbMovies(make, sys);
        GbaMemory(make()!, sys);
    }

    static void GbaMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var bus = core.FindMemory(MemoryKind.Bus)!;
        bus.Poke(0x02001042, 0x99);
        bus.Poke(0x03000010, 0x5A);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0x02001042);
        Check(found && bus.Peek(0x02041042) == 0x99, $"{sys}: ram search finds a value poked at 0x02001042, mirrored at 0x02041042 ({rs.Count} results)");
        var watch = new WatchList();
        var we = watch.Add(0x02001042, RamFormat.U8);
        watch.SetFrozen(core, we, true, 0x42);
        bus.Poke(0x02001042, 0x07);
        watch.ApplyTo(core, suspended: false);
        Check(WatchList.Read(core, we) == 0x42 && bus.Peek(0x02001042) == 0x42 && bus.Peek(0x00001042) != 0x42,
            $"{sys}: a frozen watch above $FFFF writes its own address (0x02001042 = {bus.Peek(0x02001042):X2})");
        watch.SetFrozen(core, we, false);
        bus.Poke(0x02001042, 0x99);
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        Check(ach.Peek(0x10) == 0x5A && ach.Peek(0x8000 + 0x1042) == 0x99 && ach.Size >= 0x48000,
            $"{sys}: achievements map: IWRAM at 0, EWRAM at 0x8000 ({ach.Size:X} bytes)");
    }
}
