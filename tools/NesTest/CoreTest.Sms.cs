using NesCore;
using NesCore.Achievements;
using NesCore.Systems;
using SmsCore;

/// <summary>
/// coretest on the Sega 8-bit core (FluBBa's VDP test from testroms/sms, run as a Master System and as a Game Gear): determinism,
/// rewind, run-ahead, rollback netplay, movies with a power cycle, RAM search and the achievements map, through
/// <see cref="IConsoleCore"/> only. The Game Boy checks are system-neutral and are reused.
/// </summary>
static partial class CoreTest
{
    static void SegaCores()
    {
        string rom = Path.Combine("testroms", "sms", "vdptest", "VDPTEST.sms");
        if (!File.Exists(rom)) { Check(false, $"sega: missing {rom} (scripts/fetch-sms-testroms.sh)"); return; }
        byte[] data = File.ReadAllBytes(rom);
        foreach (var (model, w, h, channels, ports) in new[] { (SmsModel.MasterSystem, 256, 192, 1, 2), (SmsModel.GameGear, 160, 144, 2, 1) })
        {
            Func<IConsoleCore?> make = () =>
            {
                var s = new Sms { SampleRate = 48000 };
                s.Load(data, model, "VDPTEST.sms");
                return s;
            };
            var probe = make()!;
            string sys = ConsoleSystems.Name(probe.System);
            probe.RunFrame();
            Check(probe.System == (model == SmsModel.GameGear ? ConsoleSystem.GameGear : ConsoleSystem.MasterSystem)
                && Math.Abs(probe.FrameRate - 3579545.0 / (228 * 262)) < 1e-4 && probe.FrameWidth == w && probe.FrameHeight == h
                && probe.AudioChannels == channels && probe.Input.Ports.Count == ports && probe.Input.FlagsOffset == 11
                && probe.Input.Ports[0].Buttons.Count == 7,
                $"{sys}: system, {probe.FrameRate:F4} fps, {probe.FrameWidth}x{probe.FrameHeight}, {probe.AudioChannels} channel(s), {probe.Input.Ports.Count} port(s), flags at byte 11");
            GbDeterminism(make, sys);
            GbRewind(make, sys);
            GbRunAhead(make, sys);
            GbNetplay(make, sys);
            GbMovies(make, sys);
            SmsMemory(make()!, sys);
        }
    }

    static void SmsMemory(IConsoleCore core, string sys)
    {
        for (int k = 0; k < 30; k++) { core.ApplyInput(GbScript(k)); core.RunFrame(); }
        var bus = core.FindMemory(MemoryKind.Bus)!;
        bus.Poke(0xC123, 0x99);
        var rs = RamSearch.ForCore(core);
        rs.FirstScan(RamFormat.U8, ScanCompare.Equal, 0x99);
        bool found = Enumerable.Range(0, rs.Count).Any(i => rs.Address(i) == 0xC123);
        Check(found && bus.Peek(0xE123) == 0x99, $"{sys}: ram search finds a value poked at 0xC123, mirrored at 0xE123 ({rs.Count} results)");
        var ach = core.FindMemory(MemoryKind.Achievements)!;
        Check(ach.Peek(0x123) == 0x99 && ach.Size == AchievementSession.MemoryMapSize(core.System),
            $"{sys}: achievements map: system RAM at 0, {ach.Size:X} bytes as rcheevos' map");
        Check(AchievementSession.ConsoleId(core.System) == (core.System == ConsoleSystem.GameGear ? 15u : 11u), $"{sys}: RetroAchievements console id");
    }
}
