using MdCore;
using NesCore;
using NesCore.Achievements;
using NesCore.Systems;

/// <summary>
/// coretest on the Mega Drive core (the 240p test suite from testroms/md, on the American and the European console): determinism,
/// rewind, run-ahead, rollback netplay, movies with a power cycle, RAM search over the 68000's and the Z80's RAM and the
/// achievements map, through <see cref="IConsoleCore"/> only. The Game Boy checks are system-neutral and are reused.
/// </summary>
static partial class CoreTest
{
    static void MegaDriveCore()
    {
        string rom = Path.Combine("testroms", "md", "240p", "240pSuite-1.21.bin");
        if (!File.Exists(rom)) { Check(false, $"mega drive: missing {rom} (scripts/fetch-md-testroms.sh)"); return; }
        byte[] data = MdCartridge.Normalize(File.ReadAllBytes(rom));
        foreach (var (region, rate) in new[] { (MdRegion.Usa, Md.NtscFrameRate), (MdRegion.Europe, Md.PalFrameRate) })
        {
            Func<IConsoleCore?> make = () =>
            {
                var m = new Md { SampleRate = 48000, RegionOverride = region };
                m.Load(data, "240pSuite.bin");
                return m;
            };
            var probe = make()!;
            string sys = ConsoleSystems.Name(probe.System) + " " + region;
            for (int i = 0; i < 120; i++) probe.RunFrame();
            Check(probe.System == ConsoleSystem.MegaDrive && Math.Abs(probe.FrameRate - rate) < 1e-9 && probe.FrameWidth is 256 or 320
                && probe.FrameHeight is 224 or 240 && probe.AudioChannels == 2 && probe.Input.Ports.Count == 2 && probe.Input.FlagsOffset == 11
                && probe.Input.Ports[0].Buttons.Count == 12,
                $"{sys}: system, {probe.FrameRate:F4} fps, {probe.FrameWidth}x{probe.FrameHeight}, {probe.AudioChannels} channels, {probe.Input.Ports.Count} ports of {probe.Input.Ports[0].Buttons.Count} buttons, flags at byte 11");
            GbDeterminism(make, sys);
            StateFileMutations(make, sys, 40);
            GbRewind(make, sys);
            GbRunAhead(make, sys);
            GbNetplay(make, sys);
            GbMovies(make, sys);
            MdMemory(make()!, sys);
        }
    }

    static void MdMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var bus = core.FindMemory(MemoryKind.Bus)!;
        var ram = core.Memory.First(m => m.Name == "ram");
        ram.Poke(0x1235, 0x99);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0xFF1235);
        Check(found && bus.Peek(0xFF1235) == 0x99 && bus.Peek(0xE01235) == 0x99,
            $"{sys}: ram search finds a value poked at FF1235h, mirrored at E01235h ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        Check(ach.Peek(0x1234) == 0x99 && ach.Size == AchievementSession.MemoryMapSize(core.System),
            $"{sys}: achievements map: 68000 RAM byte-swapped at 0, {ach.Size:X} bytes as rcheevos' map");
        Check(AchievementSession.ConsoleId(core.System) == 1u, $"{sys}: RetroAchievements console id 1");
    }
}
